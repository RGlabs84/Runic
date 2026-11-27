using System.Collections.Generic;
using UnityEngine;

namespace Wub_Runic.Core
{
    /// <summary>
    /// Small multiplayer-correct helpers shared by every spell. Verified against the 1.0.21 decompile;
    /// see DESIGN.md §8/§9. Feature-specific helpers stay in the feature's own folder.
    /// </summary>
    public static class SpellKit
    {
        private static readonly List<Player> PlayerBuffer = new List<Player>();

        /// <summary>Players within range (includes the caster when inside). "Group" in this mod means
        /// exactly this: vanilla has no parties.</summary>
        public static List<Player> PlayersInRange(Vector3 center, float range)
        {
            PlayerBuffer.Clear();
            Player.GetPlayersInRange(center, range, PlayerBuffer);
            return new List<Player>(PlayerBuffer);
        }

        /// <summary>
        /// Adds a status effect by HASH so it reaches a remote player/creature: SEMan.AddStatusEffect(int…)
        /// routes to the target's owner (the instance overload only changes the local copy). The effect
        /// must be registered in ObjectDB.m_StatusEffects on every machine (<see cref="RunicEffects.Ensure"/>).
        /// skillLevel travels with the RPC, so effects like SE_Shield can scale with the caster's skill.
        /// </summary>
        public static void ApplyStatus(Character target, int effectHash, float skillLevel = 0f, bool resetTime = true)
            => ApplyStatus(target, effectHash, 0, skillLevel, resetTime);

        /// <summary>As above, with itemLevel too (it also travels in the RPC; Tyr uses it to carry a duration).</summary>
        public static void ApplyStatus(Character target, int effectHash, int itemLevel, float skillLevel, bool resetTime = true)
        {
            if (target == null || target.GetSEMan() == null) return;
            target.GetSEMan().AddStatusEffect(effectHash, resetTime, itemLevel, skillLevel);
        }

        /// <summary>
        /// TRAP (DESIGN.md §9.6): a player-owned Aoe never hits players, because Aoe.ShouldHit rejects
        /// non-enemies unless m_hitFriendly and same-m_name targets unless m_hitSame, and all players share
        /// m_name. Call this on every Aoe a player spell spawns, after Setup: players become hittable only
        /// when the caster has PvP on; the victim's own PvP flag is still checked in Character.RPC_Damage.
        /// </summary>
        public static void ConfigureAoeForCaster(Aoe aoe, Character caster)
        {
            if (aoe == null || caster == null) return;
            bool pvp = caster.IsPVPEnabled();
            aoe.m_hitFriendly = pvp;
            aoe.m_hitSame = pvp;
        }

        /// <summary>True if the caster may damage this target under vanilla rules (creatures always,
        /// players only when both have PvP on). Use before applying direct damage/debuffs to a Player.</summary>
        public static bool CanHarm(Character caster, Character target)
        {
            if (caster == null || target == null || target == caster) return false;
            if (!(target is Player)) return true;
            return caster.IsPVPEnabled() && target.IsPVPEnabled();
        }

        /// <summary>The target filter offensive spells should use: CanHarm, and for creatures vanilla's own
        /// BaseAI.IsEnemy, so tamed animals and neutral/peaceful creatures (e.g. Dvergr) are spared.</summary>
        public static bool IsFoe(Character caster, Character target)
        {
            if (!CanHarm(caster, target)) return false;
            if (target is Player) return true;
            if (target.IsDead()) return false;
            return BaseAI.IsEnemy(caster, target);
        }
    }

    /// <summary>
    /// Registers code-built StatusEffects into ObjectDB.m_StatusEffects idempotently. Required for anything
    /// applied by hash or referenced from a networked item's SharedData. Call from an item stage on EVERY
    /// registration pass (CopyOtherDB rebuilds state). TRAP: set effect.name BEFORE anything calls NameHash()
    /// (it hashes .name, not m_name, and caches on first call).
    /// </summary>
    public static class RunicEffects
    {
        public static void Ensure(StatusEffect effect)
        {
            if (effect == null || ObjectDB.instance == null) return;
            if (string.IsNullOrEmpty(effect.name))
            {
                Plugin.Log.LogError("Runic: refusing to register a StatusEffect with no .name.");
                return;
            }
            if (ObjectDB.instance.GetStatusEffect(effect.NameHash()) != null) return;
            ObjectDB.instance.m_StatusEffects.Add(effect);
        }
    }
}
