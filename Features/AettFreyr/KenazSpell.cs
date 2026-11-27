using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;
using Wub_Runic.Core.Vfx;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Kenaz, "Torch" (T2, S): a fire bolt toward the crosshair. Fire damage becomes vanilla Burning on the
    /// victim's owner (Character.RPC_Damage -> AddFireDamage), so "that burns" needs no custom effect.
    /// Burst: a fire hit (and so Burning) on the struck target.
    ///
    /// The bolt is a clone of the Staff of Embers' <c>staff_fireball_projectile</c> (YR FireKit.cs:76-140
    /// pattern), registered in ZNetScene so every peer can instantiate it. Projectile.Setup overwrites damage,
    /// push and status hash from the HitData (DESIGN.md §9.7); m_skill = Freyr's aett gives a little skill
    /// XP per hit (Projectile.OnHit -> RaiseSkill). Projectiles respect PvP themselves (IsValidTarget with
    /// m_hitFriendly false, then the victim's own PvP check in RPC_Damage). The bolt's HitData is the kit's
    /// <see cref="SpellHits.Make"/> with blockable/dodgeable and the XP amount set (FEATURES.md "Spell kit": projectiles
    /// reuse it); the burst is a direct <see cref="SpellHits.Deal"/>, which refuses anything but a live foe.
    /// </summary>
    internal sealed class KenazSpell : FreyrSpellBase
    {
        public const string BoltPrefab = "Runic_Kenaz_Bolt";
        private const string Donor = "staff_fireball_projectile";
        private const string FallbackDonor = "Imp_fireball_projectile";

        private ConfigEntry<float> _damage;
        private ConfigEntry<float> _speed;
        private ConfigEntry<float> _gravity;
        private ConfigEntry<float> _aoe;
        private ConfigEntry<float> _push;
        private ConfigEntry<float> _xpPerHit;
        private ConfigEntry<float> _burstShare;
        private bool _missingWarned;

        public override string RuneId => "Kenaz";

        protected override void Bind()
        {
            _damage = Cfg("Fire Damage", 45f, "Fire damage of the bolt (applied as vanilla Burning), before skill and Mage scaling.");
            _speed = Cfg("Speed", 35f, "Bolt speed in metres per second.");
            _gravity = Cfg("Gravity", 1.5f, "Downward pull on the bolt. 0 = a perfectly straight shot.");
            _aoe = Cfg("Splash Radius", 1.5f, "Radius of the bolt's splash on impact. 0 = single target.");
            _push = Cfg("Push Force", 10f, "Knockback of the bolt.");
            _xpPerHit = Cfg("Skill XP Per Hit", 0.5f, "Freyr's Aett experience the caster gains each time the bolt hits a creature.");
            _burstShare = Cfg("Burst Share", 0.3f, "Burst fire damage as a share of the inscribed item's power.");
            RunicWords.Add(Tok + "_nobolt", "The torch will not kindle.");
        }

        public override void SceneStage()
        {
            GameObject clone = PrefabCloner.Get(BoltPrefab);
            if (clone == null)
            {
                string donor = ZNetScene.instance.GetPrefab(Donor) != null ? Donor : FallbackDonor;
                clone = PrefabCloner.CloneScenePrefab(donor, BoltPrefab);
                if (clone == null) return;

                // Creation-time edits (once). Embers' cinders can set buildings alight; a spammable S spell
                // should not, so the CinderSpawner goes.
                foreach (CinderSpawner cinder in clone.GetComponentsInChildren<CinderSpawner>(true))
                    Object.DestroyImmediate(cinder);
            }

            Projectile projectile = clone.GetComponent<Projectile>();
            if (projectile == null)
            {
                Plugin.Log.LogError($"Runic: '{BoltPrefab}' has no Projectile component; Kenaz is disabled.");
                return;
            }

            // Re-applied every pass (config can change with the server's values). Absolute values, so no
            // compounding across passes.
            projectile.m_aoe = Mathf.Max(0f, _aoe.Value);
            projectile.m_gravity = Mathf.Max(0f, _gravity.Value);
            projectile.m_hitOwner = false;
            projectile.m_hitFriendly = false;
            projectile.m_statusEffect = "";
            projectile.m_spawnOnHit = null;
            projectile.m_spawnOnTtl = false;
            projectile.m_respawnItemOnHit = false;
            projectile.m_onlySpawnedProjectilesDealDamage = false;
            if (projectile.m_randomSpawnOnHit == null) projectile.m_randomSpawnOnHit = new List<GameObject>();
            projectile.m_randomSpawnOnHit.Clear();
            projectile.m_ttl = Mathf.Clamp(60f / Mathf.Max(5f, _speed.Value), 1.5f, 6f);

            // Gold rune trail. Public fields copy through Instantiate, so every peer's bolt builds its own
            // particles in RuneTrail.Start (nothing networked; headless peers skip it).
            RuneTrail trail = clone.GetComponent<RuneTrail>();
            if (trail == null) trail = clone.AddComponent<RuneTrail>();
            trail.RuneId = RuneId;
            trail.Size = 0.16f;
            trail.PerMetre = 8f;

            PrefabCloner.RegisterInZNetScene(clone);
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null) return false;

            GameObject prefab = PrefabCloner.Get(BoltPrefab);
            if (prefab == null)
            {
                if (!_missingWarned) Plugin.Log.LogWarning($"Runic: '{BoltPrefab}' was never built; Kenaz cannot fire this session.");
                _missingWarned = true;
                SpellMessages.Tell(caster, Tok + "_nobolt");
                return false;
            }

            Vector3 dir = ctx.AimDirection.sqrMagnitude > 0.001f ? ctx.AimDirection.normalized : caster.transform.forward;
            Vector3 origin = caster.GetEyePoint() + Vector3.down * 0.25f + dir * 0.8f;
            Vector3 toAim = ctx.AimPoint - origin;
            if (toAim.sqrMagnitude > 1f) dir = toAim.normalized;
            Vector3 velocity = dir * Mathf.Max(5f, _speed.Value);

            GameObject go = Object.Instantiate(prefab, origin, Quaternion.LookRotation(dir));
            IProjectile proj = go.GetComponent<IProjectile>();
            if (proj == null)
            {
                ZNetScene.instance.Destroy(go);
                return false;
            }

            var damage = new HitData.DamageTypes { m_fire = Mathf.Max(0f, _damage.Value) * SpellScaling.SpellPower(ctx) };
            HitData hit = SpellHits.Make(caster, null, Aett.Freyr, dir, damage, _push.Value);
            hit.m_dodgeable = true;
            hit.m_blockable = true;
            hit.m_skillRaiseAmount = Mathf.Max(0f, _xpPerHit.Value);
            proj.Setup(caster, velocity, -1f, hit, null, null);

            SpellFx.Play(origin, Quaternion.LookRotation(dir), "sfx_imp_fireball_launch", "sfx_GoblinShaman_fireball_launch");
            SpellRunes.CastGlyph(caster, RuneId, 0.7f, dir);
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            Character target = SpellTargets.BurstTarget(ctx);
            if (target == null || ctx.Owner == null) return;

            float dmg = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (dmg <= 0f) return;

            Vector3 center = target.GetCenterPoint();
            SpellHits.Deal(ctx.Owner, target, Aett.Freyr, new HitData.DamageTypes { m_fire = dmg }, 0f,
                center - ctx.Owner.transform.position);

            SpellFx.Play(center, Quaternion.identity, "vfx_FireballHit", "fx_fireball_staff_explosion");
            SpellRunes.Proc(ctx, RuneId, target);
        }
    }
}
