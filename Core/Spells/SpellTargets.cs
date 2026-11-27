using System.Collections.Generic;
using UnityEngine;

namespace Wub_Runic.Core.Spells
{
    /// <summary>
    /// Target queries for spells and bursts. Every offensive filter is <see cref="SpellKit.IsFoe"/> (CanHarm + vanilla
    /// BaseAI.IsEnemy, DESIGN.md §9 6c) plus a dead check, so the three aett kits' private IsFoe copies (FreyrKit.IsFoe,
    /// HeimdallKit.IsFoe, TyrKit.IsFoe) collapse into one rule. Results are fresh lists the caller may keep.
    /// </summary>
    public static class SpellTargets
    {
        private static readonly List<Character> CharBuffer = new List<Character>();

        /// <summary>A living character the caster may hurt under vanilla rules (PvP for players, IsEnemy for creatures,
        /// so tames and neutral Dvergr are spared).</summary>
        public static bool IsLiveFoe(Character caster, Character target)
            => target != null && !target.IsDead() && SpellKit.IsFoe(caster, target);

        /// <summary>Foes whose transform is within <paramref name="radius"/> of <paramref name="center"/> (vanilla
        /// Character.GetCharactersInRange). <paramref name="max"/> &gt; 0 keeps only the nearest that many.</summary>
        public static List<Character> FoesInRange(Character caster, Vector3 center, float radius, int max = 0)
        {
            CharBuffer.Clear();
            Character.GetCharactersInRange(center, Mathf.Max(0f, radius), CharBuffer);
            var result = new List<Character>();
            foreach (Character c in CharBuffer)
                if (IsLiveFoe(caster, c)) result.Add(c);
            CharBuffer.Clear();
            if (max > 0 && result.Count > max)
            {
                result.Sort((a, b) => Utils.DistanceSqr(a.transform.position, center)
                    .CompareTo(Utils.DistanceSqr(b.transform.position, center)));
                result.RemoveRange(max, result.Count - max);
            }
            return result;
        }

        /// <summary>
        /// Foes in a flat cone from <paramref name="origin"/> along <paramref name="forward"/> (y ignored). The range
        /// includes each target's radius so big creatures at the edge still count, and anything within
        /// <paramref name="pointBlank"/> metres counts whatever its angle (one standing on the caster's feet).
        /// Merges Ansuz's (Features/AettFreyr/AnsuzSpell.cs:72-79) and Laguz's (Features/AettTyr/Laguz.cs:44-51) cones.
        /// </summary>
        public static List<Character> FoesInCone(Character caster, Vector3 origin, Vector3 forward, float range,
                                                 float halfAngleDegrees, float pointBlank = 1.5f)
        {
            var result = new List<Character>();
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = caster != null ? caster.transform.forward : Vector3.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
            float cosHalf = Mathf.Cos(Mathf.Clamp(halfAngleDegrees, 0f, 180f) * Mathf.Deg2Rad);
            range = Mathf.Max(0f, range);

            foreach (Character c in Character.GetAllCharacters())
            {
                if (!IsLiveFoe(caster, c)) continue;
                Vector3 to = c.transform.position - origin;
                to.y = 0f;
                float dist = to.magnitude;
                float reach = range + c.GetRadius();
                if (dist > reach) continue;
                if (dist > pointBlank && Vector3.Dot(to / dist, forward) < cosHalf) continue;
                result.Add(c);
            }
            return result;
        }

        /// <summary>Closest foe to <paramref name="point"/> within <paramref name="range"/>, or null.</summary>
        public static Character NearestFoe(Character caster, Vector3 point, float range)
        {
            Character best = null;
            float bestD = range * range;
            foreach (Character c in Character.GetAllCharacters())
            {
                if (!IsLiveFoe(caster, c)) continue;
                float d = (c.transform.position - point).sqrMagnitude;
                if (d <= bestD)
                {
                    bestD = d;
                    best = c;
                }
            }
            return best;
        }

        /// <summary>
        /// The burst's victim if the owner may hurt it; null if the victim is someone the owner may not hurt (PvP off,
        /// a tame); for a block burst with no attacker, the nearest foe to the owner within
        /// <paramref name="fallbackRange"/>. Port of FreyrKit.BurstTarget.
        /// </summary>
        public static Character BurstTarget(BurstContext ctx, float fallbackRange = 5f)
        {
            if (ctx == null || ctx.Owner == null) return null;
            if (ctx.Target != null) return IsLiveFoe(ctx.Owner, ctx.Target) ? ctx.Target : null;
            return NearestFoe(ctx.Owner, ctx.Owner.transform.position, fallbackRange);
        }

        /// <summary>Living players within <paramref name="radius"/> ("group" in this mod: vanilla has no parties).
        /// Pass the radius through <see cref="SpellScaling.AllyRadius"/> for the Paladin bonus.</summary>
        public static List<Player> AlliesInRange(Character caster, Vector3 center, float radius, bool includeCaster = true)
        {
            var result = new List<Player>();
            foreach (Player p in SpellKit.PlayersInRange(center, Mathf.Max(0f, radius)))
            {
                if (p == null || p.IsDead()) continue;
                if (!includeCaster && p == caster) continue;
                result.Add(p);
            }
            return result;
        }

        /// <summary>The nearest living player other than <paramref name="caster"/> within range, or null.</summary>
        public static Player NearestAlly(Character caster, Vector3 point, float range)
        {
            Player best = null;
            float bestD = range * range;
            foreach (Player p in AlliesInRange(caster, point, range, includeCaster: false))
            {
                float d = (p.transform.position - point).sqrMagnitude;
                if (d <= bestD)
                {
                    bestD = d;
                    best = p;
                }
            }
            return best;
        }

        // ---- ground ------------------------------------------------------------------------------------------------

        private static int _solidMask;

        /// <summary>Everything a spell should treat as floor or roof: the mask both FreyrKit.GroundPoint and Heimdall's
        /// HailDriver.SolidMask used (Features/AettHeimdall/Hagalaz.cs:121).</summary>
        public static int SolidMask
        {
            get
            {
                if (_solidMask == 0)
                    _solidMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain", "vehicle");
                return _solidMask;
            }
        }

        /// <summary>
        /// Drops a point (often a mid-air aim fallback at max range) onto the floor below it. A raycast against real
        /// colliders, not a height query, so it also works in dungeons at y &gt; 2500 (DESIGN.md §9.17). Returns the
        /// input when nothing is below within <paramref name="depth"/>.
        /// </summary>
        public static Vector3 GroundPoint(Vector3 p, float lift = 1.5f, float depth = 60f)
        {
            return Physics.Raycast(p + Vector3.up * lift, Vector3.down, out RaycastHit hit, depth + lift, SolidMask)
                ? hit.point
                : p;
        }

        /// <summary>True (and the hit point) if something solid is above <paramref name="ground"/> within
        /// <paramref name="height"/> metres: a roof, a cave ceiling, a dungeon room. Hagalaz's roof test.</summary>
        public static bool HasRoof(Vector3 ground, float height, out Vector3 roofPoint)
        {
            if (Physics.Raycast(ground + Vector3.up * 0.5f, Vector3.up, out RaycastHit hit, Mathf.Max(0f, height), SolidMask))
            {
                roofPoint = hit.point;
                return true;
            }
            roofPoint = ground + Vector3.up * height;
            return false;
        }
    }
}
