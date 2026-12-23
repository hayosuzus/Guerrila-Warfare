using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace GuerillaWarfare
{
    /// <summary>
    /// Publishes guerrilla events as in-game "Country Events": text popups on the map and
    /// entries in the World Chronicle (HistoryLogManager). Custom chronicle types start at 100
    /// (the game's own HistoryLogType enum ends at UnionUnified = 12) and are given localised
    /// keys by patching HistoryLogItem.GetKey and HistoryLogManager.GetSprite.
    /// </summary>
    internal static class CountryEventLog
    {
        public const int Rises = 100;
        public const int Raid = 101;
        public const int Broken = 102;
        public const int Sabotage = 103;
        public const int HomelandRevived = 104;
        public const int Ceded = 105;
        public const int PuppetUnrest = 106;
        public const int PuppetRevolt = 107;
        public const int Liberated = 108;
        public const int Remnants = 109;
        public const int Stalemate = 110;
        public const int Puppeted = 111;
        public const int Annexed = 112;
        public const int Split = 113;
        public const int Wavering = 114;
        public const int Brink = 115;
        public const int Faltering = 116;

        private const int Last = Faltering;

        public static string KeyFor(int type)
        {
            switch (type)
            {
                case Rises: return "tpt_guerilla_rises";
                case Raid: return "tpt_guerilla_raid";
                case Broken: return "tpt_guerilla_broken";
                case Sabotage: return "tpt_guerilla_sabotage";
                case HomelandRevived: return "tpt_guerilla_homeland_revived";
                case Ceded: return "tpt_guerilla_ceded";
                case PuppetUnrest: return "tpt_guerilla_puppet_unrest";
                case PuppetRevolt: return "tpt_guerilla_puppet_revolt";
                case Liberated: return "tpt_guerilla_liberated";
                case Remnants: return "tpt_guerilla_remnants";
                case Stalemate: return "tpt_guerilla_stalemate";
                case Puppeted: return "tpt_guerilla_puppeted";
                case Annexed: return "tpt_guerilla_annexed";
                case Split: return "tpt_guerilla_split";
                case Wavering: return "tpt_guerilla_wavering";
                case Brink: return "tpt_guerilla_brink";
                case Faltering: return "tpt_guerilla_faltering";
                default: return null;
            }
        }

        private static string TextFor(int type)
        {
            switch (type)
            {
                case Rises: return "The people of {0} rise up in guerrilla warfare against {1}!";
                case Raid: return "Guerrillas of {0} raid {1} and liberate a stronghold!";
                case Broken: return "The guerrillas of {0} are broken by {1}; the resistance is crushed.";
                case Sabotage: return "Remnants of {0} sabotage {1}, crippling their economy.";
                case HomelandRevived: return "{0} secedes from the ruins of {1} and rises again!";
                case Ceded: return "The peace leaves {0} holding part of {1}'s land.";
                case PuppetUnrest: return "Unrest simmers in {0} against its master {1}.";
                case PuppetRevolt: return "{0} rises up to break free from {1}!";
                case Liberated: return "The people of {0} drive {1} out: the occupier sues for peace!";
                case Remnants: return "Remnants of {0} keep up the fight against {1}.";
                case Stalemate: return "{0} and {1} agree to a truce: the guerrilla war grinds to a stalemate.";
                case Puppeted: return "{0} is forced to submit and becomes a puppet of {1}.";
                case Annexed: return "The resistance of {0} is crushed: {1} keeps the occupied land for good.";
                case Split: return "A stalemate between {0} and {1}: the contested land is split in half.";
                case Wavering: return "War weariness grows in {1}: the occupation of {0} is wavering.";
                case Brink: return "The resistance of {0} is on the brink of victory: {1} cannot hold the occupation much longer.";
                case Faltering: return "The guerrillas of {0} are faltering against {1}.";
                default: return null;
            }
        }

        /// <summary>
        /// The English text for one of our custom chronicle/popup keys, or null for any other key.
        /// Used as a fallback when the localisation dictionaries were rebuilt after injection.
        /// </summary>
        public static string TextForKey(string key)
        {
            if (string.IsNullOrEmpty(key) || !key.StartsWith("tpt_guerilla_", StringComparison.Ordinal))
            {
                return null;
            }
            for (int type = Rises; type <= Last; type++)
            {
                if (KeyFor(type) == key)
                {
                    return TextFor(type);
                }
            }
            return null;
        }

        private static string SpriteFieldFor(int type)
        {
            if (type < Rises || type > Last)
            {
                return null;
            }
            switch (type)
            {
                case Broken:
                case Sabotage:
                case Annexed:
                case Faltering: return "deathSprite";
                case Ceded:
                case PuppetUnrest:
                case Puppeted: return "puppetSprite";
                case PuppetRevolt: return "warSprite";
                default: return "revoltSprite";
            }
        }

        // ------------------------------------------------------------------
        //  Localization injection
        // ------------------------------------------------------------------

        private static readonly string[] LocalizedFieldNames =
        {
            "localizedEN", "localizedDE", "localizedPL", "localizedFR", "localizedIT", "localizedPTBR",
            "localizedES", "localizedESLA", "localizedTR", "localizedUA", "localizedRU", "localizedSC",
            "localizedJP", "localizedKR", "localizedFI"
        };

        private static bool _reflectionReady;
        private static FieldInfo _isInitField;
        private static FieldInfo[] _dictFields;
        private static bool _injectErrorLogged;

        private static void EnsureReflection()
        {
            if (_reflectionReady)
            {
                return;
            }
            _reflectionReady = true;
            BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            Type type = typeof(LocalizationSystem);
            _isInitField = type.GetField("isInit", flags);
            List<FieldInfo> fields = new List<FieldInfo>();
            for (int i = 0; i < LocalizedFieldNames.Length; i++)
            {
                FieldInfo field = type.GetField(LocalizedFieldNames[i], flags);
                if (field != null)
                {
                    fields.Add(field);
                }
            }
            _dictFields = fields.ToArray();
        }

        /// <summary>
        /// Makes sure every localisation dictionary contains our custom keys. Re-injects lazily
        /// because the game rebuilds its dictionaries when LocalizationSystem.Init runs.
        /// </summary>
        public static void EnsureLocalization()
        {
            try
            {
                EnsureReflection();
                if (_dictFields == null || _dictFields.Length == 0)
                {
                    return;
                }
                bool ready = _isInitField == null || (bool)_isInitField.GetValue(null);
                Dictionary<string, string> en = _dictFields[0].GetValue(null) as Dictionary<string, string>;
                if (!ready || en == null)
                {
                    // The game has not built its dictionaries yet; the lazy check before the next
                    // event will inject then (and TextForKey covers any rebuilt dictionary).
                    return;
                }
                if (en.ContainsKey("tpt_guerilla_rises"))
                {
                    return;
                }
                for (int f = 0; f < _dictFields.Length; f++)
                {
                    Dictionary<string, string> dict = _dictFields[f].GetValue(null) as Dictionary<string, string>;
                    if (dict == null)
                    {
                        continue;
                    }
                    for (int type = Rises; type <= Last; type++)
                    {
                        string key = KeyFor(type);
                        string text = TextFor(type);
                        if (key != null && text != null && !dict.ContainsKey(key))
                        {
                            dict.Add(key, text);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                if (!_injectErrorLogged)
                {
                    _injectErrorLogged = true;
                    Plugin.Log?.LogWarning("[GuerillaWarfare] Localization injection failed: " + e.Message);
                }
            }
        }

        // ------------------------------------------------------------------
        //  World Chronicle + text popups
        // ------------------------------------------------------------------

        private static MethodInfo _createTextPopup;
        private static readonly Dictionary<string, FieldInfo> SpriteFields = new Dictionary<string, FieldInfo>();

        public static void Record(int type, params object[] parameters)
        {
            Plugin cfg = Plugin.Instance;
            if (cfg == null || !cfg.CountryEvents.Value)
            {
                return;
            }
            try
            {
                EnsureLocalization();
                HistoryLogManager manager = MySingleton<HistoryLogManager>.Instance;
                if (manager == null)
                {
                    return;
                }
                object[] logParams = new object[parameters.Length];
                for (int i = 0; i < parameters.Length; i++)
                {
                    object p = parameters[i];
                    logParams[i] = p is Nation nation ? (object)nation.id : p;
                }
                manager.AddEvent((HistoryLogItem.HistoryLogType)type, logParams);
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Chronicle event failed: " + e);
            }
        }

        private static float _lastMinorPopup;

        private static bool IsMajor(int type)
        {
            switch (type)
            {
                case Rises:
                case Broken:
                case HomelandRevived:
                case Ceded:
                case PuppetRevolt:
                case Liberated:
                case Stalemate:
                case Brink:
                    return true;
                default:
                    return false;
            }
        }

        public static void ShowPopup(int type, Color color, Vector2Int position, params object[] parameters)
        {
            Plugin cfg = Plugin.Instance;
            if (cfg == null || !cfg.CountryEvents.Value)
            {
                return;
            }
            if (!IsMajor(type))
            {
                float cooldown = Mathf.Max(0f, cfg.PopupCooldown.Value);
                if (Time.unscaledTime - _lastMinorPopup < cooldown)
                {
                    return; // the chronicle still records it, only the popup is skipped
                }
                _lastMinorPopup = Time.unscaledTime;
            }
            try
            {
                EnsureLocalization();
                PopupCommands commands = PopupCommands.Instance;
                if (commands == null)
                {
                    return;
                }
                if (_createTextPopup == null)
                {
                    _createTextPopup = typeof(PopupCommands).GetMethod("CreateTextPopup",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                }
                if (_createTextPopup == null)
                {
                    return;
                }
                string key = KeyFor(type);
                if (key != null)
                {
                    _createTextPopup.Invoke(commands, new object[] { color, position, key, parameters });
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Country event popup failed: " + e);
            }
        }

        /// <summary>
        /// Records a World Chronicle entry and (when allowed by the game's popup setting) shows
        /// the matching map popup. Nation arguments become clickable links in popups and
        /// coloured nation names in the chronicle; strings are shown bold. Numbers must be
        /// passed as strings because the game treats integer chronicle parameters as nation ids.
        /// </summary>
        public static void Publish(int type, Color color, Vector2Int position, bool allowPopup, params object[] parameters)
        {
            Plugin cfg = Plugin.Instance;
            if (cfg == null || !cfg.CountryEvents.Value)
            {
                return;
            }
            Record(type, parameters);
            if (allowPopup)
            {
                ShowPopup(type, color, position, parameters);
            }
        }

        public static string GetKeyOverride(HistoryLogItem item)
        {
            return item != null ? KeyFor((int)item.type) : null;
        }

        public static Sprite GetSpriteOverride(HistoryLogManager manager, HistoryLogItem.HistoryLogType type)
        {
            if (manager == null)
            {
                return null;
            }
            string fieldName = SpriteFieldFor((int)type);
            if (fieldName == null)
            {
                return null;
            }
            if (!SpriteFields.TryGetValue(fieldName, out FieldInfo field))
            {
                field = typeof(HistoryLogManager).GetField(fieldName,
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                SpriteFields[fieldName] = field;
            }
            return field?.GetValue(manager) as Sprite;
        }
    }

    [HarmonyPatch(typeof(LocalizationSystem), "Localize", new Type[] { typeof(string) })]
    internal static class Patch_LocalizeFallback
    {
        private static bool Prefix(string key, ref string __result)
        {
            try
            {
                string text = CountryEventLog.TextForKey(key);
                if (text != null)
                {
                    __result = text;
                    return false;
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Localisation patch error: " + e);
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(HistoryLogItem), "GetKey")]
    internal static class Patch_HistoryLogGetKey
    {
        private static void Postfix(HistoryLogItem __instance, ref string __result)
        {
            try
            {
                string key = CountryEventLog.GetKeyOverride(__instance);
                if (key != null)
                {
                    __result = key;
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Chronicle key patch error: " + e);
            }
        }
    }

    [HarmonyPatch(typeof(HistoryLogManager), "GetSprite")]
    internal static class Patch_HistoryLogGetSprite
    {
        private static void Postfix(HistoryLogManager __instance, HistoryLogItem.HistoryLogType type, ref Sprite __result)
        {
            try
            {
                Sprite sprite = CountryEventLog.GetSpriteOverride(__instance, type);
                if (sprite != null)
                {
                    __result = sprite;
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("[GuerillaWarfare] Chronicle sprite patch error: " + e);
            }
        }
    }
}
