using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Wunjo, "Joy" (T7, L, Freyr's ultimate): cleanse every player in range of harmful effects, then a big
    /// buff (damage, health and stamina regeneration, a little speed). Burst: cleanse yourself.
    ///
    /// CLEANSE (DESIGN.md §8 "nothing to reuse", §9.5): SEMan.RemoveStatusEffect only works on the owner and
    /// vanilla has no remove RPC. The local player is cleansed directly. A client can't reach another client, so for
    /// remote allies the caster asks the SERVER (<see cref="RequestName"/>, Core RunicRpc, FEATURES.md "Authority API"
    /// - "Message to ONE other player"): the server checks the request against the CONNECTION's identity (the sender's
    /// character is alive, knows Wunjo, is not over the rate limit, and each target is a player character ZDO within
    /// Wunjo's radius of the sender), then sends <see cref="CleansedName"/> to each target's owner, whose own client
    /// cleanses itself. Replaces the old routed RPC (forgeable sender, client-to-client relay, a Game.Start
    /// re-registration). Registered once from Init.
    ///
    /// "Harmful" is the synced list below: vanilla hit/area debuffs. Cold and Freezing are left out on purpose
    /// (the environment re-adds them every tick).
    /// </summary>
    internal sealed class WunjoSpell : FreyrSpellBase
    {
        public const string EffectName = "Runic_SE_Wunjo";
        public const string RequestName = "Runic_AettFreyr_WunjoCleanse";
        public const string CleansedName = "Runic_AettFreyr_WunjoCleansed";

        private const string DefaultCleanse = "Burning,Frost,Lightning,Poison,Spirit,Smoked,Tared,Wet,Harpooned,Immobilized,Slimed";

        /// <summary>Most targets one request may name (a full vanilla server is 10 players).</summary>
        private const int MaxTargets = 16;
        /// <summary>Metres of slack on the server's range check (character ZDO positions lag the live transforms).</summary>
        private const float RangeSlack = 8f;

        private static ConfigEntry<string> _cleanseList;
        private static string _parsedFrom;
        private static readonly List<int> CleanseHashes = new List<int>();
        private static bool _rpcRegistered;
        private static readonly int PlayerPrefab = "Player".GetStableHashCode();

        private ScaledStats _se;

        private ConfigEntry<float> _radius;
        private ConfigEntry<float> _duration;
        private ConfigEntry<float> _damage;
        private ConfigEntry<float> _healthRegen;
        private ConfigEntry<float> _staminaRegen;
        private ConfigEntry<float> _speed;

        public override string RuneId => "Wunjo";

        protected override void Bind()
        {
            _radius = Cfg("Radius", 20f, "Players within this many metres are cleansed and receive Joy (Paladin set: x1.5).");
            _duration = Cfg("Duration", 60f, "Seconds Joy's buff lasts.");
            _damage = Cfg("Damage Bonus", 0.15f, "Damage bonus, 0.15 = +15%, before skill and Mage scaling.");
            _healthRegen = Cfg("Health Regen Bonus", 1f, "Extra health regeneration, 1 = +100%, before scaling.");
            _staminaRegen = Cfg("Stamina Regen Bonus", 1f, "Extra stamina regeneration, 1 = +100%, before scaling.");
            _speed = Cfg("Move Speed Bonus", 0.05f, "Movement speed bonus, before scaling.");
            _cleanseList = Cfg("Cleansed Effects", DefaultCleanse,
                "Comma-separated status effect names (the effect's .name) that Joy removes. Unknown names are ignored.");

            RunicWords.Add(Tok + "_se", "Joy");
            RunicWords.Add(Tok + "_se_tip", "Wunjo's joy: harm washed away, strength and breath renewed.");
            RunicWords.Add(Tok + "_cleansed", "Joy washes your afflictions away.");

            if (!_rpcRegistered)
            {
                _rpcRegistered = true;
                RunicRpc.RegisterToServer(RequestName, OnCleanseRequest);
                RunicRpc.RegisterToClient(CleansedName, OnCleansed);
            }
        }

        public override void ItemStage()
        {
            _se = SpellEffects.Ensure<ScaledStats>(EffectName, se =>
            {
                se.m_name = Tok + "_se";
                se.m_tooltip = Tok + "_se_tip";
                se.m_ttl = Mathf.Max(1f, _duration.Value);
                se.BaseDamageDealt = _damage.Value;
                se.BaseHealthRegenBonus = Mathf.Max(0f, _healthRegen.Value);
                se.BaseStaminaRegenBonus = Mathf.Max(0f, _staminaRegen.Value);
                se.BaseSpeed = _speed.Value;
                se.MaxMagnitude = 3f;
                SpellEffects.BorrowIcon(se, "MeadTasty", "MeadStrength", "Honey");
            });
        }

        public override void SceneStage()
        {
            if (_se != null) _se.m_startEffects = SpellEffects.NetworkedEffects("vfx_Potion_eitr_minor", "vfx_Potion_health_medium");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null) return false;

            float power = SpellScaling.SpellPower(ctx);
            int hash = SpellEffects.Hash(EffectName);
            float radius = SpellScaling.AllyRadius(caster, _radius.Value);
            float duration = Mathf.Max(1f, _duration.Value);
            var remote = new List<ZDOID>();
            foreach (Player p in SpellTargets.AlliesInRange(caster, caster.transform.position, radius))
            {
                if (p == Player.m_localPlayer) CleanseLocal();
                else if (remote.Count < MaxTargets && !p.GetZDOID().IsNone()) remote.Add(p.GetZDOID());
                SpellStatus.ApplyBaseDuration(p, hash, power);
                SpellRunes.Aura(p, RuneId, duration);   // RuneFx caps an aura at 30 s; Joy itself lasts longer
            }
            RequestRemoteCleanse(remote);

            SpellRunes.CastGlyph(caster, RuneId, 1.1f, ctx.AimDirection);
            SpellRunes.Ring(caster.transform.position, RuneId, radius);

            SpellFx.Play(caster.transform.position, Quaternion.identity, "vfx_HealthUpgrade", "vfx_offering");
            SpellFx.Play(caster.transform.position, Quaternion.identity, "fx_guardstone_activate", "vfx_odin_despawn");
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            if (!(ctx.Owner is Player owner) || owner != Player.m_localPlayer) return;
            CleanseLocal();
            SpellRunes.Proc(ctx, RuneId, ctx.FromArmor ? owner : null);
        }

        // ---- cleanse: caster -> server -> each target's owner ---------------------------------------------------

        private static void RequestRemoteCleanse(List<ZDOID> targets)
        {
            if (targets.Count == 0) return;
            var pkg = new ZPackage();
            pkg.Write(targets.Count);
            foreach (ZDOID id in targets) pkg.Write(id);
            if (!RunicRpc.SendToServer(RequestName, pkg))
                RunicConfig.LogDebug("Runic Freyr: Wunjo cleanse request not sent (no server connection).");
        }

        /// <summary>SERVER: validate the caster's request, then forward one cleanse to each target's owner.</summary>
        private void OnCleanseRequest(RunicSender who, ZPackage pkg)
        {
            try
            {
                // Tied to a real cast: the server must have approved a Wunjo cast from this player in the last few
                // seconds, and each approval authorises one cleanse fan-out (RunicAuthority.ServerConsumeRecentCast).
                if (who == null || !RunicAuthority.ServerConsumeRecentCast(who.Uid, RuneId, CastWindowSeconds)) return;
                if (!who.TryGetPosition(out Vector3 from)) return;
                ZDO character = who.Character;
                if (character != null && character.IsValid() && character.GetBool(ZDOVars.s_dead)) return;
                if (RunicAuthority.IsServerReady && !RunicAuthority.ServerIsLearned(who.Uid, RuneId)) return;

                int count = pkg.ReadInt();
                if (count <= 0 || count > MaxTargets || ZDOMan.instance == null) return;

                // The radius the sender could have used: the synced config x their Paladin bonus (worn, from their ZDO).
                float radius = Mathf.Max(0f, _radius.Value)
                               * (ClassBonuses.WornFromZdo(character) == RunicClass.Paladin ? 1.5f : 1f) + RangeSlack;
                float r2 = radius * radius;
                var sent = new HashSet<long>();
                for (int i = 0; i < count; i++)
                {
                    ZDOID id = pkg.ReadZDOID();
                    if (id.IsNone() || id == who.CharacterId) continue;
                    ZDO target = ZDOMan.instance.GetZDO(id);
                    if (target == null || !target.IsValid() || target.GetPrefab() != PlayerPrefab) continue;
                    if ((target.GetPosition() - from).sqrMagnitude > r2) continue;
                    long owner = target.GetOwner();
                    if (owner == 0L || !sent.Add(owner)) continue;
                    var reply = new ZPackage();
                    reply.Write(id);
                    RunicRpc.SendToClient(owner, CleansedName, reply);
                }
            }
            catch (Exception ex)
            {
                RunicConfig.LogDebug("Runic Freyr: malformed Wunjo cleanse request dropped: " + ex.Message);
            }
        }

        /// <summary>How long after the server approves a Wunjo cast its cleanse request is still accepted.</summary>
        private const float CastWindowSeconds = 5f;

        /// <summary>The target's client: cleanse only if the server named OUR character.</summary>
        private static void OnCleansed(ZPackage pkg)
        {
            try
            {
                ZDOID id = pkg.ReadZDOID();
                Player me = Player.m_localPlayer;
                if (me != null && me.GetZDOID() == id) CleanseLocal();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Runic: Wunjo cleanse failed on this client. Reason: " + ex.Message);
            }
        }

        private static void CleanseLocal()
        {
            Player me = Player.m_localPlayer;
            if (me == null || me.IsDead()) return;
            SEMan seman = me.GetSEMan();
            if (seman == null) return;

            bool any = false;
            foreach (int hash in ParsedHashes())
                if (seman.RemoveStatusEffect(hash, quiet: true)) any = true;

            if (any)
            {
                // Its own TopLeft notice on the cleansed player's machine (FEATURES.md Freyr migration note), so it never
                // overwrites the centre slot the caster's or target's own actions use.
                me.Message(MessageHud.MessageType.TopLeft, "$runic_freyr_wunjo_cleansed");
                SpellFx.Play(me.GetCenterPoint(), Quaternion.identity, "fx_DvergerMage_Support_hit", "vfx_HealthUpgrade");
            }
        }

        private static List<int> ParsedHashes()
        {
            string raw = _cleanseList != null ? _cleanseList.Value : DefaultCleanse;
            if (raw == _parsedFrom) return CleanseHashes;
            _parsedFrom = raw;
            CleanseHashes.Clear();
            foreach (string part in (raw ?? "").Split(','))
            {
                string n = part.Trim();
                if (n.Length > 0) CleanseHashes.Add(n.GetStableHashCode());
            }
            return CleanseHashes;
        }
    }
}
