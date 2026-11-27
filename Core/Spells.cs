using System;
using System.Collections.Generic;
using UnityEngine;

namespace Wub_Runic.Core
{
    /// <summary>Everything a spell needs at cast time. Built by the Casting feature on the caster's client.</summary>
    public sealed class SpellContext
    {
        public Player Caster;
        public RuneDef Rune;
        /// <summary>World point under the crosshair (or a fallback point at max range).</summary>
        public Vector3 AimPoint;
        /// <summary>Normalised direction from the caster's eye toward <see cref="AimPoint"/>.</summary>
        public Vector3 AimDirection;
        /// <summary>The Character under the crosshair, if any (enemy or ally).</summary>
        public Character AimTarget;
        /// <summary>Caster's aett skill factor, 0..1.</summary>
        public float SkillFactor;
    }

    /// <summary>Everything a burst needs when Runic Charge fills. Built by the Inscriptions feature on the
    /// client that owns the hit (attacker's client for hits; victim-owner's client for blocks).</summary>
    public sealed class BurstContext
    {
        public Character Owner;            // who carries the inscribed item
        public Character Target;           // who was hit (null for some block bursts)
        public Vector3 Point;              // hit / block point
        public ItemDrop.ItemData Item;     // the inscribed item
        public RuneDef Rune;
        /// <summary>The item's own power: total base damage for weapons/bows, block power for shields.
        /// ALREADY INCLUDES the class bonuses (ClassBonuses.BurstMultiplier / ShieldBurstMultiplier) —
        /// Inscriptions applies them; a Burst must NOT multiply them in again.</summary>
        public float ItemPower;
        /// <summary>Owner's aett skill factor, 0..1. Burst strength = ItemPower x share x (1 + SkillFactor),
        /// nothing more.</summary>
        public float SkillFactor;
        public bool FromBlock;
        /// <summary>0.2.0 armor burst (DESIGN.md §3b): the armor charge filled from hits TAKEN. Owner = the wearer,
        /// Target = the attacker of the last hit (may be null or dead), Item = the inscribed armor piece, ItemPower =
        /// that piece's armor value (class bonuses already in). Only <see cref="RuneDef.ArmorOk"/> runes get here; a
        /// Burst must work with Target == null and must not damage the wearer.</summary>
        public bool FromArmor;
    }

    /// <summary>One rune's spell + inscription burst. Implemented once per rune in Features/Aett*/.</summary>
    public interface ISpell
    {
        string RuneId { get; }

        /// <summary>Base cooldown in seconds before the config multiplier and set bonuses.</summary>
        float BaseCooldown { get; }

        /// <summary>Do the spell. Return true if it actually fired (the cooldown then starts), false if it
        /// could not (no target, blocked, etc.) so the player is not charged a cooldown.</summary>
        bool Cast(SpellContext ctx);

        /// <summary>Do the smaller passive version (DESIGN.md §4 Burst column).</summary>
        void Burst(BurstContext ctx);
    }

    public static class SpellRegistry
    {
        private static readonly Dictionary<string, ISpell> ById = new Dictionary<string, ISpell>();

        public static void Register(ISpell spell)
        {
            if (spell == null || RuneCatalog.Get(spell.RuneId) == null)
            {
                Plugin.Log.LogError($"Runic: refusing to register spell for unknown rune '{spell?.RuneId}'.");
                return;
            }
            ById[spell.RuneId] = spell;
        }

        public static ISpell Get(string runeId)
            => runeId != null && ById.TryGetValue(runeId, out ISpell s) ? s : null;

        public static IEnumerable<ISpell> All => ById.Values;

        /// <summary>Default seconds per cooldown class, before config/set multipliers.</summary>
        public static float DefaultCooldown(CooldownClass c)
        {
            switch (c)
            {
                case CooldownClass.Short: return 12f;
                case CooldownClass.Medium: return 60f;
                default: return 300f;
            }
        }
    }

    /// <summary>
    /// The local player's spell cooldowns. SERVER AUTHORITY (DESIGN.md §7b): the server keeps each cooldown's end in
    /// world time and pushes the remaining seconds; this class is the client's read-only mirror. A cooldown starts
    /// when the server APPROVES a cast (<see cref="Authority.RunicAuthority.RequestCast"/>), is refunded by
    /// <see cref="Authority.RunicAuthority.VoidCast"/> / <see cref="Authority.RunicAuthority.RequestCancelRefund"/>, and
    /// survives relogs and deaths because it lives in the server's record, not in Player.m_customData.
    /// </summary>
    public static class SpellCooldowns
    {
        /// <summary>Seconds left on the local player's cooldown for this rune (0 = ready), from the server's mirror.</summary>
        public static float Get(string runeId) => Authority.RunicMirror.CooldownLeft(runeId);

        public static bool IsReady(string runeId) => Get(runeId) <= 0f;

        /// <summary>DISPLAY ONLY: changes the local mirror until the server's next push overwrites it. The server's
        /// record decides casts. Features should not need this.</summary>
        [Obsolete("Cooldowns are server-owned: the server starts them on an approved RunicAuthority.RequestCast. This only edits the local display.")]
        public static void Start(string runeId, float seconds)
        {
            if (seconds > 0f) Authority.RunicMirror.SetCooldownLocal(runeId, seconds);
        }

        /// <summary>DISPLAY ONLY (see <see cref="Start"/>). Refunds go through RunicAuthority.VoidCast / RequestCancelRefund.</summary>
        [Obsolete("Cooldowns are server-owned: use RunicAuthority.VoidCast or RunicAuthority.RequestCancelRefund. This only edits the local display.")]
        public static void Set(string runeId, float seconds) => Authority.RunicMirror.SetCooldownLocal(runeId, seconds);

        /// <summary>No-op: the mirror is reset by Core when a world is left. (Kept so old callers compile; clearing the
        /// mirror on a player change would wipe the state the server just pushed.)</summary>
        [Obsolete("No-op: the cooldown mirror is managed by Core.")]
        public static void Clear() { }

        /// <summary>No-op: the mirror stores end times; nothing to tick.</summary>
        [Obsolete("No-op: the cooldown mirror stores end times.")]
        public static void Tick(float dt) { }

        /// <summary>No-op: cooldowns are no longer stored with the character.</summary>
        [Obsolete("No-op: cooldowns live in the server's record.")]
        public static void LoadFrom(Player player) { }

        /// <summary>Removes the legacy m_customData cooldown key if present; stores nothing.</summary>
        [Obsolete("No-op: cooldowns live in the server's record.")]
        public static void SaveTo(Player player)
        {
            if (player?.m_customData != null && player.m_customData.ContainsKey(RunicIds.PlayerCooldowns))
                player.m_customData.Remove(RunicIds.PlayerCooldowns);
        }
    }
}
