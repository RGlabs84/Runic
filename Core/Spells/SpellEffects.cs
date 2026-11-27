using System;
using System.Collections.Generic;
using UnityEngine;

namespace Wub_Runic.Core.Spells
{
    /// <summary>
    /// Code-built status effects: create once, configure every pass, register every pass. Ported from
    /// YR Registration/StatusEffects.cs:115-153 (Ensure, BorrowIcon, BorrowEffects), replacing TyrEffects.Ensure,
    /// HeimdallKit.GetOrCreateStats/BorrowSeIcon/BorrowSeEffects/BorrowItemIcon/EffectsOf, RunicScaledStats.Template,
    /// FreyrKit.ItemIcon/NetworkedEffects and TyrKit.BorrowIcon.
    ///
    /// Call <see cref="Ensure{T}"/> from a RunicRegistry item stage (FEATURES.md rule 3): it runs on every pass
    /// (ObjectDB.Awake, CopyOtherDB, every config change incl. ServerSync's values), so config-derived numbers are
    /// re-applied and a fresh ObjectDB gets the effect again (RunicEffects.Ensure, by hash).
    /// </summary>
    public static class SpellEffects
    {
        private static readonly Dictionary<string, StatusEffect> Made = new Dictionary<string, StatusEffect>();
        private static readonly HashSet<string> Warned = new HashSet<string>();

        /// <summary>
        /// Returns the effect named <paramref name="assetName"/>, creating it once, then runs
        /// <paramref name="configure"/> and registers it in ObjectDB.m_StatusEffects (Core RunicEffects.Ensure).
        /// Port of YR StatusEffects.cs:139-153:
        ///  - .name is set FIRST: it is the hash identity, and NameHash() caches on its first call;
        ///  - HideFlags.HideAndDontSave: a code-built ScriptableObject held only by a static survives a scene change's
        ///    UnloadUnusedAssets.
        /// <paramref name="configure"/> must set values only (it runs again on every pass).
        /// </summary>
        public static T Ensure<T>(string assetName, Action<T> configure = null) where T : StatusEffect
        {
            if (string.IsNullOrEmpty(assetName)) throw new ArgumentException("A Runic status effect needs an asset name.", nameof(assetName));
            if (!Made.TryGetValue(assetName, out StatusEffect se) || se == null || !(se is T))
            {
                se = ScriptableObject.CreateInstance<T>();
                se.name = assetName;   // MUST precede any NameHash() call
                se.hideFlags = HideFlags.HideAndDontSave;
                if (se is SE_Stats stats)
                {
                    // Neutral regen/damage defaults (HeimdallKit.GetOrCreateStats): SE_Stats' own are already 1, kept explicit.
                    stats.m_healthRegenMultiplier = 1f;
                    stats.m_staminaRegenMultiplier = 1f;
                    stats.m_eitrRegenMultiplier = 1f;
                    stats.m_damageModifier = 1f;
                }
                Made[assetName] = se;
            }
            configure?.Invoke((T)se);
            RunicEffects.Ensure(se);
            return (T)se;
        }

        /// <summary>The effect made by <see cref="Ensure{T}"/> under this name, or null.</summary>
        public static StatusEffect Get(string assetName)
            => assetName != null && Made.TryGetValue(assetName, out StatusEffect se) ? se : null;

        /// <summary>The hash a by-hash apply needs: the asset name's stable hash (StatusEffect.NameHash hashes .name).</summary>
        public static int Hash(string assetName) => string.IsNullOrEmpty(assetName) ? 0 : assetName.GetStableHashCode();

        /// <summary>True once the live ObjectDB carries vanilla's status effects. The main-menu ObjectDB has items but no
        /// vanilla SEs (YR StatusEffects.cs:24-28), so SE borrowing waits for this.</summary>
        public static bool VanillaEffectsReady
            => ObjectDB.instance != null && ObjectDB.instance.GetStatusEffect(SEMan.s_statusEffectWet) != null;

        // ---- icons -----------------------------------------------------------------------------------------------

        /// <summary>First icon found, by name, among vanilla status effects (asset names such as "Frost", "Wet",
        /// "Rested" - YR StatusEffects.cs:113-124), then item prefabs ("ShieldWood"). Null if none.</summary>
        public static Sprite FindIcon(params string[] names)
        {
            ObjectDB db = ObjectDB.instance;
            if (db == null || names == null) return null;
            foreach (string n in names)
            {
                if (string.IsNullOrEmpty(n)) continue;
                StatusEffect donor = db.GetStatusEffect(n.GetStableHashCode());
                if (donor != null && donor.m_icon != null) return donor.m_icon;
                GameObject item = db.GetItemPrefab(n);
                ItemDrop drop = item != null ? item.GetComponent<ItemDrop>() : null;
                Sprite[] icons = drop?.m_itemData?.m_shared?.m_icons;
                if (icons != null && icons.Length > 0 && icons[0] != null) return icons[0];
            }
            return null;
        }

        /// <summary>
        /// Gives <paramref name="se"/> the first icon found among <paramref name="names"/> unless it already has one.
        /// Hud lists an effect only when m_icon is set (SEMan.GetHUDStatusEffects), so an icon-less buff is invisible.
        /// Retried on every pass; warns once if the in-game DB has none of the donors.
        /// </summary>
        public static void BorrowIcon(StatusEffect se, params string[] names)
        {
            if (se == null || se.m_icon != null) return;
            Sprite icon = FindIcon(names);
            if (icon != null)
            {
                se.m_icon = icon;
                return;
            }
            if (VanillaEffectsReady && Warned.Add("icon:" + se.name))
                Plugin.Log.LogWarning($"Runic: no icon donor [{string.Join(", ", names ?? new string[0])}] for status effect '{se.name}'; it will not show on the HUD.");
        }

        // ---- start/stop effects ----------------------------------------------------------------------------------

        /// <summary>
        /// Shares a vanilla status effect's start/stop EffectLists (YR StatusEffects.cs:126-137: shared, not cloned -
        /// StatusEffect only reads them). Only if ours has no start effects yet; retried every pass until vanilla's
        /// SEs exist.
        /// </summary>
        public static void BorrowEffects(StatusEffect se, string vanillaAssetName)
        {
            if (se == null || HasEffects(se.m_startEffects) || ObjectDB.instance == null || string.IsNullOrEmpty(vanillaAssetName)) return;
            StatusEffect donor = ObjectDB.instance.GetStatusEffect(vanillaAssetName.GetStableHashCode());
            if (donor == null)
            {
                if (VanillaEffectsReady && Warned.Add("fx:" + vanillaAssetName))
                    Plugin.Log.LogWarning($"Runic: vanilla status effect '{vanillaAssetName}' not found; '{se.name}' has no start/stop effect.");
                return;
            }
            se.m_startEffects = donor.m_startEffects;
            se.m_stopEffects = donor.m_stopEffects;
        }

        /// <summary>
        /// An EffectList for a status effect's start effects, from ZNetScene prefab names. ONLY prefabs with a ZNetView
        /// are taken: StatusEffect.RemoveStartEffects calls GetComponent&lt;ZNetView&gt;().IsValid() with no null check
        /// (1.0.21), so a plain particle prefab there throws when the effect ends (FreyrKit.NetworkedEffects' rule;
        /// HeimdallKit.EffectsOf lacked it). Attached to the character. Missing names are skipped.
        /// </summary>
        public static EffectList NetworkedEffects(params string[] prefabNames)
        {
            var list = new List<EffectList.EffectData>();
            if (ZNetScene.instance != null && prefabNames != null)
            {
                foreach (string n in prefabNames)
                {
                    GameObject go = SpellFx.FindPrefab(n);
                    if (go == null) continue;
                    if (go.GetComponent<ZNetView>() == null)
                    {
                        if (Warned.Add("net:" + n))
                            Plugin.Log.LogWarning($"Runic: '{n}' has no ZNetView, so it cannot be a status start effect (skipped).");
                        continue;
                    }
                    list.Add(new EffectList.EffectData { m_prefab = go, m_enabled = true, m_attach = true, m_variant = -1 });
                }
            }
            return new EffectList { m_effectPrefabs = list.ToArray() };
        }

        public static bool HasEffects(EffectList list)
            => list != null && list.m_effectPrefabs != null && list.m_effectPrefabs.Length > 0;
    }
}
