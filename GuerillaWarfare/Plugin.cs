using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace GuerillaWarfare
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "aoc.guerillawarfare";
        public const string Name = "Guerilla Warfare";
        public const string Version = "1.2.0";

        internal static Plugin Instance;
        internal static ManualLogSource Log;

        internal ConfigEntry<bool> Enabled;
        internal ConfigEntry<float> TickInterval;
        internal ConfigEntry<bool> CountryEvents;
        internal ConfigEntry<float> PopupCooldown;

        internal ConfigEntry<float> RaidIntervalMin;
        internal ConfigEntry<float> RaidIntervalMax;
        internal ConfigEntry<int> GoldDrainMin;
        internal ConfigEntry<int> GoldDrainMax;
        internal ConfigEntry<float> CeDegradeChance;

        internal ConfigEntry<float> ExhaustionToDefeat;
        internal ConfigEntry<float> PassiveExhaustion;
        internal ConfigEntry<float> ExhaustionDecay;
        internal ConfigEntry<float> RaidMemory;
        internal ConfigEntry<float> TruceAfterDefeat;
        internal ConfigEntry<float> RevoltGrowthMultiplier;
        internal ConfigEntry<bool> StalemateEnabled;
        internal ConfigEntry<float> StalemateAfter;
        internal ConfigEntry<bool> DefeatCedesLand;
        internal ConfigEntry<bool> StalemateSplitsLand;

        internal ConfigEntry<bool> ShowTint;
        internal ConfigEntry<float> TintStrength;
        internal ConfigEntry<float> PatchSize;
        internal ConfigEntry<float> PatchMaxCoverage;
        internal ConfigEntry<bool> PatchAnimation;

        internal ConfigEntry<bool> MoraleEnabled;
        internal ConfigEntry<float> MoraleStart;
        internal ConfigEntry<float> MoraleSuppressionDrain;
        internal ConfigEntry<float> MoraleStrengthDrain;
        internal ConfigEntry<float> MoraleWealthDrain;
        internal ConfigEntry<float> MoraleRegen;
        internal ConfigEntry<float> MoraleRaidWinGain;
        internal ConfigEntry<float> MoraleRaidLoss;
        internal ConfigEntry<float> MoraleIntegrationLoss;
        internal ConfigEntry<float> MoraleBrokenCooldown;
        internal ConfigEntry<float> MoraleDistractionFactor;

        internal ConfigEntry<bool> DeadHomelandEnabled;
        internal ConfigEntry<float> ReturnChance;
        internal ConfigEntry<bool> BlockIntegration;
        internal ConfigEntry<float> SabotageIntervalMin;
        internal ConfigEntry<float> SabotageIntervalMax;
        internal ConfigEntry<bool> SabotageSlump;
        internal ConfigEntry<float> SabotageMoraleGain;
        internal ConfigEntry<float> SabotageMoraleLoss;

        internal ConfigEntry<bool> PuppetUnrestEnabled;
        internal ConfigEntry<int> PuppetLoyaltyThreshold;
        internal ConfigEntry<int> PuppetAutonomyThreshold;
        internal ConfigEntry<float> PuppetUnrestGrowth;
        internal ConfigEntry<int> PuppetReleaseAutonomy;
        internal ConfigEntry<bool> PuppetLiegePenalty;
        internal ConfigEntry<float> PuppetOccupierRaidBonus;
        internal ConfigEntry<float> PuppetOnDefeatChance;

        private const float VisualRefreshInterval = 0.12f;
        private float accumulator;
        private float visualAccumulator;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            Enabled = Config.Bind("1. General", "Enabled", true,
                "Turn the Guerilla Warfare mechanic on or off.");

            TickInterval = Config.Bind("1. General", "TickInterval", 0.25f,
                new ConfigDescription("Seconds of game time between guerrilla simulation ticks.",
                    new AcceptableValueRange<float>(0.05f, 2f)));

            CountryEvents = Config.Bind("1. General", "CountryEvents", true,
                "Publish guerrilla events as map text popups and World Chronicle entries (custom Country Events).");

            PopupCooldown = Config.Bind("1. General", "PopupCooldown", 2f,
                new ConfigDescription("Minimum seconds between minor guerrilla popups (raids, sabotage, unrest) so they never flood the screen. Major events (uprisings, liberation, revival) always show. The World Chronicle always records everything.",
                    new AcceptableValueRange<float>(0f, 30f)));

            RaidIntervalMin = Config.Bind("2. Raids", "RaidIntervalMin", 2.2f,
                new ConfigDescription("Shortest delay in seconds (before intensity scaling) between partisan raids by one resistance movement.",
                    new AcceptableValueRange<float>(0.2f, 30f)));

            RaidIntervalMax = Config.Bind("2. Raids", "RaidIntervalMax", 4.2f,
                new ConfigDescription("Longest delay in seconds (before intensity scaling) between partisan raids by one resistance movement.",
                    new AcceptableValueRange<float>(0.2f, 60f)));

            GoldDrainMin = Config.Bind("2. Raids", "GoldDrainMin", 8,
                new ConfigDescription("Minimum gold the occupier loses when a guerrilla raid succeeds.",
                    new AcceptableValueRange<int>(0, 500)));

            GoldDrainMax = Config.Bind("2. Raids", "GoldDrainMax", 16,
                new ConfigDescription("Maximum gold the occupier loses when a guerrilla raid succeeds.",
                    new AcceptableValueRange<int>(0, 1000)));

            CeDegradeChance = Config.Bind("2. Raids", "CeDegradeChance", 0.10f,
                new ConfigDescription("Base chance (0-1) per successful raid that the occupier's combat efficiency gets worse by one step.",
                    new AcceptableValueRange<float>(0f, 1f)));

            ExhaustionToDefeat = Config.Bind("3. War Weariness", "ExhaustionToDefeat", 100f,
                new ConfigDescription("Guerrilla pressure needed before the occupier is forced to make peace and withdraw. Lower = faster guerrilla victories.",
                    new AcceptableValueRange<float>(10f, 1000f)));

            PassiveExhaustion = Config.Bind("3. War Weariness", "PassiveExhaustion", 0.6f,
                new ConfigDescription("Multiplier for the constant wear that an occupation puts on the occupier (0 disables).",
                    new AcceptableValueRange<float>(0f, 10f)));

            ExhaustionDecay = Config.Bind("3. War Weariness", "ExhaustionDecay", 0.4f,
                new ConfigDescription("Weariness the occupier recovers per second once no partisan raid has succeeded for RaidMemory seconds. Higher = partisans must keep winning raids to ever win the war.",
                    new AcceptableValueRange<float>(0f, 5f)));

            RaidMemory = Config.Bind("3. War Weariness", "RaidMemory", 12f,
                new ConfigDescription("Seconds without a successful raid before the occupier starts recovering weariness.",
                    new AcceptableValueRange<float>(3f, 60f)));

            TruceAfterDefeat = Config.Bind("3. War Weariness", "TruceAfterDefeat", 60f,
                new ConfigDescription("Seconds of guaranteed truce between the victim and the occupier after the occupier is driven out.",
                    new AcceptableValueRange<float>(10f, 600f)));

            RevoltGrowthMultiplier = Config.Bind("3. War Weariness", "RevoltGrowthMultiplier", 1.0f,
                new ConfigDescription("How much faster occupied cities build revolt progress while guerrillas are active (0 disables).",
                    new AcceptableValueRange<float>(0f, 10f)));

            StalemateEnabled = Config.Bind("3. War Weariness", "StalemateEnabled", true,
                "If a resistance fights for a long time without either side making progress, sign a truce: the contested land is split (StalemateSplitsLand) and the resistance rests for a while.");

            StalemateAfter = Config.Bind("3. War Weariness", "StalemateAfter", 90f,
                new ConfigDescription("Seconds of active resistance before a stalemate can be declared (needs another ~16s without progress).",
                    new AcceptableValueRange<float>(20f, 600f)));

            DefeatCedesLand = Config.Bind("3. War Weariness", "DefeatCedesLand", true,
                "When a resistance is broken outside a war (peacetime occupation), the land the occupier controls becomes permanently theirs (rightful ownership moves to the occupier).");

            StalemateSplitsLand = Config.Bind("3. War Weariness", "StalemateSplitsLand", true,
                "When a stalemate is declared, split the occupied land: half goes back to the rightful owner, half is ceded to the occupier.");

            ShowTint = Config.Bind("4. Visuals", "ShowTint", true,
                "Turn contested occupied land into patchy land: guerrilla-held patches in the rightful owner's colour grow as weariness rises.");

            TintStrength = Config.Bind("4. Visuals", "TintStrength", 0.85f,
                new ConfigDescription("How strongly guerrilla-held patches blend toward the rightful owner's colour (0-1).",
                    new AcceptableValueRange<float>(0f, 1f)));

            PatchSize = Config.Bind("4. Visuals", "PatchSize", 6f,
                new ConfigDescription("Approximate size of the patches in tiles (smaller = more, smaller patches).",
                    new AcceptableValueRange<float>(2f, 24f)));

            PatchMaxCoverage = Config.Bind("4. Visuals", "PatchMaxCoverage", 0.90f,
                new ConfigDescription("Share of the occupied land (0-1) shown as guerrilla-held when weariness is close to forcing the occupier out.",
                    new AcceptableValueRange<float>(0f, 1f)));

            PatchAnimation = Config.Bind("4. Visuals", "PatchAnimation", true,
                "Let the patch edges breathe and shimmer so the resistance looks alive.");

            MoraleEnabled = Config.Bind("5. Morale", "MoraleEnabled", true,
                "Let partisans lose morale and be broken even while their homeland still exists.");

            MoraleStart = Config.Bind("5. Morale", "MoraleStart", 70f,
                new ConfigDescription("Starting morale (0-100) of a fresh resistance movement.",
                    new AcceptableValueRange<float>(1f, 100f)));

            MoraleSuppressionDrain = Config.Bind("5. Morale", "MoraleSuppressionDrain", 4f,
                new ConfigDescription("Morale lost per second while the occupier is actively suppressing revolts (isSuppressingRevolts).",
                    new AcceptableValueRange<float>(0f, 20f)));

            MoraleStrengthDrain = Config.Bind("5. Morale", "MoraleStrengthDrain", 1.5f,
                new ConfigDescription("Morale lost per second while the occupier's army is strong (high combat efficiency rating).",
                    new AcceptableValueRange<float>(0f, 20f)));

            MoraleWealthDrain = Config.Bind("5. Morale", "MoraleWealthDrain", 0.8f,
                new ConfigDescription("Morale lost per second while the occupier is far richer than the victim or the dead homeland (gold > 150 and > 2x victim gold).",
                    new AcceptableValueRange<float>(0f, 20f)));

            MoraleRegen = Config.Bind("5. Morale", "MoraleRegen", 1.5f,
                new ConfigDescription("Morale regained per second while the occupier is not suppressing revolts.",
                    new AcceptableValueRange<float>(0f, 20f)));

            MoraleRaidWinGain = Config.Bind("5. Morale", "MoraleRaidWinGain", 5f,
                new ConfigDescription("Morale gained by partisans when a raid liberates a tile.",
                    new AcceptableValueRange<float>(0f, 50f)));

            MoraleRaidLoss = Config.Bind("5. Morale", "MoraleRaidLoss", 6f,
                new ConfigDescription("Morale lost by partisans when a raid is repelled (50% more while the occupier suppresses revolts).",
                    new AcceptableValueRange<float>(0f, 50f)));

            MoraleIntegrationLoss = Config.Bind("5. Morale", "MoraleIntegrationLoss", 2f,
                new ConfigDescription("Morale lost whenever the occupier tries to pay for integrating occupied land while the resistance blocks it (at most once every 4 seconds).",
                    new AcceptableValueRange<float>(0f, 50f)));

            MoraleBrokenCooldown = Config.Bind("5. Morale", "MoraleBrokenCooldown", 45f,
                new ConfigDescription("Seconds of in-game time after a resistance is broken before a new uprising can form in the same occupied land.",
                    new AcceptableValueRange<float>(5f, 600f)));

            MoraleDistractionFactor = Config.Bind("5. Morale", "MoraleDistractionFactor", 0.5f,
                new ConfigDescription("Share (0-1) of suppression/strength/wealth morale drain that is cancelled while the occupier is distracted by Temporary_RevoltSpawned.",
                    new AcceptableValueRange<float>(0f, 1f)));

            DeadHomelandEnabled = Config.Bind("6. Fallen Homeland & Return", "DeadHomelandEnabled", true,
                "When the homeland is destroyed, surviving partisans keep sabotaging the occupier and can revive the homeland if the occupier collapses.");

            ReturnChance = Config.Bind("6. Fallen Homeland & Return", "ReturnChance", 1.00f,
                new ConfigDescription("Share (0-1) of occupied tiles handed back when guerrillas force the occupier out. At 1.0 every tile goes home; lower values leave part of the land with the occupier permanently (and its cities lose rightful ownership).",
                    new AcceptableValueRange<float>(0f, 1f)));

            BlockIntegration = Config.Bind("6. Fallen Homeland & Return", "BlockIntegration", true,
                "Stop the occupier's AI from paying to integrate occupied land while a guerrilla resistance is active there.");

            SabotageIntervalMin = Config.Bind("6. Fallen Homeland & Return", "SabotageIntervalMin", 2.5f,
                new ConfigDescription("Shortest delay in seconds between sabotage strikes by dead-homeland partisans.",
                    new AcceptableValueRange<float>(0.5f, 30f)));

            SabotageIntervalMax = Config.Bind("6. Fallen Homeland & Return", "SabotageIntervalMax", 5f,
                new ConfigDescription("Longest delay in seconds between sabotage strikes by dead-homeland partisans.",
                    new AcceptableValueRange<float>(0.5f, 60f)));

            SabotageSlump = Config.Bind("6. Fallen Homeland & Return", "SabotageSlump", true,
                "Each successful sabotage starts a Temporary_EconomicSlump (60s) on the occupier if one is not already active.");

            SabotageMoraleGain = Config.Bind("6. Fallen Homeland & Return", "SabotageMoraleGain", 5f,
                new ConfigDescription("Morale gained by dead-homeland partisans when a sabotage strike succeeds.",
                    new AcceptableValueRange<float>(0f, 50f)));

            SabotageMoraleLoss = Config.Bind("6. Fallen Homeland & Return", "SabotageMoraleLoss", 3f,
                new ConfigDescription("Morale lost by dead-homeland partisans when a sabotage strike fails (50% more while suppressed).",
                    new AcceptableValueRange<float>(0f, 50f)));

            PuppetUnrestEnabled = Config.Bind("7. Puppet Unrest", "PuppetUnrestEnabled", true,
                "Let people in puppet states with low loyalty or autonomy build unrest, sabotage their liege and eventually fight an independence war.");

            PuppetLoyaltyThreshold = Config.Bind("7. Puppet Unrest", "PuppetLoyaltyThreshold", 35,
                new ConfigDescription("A puppet with loyalty at or below this value starts building unrest.",
                    new AcceptableValueRange<int>(0, 100)));

            PuppetAutonomyThreshold = Config.Bind("7. Puppet Unrest", "PuppetAutonomyThreshold", 10,
                new ConfigDescription("A puppet with autonomy at or below this value starts building unrest.",
                    new AcceptableValueRange<int>(0, 100)));

            PuppetUnrestGrowth = Config.Bind("7. Puppet Unrest", "PuppetUnrestGrowth", 1.5f,
                new ConfigDescription("Base unrest (0-100) gained per second. At 100 the puppet declares an independence war on its liege.",
                    new AcceptableValueRange<float>(0.1f, 20f)));

            PuppetReleaseAutonomy = Config.Bind("7. Puppet Unrest", "PuppetReleaseAutonomy", 70,
                new ConfigDescription("If an independence war ends while the puppet is still a puppet, it is released when its autonomy reached this value; otherwise the uprising fizzles out.",
                    new AcceptableValueRange<int>(0, 100)));

            PuppetLiegePenalty = Config.Bind("7. Puppet Unrest", "PuppetLiegePenalty", true,
                "Apply Temporary_PuppetProblems to the liege while its puppet is restless.");

            PuppetOccupierRaidBonus = Config.Bind("7. Puppet Unrest", "PuppetOccupierRaidBonus", 0.08f,
                new ConfigDescription("Extra raid success chance (0-1) against an occupier that is itself a puppet, whose liege is distracted.",
                    new AcceptableValueRange<float>(0f, 0.5f)));

            PuppetOnDefeatChance = Config.Bind("7. Puppet Unrest", "PuppetOnDefeatChance", 0.35f,
                new ConfigDescription("Chance (0-1) that a resistance which is broken is instead forced into submission: its nation becomes a puppet of the occupier (and may later fight for independence). 0 disables it.",
                    new AcceptableValueRange<float>(0f, 1f)));

            try
            {
                new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
                CountryEventLog.EnsureLocalization();
                Logger.LogInfo("[GuerillaWarfare] v" + Version + " loaded and Harmony patches applied.");
            }
            catch (Exception e)
            {
                Logger.LogError("[GuerillaWarfare] Failed to apply Harmony patches: " + e);
            }
        }

        private void Update()
        {
            try
            {
                if (Instance == null || !Enabled.Value)
                {
                    return;
                }
                Session session = Session.Instance;
                if (session == null || !session.activeStateOn || session.gamePaused)
                {
                    accumulator = 0f;
                    visualAccumulator = 0f;
                    return;
                }

                if (ShowTint.Value && PatchAnimation.Value)
                {
                    visualAccumulator += Time.deltaTime;
                    if (visualAccumulator >= VisualRefreshInterval)
                    {
                        visualAccumulator = 0f;
                        GuerrillaCore.MarkContestedTilesForRedraw();
                    }
                }
                else
                {
                    visualAccumulator = 0f;
                }

                float tick = Mathf.Max(0.05f, TickInterval.Value);
                accumulator += Time.deltaTime;
                if (accumulator < tick)
                {
                    return;
                }
                float dt = Mathf.Min(accumulator, tick * 4f);
                accumulator = 0f;
                GuerrillaCore.Tick(dt);
            }
            catch (Exception e)
            {
                accumulator = 0f;
                Logger.LogError("[GuerillaWarfare] Tick error: " + e);
            }
        }
    }
}
