using System.Collections;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Bramble Blight (Thurisaz+Fehu bind-rune, T3, S): a patch of thorns at the aimed point. For a few seconds every foe
    /// standing in it takes poison damage each second and is slowed. Burst: poison on the struck target.
    ///
    /// POISON: the damage is plain typed <c>m_poison</c> damage through <see cref="SpellHits"/>, so vanilla's own
    /// Character.RPC_Damage turns it into the Poison status effect on the VICTIM's owner (AddPoisonDamage); nothing custom,
    /// and the PvP / tame / neutral rules are the kit's (IsLiveFoe).
    /// SLOW: a short <see cref="ScaledStats"/> (speed delta) re-applied every second by hash, so it reaches the victim's
    /// owner and lapses on its own a moment after the foe leaves the patch.
    /// SEEN BY EVERYONE: the patch is timed on the caster's client (like Ingwaz's seed), but every visual is a networked
    /// vanilla effect (<see cref="SpellFx.Play"/>) or a Core rune effect broadcast to every peer; nothing here is local-only.
    /// </summary>
    internal sealed class BrambleBlightSpell : FreyrSpellBase
    {
        public const string SlowName = "Runic_SE_BrambleSlow";

        /// <summary>Seconds between patch ticks.</summary>
        private const float Tick = 1f;

        private static readonly Color Thorn = new Color(0.45f, 0.82f, 0.22f);

        private ConfigEntry<float> _range;
        private ConfigEntry<float> _radius;
        private ConfigEntry<float> _duration;
        private ConfigEntry<float> _poison;
        private ConfigEntry<float> _slow;
        private ConfigEntry<float> _burstShare;

        public override string RuneId => "BrambleBlight";

        protected override void Bind()
        {
            _range = Cfg("Max Range", 30f, "Farthest point the patch can be planted, in metres.");
            _radius = Cfg("Radius", 3.5f, "Radius of the thorn patch in metres.");
            _duration = Cfg("Duration", 6f, "Seconds the patch lasts.");
            _poison = Cfg("Poison Damage", 60f, "Total poison damage a foe takes if it stays in the patch for its whole duration, before skill and Mage scaling.");
            _slow = Cfg("Slow", 0.35f, "Movement slow inside the patch (0.35 = 35% slower), capped at 80%.");
            _burstShare = Cfg("Burst Poison Share", 0.25f, "Burst poison damage as a share of the inscribed item's power.");

            RunicWords.Add(Tok + "_notarget", "The thorns will not take root here.");
            RunicWords.Add(Tok + "_slow", "Bramble-Snared");
            RunicWords.Add(Tok + "_slow_tip", "Thorns tangle your feet.");
        }

        public override void ItemStage()
        {
            SpellEffects.Ensure<ScaledStats>(SlowName, se =>
            {
                float seconds = Tick + 1.5f;
                se.m_name = Tok + "_slow";
                se.m_tooltip = Tok + "_slow_tip";
                se.m_ttl = seconds;
                se.BaseDuration = seconds;
                se.MaxDuration = seconds;     // a patch tick always sends this
                se.MaxMagnitude = 1f;         // the slow is fixed; the receiver ignores a bigger one
                se.BaseSpeed = -Mathf.Clamp(_slow.Value, 0f, 0.8f);
                SpellEffects.BorrowIcon(se, "Poison", "Slimed", "Frost");
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null || Plugin.Instance == null) return false;

            Vector3 eye = caster.GetEyePoint();
            Vector3 point = ctx.AimPoint;
            float range = Mathf.Max(2f, _range.Value);
            if ((point - eye).sqrMagnitude > range * range)
                point = eye + ctx.AimDirection.normalized * range;
            point = SpellTargets.GroundPoint(point);

            float radius = Mathf.Max(1f, _radius.Value);
            int ticks = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(1f, _duration.Value) / Tick));
            float perTick = Mathf.Max(0f, _poison.Value) * SpellScaling.SpellPower(ctx) / ticks;

            SpellFx.PlayTinted(point, SpellFx.RandomYaw(), Thorn, 4f, 0.8f, "fx_gdking_rootspawn", "vfx_greydwarf_root_destroyed");
            SpellFx.Play(point, Quaternion.identity, "sfx_staff_elder_root_swing", "sfx_weapons_nature_root");
            SpellRunes.CastGlyph(caster, RuneId, 0.8f, ctx.AimDirection);
            SpellRunes.Ring(point, RuneId, radius);

            Plugin.Instance.StartCoroutine(Patch(caster, point, radius, ticks, perTick));
            return true;
        }

        private IEnumerator Patch(Player caster, Vector3 point, float radius, int ticks, float poisonPerTick)
        {
            int hash = SpellEffects.Hash(SlowName);
            for (int i = 0; i < ticks; i++)
            {
                yield return new WaitForSeconds(Tick);
                if (caster == null || ZNetScene.instance == null) yield break;

                // A thorn bursting up somewhere in the patch, for every peer.
                Vector2 r = Random.insideUnitCircle * radius * 0.8f;
                Vector3 at = point + new Vector3(r.x, 0f, r.y);
                SpellFx.PlayTinted(at, SpellFx.RandomYaw(), Thorn, 3f, 0.8f, "fx_greenroots_projectile_hit", "fx_gdking_rootspawn");
                if (i % 2 == 1) SpellRunes.Ring(point, RuneId, radius);

                foreach (Character c in SpellTargets.FoesInRange(caster, point, radius + 2f))
                {
                    Vector3 to = c.transform.position - point;
                    to.y = 0f;
                    if (to.magnitude > radius + c.GetRadius()) continue;
                    if (poisonPerTick > 0f)
                        SpellHits.Deal(caster, c, Aett.Freyr, new HitData.DamageTypes { m_poison = poisonPerTick }, 0f, to);
                    SpellStatus.Apply(c, hash, Tick + 1.5f, 1f);
                }
            }
        }

        public override void Burst(BurstContext ctx)
        {
            Character target = SpellTargets.BurstTarget(ctx);
            if (target == null || ctx.Owner == null) return;
            float dmg = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (dmg <= 0f) return;

            Vector3 center = target.GetCenterPoint();
            if (!SpellHits.Deal(ctx.Owner, target, Aett.Freyr, new HitData.DamageTypes { m_poison = dmg }, 0f, center - ctx.Owner.transform.position)) return;
            SpellFx.Play(center, Quaternion.identity, "vfx_poisonarrow_hit", "vfx_Poison");
            SpellRunes.Proc(ctx, RuneId, target);
        }
    }
}
