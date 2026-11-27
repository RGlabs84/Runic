using UnityEngine;

namespace Wub_Runic.Core.Spells
{
    /// <summary>
    /// The one HitData builder for spells and bursts, replacing HeimdallKit.Hit, TyrKit.MakeHit/Stagger and the
    /// hand-built HitData in UruzSpell/KenazSpell/AnsuzSpell (which disagreed on m_skill and m_hitType).
    ///
    /// Shape ported from YR Bosses/VariantBehaviour.cs:190-204 (DamagePlayer: typed damage so armour and resistances
    /// apply, attacker, point, direction, push, hit type), extended with the fields a player spell needs:
    ///  - m_skill = the aett skill (AettSkills.For). Projectile.Setup copies it and Projectile.OnHit raises it
    ///    (DESIGN.md §8 "Free skill XP"); on a direct Character.Damage it only feeds RPC_Damage's kill-modifier stat.
    ///  - m_hitType = PlayerHit for a player attacker, EnemyHit otherwise (vanilla's death-stat bucket).
    ///  - not blockable / not dodgeable by default (spells are not swings); callers flip them for projectiles.
    /// Character.Damage routes to the victim's owner (RPC_Damage), which applies the victim's PvP flag itself.
    ///
    /// Every send is gated on <see cref="SpellTargets.IsLiveFoe"/>: the forced stagger in RPC_Damage runs BEFORE its
    /// PvP check (1.0.21: `if (... hit.m_staggerMultiplier &gt;= 100f) Stagger(hit.m_dir);` precedes the PvP return),
    /// so an unfiltered stagger would hit a non-PvP player.
    /// </summary>
    public static class SpellHits
    {
        /// <summary>m_staggerMultiplier at or above this forces Character.Stagger on the owner (1.0.21 RPC_Damage).</summary>
        public const float ForcedStagger = 100f;

        /// <summary>
        /// Builds a spell hit. <paramref name="dir"/> is flattened; when it is ~zero the direction is from the attacker
        /// to the target. Returns a hit with no damage when <paramref name="damage"/> is default.
        /// </summary>
        public static HitData Make(Character attacker, Character target, Aett aett, Vector3 dir,
                                   HitData.DamageTypes damage = default(HitData.DamageTypes), float push = 0f)
        {
            var hit = new HitData
            {
                m_damage = damage,
                m_pushForce = Mathf.Max(0f, push),
                m_skill = AettSkills.For(aett),
                m_hitType = attacker is Player ? HitData.HitType.PlayerHit : HitData.HitType.EnemyHit,
                m_blockable = false,
                m_dodgeable = false,
                m_point = target != null ? target.GetCenterPoint() : Vector3.zero,
            };

            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f && attacker != null && target != null)
            {
                dir = target.transform.position - attacker.transform.position;
                dir.y = 0f;
            }
            if (dir.sqrMagnitude < 0.0001f)
                dir = target != null ? -target.transform.forward : Vector3.forward;
            hit.m_dir = dir.normalized;

            hit.SetAttacker(attacker);
            return hit;
        }

        /// <summary>Sends a finished hit to a foe. False (nothing sent) if the target is not a living foe.</summary>
        public static bool Send(Character attacker, Character target, HitData hit)
        {
            if (hit == null || !SpellTargets.IsLiveFoe(attacker, target)) return false;
            target.Damage(hit);
            return true;
        }

        /// <summary>Typed damage (plus optional push) from a spell. False if the target is not a living foe.</summary>
        public static bool Deal(Character attacker, Character target, Aett aett, HitData.DamageTypes damage,
                                float push = 0f, Vector3 dir = default(Vector3))
            => Send(attacker, target, Make(attacker, target, aett, dir, damage, push));

        /// <summary>
        /// Forced stagger with zero damage (m_staggerMultiplier = <see cref="ForcedStagger"/>). The zero-damage hit then
        /// returns early in ApplyDamage, so the stagger alone draws no aggro (TyrKit.Stagger's finding).
        /// <paramref name="from"/> is the point the stagger pushes away from (usually the caster).
        /// </summary>
        public static bool Stagger(Character attacker, Character target, Aett aett, Vector3 from)
        {
            if (target == null) return false;
            HitData hit = Make(attacker, target, aett, target.transform.position - from);
            hit.m_staggerMultiplier = ForcedStagger;
            return Send(attacker, target, hit);
        }

        /// <summary>
        /// Knockback with zero damage: RPC_Damage's ApplyPushback (after the PvP check) shoves the target along
        /// <paramref name="dir"/> by <paramref name="push"/> (vanilla scales it by 1/mass x 2.5). Add
        /// <paramref name="stagger"/> to also force a stagger.
        /// </summary>
        public static bool Knockback(Character attacker, Character target, Aett aett, Vector3 dir, float push, bool stagger = false)
        {
            if (target == null || push <= 0f) return false;
            HitData hit = Make(attacker, target, aett, dir, default(HitData.DamageTypes), push);
            if (stagger) hit.m_staggerMultiplier = ForcedStagger;
            return Send(attacker, target, hit);
        }
    }
}
