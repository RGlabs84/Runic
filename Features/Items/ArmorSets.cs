using System.Collections.Generic;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Items
{
    /// <summary>
    /// 12 class armor sets: 3 classes x 4 tiers x helmet/chest/legs = 36 items (DESIGN.md §5).
    /// light = Mage, medium = SpellSword, heavy = Paladin. Every donor name below was checked against the 1.0
    /// ObjectDB item table and its vanilla recipe (libs-Tools/1.0/ASSET-DATA/sf_data.json); armor values there:
    ///   Mage       T1 TrollLeather 6   T2 Fenring 10   T3 Mage_Ashlands 19   T4 DeepNorthMage 22
    ///   SpellSword T1 Root 8           T2 Wolf/Drake 20 T3 AshlandsMedium 28 T4 DeepNorthMedium 34
    ///   Paladin    T1 Bronze 8         T2 Padded 26    T3 Flametal 38        T4 DeepNorthHeavy 44
    ///
    /// LOOK vs STATS (ASSET-002 option B, owner 2026-11-17): the Mage T4 and Paladin T4 chest/legs are CLONED from slimmer
    /// Mistlands bases (ArmorMageChest/Legs, ArmorCarapaceChest/Legs: armor_attach.json "_kits") so the class plates fit, but
    /// every gameplay number still comes from the Deep North items they replaced (<see cref="ArmorDef.StatDonor"/>): the whole
    /// gameplay part of SharedData is copied from the stat donor (<see cref="CopyGameplay"/>), so the swap is visual only.
    ///
    /// Stats are DONOR-TRANSFORMED every pass, reading the donor (never the clone), so passes never compound.
    /// The 3-piece bonus itself lives in Core ClassBonuses; the set SE here is display-only.
    /// </summary>
    internal static class ArmorSets
    {
        internal enum Slot { Helmet, Chest, Legs }

        internal sealed class ArmorDef
        {
            public RunicClass Class;
            public int Tier;          // 1..4
            public Slot Slot;
            public string Donor;      // the prefab cloned: its look (meshes, body texture, icons)
            public string StatDonor;  // the item whose gameplay numbers this piece keeps (= Donor except the T4 base swap)

            // Prefab names are save identity; the single definition lives in Core.
            public string Prefab => RunicIds.Armor(Class, Tier, Slot.ToString());
            public string NameToken => $"$runic_armor_{Class.ToString().ToLowerInvariant()}_t{Tier}_{Slot.ToString().ToLowerInvariant()}";
            public string DescToken => $"$runic_armor_{Class.ToString().ToLowerInvariant()}_desc";

            /// <summary>Recipe floor per armor tier (decided: 2/4/6/8); each quality star adds one level.</summary>
            public int MinStationLevel => Tier == 1 ? 1 : Tier + 1;   // 1/3/4/5: every tier reaches ★4 by level 8 (decided 2026-11-17)

            /// <summary>Shard tier for the armor tier: the lower biome of its era (BF, Mountains, Mistlands, DN).</summary>
            public int ShardTier => Tier == 4 ? 8 : Tier * 2;
        }

        private static readonly RunicClass[] Classes = { RunicClass.Mage, RunicClass.SpellSword, RunicClass.Paladin };

        // [class][tier-1] = { helmet, chest, legs }
        private static readonly Dictionary<RunicClass, string[][]> Donors = new Dictionary<RunicClass, string[][]>
        {
            [RunicClass.Mage] = new[]
            {
                new[] { "HelmetTrollLeather", "ArmorTrollLeatherChest", "ArmorTrollLeatherLegs" },
                new[] { "HelmetFenring", "ArmorFenringChest", "ArmorFenringLegs" },
                new[] { "HelmetMage_Ashlands", "ArmorMageChest_Ashlands", "ArmorMageLegs_Ashlands" },
                new[] { "HelmetDNMage", "ArmorDeepNorthMageChest", "ArmorDeepNorthMagelegs" },
            },
            [RunicClass.SpellSword] = new[]
            {
                new[] { "HelmetRoot", "ArmorRootChest", "ArmorRootLegs" },
                new[] { "HelmetDrake", "ArmorWolfChest", "ArmorWolfLegs" },
                new[] { "HelmetAshlandsMediumHood", "ArmorAshlandsMediumChest", "ArmorAshlandsMediumlegs" },
                new[] { "HelmetDNMediumHood", "ArmorDeepNorthMediumChest", "ArmorDeepNorthMediumlegs" },
            },
            [RunicClass.Paladin] = new[]
            {
                new[] { "HelmetBronze", "ArmorBronzeChest", "ArmorBronzeLegs" },
                new[] { "HelmetPadded", "ArmorPaddedCuirass", "ArmorPaddedGreaves" },
                new[] { "HelmetFlametal", "ArmorFlametalChest", "ArmorFlametalLegs" },
                new[] { "HelmetDNHeavy", "ArmorDeepNorthHeavyChest", "ArmorDeepNorthHeavylegs" },
            },
        };

        // Option B (owner 2026-11-17, ASSET-002): the T4 base layer the class plates were fitted over. [class] = { chest, legs };
        // the stats stay those of the Deep North donors above.
        private static readonly Dictionary<RunicClass, string[]> T4LookDonors = new Dictionary<RunicClass, string[]>
        {
            [RunicClass.Mage] = new[] { "ArmorMageChest", "ArmorMageLegs" },
            [RunicClass.Paladin] = new[] { "ArmorCarapaceChest", "ArmorCarapaceLegs" },
        };

        internal static readonly List<ArmorDef> All = BuildDefs();

        private static List<ArmorDef> BuildDefs()
        {
            var list = new List<ArmorDef>();
            foreach (RunicClass c in Classes)
                for (int tier = 1; tier <= 4; tier++)
                    for (int s = 0; s < 3; s++)
                    {
                        string stat = Donors[c][tier - 1][s];
                        string look = tier == 4 && s > 0 && T4LookDonors.TryGetValue(c, out string[] l) ? l[s - 1] : stat;
                        list.Add(new ArmorDef { Class = c, Tier = tier, Slot = (Slot)s, Donor = look, StatDonor = stat });
                    }
            return list;
        }

        // ---- Set status effects (display-only) -------------------------------------------------------

        private static readonly Dictionary<RunicClass, StatusEffect> SetEffects = new Dictionary<RunicClass, StatusEffect>();

        internal static string SetEffectName(RunicClass c) => RunicIds.SetEffect(c);
        private static string SetEffectToken(RunicClass c) => "$runic_se_set_" + c.ToString().ToLowerInvariant();

        internal static void EnsureEffects()
        {
            foreach (RunicClass c in Classes)
            {
                if (!SetEffects.TryGetValue(c, out StatusEffect se) || !ItemKit.IsAlive(se))
                {
                    se = ScriptableObject.CreateInstance<StatusEffect>();
                    // .name is the hash identity and NameHash() caches on first call: set it first.
                    se.name = SetEffectName(c);
                    // Runtime ScriptableObjects are otherwise eligible for UnloadUnusedAssets on scene change.
                    se.hideFlags = HideFlags.HideAndDontSave;
                    SetEffects[c] = se;
                }

                se.m_name = SetEffectToken(c);
                se.m_tooltip = SetEffectToken(c) + "_tooltip";
                se.m_ttl = 0f;
                // The class's tier-1 helmet icon: the class-tinted copy once ArmorLook has built it (a later pass; this
                // stage runs before the armor), otherwise the vanilla donor's (always present).
                Sprite tinted = ArmorLook.IconFor(RunicIds.Armor(c, 1, Slot.Helmet.ToString()));
                if (tinted != null) se.m_icon = tinted;
                else if (se.m_icon == null)
                {
                    Sprite[] icons = ItemKit.DonorShared(Donors[c][0][0])?.m_icons;
                    if (icons != null && icons.Length > 0) se.m_icon = icons[0];
                }

                RunicEffects.Ensure(se);
            }
        }

        // ---- Items ---------------------------------------------------------------------------------------

        internal static void EnsureItems()
        {
            foreach (ArmorDef d in All)
            {
                GameObject clone = PrefabCloner.Get(d.Prefab);
                bool created = clone == null;
                if (created) clone = PrefabCloner.CloneItem(d.Donor, d.Prefab);
                if (clone == null) continue;

                if (created) Dress(d, clone);
                Apply(d, clone);
                // Worn body texture (class repaint) + icons: built once per piece, re-assigned (not re-built) on every pass.
                ArmorLook.Apply(d, clone, TintFor(d.Class));
                PrefabCloner.RegisterInObjectDb(clone);
            }
        }

        /// <summary>Re-applies config-derived stats to clones already made (SettingChanged / ServerSync push).</summary>
        internal static void ReapplyAll()
        {
            if (!PrefabCloner.IsObjectDbReady()) return;
            foreach (ArmorDef d in All)
            {
                GameObject clone = PrefabCloner.Get(d.Prefab);
                if (clone != null) Apply(d, clone);
            }
        }

        private static void Apply(ArmorDef d, GameObject clone)
        {
            ItemDrop.ItemData.SharedData donor = ItemKit.DonorShared(d.StatDonor);
            if (donor == null) return;

            // T4 base swap: the clone is a Mistlands item; take every gameplay field from the Deep North stat donor first.
            if (d.StatDonor != d.Donor) CopyGameplay(d.StatDonor, donor, clone);

            // PrepareItem clears every vanilla set field the donor carried (Fenring, Root, Padded, ... sets).
            ItemDrop.ItemData.SharedData s = ItemKit.PrepareItem(clone, d.NameToken, d.DescToken);
            if (s == null) return;

            float mult = ItemsConfig.ArmorMultiplier(d.Class);

            s.m_armor = donor.m_armor * mult;
            s.m_armorPerLevel = donor.m_armorPerLevel * mult;
            s.m_weight = donor.m_weight;
            s.m_useDurability = donor.m_useDurability;
            s.m_maxDurability = donor.m_maxDurability;
            s.m_durabilityPerLevel = donor.m_durabilityPerLevel;
            s.m_movementModifier = donor.m_movementModifier;
            s.m_maxQuality = donor.m_maxQuality;
            s.m_eitrRegenModifier = donor.m_eitrRegenModifier
                + (d.Class == RunicClass.Mage ? ItemsConfig.MageEitrRegenBonus.Value : 0f);
            s.m_damageModifiers = donor.m_damageModifiers != null
                ? new List<HitData.DamageModPair>(donor.m_damageModifiers)
                : new List<HitData.DamageModPair>();

            // Class set (DESIGN.md §9.3: setSize > 1, and a name no weapon or shield ever carries).
            s.m_setName = ClassBonuses.SetName(d.Class);
            s.m_setSize = 3;
            SetEffects.TryGetValue(d.Class, out StatusEffect se);
            s.m_setStatusEffect = ItemKit.IsAlive(se) ? se : null;

            // Our helmets are modelled over the bald head (ASSET-001: hide hair on all 12). Item data, so on every machine.
            if (d.Slot == Slot.Helmet) s.m_helmetHideHair = ItemDrop.ItemData.HelmetHairType.Hidden;
        }

        // SharedData fields that are the LOOK of the cloned base, never copied from the stat donor.
        private static readonly HashSet<string> LookFields = new HashSet<string>
        {
            "m_name", "m_description", "m_subtitle", "m_icons", "m_armorMaterial", "m_variants", "m_hoverOffset", "m_centerCamera",
            "m_itemStandOffsets", "m_helmetHideHair", "m_helmetHideBeard", "m_helmetHairSettings", "m_helmetBeardSettings", "m_dlc",
        };

        /// <summary>Every public instance field of the stat donor's SharedData except the look (and ItemData's own durability), so
        /// a look-swapped clone plays exactly like the item it replaced. Reads the donor every pass: nothing compounds.</summary>
        private static void CopyGameplay(string statDonor, ItemDrop.ItemData.SharedData from, GameObject clone)
        {
            ItemDrop drop = clone.GetComponent<ItemDrop>();
            ItemDrop.ItemData.SharedData to = drop?.m_itemData?.m_shared;
            if (to == null || from == null || ReferenceEquals(to, from)) return;
            foreach (System.Reflection.FieldInfo f in typeof(ItemDrop.ItemData.SharedData).GetFields(
                         System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
            {
                if (LookFields.Contains(f.Name)) continue;
                object v = f.GetValue(from);
                if (v is System.Collections.IList list && !(v is System.Array))
                    v = System.Activator.CreateInstance(v.GetType(), list);   // own list: nothing we write reaches the donor
                f.SetValue(to, v);
            }
            GameObject statPrefab = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(statDonor) : null;
            ItemDrop.ItemData statItem = statPrefab != null ? statPrefab.GetComponent<ItemDrop>()?.m_itemData : null;
            if (statItem != null) drop.m_itemData.m_durability = statItem.m_durability;
        }

        // ---- Look (cosmetic, creation-only, never on a headless server) ---------------------------------

        private static bool Headless => ArmorLook.Headless;

        /// <summary>The class tint (icons, and the tinted look wherever our models or the repaint are missing): armor_materials.json
        /// class_palette.&lt;Class&gt;.tint, the one place class colours live; the values below only if that file is missing.</summary>
        internal static Color TintFor(RunicClass c)
        {
            Color? t = ArmorSpec.Tint(c);
            if (t.HasValue) return t.Value;
            switch (c)
            {
                case RunicClass.Mage: return new Color(0.74f, 0.84f, 1f);   // midnight blue (owner pick A, 2026-11-18; was violet)
                case RunicClass.SpellSword: return new Color(0.82f, 1f, 0.9f);
                default: return new Color(1f, 0.93f, 0.76f);
            }
        }

        /// <summary>
        /// Creation pass, client only: our models (ArmorModels: the helmet, the chest/legs plates), the class repaint of the
        /// base layer's extra meshes (ArmorLook), and today's tint wherever one of those is missing (the fallback look).
        /// Extras first: the plates added afterwards carry our shared materials, which must never be tinted.
        /// </summary>
        private static void Dress(ArmorDef d, GameObject clone)
        {
            if (Headless) return;
            if (d.Slot == Slot.Helmet)
            {
                if (!ArmorModels.Dress(d, clone)) Tint(clone, d);
                return;
            }
            ArmorLook.DressExtras(d, clone, TintFor(d.Class));
            ArmorModels.Dress(d, clone);
        }

        /// <summary>
        /// A subtle per-class colour multiply on the clone's own renderers (dropped model and the attach
        /// children VisEquipment instantiates when worn). Materials are copied first, so the vanilla donor
        /// never changes. Chest/legs body textures come from m_armorMaterial: <see cref="ArmorLook"/> tints those
        /// (and the icons).
        /// </summary>
        internal static void Tint(GameObject clone, ArmorDef d)
        {
            if (Headless) return;
            try
            {
                Color tint = TintFor(d.Class);
                foreach (Renderer r in clone.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer) continue;
                    Material[] mats = r.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] == null || !mats[i].HasProperty("_Color")) continue;
                        var copy = new Material(mats[i]) { name = mats[i].name + "_runic" };
                        copy.SetColor("_Color", mats[i].GetColor("_Color") * tint);
                        // BWH TintMaterial: an existing glow (Flametal, Ashlands mage) follows the class colour too;
                        // emission is never switched on where the donor had none.
                        if (copy.HasProperty("_EmissionColor") && copy.IsKeywordEnabled("_EMISSION"))
                            copy.SetColor("_EmissionColor", copy.GetColor("_EmissionColor") * tint);
                        mats[i] = copy;
                        changed = true;
                    }
                    if (changed) r.sharedMaterials = mats;
                }
            }
            catch (System.Exception ex)
            {
                Plugin.Log.LogWarning($"Runic: could not tint '{d.Prefab}' (cosmetic; it keeps the donor look). Reason: {ex.Message}");
            }
        }

        // ---- Text --------------------------------------------------------------------------------------

        private static readonly string[] TierWord = { "", "Runebound", "Frostrune", "Emberrune", "Deeprune" };

        private static string SlotWord(RunicClass c, Slot s)
        {
            switch (c)
            {
                case RunicClass.Mage: return s == Slot.Helmet ? "Hood" : s == Slot.Chest ? "Robe" : "Leggings";
                case RunicClass.SpellSword: return s == Slot.Helmet ? "Helm" : s == Slot.Chest ? "Tunic" : "Breeches";
                default: return s == Slot.Helmet ? "Helm" : s == Slot.Chest ? "Breastplate" : "Greaves";
            }
        }

        internal static void AddWords()
        {
            foreach (ArmorDef d in All)
                RunicWords.Add(d.NameToken, $"{TierWord[d.Tier]} {d.Class} {SlotWord(d.Class, d.Slot)}");

            RunicWords.Add("$runic_armor_mage_desc",
                "Light runic armor, woven for spell-casters. Wear a full Mage set (helmet, chest, legs; any tier) for shorter spell cooldowns and stronger spells.");
            RunicWords.Add("$runic_armor_spellsword_desc",
                "Medium runic armor for those who fight with inscribed steel. Wear a full SpellSword set (any tier) to build Runic Charge faster and hit harder with bursts.");
            RunicWords.Add("$runic_armor_paladin_desc",
                "Heavy runic armor for the group's shield. Wear a full Paladin set (any tier) for a wider reach on ally spells and stronger shield bursts.");

            RunicWords.Add("$runic_se_set_mage", "Mage");
            RunicWords.Add("$runic_se_set_mage_tooltip", "Runic set: shorter spell cooldowns, stronger spells.");
            RunicWords.Add("$runic_se_set_spellsword", "SpellSword");
            RunicWords.Add("$runic_se_set_spellsword_tooltip", "Runic set: Runic Charge builds faster, bursts hit harder.");
            RunicWords.Add("$runic_se_set_paladin", "Paladin");
            RunicWords.Add("$runic_se_set_paladin_tooltip", "Runic set: bigger ally spell radius, stronger shield bursts.");
        }
    }
}
