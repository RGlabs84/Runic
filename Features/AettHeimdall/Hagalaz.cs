using BepInEx.Configuration;
using UnityEngine;
using System.Collections.Generic;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;
using Wub_Runic.Core.Vfx;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>
    /// Hagalaz, "Hailstorm" (T3, S): hail falls on the aimed ground for a few seconds. Each hailstone is a
    /// clone of the vanilla ice-shard staff projectile (staff_iceshard_projectile) fired straight down from
    /// above the area, carrying frost damage (vanilla frost damage brings the Frost slow on its own) and a
    /// small splash. Projectiles respect PvP on their own (Projectile.IsValidTarget), run their logic on the
    /// owner, and replicate through their ZNetView; the HitData comes from SpellHits.Make (m_skill = Heimdall gives the
    /// free hit XP). The clone is stripped of everything the donor spawns or drops on hit/expiry (YR FireKit.cs:112-121,
    /// Kenaz). Burst: a direct frost hit on the struck target.
    /// </summary>
    internal sealed class HagalazSpell : HeimdallSpell
    {
        public override string RuneId => "Hagalaz";

        internal const string DonorName = "staff_iceshard_projectile";
        internal const string HailName = "Runic_HagalazHail";

        private ConfigEntry<float> _frost, _pierce, _radius, _seconds, _splash, _burstShare;
        private ConfigEntry<int> _stones;

        public override void Init()
        {
            _frost = RunicConfig.Synced(Section, "Frost Damage Per Stone", 14f, "Frost damage of each hailstone before skill/class scaling.");
            _pierce = RunicConfig.Synced(Section, "Pierce Damage Per Stone", 4f, "Pierce damage of each hailstone before skill/class scaling.");
            _stones = RunicConfig.Synced(Section, "Hailstones", 16, "Hailstones per cast.");
            _radius = RunicConfig.Synced(Section, "Radius", 5f, "Radius of the hail area.");
            _seconds = RunicConfig.Synced(Section, "Seconds", 2.5f, "How long the hail lasts.");
            _splash = RunicConfig.Synced(Section, "Splash Radius", 1.2f, "Each hailstone's splash radius (Projectile.m_aoe).");
            _burstShare = RunicConfig.Synced(Section, "Burst Frost Share", 0.25f, "Burst: frost damage = item power × this × skill/class.");

            RunicWords.Add("$runic_spell_hagalaz", "Hailstorm");

            RunicRegistry.AddSceneStage("Heimdall Hagalaz hail", SceneStage);
        }

        private void SceneStage()
        {
            GameObject hail = PrefabCloner.CloneScenePrefab(DonorName, HailName);
            if (hail == null) return;
            PrefabCloner.RegisterInZNetScene(hail);

            Projectile proj = hail.GetComponent<Projectile>();
            if (proj == null)
            {
                Plugin.Log.LogError($"Runic: Feature Lost - Hagalaz. Donor '{DonorName}' has no Projectile component.");
                return;
            }
            proj.m_aoe = Mathf.Max(0f, _splash.Value);
            proj.m_hitOwner = false;
            proj.m_hitFriendly = false;
            // The donor raytests from the OWNER to the stone on its first frame; spawned 14 m up over the target,
            // that ray crosses trees/walls/terrain between caster and target and detonates the hail there.
            proj.m_doOwnerRaytest = false;
            proj.m_adrenaline = 0f;   // no adrenaline per hailstone
            if (proj.m_ttl < 3f) proj.m_ttl = 3f;

            // Strip the donor's spawn-on-hit/expiry payload (port of YR FireKit.cs:112-121 / KenazSpell; fields checked
            // against the 1.0.21 Projectile): Projectile.OnHit calls SpawnOnHit when m_spawnOnHit, m_spawnItem or
            // m_randomSpawnOnHit is set, FixedUpdate does on expiry with m_spawnOnTtl, and Setup copies the weapon item
            // into m_spawnItem with m_respawnItemOnHit (an item drop per hailstone). m_onlySpawnedProjectilesDealDamage
            // would zero the hail's own damage. Absolute values every pass, so nothing compounds.
            proj.m_statusEffect = "";
            proj.m_spawnOnHit = null;
            proj.m_spawnOnTtl = false;
            proj.m_respawnItemOnHit = false;
            proj.m_spawnItem = null;
            proj.m_onlySpawnedProjectilesDealDamage = false;
            proj.m_divideDamageBetweenProjectiles = false;
            proj.m_projectilesInheritHitData = false;
            if (proj.m_randomSpawnOnHit == null) proj.m_randomSpawnOnHit = new List<GameObject>();
            proj.m_randomSpawnOnHit.Clear();
            proj.m_spawnOnHitEffects = new EffectList();

            // Rune trail on every hailstone: public fields ride through Instantiate, so each peer's copy of the
            // networked stone builds its own trail (no-op on a headless server). Sparse and small: up to ~3 stones
            // are in the air at once and the rune material is additive.
            RuneTrail trail = hail.GetComponent<RuneTrail>() ?? hail.AddComponent<RuneTrail>();
            trail.RuneId = RuneId;
            trail.Size = 0.12f;
            trail.PerMetre = 3f;
        }

        public override bool Cast(SpellContext ctx)
        {
            GameObject prefab = PrefabCloner.Get(HailName);
            if (prefab == null) return false;

            float scale = SpellScaling.SpellPower(ctx);
            var damage = new HitData.DamageTypes
            {
                m_frost = Mathf.Max(0f, _frost.Value) * scale,
                m_pierce = Mathf.Max(0f, _pierce.Value) * scale
            };

            Vector3 ground = SpellTargets.GroundPoint(ctx.AimPoint, 1f);
            float radius = Mathf.Max(0.5f, _radius.Value);
            var go = new GameObject("Runic_HailDriver");
            HailDriver driver = go.AddComponent<HailDriver>();
            driver.Begin(ctx.Caster, prefab, ground, radius,
                Mathf.Clamp(_stones.Value, 1, 200), Mathf.Max(0.1f, _seconds.Value), damage);

            SpellFx.Play(ctx.AimPoint, "fx_fenring_frost_hand_aoestart");
            SpellRunes.CastGlyph(ctx.Caster, RuneId);
            SpellRunes.Ring(ground, RuneId, radius);
            return true;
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

    /// <summary>Local, non-networked timer on the caster's client that drops the hailstones over time.
    /// Only the projectiles it spawns are networked.</summary>
    internal sealed class HailDriver : MonoBehaviour
    {
        private const float DropHeight = 14f;
        private const float DropSpeed = 32f;

        private Player _caster;
        private GameObject _prefab;
        private Vector3 _center;
        private float _radius;
        private int _remaining;
        private float _interval;
        private float _timer;
        private HitData.DamageTypes _damage;
        private float _raisePerStone;

        public void Begin(Player caster, GameObject prefab, Vector3 center, float radius, int stones, float seconds, HitData.DamageTypes damage)
        {
            _caster = caster;
            _prefab = prefab;
            _center = center;
            _radius = radius;
            _remaining = stones;
            _interval = seconds / stones;
            _timer = 0f;
            _damage = damage;
            _raisePerStone = 1f / stones;   // the whole storm is worth about one hit's XP
        }

        private void Update()
        {
            if (_caster == null || _caster.IsDead() || _prefab == null || _remaining <= 0)
            {
                Destroy(gameObject);
                return;
            }
            _timer -= Time.deltaTime;
            while (_timer <= 0f && _remaining > 0)
            {
                _remaining--;
                _timer += _interval;
                DropOne();
            }
        }

        private void DropOne()
        {
            try
            {
                Vector2 r = Random.insideUnitCircle * _radius;
                Vector3 ground = _center + new Vector3(r.x, 0f, r.y);
                // Start under any roof/cave ceiling so the stone is not spent on it (HasRoof casts up from 0.5 m).
                float height = DropHeight;
                if (SpellTargets.HasRoof(ground, DropHeight, out Vector3 roof))
                    height = Mathf.Max(1.5f, roof.y - (ground.y + 0.5f) - 0.3f);
                Vector3 start = ground + Vector3.up * height + new Vector3(Random.Range(-0.5f, 0.5f), 0f, Random.Range(-0.5f, 0.5f));
                Vector3 vel = (ground - start).normalized * DropSpeed;

                GameObject stone = Instantiate(_prefab, start, Quaternion.LookRotation(vel));
                IProjectile proj = stone.GetComponent<IProjectile>();
                if (proj == null) return;

                // Kit HitData (aett skill, hit type, attacker); a projectile can be blocked and dodged.
                HitData hit = SpellHits.Make(_caster, null, Aett.Heimdall, vel, _damage);
                hit.m_blockable = true;
                hit.m_dodgeable = true;
                hit.m_skillRaiseAmount = _raisePerStone;
                proj.Setup(_caster, vel, -1f, hit, null, null);
            }
            catch (System.Exception ex)
            {
                Plugin.Log.LogWarning($"Runic: Hagalaz hailstone failed. Reason: {ex.Message}");
                _remaining = 0;
            }
        }
    }
}
