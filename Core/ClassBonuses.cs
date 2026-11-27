namespace Wub_Runic.Core
{
    public enum RunicClass
    {
        None,
        SpellSword,
        Paladin,
        Mage
    }

    /// <summary>
    /// Reads the class armor set a character wears (DESIGN.md §5) and exposes the bonus numbers other
    /// features apply. The Items feature builds the armor and stamps m_setName with <see cref="SetName"/>;
    /// Casting, the aett spells and Inscriptions read the multipliers here. Bonuses need the full
    /// 3-piece set (helmet + chest + legs), any tier mixed.
    ///
    /// GetSetCount counts both hands too, so no weapon/shield may ever carry these set names
    /// (DESIGN.md §9.3).
    /// TODO balance pass: move the constants to synced config.
    /// </summary>
    public static class ClassBonuses
    {
        public static string SetName(RunicClass c) => c == RunicClass.None ? "" : "Runic_" + c;

        public static RunicClass Worn(Humanoid h)
        {
            if (h == null) return RunicClass.None;
            string helmet = h.m_helmetItem?.m_shared?.m_setName;
            if (string.IsNullOrEmpty(helmet) || !helmet.StartsWith("Runic_")) return RunicClass.None;
            if (h.m_chestItem?.m_shared?.m_setName != helmet || h.m_legItem?.m_shared?.m_setName != helmet)
                return RunicClass.None;
            switch (helmet)
            {
                case "Runic_SpellSword": return RunicClass.SpellSword;
                case "Runic_Paladin": return RunicClass.Paladin;
                case "Runic_Mage": return RunicClass.Mage;
                default: return RunicClass.None;
            }
        }

        /// <summary>
        /// SERVER-SIDE class read from a character ZDO's replicated equipment (VisEquipment writes ZDOVars.s_helmetItem /
        /// s_chestItem / s_legItem as the item's drop-prefab name hash, Humanoid.SetupVisEquipment). Each hash resolves
        /// through ObjectDB to the item's m_setName; same full-set rule as <see cref="Worn"/>.
        /// </summary>
        public static RunicClass WornFromZdo(ZDO character)
        {
            if (character == null || !character.IsValid() || ObjectDB.instance == null) return RunicClass.None;
            string helmet = SetNameOf(character.GetInt(ZDOVars.s_helmetItem));
            if (string.IsNullOrEmpty(helmet) || !helmet.StartsWith("Runic_")) return RunicClass.None;
            if (SetNameOf(character.GetInt(ZDOVars.s_chestItem)) != helmet || SetNameOf(character.GetInt(ZDOVars.s_legItem)) != helmet)
                return RunicClass.None;
            return FromSetName(helmet);
        }

        private static string SetNameOf(int itemHash)
        {
            if (itemHash == 0) return null;
            UnityEngine.GameObject prefab = ObjectDB.instance.GetItemPrefab(itemHash);
            ItemDrop drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
            return drop?.m_itemData?.m_shared?.m_setName;
        }

        private static RunicClass FromSetName(string setName)
        {
            switch (setName)
            {
                case "Runic_SpellSword": return RunicClass.SpellSword;
                case "Runic_Paladin": return RunicClass.Paladin;
                case "Runic_Mage": return RunicClass.Mage;
                default: return RunicClass.None;
            }
        }

        // ---- Mage: shorter cooldowns, stronger spells ----
        public static float CooldownMultiplier(Humanoid h) => CooldownMultiplier(Worn(h));
        /// <summary>The server computes cooldowns with this, from <see cref="WornFromZdo"/>.</summary>
        public static float CooldownMultiplier(RunicClass c) => c == RunicClass.Mage ? 0.8f : 1f;
        public static float SpellPowerMultiplier(Humanoid h) => Worn(h) == RunicClass.Mage ? 1.15f : 1f;

        // ---- SpellSword: charge builds faster, bursts hit harder ----
        /// <summary>Hits removed from the charge requirement (5 → 4).</summary>
        public static int ChargeHitReduction(Humanoid h) => Worn(h) == RunicClass.SpellSword ? 1 : 0;
        public static float BurstMultiplier(Humanoid h) => Worn(h) == RunicClass.SpellSword ? 1.25f : 1f;

        // ---- Paladin: bigger ally radius, stronger shield bursts ----
        public static float AllyRadiusMultiplier(Humanoid h) => Worn(h) == RunicClass.Paladin ? 1.5f : 1f;
        public static float ShieldBurstMultiplier(Humanoid h) => Worn(h) == RunicClass.Paladin ? 1.4f : 1f;
    }
}
