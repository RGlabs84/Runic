using System;
using System.Globalization;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;

namespace Wub_Runic.Features.Casting
{
    /// <summary>
    /// Slot i (or a rune id from the book, 0.2.0) -> equipped spellbook -> loadout rune -> local pre-checks -> aim -> RunicAuthority.RequestCast ->
    /// (server approves: it starts the cooldown and later grants the cast XP) -> ISpell.Cast with the SERVER's
    /// skill factor -> VoidCast if the spell declined. DESIGN.md §7b, FEATURES.md "Authority API".
    /// The local checks only give instant feedback from the mirror; the server decides. Runs on the caster's own
    /// client; spells are responsible for their own networked effects.
    /// </summary>
    internal static class CastPipeline
    {
        private static readonly RaycastHit[] Hits = new RaycastHit[32];
        private static int _rayMask;

        /// <summary>Requests are answered exactly once (timeout ~6 s), but Core drops pending ones when the world
        /// is left without answering; the stamp/owner below keep a lost reply from blocking input forever.</summary>
        private const float InFlightGiveUp = 10f;
        private static int _inFlightToken;
        private static float _inFlightSince = -1f;
        private static Player _inFlightFor;

        /// <summary>Solid world + characters (vanilla Attack's mask without piece_nonsolid).</summary>
        private static int RayMask
        {
            get
            {
                if (_rayMask == 0)
                    _rayMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain", "vehicle",
                        "character", "character_net", "character_ghost", "hitbox", "character_noenv");
                return _rayMask;
            }
        }

        /// <summary>True while a cast request is waiting for the server: spell keys are ignored (no double-send).</summary>
        internal static bool RequestInFlight
        {
            get
            {
                if (_inFlightSince < 0f) return false;
                if (_inFlightFor == Player.m_localPlayer && Time.realtimeSinceStartup - _inFlightSince < InFlightGiveUp) return true;
                _inFlightSince = -1f; // reply lost (world left, player changed): stop blocking
                _inFlightFor = null;
                return false;
            }
        }

        /// <summary>Spell key: the rune in loadout slot <paramref name="slot"/>. Returns true if a cast request was sent
        /// to the server.</summary>
        internal static bool TryCast(Player player, int slot)
        {
            if (player == null || slot < 0 || slot >= ItemRunes.LoadoutSlots || RequestInFlight) return false;
            if (!Alive(player)) return false;

            ItemDrop.ItemData book = ItemRunes.EquippedSpellbook(player);
            if (book == null)
                return Fail(player, "$runic_msg_no_book");

            string runeId = ItemRunes.GetLoadout(book)[slot];
            RuneDef rune = RuneCatalog.Get(runeId);
            if (rune == null)
                return Fail(player, "$runic_msg_empty_slot " + (slot + 1));

            return Cast(player, rune, slot);
        }

        /// <summary>0.2.0 (DESIGN.md §2b): cast a rune by id, the spellbook's right-click. Same checks, aim and server
        /// request as a slot key; the rune does not have to be in a slot (the server does not require it). Returns true
        /// if a cast request was sent.</summary>
        internal static bool TryCastRune(Player player, string runeId)
        {
            if (player == null || string.IsNullOrEmpty(runeId) || RequestInFlight) return false;
            if (!Alive(player)) return false;

            if (ItemRunes.EquippedSpellbook(player) == null)
                return Fail(player, "$runic_msg_no_book");

            RuneDef rune = RuneCatalog.Get(runeId);
            if (rune == null || !RuneCatalog.Available(rune))
                return false;

            return Cast(player, rune, -1);
        }

        private static bool Alive(Player player)
            => !(player.IsDead() || player.IsTeleporting() || player.InCutscene() || player.InIntro());

        /// <summary>The shared part: local pre-checks -> aim -> server request. <paramref name="slot"/> is -1 for a
        /// cast by rune id (only used for the debug line).</summary>
        private static bool Cast(Player player, RuneDef rune, int slot)
        {
            // Until the server's first push the mirror is empty: every check below would lie.
            if (!RunicAuthority.HasState)
                return Fail(player, "$runic_refuse_" + RefuseReason.NotReady);

            if (!PlayerRunes.IsLearned(player, rune.Id))
                return Fail(player, rune.NameToken + ": $runic_msg_not_learned");

            if (!AettSkills.CanUse(player, rune))
                return Fail(player, SkillLowText(rune));

            if (!SpellCooldowns.IsReady(rune.Id))
                return Fail(player, CooldownText(rune, SpellCooldowns.Get(rune.Id)));

            if (SpellRegistry.Get(rune.Id) == null)
                return Fail(player, rune.NameToken + " $runic_msg_no_spell");

            if (!CanCastNow(player))
                return Fail(player, "$runic_msg_cannot_cast");

            // Aim is captured at the key press; the spell runs one round trip later.
            SpellContext ctx = BuildContext(player, rune);

            int token = ++_inFlightToken;
            _inFlightSince = Time.realtimeSinceStartup;
            _inFlightFor = player;
            RunicAuthority.RequestCast(rune.Id, verdict => OnVerdict(token, player, rune, slot, ctx, verdict));
            return true;
        }

        private static void OnVerdict(int token, Player player, RuneDef rune, int slot, SpellContext ctx, CastVerdict verdict)
        {
            if (token == _inFlightToken)
            {
                _inFlightSince = -1f;
                _inFlightFor = null;
            }
            if (verdict == null) return;

            // Gone (logout, character switch) or dead since the key press.
            bool casterHere = player != null && player == Player.m_localPlayer && !player.IsDead();
            if (!verdict.Approved)
            {
                if (casterHere) Fail(player, RefusalText(rune, verdict));
                RunicConfig.LogDebug($"Runic: cast {rune.Id} refused: {verdict.Reason}.");
                return;
            }
            if (!casterHere)
            {
                RunicAuthority.VoidCast(verdict.Seq);
                return;
            }

            ISpell spell = SpellRegistry.Get(rune.Id);
            if (spell == null || !CanCastNow(player))
            {
                RunicAuthority.VoidCast(verdict.Seq);
                Fail(player, "$runic_msg_cannot_cast");
                return;
            }

            ctx.SkillFactor = verdict.SkillFactor; // the SERVER's factor
            RefreshAim(player, ctx);

            bool fired;
            try
            {
                fired = spell.Cast(ctx);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Runic: spell {rune.Id} threw while casting: {ex}");
                RunicAuthority.VoidCast(verdict.Seq);
                Fail(player, rune.NameToken + " $runic_msg_fizzled");
                return;
            }

            if (!fired)
            {
                RunicAuthority.VoidCast(verdict.Seq);
                RunicConfig.LogDebug($"Runic: {rune.Id} did not fire (spell declined); cooldown voided.");
                return;
            }
            RunicConfig.LogDebug($"Runic: cast {rune.Id} ({(slot >= 0 ? "slot " + (slot + 1) : "from the book")}), server cooldown {verdict.Cooldown:0.#}s.");
        }

        private static string RefusalText(RuneDef rune, CastVerdict verdict)
        {
            string reason = string.IsNullOrEmpty(verdict.Reason) ? RefuseReason.Timeout : verdict.Reason;
            if (reason == RefuseReason.Cooldown && verdict.Cooldown > 0f) return CooldownText(rune, verdict.Cooldown);
            if (reason == RefuseReason.SkillLow) return SkillLowText(rune);
            return rune.NameToken + ": $runic_refuse_" + reason;
        }

        private static string SkillLowText(RuneDef rune)
            => rune.NameToken + " $runic_msg_skill_low " + RunicIds.SkillToken(rune.Aett) + " " + AettSkills.RequiredLevel(rune.Tier);

        private static string CooldownText(RuneDef rune, float seconds)
            => rune.NameToken + " $runic_msg_cooldown " + FormatSeconds(seconds);

        /// <summary>States where a cast makes no sense: riding/sitting/steering, swimming, build mode,
        /// sleeping, staggered.</summary>
        private static bool CanCastNow(Player player)
        {
            if (player.IsAttached() || player.IsSitting()) return false;
            if (player.IsSwimming()) return false;
            if (player.InPlaceMode()) return false;
            if (player.IsSleeping()) return false;
            if (player.IsStaggering()) return false;
            return true;
        }

        private static bool Fail(Player player, string message)
        {
            player.Message(MessageHud.MessageType.Center, message);
            return false;
        }

        private static string FormatSeconds(float seconds)
        {
            int s = Mathf.CeilToInt(seconds);
            if (s >= 60) return (s / 60).ToString(CultureInfo.InvariantCulture) + "m " + (s % 60).ToString("00", CultureInfo.InvariantCulture) + "s";
            return s.ToString(CultureInfo.InvariantCulture) + "s";
        }

        internal static SpellContext BuildContext(Player player, RuneDef rune)
        {
            Aim(player, out Vector3 point, out Vector3 direction, out Character target);
            return new SpellContext
            {
                Caster = player,
                Rune = rune,
                AimPoint = point,
                AimDirection = direction,
                AimTarget = target,
                SkillFactor = 0f, // set from the server's verdict
            };
        }

        /// <summary>At the server's reply: keep the aimed point, re-derive the direction from where the eye is now,
        /// and drop a target that was destroyed during the round trip.</summary>
        private static void RefreshAim(Player player, SpellContext ctx)
        {
            if (ctx.AimTarget == null) ctx.AimTarget = null; // Unity-null (destroyed) -> real null
            Transform eye = player.m_eye != null ? player.m_eye : player.transform;
            Vector3 dir = ctx.AimPoint - eye.position;
            if (dir.sqrMagnitude > 0.0001f) ctx.AimDirection = dir.normalized;
        }

        /// <summary>
        /// Crosshair aim. Vanilla's own crosshair rays (Player.UpdateHover/placement) use the GameCamera
        /// transform, which in third person sits behind and beside the player; the ray is started level with
        /// the player's eye so nothing between camera and player is picked. Falls back to the eye's forward
        /// (MistsofAvalor AvalorCommands.AimPoint) and to a point at max range when nothing is hit.
        /// </summary>
        internal static void Aim(Player player, out Vector3 point, out Vector3 direction, out Character target)
        {
            Transform eye = player.m_eye != null ? player.m_eye : player.transform;
            float range = Mathf.Max(1f, CastingConfig.MaxRange.Value);

            Vector3 origin, dir;
            GameCamera cam = GameCamera.instance;
            if (cam != null)
            {
                Transform ct = cam.transform;
                dir = ct.forward;
                float along = Vector3.Dot(eye.position - ct.position, dir);
                origin = ct.position + dir * Mathf.Max(0f, along);
            }
            else
            {
                origin = eye.position;
                dir = eye.forward;
            }

            target = null;
            point = origin + dir * range;

            int count = Physics.RaycastNonAlloc(origin, dir, Hits, range, RayMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = Hits[i];
                if (hit.collider == null || hit.distance >= best) continue;
                Character c = hit.collider.GetComponentInParent<Character>();
                if (c == player) continue; // never aim at yourself
                best = hit.distance;
                point = hit.point;
                target = c;
            }

            direction = point - eye.position;
            direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : dir;
        }
    }
}
