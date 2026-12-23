using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace GuerillaWarfare
{
    /// <summary>
    /// Tracks the guerrilla resistance of one victim nation against one occupier nation.
    /// </summary>
    internal sealed class PairState
    {
        public int VictimId;
        public int OccupierId;
        public float Intensity;   // 0.15 .. 2.0, how organised and bold the partisans are
        public float Exhaustion;  // 0 .. ExhaustionToDefeat, war weariness of the occupier
        public float RaidTimer;
        public bool Announced;
        public bool Defeated;
        public int Raids;
        public int SuccessfulRaids;

        // v1.2.0: morale (alive homeland), fallen-homeland insurgency, puppet unrest
        public float Morale;
        public bool DeadHomeland;
        public float SabotageTimer;
        public int Sabotages;
        public float IntegrateBlockTimer;
        public bool PuppetResistance;
        public float Unrest;
        public float PressureTimer;
        public int PressureTicks;
        public bool PuppetWarStarted;

        // Stalemate tracking (alive-homeland resistance).
        public float Age;
        public float LastExhaustion;
        public float LastMorale;
        public float ProgressTimer;
        public int StalemateScore;

        // Seconds since the last successful raid: without pressure the occupier recovers weariness.
        public float SinceRaidSuccess;

        // Country Events milestones (fire once each).
        public bool MilestoneHalf;
        public bool MilestoneHigh;
        public bool MoraleWarned;
    }

    internal static class GuerrillaCore
    {
        private static readonly Dictionary<long, PairState> States = new Dictionary<long, PairState>();

        // Pairs whose uprising was broken while the homeland lives: no new uprising until this in-game time.
        private static readonly Dictionary<long, float> SuppressedUntil = new Dictionary<long, float>();

        // Fallen-homeland insurgencies that were crushed for good (keyed by victim/occupier pair).
        private static readonly HashSet<long> DeadDefeated = new HashSet<long>();

        // Fallen-homeland conflicts that are still simmering (victim destroyed, occupier/killer alive).
        private static readonly HashSet<long> DeadPairs = new HashSet<long>();

        // Puppet unrest pairs collected for the current tick.
        private static readonly HashSet<long> PuppetSet = new HashSet<long>();

        // Scratch collections reused every tick to keep allocations low.
        private static readonly List<long> PairKeys = new List<long>();
        private static readonly HashSet<long> PairSet = new HashSet<long>();
        private static readonly List<long> RemoveBuffer = new List<long>();
        private static readonly List<long> DeadPairsRemove = new List<long>();
        private static readonly List<long> StateKeysBuffer = new List<long>();
        private static readonly List<LandTile> ClaimBuffer = new List<LandTile>();

        private static readonly Dictionary<int, List<LandTile>> DeadTilesByOwner = new Dictionary<int, List<LandTile>>();
        private static readonly List<LandTile> EmptyDeadTiles = new List<LandTile>();
        private static float _deadScanTime = float.NegativeInfinity;

        private struct PendingRevival
        {
            public int VictimId;
            public int DeadOccupierId;
        }

        private static readonly List<PendingRevival> PendingRevivals = new List<PendingRevival>();

        private static Func<Color, Color> _warBorder;
        private static Func<Color, Color> _faintBorder;
        private static Func<FrameDisplayConfig, LandTile, Color, Color> _terrainShading;
        private static Func<FrameDisplayConfig, Color, LandTile, Color> _crossingFade;

        private static FieldInfo _nationLogicMe;
        private static MethodInfo _setNewPos;
        private static bool _reflectionErrorLogged;

        public static int ActiveStateCount => States.Count;

        private static long Key(int victimId, int occupierId)
        {
            return ((long)victimId << 32) | (uint)occupierId;
        }

        private static int KeyVictim(long key)
        {
            return (int)(key >> 32);
        }

        private static int KeyOccupier(long key)
        {
            return (int)(key & 0xffffffffL);
        }

        private static Nation SafeNation(int id)
        {
            List<Nation> all = Events.allNations;
            if (all == null || id < 0 || id >= all.Count)
            {
                return null;
            }
            return all[id];
        }

        private static float Now()
        {
            Events events = MySingleton<Events>.Instance;
            return events != null ? events.inGameTime : 0f;
        }

        public static void Reset()
        {
            States.Clear();
            SuppressedUntil.Clear();
            DeadDefeated.Clear();
            DeadPairs.Clear();
            PuppetSet.Clear();
            PairKeys.Clear();
            PairSet.Clear();
            RemoveBuffer.Clear();
            DeadPairsRemove.Clear();
            StateKeysBuffer.Clear();
            ClaimBuffer.Clear();
            DeadTilesByOwner.Clear();
            _deadScanTime = float.NegativeInfinity;
            PendingRevivals.Clear();
        }

        // ------------------------------------------------------------------
        //  Simulation tick
        // ------------------------------------------------------------------

        public static void Tick(float dt)
        {
            Plugin cfg = Plugin.Instance;
            if (cfg == null || Events.activeWars == null || Events.activeNations == null || Events.allNations == null)
            {
                return;
            }
            if (dt <= 0f)
            {
                return;
            }

            float now = Now();

            // 0) Revive homelands whose occupier collapsed since the last tick.
            ProcessPendingRevivals(cfg, now);

            // 1) Snapshot every occupation: occupierId -> victimId -> occupied tiles.
            //    Destroyed rightful owners are kept so fallen-homeland insurgencies can see held land.
            Dictionary<int, Dictionary<int, List<LandTile>>> occupations = null;
            List<Nation> active = Events.activeNations;
            for (int i = 0; i < active.Count; i++)
            {
                Nation occupier = active[i];
                if (occupier == null || occupier.destroyed || occupier.occupiedTiles == null || occupier.occupiedTiles.Count == 0)
                {
                    continue;
                }
                foreach (LandTile tile in occupier.occupiedTiles)
                {
                    if (tile == null || tile.owner != occupier)
                    {
                        continue;
                    }
                    Nation rightful = tile.rightfulOwner;
                    if (rightful == null || rightful == occupier)
                    {
                        continue;
                    }
                    if (occupations == null)
                    {
                        occupations = new Dictionary<int, Dictionary<int, List<LandTile>>>();
                    }
                    if (!occupations.TryGetValue(occupier.id, out Dictionary<int, List<LandTile>> byVictim))
                    {
                        byVictim = new Dictionary<int, List<LandTile>>();
                        occupations[occupier.id] = byVictim;
                    }
                    if (!byVictim.TryGetValue(rightful.id, out List<LandTile> list))
                    {
                        list = new List<LandTile>();
                        byVictim[rightful.id] = list;
                    }
                    list.Add(tile);
                }
            }

            // 2) Collect the (victim, occupier) pairs that are currently relevant.
            PairKeys.Clear();
            PairSet.Clear();
            PuppetSet.Clear();

            List<War> wars = Events.activeWars;
            for (int w = 0; w < wars.Count; w++)
            {
                War war = wars[w];
                if (war == null || war.attackersLeft == null || war.defendersLeft == null)
                {
                    continue;
                }
                for (int ai = 0; ai < war.attackersLeft.Count; ai++)
                {
                    Nation attacker = SafeNation(war.attackersLeft[ai]);
                    if (attacker == null || attacker.destroyed)
                    {
                        continue;
                    }
                    for (int di = 0; di < war.defendersLeft.Count; di++)
                    {
                        Nation defender = SafeNation(war.defendersLeft[di]);
                        if (defender == null || defender.destroyed || defender == attacker)
                        {
                            continue;
                        }
                        // A defender under attack always starts a (possibly latent) resistance movement.
                        AddPair(defender.id, attacker.id, now);
                        // The attacker only gets guerrillas if the defender manages to occupy its land.
                        if (HasOccupation(occupations, defender.id, attacker.id))
                        {
                            AddPair(attacker.id, defender.id, now);
                        }
                    }
                }
            }

            // Peacetime occupations keep simmering until integrated or abandoned; dead homelands keep fighting.
            if (occupations != null)
            {
                foreach (KeyValuePair<int, Dictionary<int, List<LandTile>>> occKv in occupations)
                {
                    Nation occupier = SafeNation(occKv.Key);
                    if (occupier == null || occupier.destroyed)
                    {
                        continue;
                    }
                    foreach (KeyValuePair<int, List<LandTile>> vicKv in occKv.Value)
                    {
                        if (vicKv.Value == null || vicKv.Value.Count == 0)
                        {
                            continue;
                        }
                        Nation victim = SafeNation(vicKv.Key);
                        if (victim == null || victim == occupier)
                        {
                            continue;
                        }
                        if (!victim.destroyed)
                        {
                            AddPair(victim.id, occupier.id, now);
                        }
                        // Destroyed nations never start a new insurgency here: only remnants of a
                        // resistance that was already fighting before the homeland fell (DeadPairs,
                        // seeded when the nation was destroyed) keep going.
                    }
                }
            }

            // Fallen-homeland conflicts whose killer holds no land but left dead tiles behind.
            if (cfg.DeadHomelandEnabled.Value)
            {
                if (DeadPairs.Count > 0)
                {
                    DeadPairsRemove.Clear();
                    foreach (long dkey in DeadPairs)
                    {
                        int vId = KeyVictim(dkey);
                        int oId = KeyOccupier(dkey);
                        Nation victim = SafeNation(vId);
                        Nation occupier = SafeNation(oId);
                        if (victim == null || occupier == null || !victim.destroyed || occupier.destroyed
                            || occupier == victim || DeadDefeated.Contains(dkey))
                        {
                            DeadPairsRemove.Add(dkey);
                            continue;
                        }
                        AddRawPair(dkey);
                    }
                    for (int i = 0; i < DeadPairsRemove.Count; i++)
                    {
                        DeadPairs.Remove(DeadPairsRemove[i]);
                    }
                }
            }
            else if (DeadPairs.Count > 0)
            {
                DeadPairs.Clear();
            }

            // Puppet unrest: puppets with low loyalty or autonomy simmer against their liege.
            if (cfg.PuppetUnrestEnabled.Value)
            {
                for (int i = 0; i < active.Count; i++)
                {
                    Nation puppet = active[i];
                    if (puppet == null || puppet.destroyed || !puppet.IsPuppet())
                    {
                        continue;
                    }
                    Nation liege = SafeNation(puppet.liegeId);
                    if (liege == null || liege.destroyed || liege == puppet)
                    {
                        continue;
                    }
                    long pkey = Key(puppet.id, liege.id);
                    bool hasState = States.TryGetValue(pkey, out PairState pstate) && pstate.PuppetResistance;
                    if (hasState || ShouldStartPuppetUnrest(cfg, puppet))
                    {
                        PuppetSet.Add(pkey);
                        AddRawPair(pkey);
                    }
                }
            }

            // 3) Advance every relevant pair.
            for (int i = 0; i < PairKeys.Count; i++)
            {
                long key = PairKeys[i];
                int victimId = KeyVictim(key);
                int occupierId = KeyOccupier(key);
                Nation victim = SafeNation(victimId);
                Nation occupier = SafeNation(occupierId);
                if (victim == null || occupier == null || occupier.destroyed || victim == occupier)
                {
                    continue;
                }

                bool puppetKey = PuppetSet.Contains(key);
                bool deadKey = !puppetKey && victim.destroyed;
                if (deadKey)
                {
                    if (!cfg.DeadHomelandEnabled.Value || DeadDefeated.Contains(key) || !DeadPairs.Contains(key))
                    {
                        continue;
                    }
                }
                else if (!puppetKey && IsSuppressed(key, now))
                {
                    continue;
                }

                if (!States.TryGetValue(key, out PairState state))
                {
                    state = new PairState
                    {
                        VictimId = victimId,
                        OccupierId = occupierId,
                        Intensity = 0.15f,
                        RaidTimer = UnityEngine.Random.Range(0.6f, 1.6f),
                        Morale = cfg.MoraleStart.Value
                    };
                    States[key] = state;
                }

                List<LandTile> tiles = null;
                if (occupations != null && occupations.TryGetValue(occupierId, out Dictionary<int, List<LandTile>> byVictim))
                {
                    byVictim.TryGetValue(victimId, out tiles);
                }

                if (puppetKey)
                {
                    if (!state.PuppetResistance)
                    {
                        state.PuppetResistance = true;
                        state.DeadHomeland = false;
                        state.Defeated = false;
                        state.Unrest = 0f;
                        state.PressureTimer = 1.5f;
                        state.PuppetWarStarted = false;
                        state.Announced = false;
                    }
                    UpdatePuppetUnrest(state, victim, occupier, cfg, dt);
                }
                else if (deadKey)
                {
                    if (!state.DeadHomeland)
                    {
                        state.DeadHomeland = true;
                        state.PuppetResistance = false;
                        state.Defeated = false;
                        state.SabotageTimer = UnityEngine.Random.Range(1.0f, 2.5f);
                        state.Intensity = Mathf.Max(state.Intensity, 0.30f);
                        if (state.Morale <= 0f)
                        {
                            state.Morale = cfg.MoraleStart.Value;
                        }
                    }
                    UpdateDeadHomeland(state, victim, occupier, tiles, cfg, now, dt);
                }
                else
                {
                    if (state.DeadHomeland || state.PuppetResistance)
                    {
                        // The homeland was restored (or the nation is no longer a puppet): back to normal resistance.
                        state.DeadHomeland = false;
                        state.PuppetResistance = false;
                        state.Defeated = false;
                        state.Morale = cfg.MoraleStart.Value;
                        state.Announced = false;
                        state.Exhaustion = 0f;
                        state.SabotageTimer = 0f;
                        state.Age = 0f;
                        state.ProgressTimer = 0f;
                        state.StalemateScore = 0;
                        state.LastExhaustion = 0f;
                        state.LastMorale = state.Morale;
                        state.SinceRaidSuccess = 0f;
                        state.MilestoneHalf = false;
                        state.MilestoneHigh = false;
                        state.MoraleWarned = false;
                    }
                    UpdatePair(state, victim, occupier, tiles, dt);
                }
            }

            // 4) Let states that are no longer active (peace + no occupation, or a dead side) fade out.
            if (States.Count > 0)
            {
                RemoveBuffer.Clear();
                foreach (KeyValuePair<long, PairState> kv in States)
                {
                    if (PairSet.Contains(kv.Key))
                    {
                        continue;
                    }
                    PairState state = kv.Value;
                    Nation victim = SafeNation(state.VictimId);
                    Nation occupier = SafeNation(state.OccupierId);
                    if (state.PuppetResistance || state.DeadHomeland || state.Defeated)
                    {
                        RemoveBuffer.Add(kv.Key);
                        continue;
                    }
                    if (victim == null || occupier == null || victim.destroyed || occupier.destroyed)
                    {
                        RemoveBuffer.Add(kv.Key);
                        continue;
                    }
                    state.Intensity = Mathf.MoveTowards(state.Intensity, 0f, 0.08f * dt);
                    state.Exhaustion = Mathf.MoveTowards(state.Exhaustion, 0f, 0.6f * dt);
                    if (state.Intensity <= 0.01f && state.Exhaustion <= 0.01f)
                    {
                        RemoveBuffer.Add(kv.Key);
                    }
                }
                for (int i = 0; i < RemoveBuffer.Count; i++)
                {
                    States.Remove(RemoveBuffer[i]);
                }
            }
        }

        private static void AddRawPair(long key)
        {
            if (PairSet.Add(key))
            {
                PairKeys.Add(key);
            }
        }

        private static void AddPair(int victimId, int occupierId, float now)
        {
            long key = Key(victimId, occupierId);
            if (IsSuppressed(key, now))
            {
                return;
            }
            // A puppet resisting its own liege is handled by the puppet unrest system, not by
            // ordinary guerrilla resistance (which would otherwise never end).
            Nation victim = SafeNation(victimId);
            if (victim != null && victim.IsPuppet() && victim.liegeId == occupierId)
            {
                return;
            }
            AddRawPair(key);
        }

        private static bool IsSuppressed(long key, float now)
        {
            if (!SuppressedUntil.TryGetValue(key, out float until))
            {
                return false;
            }
            if (until <= now)
            {
                SuppressedUntil.Remove(key);
                return false;
            }
            return true;
        }

        private static bool HasOccupation(Dictionary<int, Dictionary<int, List<LandTile>>> occupations, int occupierId, int victimId)
        {
            return occupations != null
                && occupations.TryGetValue(occupierId, out Dictionary<int, List<LandTile>> byVictim)
                && byVictim.TryGetValue(victimId, out List<LandTile> list)
                && list.Count > 0;
        }

        // ------------------------------------------------------------------
        //  Normal resistance (homeland still alive)
        // ------------------------------------------------------------------

        private static void UpdatePair(PairState state, Nation victim, Nation occupier, List<LandTile> occupiedTiles, float dt)
        {
            Plugin cfg = Plugin.Instance;
            int occupiedCount = occupiedTiles != null ? occupiedTiles.Count : 0;
            bool atWar = victim.IsWarEnemyOf(occupier);

            int occupiedCities = 0;
            if (victim.cities != null)
            {
                for (int i = 0; i < victim.cities.Count; i++)
                {
                    City city = victim.cities[i];
                    if (city != null && city.owner == occupier && city.rightfulOwner == victim)
                    {
                        occupiedCities++;
                    }
                }
            }

            // Target intensity: rises with the share of the country under occupation, occupied cities and time.
            float totalLand = Mathf.Max(1f, victim.area + occupiedCount);
            float lostRatio = occupiedCount / totalLand;
            float target;
            if (occupiedCount == 0)
            {
                target = 0.15f; // latent resistance while at war but not invaded yet
            }
            else
            {
                target = 0.25f
                    + 0.85f * Mathf.Clamp01(lostRatio * 2.5f)
                    + 0.10f * Mathf.Min(occupiedCities, 3)
                    + 0.10f;
                if (!atWar)
                {
                    target *= 0.7f; // peacetime resistance is less organised
                }
                target = Mathf.Clamp(target, 0.20f, 2.0f);
            }

            float ramp = target > state.Intensity ? 0.09f : 0.035f;
            state.Intensity = Mathf.MoveTowards(state.Intensity, target, ramp * dt);

            if (occupiedCount == 0)
            {
                // At war but not invaded yet: the resistance is latent, nothing to raid.
                return;
            }

            // Morale: partisans can be worn down and broken even while the homeland still exists.
            if (cfg.MoraleEnabled.Value)
            {
                UpdateMorale(state, victim, occupier, occupiedCount, cfg, dt, false);
                if (state.Morale <= 0f)
                {
                    PartisansLose(state, victim, occupier, cfg);
                    return;
                }
                if (!state.MoraleWarned && state.Morale <= 25f)
                {
                    state.MoraleWarned = true;
                    CountryEventLog.Record(CountryEventLog.Faltering, victim, occupier);
                }
            }

            if (!state.Announced && atWar)
            {
                Announce(state, victim, occupier, occupiedCount, occupiedCities, true);
            }

            // Occupied cities drift toward open revolt while partisans are active.
            float revoltMultiplier = cfg.RevoltGrowthMultiplier.Value;
            if (occupiedCities > 0 && revoltMultiplier > 0f && victim.cities != null)
            {
                float growth = (0.25f + 0.35f * state.Intensity) * revoltMultiplier * dt;
                for (int i = 0; i < victim.cities.Count; i++)
                {
                    City city = victim.cities[i];
                    if (city != null && city.owner == occupier && city.rightfulOwner == victim)
                    {
                        city.RevoltProgress = Mathf.Min(150f, city.RevoltProgress + growth);
                    }
                }
            }

            // Constant wear on the occupier for as long as the occupation lasts.
            float threshold = Mathf.Max(10f, cfg.ExhaustionToDefeat.Value);
            float passive = cfg.PassiveExhaustion.Value
                * (0.10f + Mathf.Min(occupiedCount, 12) * 0.03f)
                * (0.5f + 0.5f * state.Intensity) * dt;
            if (passive > 0f)
            {
                // A broke occupier is more fragile: every coin of debt wears it down faster.
                if (occupier.StoredBns < 0)
                {
                    passive *= 1.15f;
                }
                state.Exhaustion = Mathf.Min(threshold, state.Exhaustion + passive);
            }

            // If the partisans stop landing raids, the occupier recovers: weariness bleeds away.
            state.SinceRaidSuccess += dt;
            if (cfg.ExhaustionDecay.Value > 0f && state.SinceRaidSuccess >= cfg.RaidMemory.Value)
            {
                state.Exhaustion = Mathf.Max(0f, state.Exhaustion - cfg.ExhaustionDecay.Value * dt);
            }

            // Country Events milestones: the occupation starts to crack, then is on the brink.
            float wearinessRatio = state.Exhaustion / threshold;
            if (!state.MilestoneHalf && wearinessRatio >= 0.5f)
            {
                state.MilestoneHalf = true;
                CountryEventLog.Record(CountryEventLog.Wavering, victim, occupier);
            }
            if (!state.MilestoneHigh && wearinessRatio >= 0.9f)
            {
                state.MilestoneHigh = true;
                CountryEventLog.Publish(CountryEventLog.Brink, Color.yellow, occupier.pos,
                    cfg.CountryEvents.Value && Settings.popupRevolts, victim, occupier);
            }

            // Periodic partisan raids.
            state.RaidTimer -= dt;
            if (state.RaidTimer <= 0f)
            {
                float min = Mathf.Max(0.2f, cfg.RaidIntervalMin.Value);
                float max = Mathf.Max(min, cfg.RaidIntervalMax.Value);
                state.RaidTimer = UnityEngine.Random.Range(min, max) / Mathf.Max(0.35f, state.Intensity);
                LaunchRaid(state, victim, occupier, occupiedTiles, occupiedCities, threshold);
                if (cfg.MoraleEnabled.Value && state.Morale <= 0f)
                {
                    PartisansLose(state, victim, occupier, cfg);
                    return;
                }
            }

            if (state.Exhaustion >= threshold - 0.001f)
            {
                DefeatOccupier(state, victim, occupier);
                return;
            }

            // Stalemate: a long struggle where neither side makes progress ends in a truce (status quo).
            if (cfg.StalemateEnabled.Value)
            {
                state.Age += dt;
                if (state.Age >= cfg.StalemateAfter.Value)
                {
                    state.ProgressTimer += dt;
                    if (state.ProgressTimer >= StalemateProgressWindow)
                    {
                        float exhaustionDelta = state.Exhaustion - state.LastExhaustion;
                        float moraleDelta = state.Morale - state.LastMorale;
                        state.LastExhaustion = state.Exhaustion;
                        state.LastMorale = state.Morale;
                        state.ProgressTimer = 0f;
                        if (exhaustionDelta < 1.5f && moraleDelta < 2f && moraleDelta > -2f)
                        {
                            state.StalemateScore++;
                        }
                        else
                        {
                            state.StalemateScore = 0;
                        }
                        if (state.StalemateScore >= 2)
                        {
                            ForceStalemate(state, victim, occupier, cfg);
                        }
                    }
                }
            }
        }

        private const float StalemateProgressWindow = 8f;

        /// <summary>
        /// Neither side can win: sign a truce, keep every tile where it is (status quo), and let the
        /// resistance rest for a while before it may rise again.
        /// </summary>
        private static void ForceStalemate(PairState state, Nation victim, Nation occupier, Plugin cfg)
        {
            long key = Key(state.VictimId, state.OccupierId);
            States.Remove(key);
            SuppressedUntil[key] = Now() + Mathf.Max(1f, cfg.MoraleBrokenCooldown.Value);

            try
            {
                if (victim.IsWarEnemyOf(occupier))
                {
                    MySingleton<Events>.Instance.ManualPeace(occupier, victim);
                }
                float endDate = MySingleton<Events>.Instance.inGameTime + Mathf.Max(10f, cfg.TruceAfterDefeat.Value);
                victim.truces.Add(new Truce(occupier.id) { endDate = endDate });
                occupier.truces.Add(new Truce(victim.id) { endDate = endDate });
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Stalemate truce failed: " + e);
            }

            // The contested land is split: half goes home, half stays with the occupier.
            if (cfg.StalemateSplitsLand.Value && !victim.destroyed && !occupier.destroyed)
            {
                SplitOccupiedTiles(victim, occupier);
            }

            CountryEventLog.Publish(CountryEventLog.Stalemate, Color.gray, occupier.pos,
                cfg.CountryEvents.Value && Settings.popupRevolts, victim, occupier);

            Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}STALEMATE between {victim.name} and {occupier.name}: "
                + $"a truce is signed after {state.Age:0}s of fighting. Contested land is split (see settlement); "
                + $"the resistance rests for {cfg.MoraleBrokenCooldown.Value:0}s. (weariness {state.Exhaustion:0}/{Mathf.Max(10f, cfg.ExhaustionToDefeat.Value):0}, morale {state.Morale:0})");
        }

        // ------------------------------------------------------------------
        //  Morale (shared by alive-homeland partisans and dead-homeland remnants)
        // ------------------------------------------------------------------

        private static void UpdateMorale(PairState state, Nation victim, Nation occupier, int occupiedCount, Plugin cfg, float dt, bool deadMode)
        {
            float regen = 0f;
            float drain = 0f;

            bool suppressing = occupier.isSuppressingRevolts;
            float suppressFactor = suppressing ? (occupier.IsPuppet() ? 0.5f : 1f) : 0f;
            if (suppressFactor > 0f)
            {
                drain += cfg.MoraleSuppressionDrain.Value * suppressFactor;
            }
            if (occupier.combatEfficiency <= 4)
            {
                drain += cfg.MoraleStrengthDrain.Value;
            }
            bool rich = occupier.StoredBns > 150 && occupier.StoredBns > Mathf.Max(0, victim.StoredBns) * 2;
            if (rich)
            {
                drain += cfg.MoraleWealthDrain.Value;
            }
            if (suppressFactor <= 0f)
            {
                regen += cfg.MoraleRegen.Value;
            }
            if (occupier.combatEfficiency >= 8)
            {
                regen += cfg.MoraleRegen.Value * 0.5f;
            }

            // An occupier busy with a fresh revolt elsewhere is distracted: its partisans breathe easier.
            bool distracted = HasActiveTempBonus(occupier, typeof(Temporary_RevoltSpawned));
            if (distracted)
            {
                drain *= 1f - Mathf.Clamp01(cfg.MoraleDistractionFactor.Value);
                regen += cfg.MoraleRegen.Value * 0.5f;
            }

            if (deadMode)
            {
                drain *= 1.15f;
                regen *= 0.5f;
            }

            state.Morale = Mathf.Clamp(state.Morale + (regen - drain) * dt, 0f, 100f);
        }

        private static void PartisansLose(PairState state, Nation victim, Nation occupier, Plugin cfg)
        {
            long key = Key(state.VictimId, state.OccupierId);
            bool deadMode = state.DeadHomeland;
            float cooldown = 0f;
            States.Remove(key);

            if (deadMode)
            {
                // Fallen-homeland remnants are crushed for good: no revival when the occupier later falls.
                DeadDefeated.Add(key);
                DeadPairs.Remove(key);
            }
            else
            {
                cooldown = Mathf.Max(1f, cfg.MoraleBrokenCooldown.Value);
                SuppressedUntil[key] = Now() + cooldown;
            }

            // Refresh the map so the guerrilla tint disappears on the occupier's land.
            Map map = MySingleton<Map>.Instance;
            if (map != null && occupier != null)
            {
                map.UpdateNationTilesOnMap(occupier);
            }

            string victimName = victim != null ? victim.name : "?";
            string occupierName = occupier != null ? occupier.name : "?";
            if (occupier != null)
            {
                float threshold = Mathf.Max(10f, cfg.ExhaustionToDefeat.Value);
                CountryEventLog.Publish(CountryEventLog.Broken, Color.gray, occupier.pos, cfg.CountryEvents.Value && Settings.popupRevolts,
                    victimName, occupierName);
                Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}{occupierName} has BROKEN the {victimName} guerrillas!"
                    + (deadMode
                        ? " The last remnants are crushed; the homeland stays dead."
                        : $" New uprisings are suppressed for {cooldown:0}s. (weariness was {state.Exhaustion:0}/{threshold:0})"));
            }

            // A broken resistance may be forced into submission: the nation becomes a puppet of the occupier.
            if (!deadMode)
            {
                // Peacetime settlement: the land the occupier holds becomes permanently theirs.
                if (cfg.DefeatCedesLand.Value && victim != null && occupier != null
                    && !victim.IsWarEnemyOf(occupier))
                {
                    CedeOccupiedTiles(victim, occupier);
                }
                TryPuppetize(victim, occupier, cfg);
            }
        }

        /// <summary>
        /// The resistance lost outside a war: every tile the occupier holds from the victim is ceded
        /// to the occupier for good (rightful ownership moves, cities included).
        /// </summary>
        private static void CedeOccupiedTiles(Nation victim, Nation occupier)
        {
            int ceded = 0;
            if (occupier.occupiedTiles != null)
            {
                foreach (LandTile tile in new List<LandTile>(occupier.occupiedTiles))
                {
                    if (tile == null || tile.owner != occupier || tile.rightfulOwner != victim)
                    {
                        continue;
                    }
                    tile.SetRightfulOwner(occupier);
                    if (tile.city != null && tile.city.rightfulOwner == victim)
                    {
                        tile.city.SetRightfulOwner(occupier);
                    }
                    MarkDirty(tile);
                    ceded++;
                }
            }
            if (ceded <= 0)
            {
                return;
            }
            Map map = MySingleton<Map>.Instance;
            if (map != null)
            {
                map.UpdateNationTilesOnMap(occupier);
                map.UpdateNationTilesOnMap(victim);
            }
            CountryEventLog.Record(CountryEventLog.Annexed, victim, occupier);
            Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}{victim.name}'s resistance is crushed: {ceded} occupied tile(s) are ceded to {occupier.name} for good.");
        }

        /// <summary>
        /// A stalemate splits the contested land: half goes back to the rightful owner, half is ceded.
        /// The split follows whole connected regions (like provinces) instead of random single tiles,
        /// so the border stays coherent. Regions that touch the homeland are returned first.
        /// </summary>
        private static void SplitOccupiedTiles(Nation victim, Nation occupier)
        {
            if (victim == null || occupier == null || occupier.occupiedTiles == null)
            {
                return;
            }
            List<LandTile> tiles = new List<LandTile>();
            foreach (LandTile tile in occupier.occupiedTiles)
            {
                if (tile != null && tile.owner == occupier && tile.rightfulOwner == victim)
                {
                    tiles.Add(tile);
                }
            }
            int count = tiles.Count;
            if (count == 0)
            {
                return;
            }

            // Group the contested tiles into connected regions (4-neighbour).
            HashSet<LandTile> contested = new HashSet<LandTile>(tiles);
            HashSet<LandTile> visited = new HashSet<LandTile>();
            List<List<LandTile>> regions = new List<List<LandTile>>();
            List<LandTile> queue = new List<LandTile>();
            for (int i = 0; i < count; i++)
            {
                LandTile start = tiles[i];
                if (!visited.Add(start))
                {
                    continue;
                }
                List<LandTile> region = new List<LandTile>();
                queue.Clear();
                queue.Add(start);
                for (int q = 0; q < queue.Count; q++)
                {
                    LandTile tile = queue[q];
                    region.Add(tile);
                    AddContestedNeighbour(tile.pleft, contested, visited, queue);
                    AddContestedNeighbour(tile.pright, contested, visited, queue);
                    AddContestedNeighbour(tile.pup, contested, visited, queue);
                    AddContestedNeighbour(tile.pdown, contested, visited, queue);
                }
                regions.Add(region);
            }

            // Bigger regions first, and regions that touch the homeland before the rest.
            regions.Sort((a, b) =>
            {
                bool ta = RegionTouchesNation(victim, a);
                bool tb = RegionTouchesNation(victim, b);
                if (ta != tb)
                {
                    return ta ? -1 : 1;
                }
                return b.Count.CompareTo(a.Count);
            });

            int returnTarget = (count + 1) / 2;
            bool[] giveBack = new bool[regions.Count];
            int planned = 0;
            for (int r = 0; r < regions.Count; r++)
            {
                int size = regions[r].Count;
                if (planned + size <= returnTarget)
                {
                    giveBack[r] = true;
                    planned += size;
                }
            }
            if (planned == 0 && regions.Count > 0)
            {
                giveBack[0] = true; // one huge region: at least something goes home
            }

            int returned = 0;
            int ceded = 0;
            for (int r = 0; r < regions.Count; r++)
            {
                List<LandTile> region = regions[r];
                for (int i = 0; i < region.Count; i++)
                {
                    LandTile tile = region[i];
                    if (giveBack[r])
                    {
                        tile.SeizeTile(victim);
                        MarkDirty(tile);
                        WakeNeighbours(tile);
                        returned++;
                    }
                    else
                    {
                        tile.SetRightfulOwner(occupier);
                        if (tile.city != null && tile.city.rightfulOwner == victim)
                        {
                            tile.city.SetRightfulOwner(occupier);
                        }
                        MarkDirty(tile);
                        ceded++;
                    }
                }
            }
            Map map = MySingleton<Map>.Instance;
            if (map != null)
            {
                map.UpdateNationTilesOnMap(occupier);
                map.UpdateNationTilesOnMap(victim);
            }
            CountryEventLog.Record(CountryEventLog.Split, victim, occupier);
            Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}Stalemate settlement between {victim.name} and {occupier.name}: "
                + $"{returned} tile(s) returned, {ceded} tile(s) ceded to {occupier.name} ({regions.Count} region(s) kept whole).");
        }

        private static void AddContestedNeighbour(LandTile neighbour, HashSet<LandTile> contested, HashSet<LandTile> visited, List<LandTile> queue)
        {
            if (neighbour != null && contested.Contains(neighbour) && visited.Add(neighbour))
            {
                queue.Add(neighbour);
            }
        }

        private static bool RegionTouchesNation(Nation nation, List<LandTile> region)
        {
            for (int i = 0; i < region.Count; i++)
            {
                LandTile tile = region[i];
                if (IsOwnedBy(tile.pleft, nation) || IsOwnedBy(tile.pright, nation)
                    || IsOwnedBy(tile.pup, nation) || IsOwnedBy(tile.pdown, nation))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// After a resistance is broken there is a chance that its nation is made a puppet of the occupier
        /// instead of simply being left alone. The puppet can later rise for independence.
        /// </summary>
        private static void TryPuppetize(Nation victim, Nation occupier, Plugin cfg)
        {
            if (victim == null || occupier == null || victim.destroyed || occupier.destroyed)
            {
                return;
            }
            float chance = Mathf.Clamp01(cfg.PuppetOnDefeatChance.Value);
            if (chance <= 0f || UnityEngine.Random.value > chance)
            {
                return;
            }
            if (occupier.IsPuppet() || victim.IsPuppet() || victim.puppetIds.Count > 0 || occupier == victim)
            {
                return;
            }
            try
            {
                Events events = MySingleton<Events>.Instance;
                if (events == null)
                {
                    return;
                }
                // End the war first so the defeated nation can be bound to the occupier cleanly.
                if (victim.IsWarEnemyOf(occupier))
                {
                    events.ManualPeace(occupier, victim);
                }
                events.ManualPuppet(occupier, victim);
                if (victim.IsPuppet() && victim.liegeId == occupier.id)
                {
                    // A puppet installed over a resisting people is unstable: low loyalty, low autonomy.
                    victim.puppetRank = Mathf.Clamp(victim.puppetRank, 0, 25);
                    victim.puppetLoyalty = Mathf.Clamp(victim.puppetLoyalty, 0, 30);
                    victim.UpdatePuppetColor();
                    CountryEventLog.Record(CountryEventLog.Puppeted, victim, occupier);
                    Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}{victim.name} is forced to submit and becomes a puppet of {occupier.name} "
                        + $"(loyalty {victim.puppetLoyalty}, autonomy {victim.puppetRank}).");
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Puppetization failed: " + e);
            }
        }

        // ------------------------------------------------------------------
        //  Raids
        // ------------------------------------------------------------------

        private static void LaunchRaid(PairState state, Nation victim, Nation occupier, List<LandTile> occupiedTiles, int occupiedCities, float threshold)
        {
            Plugin cfg = Plugin.Instance;
            LandTile target = PickTarget(victim, occupiedTiles);
            if (target == null)
            {
                return;
            }

            state.Raids++;
            bool occupierIsPuppet = occupier.IsPuppet();

            // A peacetime occupation only announces itself once the partisans actually strike.
            if (!state.Announced)
            {
                Announce(state, victim, occupier, occupiedTiles.Count, occupiedCities, false);
            }

            // Chance that the raid liberates the tile.
            float chance = 0.22f + 0.16f * state.Intensity;
            switch (target.type)
            {
                case Terrain.Forest:
                case Terrain.Hill:
                    chance += 0.15f;
                    break;
                case Terrain.Desert:
                case Terrain.Tundra:
                    chance += 0.05f;
                    break;
            }
            if (target.city != null)
            {
                chance += 0.10f;
            }
            if (HasFriendlyNeighbour(victim, target))
            {
                chance += 0.10f;
            }
            chance += 0.02f * (occupier.combatEfficiency - 5);
            if (occupiedCities > 0)
            {
                chance += 0.05f;
            }
            if (occupierIsPuppet)
            {
                // A puppet occupier is distracted by its own master and restless population.
                chance += cfg.PuppetOccupierRaidBonus.Value;
            }
            chance = Mathf.Clamp(chance, 0.08f, 0.88f);

            if (UnityEngine.Random.value < chance)
            {
                state.SuccessfulRaids++;
                state.SinceRaidSuccess = 0f;
                bool wasCity = target.city != null;

                // Liberate the tile back to its rightful owner.
                target.RevoltOnTile(victim);
                MarkDirty(target);
                WakeNeighbours(target);

                // Bleed the occupier.
                int drainMin = Mathf.Max(0, cfg.GoldDrainMin.Value);
                int drainMax = Mathf.Max(drainMin, cfg.GoldDrainMax.Value);
                int drain = UnityEngine.Random.Range(drainMin, drainMax + 1) + Mathf.RoundToInt(6f * state.Intensity);
                if (drain > 0)
                {
                    occupier.StoredBns -= drain;
                }

                if (occupier.combatEfficiency < 11
                    && UnityEngine.Random.value < cfg.CeDegradeChance.Value * (0.6f + 0.6f * state.Intensity))
                {
                    occupier.DecreaseCE();
                    Plugin.Log?.LogInfo($"[GuerillaWarfare] {victim.name} partisans wear down {occupier.name}: combat efficiency is now {occupier.combatEfficiency}.");
                }

                // War weariness grows with every liberated tile (cities hurt more).
                float gain = (1.2f + 0.9f * state.Intensity) * (wasCity ? 1.15f : 1.0f);
                state.Exhaustion = Mathf.Min(threshold, state.Exhaustion + gain);

                if (cfg.MoraleEnabled.Value)
                {
                    state.Morale = Mathf.Clamp(state.Morale + cfg.MoraleRaidWinGain.Value * (0.75f + 0.25f * state.Intensity), 0f, 100f);
                }

                // A puppet occupier bleeds its liege's patience: unrest grows and the liege pays for puppet problems.
                if (occupierIsPuppet)
                {
                    occupier.Loyalty = Mathf.Max(0, occupier.Loyalty - 1);
                    Nation liege = SafeNation(occupier.liegeId);
                    if (liege != null && !liege.destroyed && liege.IsLiege() && UnityEngine.Random.value < 0.35f)
                    {
                        AddTempBonus<Temporary_PuppetProblems>(liege);
                    }
                }

                PopupCommands popups = PopupCommands.Instance;
                if (popups != null)
                {
                    if (wasCity)
                    {
                        if (UnityEngine.Random.value < 0.5f)
                        {
                            popups.Fire(target);
                        }
                    }
                    else if (UnityEngine.Random.value < 0.35f)
                    {
                        popups.Smoke(target);
                    }
                }

                if (state.SuccessfulRaids <= 3 || state.SuccessfulRaids % 5 == 0 || wasCity)
                {
                    Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}Raid success: {victim.name} liberated ({target.x},{target.y}) from {occupier.name}. "
                        + $"Occupier gold -{drain}; weariness {state.Exhaustion:0}/{threshold:0}; morale {state.Morale:0}.");
                }
                if (state.SuccessfulRaids == 1 || state.SuccessfulRaids % 5 == 0 || wasCity)
                {
                    CountryEventLog.Publish(CountryEventLog.Raid, Color.red, target.position,
                        cfg.CountryEvents.Value && Settings.popupRevolts, victim, occupier);
                }
            }
            else
            {
                // The raid was repelled: no weariness gained, the occupier only loses a little gold.
                int drain = UnityEngine.Random.Range(1, 5);
                occupier.StoredBns -= drain;
                if (cfg.MoraleEnabled.Value)
                {
                    float loss = cfg.MoraleRaidLoss.Value * (occupier.isSuppressingRevolts ? 1.5f : 1f);
                    state.Morale = Mathf.Max(0f, state.Morale - loss);
                }

                PopupCommands popups = PopupCommands.Instance;
                if (popups != null && UnityEngine.Random.value < 0.2f)
                {
                    popups.Smoke(target);
                }
            }
        }

        private static LandTile PickTarget(Nation victim, List<LandTile> occupiedTiles)
        {
            LandTile best = null;
            float totalWeight = 0f;
            for (int i = 0; i < occupiedTiles.Count; i++)
            {
                LandTile tile = occupiedTiles[i];
                if (tile == null || tile.owner == null || tile.rightfulOwner != victim)
                {
                    continue;
                }
                float weight = 1f;
                if (tile.city != null)
                {
                    weight += 2.0f;
                }
                if (HasFriendlyNeighbour(victim, tile))
                {
                    weight += 2.5f;
                }
                totalWeight += weight;
                // Weighted reservoir sampling.
                if (UnityEngine.Random.value * totalWeight <= weight)
                {
                    best = tile;
                }
            }
            return best;
        }

        private static bool HasFriendlyNeighbour(Nation victim, LandTile tile)
        {
            return IsOwnedBy(tile.pleft, victim)
                || IsOwnedBy(tile.pright, victim)
                || IsOwnedBy(tile.pup, victim)
                || IsOwnedBy(tile.pdown, victim);
        }

        private static bool IsOwnedBy(LandTile tile, Nation nation)
        {
            return tile != null && tile.owner == nation;
        }

        // ------------------------------------------------------------------
        //  Fallen homeland: remnants sabotage the occupier, homeland can be restored
        // ------------------------------------------------------------------

        private static bool OccupierHoldsTilesOf(Nation occupier, Nation victim)
        {
            if (occupier == null || occupier.occupiedTiles == null)
            {
                return false;
            }
            foreach (LandTile tile in occupier.occupiedTiles)
            {
                if (tile != null && tile.owner == occupier && tile.rightfulOwner == victim)
                {
                    return true;
                }
            }
            return false;
        }

        private static void InvalidateDeadTiles(int victimId)
        {
            // One global scan cache: any change forces the next lookup to rescan the map.
            _deadScanTime = float.NegativeInfinity;
        }

        /// <summary>
        /// Returns the owner-less tiles whose rightful owner is victimId. One map scan per second
        /// is shared by every dead-homeland insurgency instead of one scan per victim.
        /// </summary>
        private static List<LandTile> GetDeadTiles(int victimId, float now)
        {
            if (now - _deadScanTime >= 1f || now < _deadScanTime)
            {
                _deadScanTime = now;
                foreach (KeyValuePair<int, List<LandTile>> kv in DeadTilesByOwner)
                {
                    kv.Value.Clear();
                }
                Map map = MySingleton<Map>.Instance;
                if (map != null && Map.grid != null)
                {
                    SimpleGrid<LandTile> grid = Map.grid;
                    for (int y = 0; y < grid.height; y++)
                    {
                        for (int x = 0; x < grid.width; x++)
                        {
                            LandTile tile = grid.GetValue(x, y);
                            if (tile == null || tile.owner != null || tile.rightfulOwner == null)
                            {
                                continue;
                            }
                            int id = tile.rightfulOwner.id;
                            if (!DeadTilesByOwner.TryGetValue(id, out List<LandTile> list))
                            {
                                list = new List<LandTile>();
                                DeadTilesByOwner[id] = list;
                            }
                            list.Add(tile);
                        }
                    }
                }
            }
            return DeadTilesByOwner.TryGetValue(victimId, out List<LandTile> tiles) ? tiles : EmptyDeadTiles;
        }

        private static void UpdateDeadHomeland(PairState state, Nation victim, Nation occupier, List<LandTile> heldTiles, Plugin cfg, float now, float dt)
        {
            int heldCount = heldTiles != null ? heldTiles.Count : 0;
            List<LandTile> deadTiles = GetDeadTiles(victim.id, now);
            int deadCount = deadTiles.Count;
            bool killerMatch = victim.killerId == occupier.id;

            if (heldCount == 0 && (deadCount == 0 || !killerMatch))
            {
                // Nothing left to reclaim and no soil to rise from.
                long goneKey = Key(state.VictimId, state.OccupierId);
                States.Remove(goneKey);
                DeadPairs.Remove(goneKey);
                return;
            }

            // Intensity: bolder while occupied land remains to be liberated, quieter when only dead soil waits.
            float target = heldCount > 0
                ? 0.40f + 0.70f * Mathf.Clamp01((heldCount / (float)Mathf.Max(1, heldCount + deadCount)) * 2f)
                : 0.30f;
            if (killerMatch)
            {
                target += 0.10f;
            }
            target = Mathf.Clamp(target, 0.25f, 1.6f);
            state.Intensity = Mathf.MoveTowards(state.Intensity, target, (target > state.Intensity ? 0.06f : 0.03f) * dt);

            if (!state.Announced)
            {
                state.Announced = true;
                CountryEventLog.Publish(CountryEventLog.Remnants, new Color(0.75f, 0.25f, 0.25f), occupier.pos,
                    cfg.CountryEvents.Value && Settings.popupRevolts, victim.name, occupier.name);
                Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}Remnants of {victim.name} keep fighting {occupier.name} after the homeland fell: "
                    + $"{heldCount} occupied tile(s), {deadCount} dead homeland tile(s), killerMatch={killerMatch}");
            }

            if (cfg.MoraleEnabled.Value)
            {
                UpdateMorale(state, victim, occupier, heldCount, cfg, dt, true);
                if (state.Morale <= 0f)
                {
                    PartisansLose(state, victim, occupier, cfg);
                    return;
                }
            }

            // Weariness is only a visual/pace meter in this mode: there is no occupier government to force to peace.
            float threshold = Mathf.Max(10f, cfg.ExhaustionToDefeat.Value);
            float passive = cfg.PassiveExhaustion.Value * 0.06f * (0.5f + 0.5f * state.Intensity) * dt;
            if (passive > 0f)
            {
                state.Exhaustion = Mathf.Min(threshold, state.Exhaustion + passive);
            }

            state.SabotageTimer -= dt;
            if (state.SabotageTimer <= 0f)
            {
                float min = Mathf.Max(0.5f, cfg.SabotageIntervalMin.Value);
                float max = Mathf.Max(min, cfg.SabotageIntervalMax.Value);
                state.SabotageTimer = UnityEngine.Random.Range(min, max) / Mathf.Clamp(0.55f + 0.45f * state.Intensity, 0.5f, 1.3f);
                LaunchSabotage(state, victim, occupier, heldTiles, deadTiles, threshold, cfg);
                if (cfg.MoraleEnabled.Value && state.Morale <= 0f)
                {
                    PartisansLose(state, victim, occupier, cfg);
                }
            }
        }

        private static LandTile PickSabotageTarget(List<LandTile> heldTiles, List<LandTile> deadTiles)
        {
            if (heldTiles != null && heldTiles.Count > 0)
            {
                LandTile best = null;
                float totalWeight = 0f;
                for (int i = 0; i < heldTiles.Count; i++)
                {
                    LandTile tile = heldTiles[i];
                    if (tile == null || tile.owner == null)
                    {
                        continue;
                    }
                    float weight = 1f + (tile.city != null ? 2.5f : 0f);
                    totalWeight += weight;
                    if (UnityEngine.Random.value * totalWeight <= weight)
                    {
                        best = tile;
                    }
                }
                if (best != null)
                {
                    return best;
                }
            }
            if (deadTiles != null)
            {
                for (int i = 0; i < deadTiles.Count; i++)
                {
                    LandTile tile = deadTiles[i];
                    if (tile != null && tile.city != null)
                    {
                        return tile;
                    }
                }
                for (int i = 0; i < deadTiles.Count; i++)
                {
                    LandTile tile = deadTiles[i];
                    if (tile != null && tile.isOwnable)
                    {
                        return tile;
                    }
                }
            }
            return null;
        }

        private static void LaunchSabotage(PairState state, Nation victim, Nation occupier, List<LandTile> heldTiles,
            List<LandTile> deadTiles, float threshold, Plugin cfg)
        {
            LandTile target = PickSabotageTarget(heldTiles, deadTiles);
            if (target == null)
            {
                return;
            }
            state.Sabotages++;

            // Sabotage is easier in rough terrain and against a distracted, overstretched or puppet occupier.
            float chance = 0.58f + 0.16f * state.Intensity + 0.025f * (occupier.combatEfficiency - 5);
            if (target.type == Terrain.Forest || target.type == Terrain.Hill)
            {
                chance += 0.08f;
            }
            if (occupier.isSuppressingRevolts)
            {
                chance -= occupier.IsPuppet() ? 0.10f : 0.20f;
            }
            if (occupier.IsPuppet())
            {
                chance += cfg.PuppetOccupierRaidBonus.Value;
            }
            if (HasActiveTempBonus(occupier, typeof(Temporary_RevoltSpawned)))
            {
                chance += 0.08f;
            }
            chance = Mathf.Clamp(chance, 0.15f, 0.95f);

            if (UnityEngine.Random.value < chance)
            {
                int drainMin = Mathf.Max(0, cfg.GoldDrainMin.Value);
                int drainMax = Mathf.Max(drainMin, cfg.GoldDrainMax.Value);
                int drain = UnityEngine.Random.Range(drainMin, drainMax + 1) + Mathf.RoundToInt(5f * state.Intensity);
                if (drain > 0)
                {
                    occupier.StoredBns -= drain;
                }

                if (occupier.combatEfficiency < 11
                    && UnityEngine.Random.value < cfg.CeDegradeChance.Value * (0.5f + 0.4f * state.Intensity) * 0.75f)
                {
                    occupier.DecreaseCE();
                    Plugin.Log?.LogInfo($"[GuerillaWarfare] {victim.name} remnants sabotage {occupier.name}: combat efficiency is now {occupier.combatEfficiency}.");
                }

                // Real economic penalty: the game's own Temporary_EconomicSlump (negative income for 60s).
                if (cfg.SabotageSlump.Value && !HasActiveTempBonus(occupier, typeof(Temporary_EconomicSlump)))
                {
                    AddTempBonus<Temporary_EconomicSlump>(occupier);
                }

                state.Exhaustion = Mathf.Min(threshold, state.Exhaustion + 2.5f + 1.5f * state.Intensity);
                if (cfg.MoraleEnabled.Value)
                {
                    state.Morale = Mathf.Clamp(state.Morale + cfg.SabotageMoraleGain.Value, 0f, 100f);
                }

                PopupCommands popups = PopupCommands.Instance;
                if (popups != null && (Settings.displayMapAnimations || Settings.popupRevolts))
                {
                    bool wasCity = target.city != null;
                    if (wasCity || UnityEngine.Random.value < 0.35f)
                    {
                        popups.Fire(target);
                    }
                    else
                    {
                        popups.Smoke(target);
                    }
                }
                if (target.owner == occupier)
                {
                    MarkDirty(target);
                }

                if (state.Sabotages == 1 || state.Sabotages % 3 == 0 || target.city != null)
                {
                    CountryEventLog.Publish(CountryEventLog.Sabotage, new Color(0.9f, 0.35f, 0.2f), target.position,
                        cfg.CountryEvents.Value && Settings.popupRevolts, victim.name, occupier.name);
                }
                Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}Sabotage by {victim.name} remnants against {occupier.name} ({target.x},{target.y}): "
                    + $"gold -{drain}; slump active={HasActiveTempBonus(occupier, typeof(Temporary_EconomicSlump))}; morale {state.Morale:0}.");
            }
            else
            {
                int drain = UnityEngine.Random.Range(1, 4);
                occupier.StoredBns -= drain;
                if (cfg.MoraleEnabled.Value)
                {
                    float loss = cfg.SabotageMoraleLoss.Value * (occupier.isSuppressingRevolts ? 1.5f : 1f);
                    state.Morale = Mathf.Max(0f, state.Morale - loss);
                }
                PopupCommands popups = PopupCommands.Instance;
                if (popups != null && UnityEngine.Random.value < 0.2f
                    && (Settings.displayMapAnimations || Settings.popupRevolts))
                {
                    popups.Smoke(target);
                }
            }
        }

        // ------------------------------------------------------------------
        //  Puppet unrest: puppets resist their liege and can win independence
        // ------------------------------------------------------------------

        private static bool ShouldStartPuppetUnrest(Plugin cfg, Nation puppet)
        {
            return cfg.PuppetUnrestEnabled.Value
                && (puppet.Loyalty <= cfg.PuppetLoyaltyThreshold.Value || puppet.Autonomy <= cfg.PuppetAutonomyThreshold.Value);
        }

        private static void UpdatePuppetUnrest(PairState state, Nation puppet, Nation liege, Plugin cfg, float dt)
        {
            long key = Key(state.VictimId, state.OccupierId);
            if (!puppet.IsPuppet() || puppet.liegeId != liege.id || liege.destroyed)
            {
                States.Remove(key);
                return;
            }

            bool atWarWithLiege = puppet.IsWarEnemyOf(liege);

            // An independence war just ended.
            if (state.PuppetWarStarted && !atWarWithLiege)
            {
                if (puppet.IsPuppet() && puppet.liegeId == liege.id && puppet.Autonomy >= cfg.PuppetReleaseAutonomy.Value)
                {
                    try
                    {
                        MySingleton<Events>.Instance.ManualRelease(liege, puppet);
                    }
                    catch (Exception e)
                    {
                        Plugin.Log?.LogError("[GuerillaWarfare] ManualRelease failed: " + e);
                    }
                    if (!puppet.IsPuppet())
                    {
                        Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}{liege.name} lets {puppet.name} go after its independence war (autonomy {puppet.Autonomy}).");
                        States.Remove(key);
                        return;
                    }
                }
                // The uprising failed to win independence: the liege reasserts control and unrest collapses.
                state.PuppetWarStarted = false;
                state.Unrest = Mathf.Min(state.Unrest, 10f);
                Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}{puppet.name}'s independence war against {liege.name} ended; uprising fizzles out "
                    + $"(loyalty {puppet.Loyalty}, autonomy {puppet.Autonomy}).");
            }

            if (!puppet.IsPuppet() || puppet.liegeId != liege.id)
            {
                States.Remove(key);
                return;
            }

            if (!state.Announced)
            {
                state.Announced = true;
                CountryEventLog.Publish(CountryEventLog.PuppetUnrest, Color.magenta, puppet.pos,
                    cfg.CountryEvents.Value && Settings.popupPuppets, puppet, liege);
                Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}Unrest simmers in {puppet.name} against its master {liege.name}: "
                    + $"loyalty {puppet.Loyalty}, autonomy {puppet.Autonomy}.");
            }

            bool triggered = ShouldStartPuppetUnrest(cfg, puppet);
            if (!state.PuppetWarStarted && !triggered && state.Unrest <= 1f)
            {
                States.Remove(key);
                Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}Unrest in {puppet.name} fades (loyalty {puppet.Loyalty}, autonomy {puppet.Autonomy}).");
                return;
            }

            // Unrest grows when the liege is weak, at war or distracted, and shrinks under effective suppression.
            float growth = cfg.PuppetUnrestGrowth.Value;
            if (liege.IsAtWar())
            {
                growth += 0.8f;
            }
            if (liege.combatEfficiency >= 8)
            {
                growth += 0.5f;
            }
            if (liege.StoredBns < 0)
            {
                growth += 0.4f;
            }
            if (atWarWithLiege)
            {
                growth += 0.8f;
            }
            if (liege.isSuppressingRevolts)
            {
                growth -= liege.IsPuppet() ? 0.4f : 0.9f;
            }
            if (liege.combatEfficiency <= 4)
            {
                growth -= 0.5f;
            }
            if (!triggered && !atWarWithLiege)
            {
                growth = Mathf.Min(growth, -0.3f);
            }
            state.Unrest = Mathf.Clamp(state.Unrest + growth * dt, 0f, 100f);

            // Pressure pulses: loyalty falls, autonomy rises, the liege pays for puppet problems.
            state.PressureTimer -= dt;
            if (state.PressureTimer <= 0f)
            {
                state.PressureTimer = 3.5f;
                state.PressureTicks++;
                puppet.Loyalty = Mathf.Max(0, puppet.Loyalty - 2);
                puppet.Autonomy = Mathf.Min(100, puppet.Autonomy + 2);
                if (cfg.PuppetLiegePenalty.Value && liege.IsLiege())
                {
                    AddTempBonus<Temporary_PuppetProblems>(liege);
                }
            }

            // At full unrest the puppet rises in an independence war (logged by the game as tpt_independence_war).
            if (!state.PuppetWarStarted && state.Unrest >= 99.999f)
            {
                if (!atWarWithLiege)
                {
                    try
                    {
                        MySingleton<Events>.Instance.ManualAttack(puppet, liege, false);
                    }
                    catch (Exception e)
                    {
                        Plugin.Log?.LogError("[GuerillaWarfare] Puppet independence attack failed: " + e);
                    }
                    atWarWithLiege = puppet.IsWarEnemyOf(liege);
                }
                if (atWarWithLiege)
                {
                    state.PuppetWarStarted = true;
                    state.Unrest = 100f;
                    CountryEventLog.Publish(CountryEventLog.PuppetRevolt, Color.magenta, puppet.pos, false, puppet, liege);
                    Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}{puppet.name} declares an independence war on its liege {liege.name}! "
                        + $"(loyalty {puppet.Loyalty}, autonomy {puppet.Autonomy})");
                }
                else
                {
                    state.Unrest = 90f; // try again shortly
                }
            }

            if (state.Unrest <= 0f && !state.PuppetWarStarted && !triggered)
            {
                States.Remove(key);
                Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}Unrest in {puppet.name} is crushed by {liege.name} (loyalty {puppet.Loyalty}, autonomy {puppet.Autonomy}).");
            }
        }

        // ------------------------------------------------------------------
        //  Occupier defeated: forced peace, partial return, cession, truce
        // ------------------------------------------------------------------

        private static void DefeatOccupier(PairState state, Nation victim, Nation occupier)
        {
            if (state.Defeated)
            {
                return;
            }
            state.Defeated = true;

            long key = Key(state.VictimId, state.OccupierId);
            if (victim == null || occupier == null || victim.destroyed || occupier.destroyed)
            {
                States.Remove(key);
                return;
            }

            Plugin cfg = Plugin.Instance;
            Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}{victim.name}'s guerrillas have WORN DOWN {occupier.name}! "
                + $"Raids: {state.SuccessfulRaids}/{state.Raids} successful. Forcing peace and a settlement.");

            // 1) Force the occupier to drop out of the war.
            try
            {
                if (victim.IsWarEnemyOf(occupier))
                {
                    MySingleton<Events>.Instance.ManualPeace(occupier, victim);
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] ManualPeace failed: " + e);
            }

            // 2) Settle every occupied tile of the victim: most go home, the rest are ceded for good.
            int liberated = 0;
            int ceded = 0;
            float returnChance = Mathf.Clamp01(cfg.ReturnChance.Value);
            try
            {
                if (occupier.occupiedTiles != null)
                {
                    foreach (LandTile tile in new List<LandTile>(occupier.occupiedTiles))
                    {
                        if (tile == null || tile.owner != occupier || tile.rightfulOwner != victim)
                        {
                            continue;
                        }
                        if (returnChance >= 1f || UnityEngine.Random.value < returnChance)
                        {
                            // Hand the tile back to its rightful owner.
                            tile.SeizeTile(victim);
                            MarkDirty(tile);
                            WakeNeighbours(tile);
                            liberated++;
                        }
                        else
                        {
                            // The treaty leaves this tile with the occupier permanently.
                            tile.SetRightfulOwner(occupier);
                            if (tile.city != null && tile.city.rightfulOwner == victim)
                            {
                                tile.city.SetRightfulOwner(occupier);
                            }
                            MarkDirty(tile);
                            WakeNeighbours(tile);
                            ceded++;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Liberation failed: " + e);
            }

            // 3) Guarantee a truce so the occupier cannot immediately re-invade.
            try
            {
                float endDate = MySingleton<Events>.Instance.inGameTime + Mathf.Max(10f, cfg.TruceAfterDefeat.Value);
                Truce toVictim = new Truce(victim.id) { endDate = endDate };
                occupier.truces.Add(toVictim);
                Truce toOccupier = new Truce(occupier.id) { endDate = endDate };
                victim.truces.Add(toOccupier);
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Truce failed: " + e);
            }

            // 4) Reward the victors and refresh the visuals / UI.
            try
            {
                if (liberated > 0)
                {
                    victim.IncreaseCE();
                    victim.StoredBns += Mathf.Min(150, 20 + liberated * 4);
                }

                PopupCommands popups = PopupCommands.Instance;
                if (popups != null)
                {
                    popups.RevoltSprite(victim);
                }

                Map map = MySingleton<Map>.Instance;
                if (map != null)
                {
                    map.UpdateNationTilesOnMap(victim);
                    map.UpdateNationTilesOnMap(occupier);
                }
                occupier.UpdateListererTilesOnMap();

                NationDiplomacy diplomacy = MySingleton<NationDiplomacy>.Instance;
                if (diplomacy != null)
                {
                    diplomacy.CheckDiplomacyUpdate(victim);
                    diplomacy.CheckDiplomacyUpdate(occupier);
                }
                EconomyManager economy = MySingleton<EconomyManager>.Instance;
                if (economy != null)
                {
                    economy.UpdateIncomeValues();
                }

                // Country Events: liberation + any permanently ceded land.
                if (cfg.CountryEvents.Value)
                {
                    CountryEventLog.Publish(CountryEventLog.Liberated, new Color(0.35f, 0.85f, 0.45f), victim.pos,
                        Settings.popupRevolts, victim, occupier);
                    if (ceded > 0)
                    {
                        CountryEventLog.Publish(CountryEventLog.Ceded, new Color(0.95f, 0.8f, 0.3f), occupier.pos,
                            Settings.popupRevolts, occupier, victim);
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Post-victory update failed: " + e);
            }

            Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}{victim.name} drove {occupier.name} out: liberated {liberated} tile(s), ceded {ceded} tile(s) to {occupier.name}. ");
            States.Remove(key);
        }

        // ------------------------------------------------------------------
        //  Nation destroyed hook (victim -> dead homeland; occupier -> revival)
        // ------------------------------------------------------------------

        public static void OnNationDestroyed(Nation nation, Nation attacker)
        {
            Plugin cfg = Plugin.Instance;
            if (cfg == null || !cfg.Enabled.Value || nation == null)
            {
                return;
            }
            Session session = Session.Instance;
            if (session == null || !session.activeStateOn)
            {
                return;
            }
            InvalidateDeadTiles(nation.id);

            Nation killer = attacker != null && attacker != nation && !attacker.destroyed ? attacker : null;
            if (killer == null)
            {
                Nation k = SafeNation(nation.killerId);
                if (k != null && k != nation && !k.destroyed)
                {
                    killer = k;
                }
            }

            // 1) States in which this nation was the victim: an alive-homeland uprising becomes a dead-homeland one.
            StateKeysBuffer.Clear();
            foreach (KeyValuePair<long, PairState> kv in States)
            {
                if (kv.Value.VictimId == nation.id)
                {
                    StateKeysBuffer.Add(kv.Key);
                }
            }
            for (int i = 0; i < StateKeysBuffer.Count; i++)
            {
                long key = StateKeysBuffer[i];
                if (!States.TryGetValue(key, out PairState state))
                {
                    continue;
                }
                Nation occupier = SafeNation(state.OccupierId);
                bool occupierAlive = occupier != null && !occupier.destroyed && occupier != nation;
                States.Remove(key);

                if (state.PuppetResistance || state.DeadHomeland || state.Defeated)
                {
                    continue;
                }
                if (!cfg.DeadHomelandEnabled.Value || !occupierAlive)
                {
                    continue;
                }
                bool isKiller = killer != null && occupier.id == killer.id;
                bool holdsLand = OccupierHoldsTilesOf(occupier, nation);
                if (!isKiller && !holdsLand)
                {
                    continue;
                }
                if (DeadDefeated.Contains(key))
                {
                    continue;
                }
                state.DeadHomeland = true;
                state.PuppetResistance = false;
                state.Defeated = false;
                state.Announced = false;
                state.SabotageTimer = UnityEngine.Random.Range(1.0f, 2.5f);
                state.Intensity = Mathf.Max(state.Intensity, 0.30f);
                if (state.Morale <= 0f)
                {
                    state.Morale = cfg.MoraleStart.Value;
                }
                States[key] = state;
                DeadPairs.Add(key);
            }

            // A nation that was already annexed or defeated does NOT get a fresh insurgency:
            // only the remnants of a resistance that was already fighting are carried over above.

            // 2) States in which this nation was the occupier: dead-homeland victims may now rise again.
            StateKeysBuffer.Clear();
            foreach (KeyValuePair<long, PairState> kv in States)
            {
                if (kv.Value.OccupierId == nation.id)
                {
                    StateKeysBuffer.Add(kv.Key);
                }
            }
            for (int i = 0; i < StateKeysBuffer.Count; i++)
            {
                long key = StateKeysBuffer[i];
                if (!States.TryGetValue(key, out PairState state))
                {
                    continue;
                }
                States.Remove(key);
                DeadPairs.Remove(key);
                SuppressedUntil.Remove(key);
                if (state.DeadHomeland && cfg.DeadHomelandEnabled.Value)
                {
                    Nation victim = SafeNation(state.VictimId);
                    if (victim != null && victim.destroyed)
                    {
                        PendingRevivals.Add(new PendingRevival { VictimId = state.VictimId, DeadOccupierId = nation.id });
                    }
                }
            }
            DeadPairs.RemoveWhere(k => KeyOccupier(k) == nation.id);
        }

        private static void ProcessPendingRevivals(Plugin cfg, float now)
        {
            if (PendingRevivals.Count == 0)
            {
                return;
            }
            for (int i = 0; i < PendingRevivals.Count; i++)
            {
                PendingRevival pending = PendingRevivals[i];
                if (!cfg.DeadHomelandEnabled.Value)
                {
                    continue;
                }
                Nation victim = SafeNation(pending.VictimId);
                if (victim == null || !victim.destroyed)
                {
                    continue;
                }
                Nation deadOccupier = SafeNation(pending.DeadOccupierId);
                TryReviveHomeland(victim, deadOccupier, cfg, now);
            }
            PendingRevivals.Clear();
        }

        /// <summary>
        /// Restores a destroyed nation on its dead (owner-less) tiles once the occupier that killed it has fallen.
        /// </summary>
        private static bool TryReviveHomeland(Nation victim, Nation deadOccupier, Plugin cfg, float now)
        {
            if (victim == null || !victim.destroyed)
            {
                return false;
            }
            InvalidateDeadTiles(victim.id);
            List<LandTile> dead = GetDeadTiles(victim.id, now);
            ClaimBuffer.Clear();
            for (int i = 0; i < dead.Count; i++)
            {
                LandTile tile = dead[i];
                if (tile != null && tile.owner == null && tile.rightfulOwner == victim && tile.isOwnable)
                {
                    ClaimBuffer.Add(tile);
                }
            }
            if (ClaimBuffer.Count == 0)
            {
                return false;
            }

            // Pick the new capital: a city that rightfully belongs to the victim first.
            LandTile capital = null;
            for (int i = 0; i < ClaimBuffer.Count; i++)
            {
                LandTile tile = ClaimBuffer[i];
                if (tile.city != null && tile.city.rightfulOwner == victim)
                {
                    capital = tile;
                    break;
                }
            }
            if (capital == null)
            {
                for (int i = 0; i < ClaimBuffer.Count; i++)
                {
                    if (ClaimBuffer[i].isLand)
                    {
                        capital = ClaimBuffer[i];
                        break;
                    }
                }
            }
            if (capital == null)
            {
                capital = ClaimBuffer[0];
            }

            string victimName = victim.name;
            string occupierName = deadOccupier != null ? deadOccupier.name : "?";
            int occupierPosX = deadOccupier != null ? deadOccupier.pos.x : capital.x;
            int occupierPosY = deadOccupier != null ? deadOccupier.pos.y : capital.y;

            // Bring the nation back to life before claiming tiles.
            try
            {
                victim.destroyed = false;
                victim.killerId = 0;
                victim.endYear = 0f;
                victim.startYear = now;
                victim.StoredBns = 50;
                victim.combatEfficiency = 5;
                victim.nlogic = null; // the old NationLogic was destroyed with the nation
                if (victim.truces != null)
                {
                    victim.truces.Clear();
                }
                if (_setNewPos == null)
                {
                    _setNewPos = typeof(Nation).GetMethod("SetNewPos", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                }
                _setNewPos?.Invoke(victim, new object[] { capital });
                victim.SetOriginalPos(capital.position);
                if (Events.activeNations != null && !Events.activeNations.Contains(victim))
                {
                    Events.activeNations.Add(victim);
                }

                Map map = MySingleton<Map>.Instance;
                if (victim.neighbours == null)
                {
                    victim.neighbours = new List<Nation>();
                }
                victim.neighbours.Clear();

                // Claim every dead tile of the homeland and rebuild the neighbour graph around it.
                for (int i = 0; i < ClaimBuffer.Count; i++)
                {
                    LandTile tile = ClaimBuffer[i];
                    tile.RevoltOnTile(victim);
                    if (map != null)
                    {
                        map.AddToUpdateTiles(tile);
                    }
                    LinkNeighbour(victim, tile.pleft);
                    LinkNeighbour(victim, tile.pright);
                    LinkNeighbour(victim, tile.pup);
                    LinkNeighbour(victim, tile.pdown);
                }
                for (int i = 0; i < ClaimBuffer.Count; i++)
                {
                    ClaimBuffer[i].CheckIfUnsafe();
                }

                Events events = MySingleton<Events>.Instance;
                events?.SpawnNationObjects(victim);

                EconomyManager economy = MySingleton<EconomyManager>.Instance;
                if (economy != null)
                {
                    economy.UpdateIncomeValues();
                }
                NationDiplomacy diplomacy = MySingleton<NationDiplomacy>.Instance;
                if (diplomacy != null)
                {
                    diplomacy.CheckDiplomacyUpdate(victim);
                }
                StatsManager stats = MySingleton<StatsManager>.Instance;
                if (stats != null)
                {
                    stats.RemapGraph();
                }
                AddTempBonus<Temporary_NewNation>(victim);

                if (map != null)
                {
                    if (victim.area > 150)
                    {
                        map.UpdateWholeMap();
                    }
                    else
                    {
                        map.UpdateNationTilesOnMap(victim);
                    }
                }
                PopupCommands popups = PopupCommands.Instance;
                if (popups != null)
                {
                    popups.RevoltSprite(victim);
                }

                CountryEventLog.Publish(CountryEventLog.HomelandRevived, new Color(0.35f, 0.9f, 0.5f), capital.position,
                    cfg.CountryEvents.Value && Settings.popupRevolts, victim, occupierName);

                Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}{victimName} RISES AGAIN from {ClaimBuffer.Count} dead tile(s) after {occupierName} collapsed! "
                    + $"New capital ({capital.x},{capital.y}); old occupier pos ({occupierPosX},{occupierPosY}).");
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Homeland revival failed: " + e);
                return false;
            }

            // Clean up all dead-homeland bookkeeping for this victim.
            DeadPairs.RemoveWhere(k => KeyVictim(k) == victim.id);
            DeadDefeated.RemoveWhere(k => KeyVictim(k) == victim.id);
            StateKeysBuffer.Clear();
            foreach (KeyValuePair<long, PairState> kv in States)
            {
                if (kv.Value.VictimId == victim.id && kv.Value.DeadHomeland)
                {
                    StateKeysBuffer.Add(kv.Key);
                }
            }
            for (int i = 0; i < StateKeysBuffer.Count; i++)
            {
                States.Remove(StateKeysBuffer[i]);
            }
            return true;
        }

        private static void LinkNeighbour(Nation nation, LandTile neighbour)
        {
            if (nation == null || neighbour == null)
            {
                return;
            }
            Nation other = neighbour.owner;
            if (other == null || other == nation)
            {
                return;
            }
            if (!nation.neighbours.Contains(other))
            {
                nation.neighbours.Add(other);
            }
            if (other.neighbours != null && !other.neighbours.Contains(nation))
            {
                other.neighbours.Add(nation);
            }
        }

        // ------------------------------------------------------------------
        //  Integration blocking (nerf to annexing rightful land)
        // ------------------------------------------------------------------

        public static bool ShouldBlockIntegration(NationLogic logic)
        {
            Plugin cfg = Plugin.Instance;
            if (logic == null || cfg == null || !cfg.Enabled.Value || !cfg.BlockIntegration.Value)
            {
                return false;
            }
            Nation nation = null;
            try
            {
                if (_nationLogicMe == null)
                {
                    _nationLogicMe = typeof(NationLogic).GetField("me", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                }
                nation = _nationLogicMe?.GetValue(logic) as Nation;
            }
            catch (Exception e)
            {
                if (!_reflectionErrorLogged)
                {
                    _reflectionErrorLogged = true;
                    Plugin.Log?.LogWarning("[GuerillaWarfare] Could not read NationLogic.me: " + e.Message);
                }
                return false;
            }
            if (nation == null || nation.destroyed)
            {
                return false;
            }

            float now = Now();
            bool block = false;
            foreach (KeyValuePair<long, PairState> kv in States)
            {
                PairState state = kv.Value;
                if (state.OccupierId != nation.id || state.PuppetResistance || state.Defeated)
                {
                    continue;
                }
                if (!state.DeadHomeland && state.Intensity < 0.20f)
                {
                    continue;
                }
                block = true;
                if (cfg.MoraleEnabled.Value && !state.DeadHomeland && now >= state.IntegrateBlockTimer)
                {
                    state.IntegrateBlockTimer = now + 4f;
                    state.Morale = Mathf.Max(0f, state.Morale - cfg.MoraleIntegrationLoss.Value);
                }
            }
            return block;
        }

        // ------------------------------------------------------------------
        //  Conquest hook
        // ------------------------------------------------------------------

        /// <summary>
        /// Called after a tile is conquered. A fresh occupation immediately sparks resistance.
        /// </summary>
        public static void OnTileConquered(LandTile tile, Nation previousOwner, Nation attacker)
        {
            Plugin cfg = Plugin.Instance;
            if (cfg == null || !cfg.Enabled.Value || tile == null || previousOwner == null || attacker == null)
            {
                return;
            }
            if (previousOwner == attacker || previousOwner.destroyed || attacker.destroyed)
            {
                return;
            }
            if (!previousOwner.IsWarEnemyOf(attacker))
            {
                return;
            }

            long key = Key(previousOwner.id, attacker.id);
            if (IsSuppressed(key, Now()))
            {
                return;
            }
            if (previousOwner.IsPuppet() && previousOwner.liegeId == attacker.id)
            {
                return; // puppet unrest handles resistance against the liege
            }
            if (!States.TryGetValue(key, out PairState state))
            {
                state = new PairState
                {
                    VictimId = previousOwner.id,
                    OccupierId = attacker.id,
                    Intensity = 0.25f,
                    RaidTimer = UnityEngine.Random.Range(0.8f, 1.8f),
                    Morale = cfg.MoraleStart.Value
                };
                States[key] = state;
            }
            state.Intensity = Mathf.Max(state.Intensity, 0.30f);
        }

        private static void Announce(PairState state, Nation victim, Nation occupier, int occupiedCount, int occupiedCities, bool withPopupText)
        {
            state.Announced = true;
            if (withPopupText)
            {
                CountryEventLog.Publish(CountryEventLog.Rises, Color.red, occupier.pos,
                    Plugin.Instance != null && Settings.popupRevolts, victim, occupier);
            }
            PopupCommands popups = PopupCommands.Instance;
            if (popups != null)
            {
                popups.RevoltSprite(victim);
            }
            Plugin.Log?.LogInfo($"[GuerillaWarfare] {TimeTag()}{victim.name} rises in guerrilla resistance against {occupier.name}: "
                + $"{occupiedCount} occupied tile(s), {occupiedCities} occupied city/cities, atWar={victim.IsWarEnemyOf(occupier)}, morale {state.Morale:0}");
        }

        // ------------------------------------------------------------------
        //  Helpers: temporary bonuses
        // ------------------------------------------------------------------

        private static bool HasActiveTempBonus(Nation nation, Type bonusType)
        {
            if (nation == null || nation.temporaryBonuses == null)
            {
                return false;
            }
            float now = Now();
            for (int i = 0; i < nation.temporaryBonuses.Count; i++)
            {
                BonusHit hit = nation.temporaryBonuses[i];
                if (hit.bonus != null && hit.bonus.GetType() == bonusType && hit.GetEndTime() > now)
                {
                    return true;
                }
            }
            return false;
        }

        private static void AddTempBonus<T>(Nation nation) where T : class
        {
            if (nation == null)
            {
                return;
            }
            try
            {
                BonusManager manager = MySingleton<BonusManager>.Instance;
                if (manager != null)
                {
                    manager.AddTemporaryBonus<T>(nation, Array.Empty<object>());
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Temporary bonus failed: " + e);
            }
        }

        // ------------------------------------------------------------------
        //  Patchy lands: map tint for contested occupations
        // ------------------------------------------------------------------

        private const float TintIntensityThreshold = 0.20f;
        private const float PatchEdgeBand = 0.045f;

        /// <summary>
        /// Queues every occupied tile that is currently contested so the map redraws its colour.
        /// Called a few times per second while PatchAnimation is on to animate the patch edges.
        /// </summary>
        public static void MarkContestedTilesForRedraw()
        {
            if (States.Count == 0)
            {
                return;
            }
            Map map = MySingleton<Map>.Instance;
            List<Nation> active = Events.activeNations;
            if (map == null || active == null)
            {
                return;
            }
            for (int i = 0; i < active.Count; i++)
            {
                Nation occupier = active[i];
                if (occupier == null || occupier.destroyed || occupier.occupiedTiles == null || occupier.occupiedTiles.Count == 0)
                {
                    continue;
                }
                foreach (LandTile tile in occupier.occupiedTiles)
                {
                    if (tile == null || tile.owner != occupier)
                    {
                        continue;
                    }
                    Nation rightful = tile.rightfulOwner;
                    if (rightful == null || rightful == occupier)
                    {
                        continue;
                    }
                    if (!States.TryGetValue(Key(rightful.id, occupier.id), out PairState state)
                        || state.PuppetResistance
                        || state.Intensity < TintIntensityThreshold)
                    {
                        continue;
                    }
                    map.AddToUpdateTiles(tile);
                }
            }
        }

        public static bool TryGetTint(FrameDisplayConfig config, LandTile tile, out Color result)
        {
            result = default(Color);
            Plugin cfg = Plugin.Instance;
            if (cfg == null || tile == null || !cfg.ShowTint.Value || !tile.isLand)
            {
                return false;
            }
            Nation owner = tile.owner;
            if (owner == null)
            {
                return false;
            }
            Nation rightful = tile.rightfulOwner;
            if (rightful == null || rightful == owner)
            {
                return false;
            }
            if (!States.TryGetValue(Key(rightful.id, owner.id), out PairState state))
            {
                return false;
            }
            if (state.PuppetResistance)
            {
                return false;
            }
            if (rightful.destroyed && !state.DeadHomeland)
            {
                return false;
            }
            if (state.Intensity < TintIntensityThreshold)
            {
                return false;
            }

            float threshold = Mathf.Max(10f, cfg.ExhaustionToDefeat.Value);
            float progress = state.DeadHomeland
                ? Mathf.Clamp01(0.25f + 0.6f * (state.Exhaustion / threshold))
                : Mathf.Clamp01(state.Exhaustion / threshold);
            result = ComputePatchColor(cfg, config, tile, owner, rightful, state.VictimId, state.OccupierId, progress);
            return true;
        }

        /// <summary>
        /// Builds the patchy occupation colour for one tile. progress (0-1) is how close the occupier
        /// is to being worn down; it decides how much of the land flips to the rightful colour.
        /// </summary>
        internal static Color ComputePatchColor(Plugin cfg, FrameDisplayConfig config, LandTile tile, Nation owner, Nation rightful,
            int victimId, int occupierId, float progress)
        {
            EnsureDelegates();

            float time = cfg.PatchAnimation.Value ? Time.unscaledTime : 0f;
            float maxCoverage = Mathf.Clamp01(cfg.PatchMaxCoverage.Value);
            float coverage = Mathf.Lerp(0.04f, maxCoverage, Mathf.Pow(progress, 0.85f));

            // Stable organic noise per tile, seeded per (victim, occupier) pair so every conflict
            // gets its own pattern of patches.
            float patchSize = Mathf.Max(2f, cfg.PatchSize.Value);
            int seed = unchecked((victimId * 73856093) ^ (occupierId * 19349663));
            float noise = PatchNoise(tile.x, tile.y, seed, patchSize);

            // Tiles next to the victim's own land, in rough terrain or around cities rise up first.
            float bias = 0f;
            if (HasFriendlyNeighbour(rightful, tile))
            {
                bias += 0.10f;
            }
            if (tile.type == Terrain.Forest || tile.type == Terrain.Hill)
            {
                bias += 0.06f;
            }
            if (tile.city != null)
            {
                bias += 0.07f;
            }

            // Slow breathing + per-tile shimmer makes the front of the uprising look alive.
            float breathe = 0.035f * Mathf.Sin(time * 1.7f + victimId * 0.7f)
                          + 0.030f * Mathf.Sin(time * 2.6f + (tile.x * 0.9f + tile.y * 1.3f) * 0.55f + seed * 0.001f);

            // The more weariness piled up, the lower the cut and the more land flips to patch colour.
            float cut = Mathf.Lerp(0.78f, 0.20f, Mathf.Pow(coverage, 0.85f));
            float value = noise + bias + breathe;
            float zone = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(cut - PatchEdgeBand, cut + PatchEdgeBand, value));

            float strength = Mathf.Clamp01(cfg.TintStrength.Value);
            float pulse = 0.5f + 0.5f * Mathf.Sin(time * 3.0f + (tile.x - tile.y) * 0.45f);
            float occupierBlend = strength * 0.05f;                                   // barely a hint on held land
            float patchBlend = Mathf.Clamp01(strength * (0.93f + 0.07f * pulse));     // nearly the rightful colour in a patch
            float blend = Mathf.Lerp(occupierBlend, patchBlend, zone);

            Color color = Color.Lerp(owner.DisplayColor, rightful.DisplayColor, blend);

            // A dark ink-like rim where the patch meets the occupier's land makes the patchwork pop.
            float rim = zone * (1f - zone) * 4f;
            if (rim > 0.02f)
            {
                color *= Mathf.Lerp(1f, 0.68f, rim);
            }

            // Keep the game's diagonal occupation stripes on the part still held by the occupier;
            // they fade out inside the partisan patches.
            if (tile.safe)
            {
                bool striped = ((tile.x - tile.y) % 4) == 0;
                bool atWar = owner.IsAtWar() && owner.IsWarEnemyOf(rightful);
                float stripe = 0f;
                if (atWar)
                {
                    stripe = striped ? 0.10f : 0.20f;
                }
                else if (Settings.displayPeacetimeOccupations && striped)
                {
                    stripe = 0.10f;
                }
                if (stripe > 0f)
                {
                    color = Color.Lerp(color, Color.white, stripe * (1f - zone * 0.9f));
                }
            }
            else
            {
                color = owner.IsAtWar() ? _warBorder(color) : _faintBorder(color);
            }
            color = _terrainShading(config, tile, color);
            color = _crossingFade(config, color, tile);
            return color;
        }

        // ------------------------------------------------------------------
        //  Value noise helpers (stable per tile, no allocations)
        // ------------------------------------------------------------------

        private static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393) + (uint)(y * 668265263) + (uint)(seed * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0x00FFFFFFu) / 16777215f;
            }
        }

        private static float ValueNoise(float x, float y, int seed)
        {
            int xi = Mathf.FloorToInt(x);
            int yi = Mathf.FloorToInt(y);
            float tx = x - xi;
            float ty = y - yi;
            float sx = tx * tx * (3f - 2f * tx);
            float sy = ty * ty * (3f - 2f * ty);
            float a = Hash01(xi, yi, seed);
            float b = Hash01(xi + 1, yi, seed);
            float c = Hash01(xi, yi + 1, seed);
            float d = Hash01(xi + 1, yi + 1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, sx), Mathf.Lerp(c, d, sx), sy);
        }

        private static float PatchNoise(int x, int y, int seed, float size)
        {
            float coarse = ValueNoise(x / size, y / size, seed) * 0.62f
                         + ValueNoise(x / (size * 0.45f) + 13.7f, y / (size * 0.45f) + 7.3f, seed ^ 0x5bd1e995) * 0.38f;
            // A fine octave tears the patch borders into ragged little edges.
            float fine = ValueNoise(x / (size * 0.26f) + 31.1f, y / (size * 0.26f) + 17.9f, seed ^ 0x27d4eb2f);
            return coarse * 0.86f + fine * 0.14f;
        }

        private static void EnsureDelegates()
        {
            if (_warBorder != null)
            {
                return;
            }
            Type type = typeof(MapDisplayFunctions);
            BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            _warBorder = (Func<Color, Color>)Delegate.CreateDelegate(typeof(Func<Color, Color>), type.GetMethod("ApplyWarBorder", flags));
            _faintBorder = (Func<Color, Color>)Delegate.CreateDelegate(typeof(Func<Color, Color>), type.GetMethod("ApplyFaintBorder", flags));
            _terrainShading = (Func<FrameDisplayConfig, LandTile, Color, Color>)Delegate.CreateDelegate(
                typeof(Func<FrameDisplayConfig, LandTile, Color, Color>), type.GetMethod("ApplyTerrainShading", flags));
            _crossingFade = (Func<FrameDisplayConfig, Color, LandTile, Color>)Delegate.CreateDelegate(
                typeof(Func<FrameDisplayConfig, Color, LandTile, Color>), type.GetMethod("ApplyCrossingFade", flags));
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------

        private static string TimeTag()
        {
            Events events = MySingleton<Events>.Instance;
            return events != null ? "[t=" + events.inGameTime.ToString("0.0") + "s] " : "";
        }

        private static void MarkDirty(LandTile tile)
        {
            if (tile == null)
            {
                return;
            }
            Map map = MySingleton<Map>.Instance;
            if (map != null)
            {
                map.AddToUpdateTiles(tile);
            }
        }

        private static void WakeNeighbours(LandTile tile)
        {
            if (tile == null)
            {
                return;
            }
            LandTile[] neighbours = { tile.pleft, tile.pright, tile.pup, tile.pdown };
            for (int i = 0; i < neighbours.Length; i++)
            {
                LandTile neighbour = neighbours[i];
                if (neighbour == null)
                {
                    continue;
                }
                MarkDirty(neighbour);
                if (neighbour.owner != null)
                {
                    neighbour.CheckIfUnsafe();
                }
            }
        }
    }
}
