using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>
    /// Frost Lance (Isa+Hagalaz bind-rune, T4, S): an ice spear along the crosshair that runs through up to two foes, hurting
    /// each and slowing it. Burst: a frost hit on the struck target.
    ///
    /// Hit-scan with a travelling look: the foes on the line are found when the key is pressed (the line stops at the first
    /// wall or rock), then each is struck as the lance's head reaches it, and a trail of rune bursts and ice effects marks
    /// the path for every peer. Every strike is a direct kit hit (<see cref="SpellHits.Deal"/>: foes only, PvP and tames
    /// respected). Vanilla frost damage brings its own Frost slow on the victim's owner; the lance adds a short slow of its
    /// own by hash (<see cref="ScaledStats"/>), so a frost-resistant foe is slowed too.
    /// </summary>
    internal sealed class FrostLanceSpell : HeimdallSpell
    {
        public override string RuneId => "FrostLance";

        internal const string SlowName = "Runic_SE_FrostLanceSlow";

        /// <summary>How far the lance's head travels per second.</summary>
        private const float HeadSpeed = 70f;

        private ConfigEntry<float> _range, _frost, _pierce, _second, _push, _slow, _slowSeconds, _width, _burstShare;
        private ConfigEntry<int> _maxFoes;

        public override void Init()
        {
            _range = RunicConfig.Synced(Section, "Max Range", 30f, "How far the lance flies, in metres (it stops at walls).");
            _frost = RunicConfig.Synced(Section, "Frost Damage", 34f, "Frost damage to the first foe before skill/class scaling.");
            _pierce = RunicConfig.Synced(Section, "Pierce Damage", 14f, "Pierce damage to the first foe before skill/class scaling.");
            _second = RunicConfig.Synced(Section, "Second Foe Share", 0.75f, "The second foe takes this share of the first foe's damage.");
            _maxFoes = RunicConfig.Synced(Section, "Foes Pierced", 2, "How many foes one lance runs through.");
            _push = RunicConfig.Synced(Section, "Push Force", 12f, "Knockback of each strike.");
            _width = RunicConfig.Synced(Section, "Width", 0.7f, "How far off the line (plus the foe's own size) a foe can be and still be hit, in metres.");
            _slow = RunicConfig.Synced(Section, "Slow", 0.4f, "Movement slow of a struck foe (0.4 = 40% slower), capped at 80%.");
            _slowSeconds = RunicConfig.Synced(Section, "Slow Seconds", 4f, "How long the slow lasts.");
            _burstShare = RunicConfig.Synced(Section, "Burst Frost Share", 0.25f, "Burst: frost damage = item power x this x skill/class.");

            RunicWords.Add("$runic_se_frostlanceslow", "Lance-Chilled");
            RunicWords.Add("$runic_se_frostlanceslow_tt", "An ice spear's cold slows every step.");

            RunicRegistry.AddItemStage("Heimdall FrostLance effects", ItemStage);
        }

        private float SlowSeconds => Mathf.Max(0.5f, _slowSeconds.Value);

        private void ItemStage()
        {
            SpellEffects.Ensure<ScaledStats>(SlowName, se =>
            {
                se.m_name = "$runic_se_frostlanceslow";
                se.m_tooltip = "$runic_se_frostlanceslow_tt";
                se.m_ttl = SlowSeconds;
                se.BaseDuration = SlowSeconds;
                se.MaxDuration = SlowSeconds * MaxCastPower;
                se.MaxMagnitude = 1f;
                se.BaseSpeed = -Mathf.Clamp(_slow.Value, 0f, 0.8f);
                SpellEffects.BorrowIcon(se, "Frost");
                SpellEffects.BorrowEffects(se, "Frost");
            });
        }

        private struct Pick
        {
            public Character Foe;
            public float Along;
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null || Plugin.Instance == null) return false;

            Vector3 origin = caster.GetEyePoint() + Vector3.down * 0.25f;
            Vector3 dir = ctx.AimPoint - origin;
            if (dir.sqrMagnitude < 0.01f) dir = ctx.AimDirection;
            dir = dir.normalized;

            // The lance stops at the first wall or rock.
            float range = Mathf.Max(2f, _range.Value);
            if (Physics.Raycast(origin, dir, out RaycastHit wall, range, SpellTargets.SolidMask)) range = wall.distance;

            var hits = new List<Pick>();
            float width = Mathf.Max(0.1f, _width.Value);
            foreach (Character c in Character.GetAllCharacters())
            {
                if (!SpellTargets.IsLiveFoe(caster, c)) continue;
                Vector3 to = c.GetCenterPoint() - origin;
                float along = Vector3.Dot(to, dir);
                if (along < 0f || along > range + c.GetRadius()) continue;
                if ((to - dir * along).magnitude > width + c.GetRadius()) continue;
                hits.Add(new Pick { Foe = c, Along = along });
            }
            hits.Sort((a, b) => a.Along.CompareTo(b.Along));
            int max = Mathf.Max(1, _maxFoes.Value);
            if (hits.Count > max) hits.RemoveRange(max, hits.Count - max);

            float power = SpellScaling.SpellPower(ctx);
            var damage = new HitData.DamageTypes { m_frost = Mathf.Max(0f, _frost.Value) * power, m_pierce = Mathf.Max(0f, _pierce.Value) * power };

            SpellFx.Play(origin + dir * 0.8f, Quaternion.LookRotation(dir), "fx_iceshard_launch", "sfx_icestaff_start");
            SpellRunes.CastGlyph(caster, RuneId, 0.7f, dir);
            Plugin.Instance.StartCoroutine(Fly(caster, origin, dir, range, hits, damage));
            return true;
        }

        private IEnumerator Fly(Player caster, Vector3 origin, Vector3 dir, float range, List<Pick> hits, HitData.DamageTypes first)
        {
            float travelled = 0f;
            float nextTrail = 0f;
            int next = 0;
            int hash = SpellEffects.Hash(SlowName);
            float share = 1f;
            while (travelled < range)
            {
                yield return null;
                if (caster == null || ZNetScene.instance == null) yield break;
                travelled = Mathf.Min(range, travelled + HeadSpeed * Time.deltaTime);

                // Strike every foe the head has reached.
                while (next < hits.Count && hits[next].Along <= travelled)
                {
                    Character c = hits[next].Foe;
                    if (c != null && !c.IsDead())
                    {
                        HitData.DamageTypes d = first;
                        d.m_frost *= share;
                        d.m_pierce *= share;
                        SpellHits.Deal(caster, c, Aett.Heimdall, d, _push.Value, dir);
                        SpellStatus.Apply(c, hash, SlowSeconds, 1f);
                        SpellFx.Play(c.GetCenterPoint(), Quaternion.identity, "fx_iceshard_hit", "vfx_ice_hit");
                        SpellRunes.Burst(c.GetCenterPoint(), RuneId, 0.7f);
                    }
                    share *= Mathf.Clamp01(_second.Value);
                    next++;
                }

                // A trail of runes and frost behind the head.
                while (nextTrail <= travelled)
                {
                    Vector3 p = origin + dir * nextTrail;
                    SpellRunes.Burst(p, RuneId, 0.4f);
                    if (((int)(nextTrail / 4f)) % 2 == 0) SpellFx.Play(p, Quaternion.LookRotation(dir), "vfx_ice_hit", "fx_iceshard_hit");
                    nextTrail += 4f;
                }
            }
            SpellFx.Play(origin + dir * range, Quaternion.identity, "fx_iceshard_hit", "vfx_ice_hit");
        }

        public override void Burst(BurstContext ctx)
        {
            if (!SpellTargets.IsLiveFoe(ctx.Owner, ctx.Target)) return;
            float frost = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (frost <= 0f) return;
            if (!SpellHits.Deal(ctx.Owner, ctx.Target, Aett.Heimdall, new HitData.DamageTypes { m_frost = frost })) return;
            SpellFx.Play(ctx.Target.GetCenterPoint(), "fx_iceshard_hit");
            SpellRunes.Proc(ctx, RuneId);
        }
    }
}
