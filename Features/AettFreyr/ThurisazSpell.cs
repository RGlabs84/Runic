using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Thurisaz, "Thurs-Thorn" (T1, S): a lightning strike at the crosshair. Burst: a small lightning hit.
    ///
    /// VISUAL: vanilla <c>lightningAOE</c> (the thunderstorm strike, networked: every peer sees it), spawned through
    /// <see cref="SpellFx.Spawn"/> so it is always removed.
    ///
    /// DAMAGE: direct kit hits (<see cref="SpellHits"/>), not the prefab's Aoes. The Rule-0 audit (2026-11-17) found
    /// the Aoe path hit tames whenever the caster had PvP on (SpellKit.ConfigureAoeForCaster sets m_hitFriendly) and
    /// aggravated neutral Dvergr (Aoe.ShouldHit counts any aggravatable creature as an enemy of a player owner,
    /// 1.0.21). <see cref="SpellTargets.IsLiveFoe"/> spares both. The strike's SHAPE is still read from the prefab's
    /// child Aoes (AOE_ROD / AOE_AREA under the root, YR LightningKit.cs:186-207): each child contributes an equal
    /// share of the damage to the foes inside its radius after its own activation delay, exactly as the armed Aoes
    /// did, so a target at the centre still takes the full strike and the fringe less. The children are then
    /// removed from the local (owning) instance; a non-owner's copy never runs its Aoe (Aoe.CustomFixedUpdate
    /// returns unless m_nview.IsOwner()).
    ///
    /// "Hits Structures" on keeps the children as structure-only Aoes (m_hitCharacters = false, which makes
    /// Aoe.ShouldHit reject every Character, hitbox colliders included), so buildings and trees take their share
    /// while characters only ever get the filtered direct hits.
    /// </summary>
    internal sealed class ThurisazSpell : FreyrSpellBase
    {
        private const string StrikePrefab = "lightningAOE";

        /// <summary>Seconds before the spawned strike is removed (SpellFx.EnsureLifetime; the prefab's own wins).</summary>
        private const float StrikeLifetime = 8f;

        /// <summary>Radius used if the prefab has no child Aoes on this game version (Aoe.m_radius's default).</summary>
        private const float FallbackRadius = 4f;

        private ConfigEntry<float> _damage;
        private ConfigEntry<float> _range;
        private ConfigEntry<float> _push;
        private ConfigEntry<bool> _hitStructures;
        private ConfigEntry<float> _burstShare;
        private bool _missingWarned;

        public override string RuneId => "Thurisaz";

        protected override void Bind()
        {
            _damage = Cfg("Lightning Damage", 40f, "Lightning damage at the centre of the strike, before skill and Mage scaling.");
            _range = Cfg("Max Range", 40f, "Farthest point the strike can land, in metres.");
            _push = Cfg("Push Force", 15f, "Knockback of the strike.");
            _hitStructures = Cfg("Hits Structures", false, "When off, the strike only hits characters (no damage to buildings or trees).");
            _burstShare = Cfg("Burst Share", 0.25f, "Burst lightning damage as a share of the inscribed item's power.");
            RunicWords.Add(Tok + "_nostrike", "The thunder will not answer here.");
        }

        /// <summary>One ring of the strike: an equal damage share inside a radius, after a delay.</summary>
        private struct Ring
        {
            public float Radius;
            public float Delay;
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null || ZNetScene.instance == null) return false;

            if (SpellFx.FindPrefab(StrikePrefab) == null)
            {
                if (!_missingWarned) Plugin.Log.LogWarning($"Runic: '{StrikePrefab}' not found; Thurisaz cannot strike this session.");
                _missingWarned = true;
                SpellMessages.Tell(caster, Tok + "_nostrike");
                return false;
            }

            Vector3 eye = caster.GetEyePoint();
            Vector3 point = ctx.AimPoint;
            float range = Mathf.Max(2f, _range.Value);
            if ((point - eye).sqrMagnitude > range * range)
                point = eye + ctx.AimDirection.normalized * range;
            point = SpellTargets.GroundPoint(point);

            GameObject strike = SpellFx.Spawn(point, SpellFx.RandomYaw(), StrikeLifetime, 1f, StrikePrefab);
            SpellRunes.CastGlyph(caster, RuneId, 0.8f, ctx.AimDirection);
            SpellRunes.Burst(point + Vector3.up * 0.5f, RuneId, 1.2f);

            float total = Mathf.Max(0f, _damage.Value) * SpellScaling.SpellPower(ctx);
            var rings = new List<Ring>();
            Aoe[] aoes = strike != null ? strike.GetComponentsInChildren<Aoe>(true) : new Aoe[0];
            foreach (Aoe aoe in aoes)
                rings.Add(new Ring { Radius = Mathf.Max(0.5f, aoe.m_radius), Delay = Mathf.Max(0f, aoe.m_activationDelay) });
            if (rings.Count == 0)
            {
                if (strike != null) Plugin.Log.LogWarning($"Runic: '{StrikePrefab}' has no Aoe children on this game version; Thurisaz strikes a {FallbackRadius} m circle.");
                rings.Add(new Ring { Radius = FallbackRadius, Delay = 0f });
            }
            float share = total / rings.Count;
            DisarmOrStructureOnly(aoes, caster, share);

            foreach (Ring ring in rings)
            {
                if (ring.Delay <= 0.01f || Plugin.Instance == null) StrikeRing(caster, point, ring.Radius, share);
                else Plugin.Instance.StartCoroutine(StrikeLater(caster, point, ring, share));
            }
            return true;
        }

        /// <summary>
        /// The prefab's Aoes never touch characters. Off (default): removed from this, the owning, instance.
        /// On: armed against structures only, with their damage share.
        /// </summary>
        private void DisarmOrStructureOnly(Aoe[] aoes, Character caster, float share)
        {
            bool structures = _hitStructures.Value;
            foreach (Aoe aoe in aoes)
            {
                if (aoe == null) continue;
                if (!structures)
                {
                    Object.DestroyImmediate(aoe);
                    continue;
                }
                var hit = new HitData
                {
                    m_pushForce = 0f,
                    m_dodgeable = false,
                    m_blockable = false,
                    m_hitType = HitData.HitType.PlayerHit,
                    m_skill = Skills.SkillType.None,   // a set skill would make Aoe.OnHit apply a random skill factor
                };
                hit.m_damage.m_lightning = share;
                aoe.m_useAttackSettings = true;
                aoe.Setup(caster, Vector3.zero, -1f, hit, null, null);
                aoe.m_hitOwner = false;
                aoe.m_hitCharacters = false;   // Aoe.ShouldHit: rejects every Character, whatever collider found it
            }
        }

        private IEnumerator StrikeLater(Character caster, Vector3 point, Ring ring, float share)
        {
            yield return new WaitForSeconds(ring.Delay);
            if (caster != null) StrikeRing(caster, point, ring.Radius, share);
        }

        /// <summary>One share of lightning on every live foe whose body reaches into the ring (like Aoe's collider overlap).</summary>
        private void StrikeRing(Character caster, Vector3 point, float radius, float share)
        {
            if (share <= 0f) return;
            var damage = new HitData.DamageTypes { m_lightning = share };
            foreach (Character c in SpellTargets.FoesInRange(caster, point, radius + 2f))
            {
                Vector3 to = c.transform.position - point;
                to.y = 0f;
                if (to.magnitude > radius + c.GetRadius()) continue;
                HitData hit = SpellHits.Make(caster, c, Aett.Freyr, to, damage, _push.Value);
                hit.m_blockable = true;   // as the armed Aoes were (HitData copied by Aoe.Setup)
                SpellHits.Send(caster, c, hit);
            }
        }

        public override void Burst(BurstContext ctx)
        {
            Character target = SpellTargets.BurstTarget(ctx);
            if (target == null || ctx.Owner == null) return;

            float dmg = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (dmg <= 0f) return;

            Vector3 center = target.GetCenterPoint();
            SpellHits.Deal(ctx.Owner, target, Aett.Freyr, new HitData.DamageTypes { m_lightning = dmg }, 5f,
                center - ctx.Owner.transform.position);

            SpellFx.Play(center, Quaternion.identity, "fx_chainlightning_hit", "fx_lightningweapon_hit", "fx_lightningstaffprojectile_hit");
            SpellRunes.Proc(ctx, RuneId, target);
        }
    }
}
