using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;

namespace Wub_Runic.Features.Inscriptions
{
    /// <summary>
    /// The armor charge (0.2.0, DESIGN.md §3b). Hits TAKEN by the local player while wearing inscribed armor fill it
    /// (<see cref="InscriptionsFeature.ArmorHitsToBurst"/>, synced, default 5); it is separate from the weapon's Runic
    /// Charge and lives on the player ZDO (<see cref="RunicIds.ZdoArmorCharge"/>, owner-written, read by every peer for the
    /// armor glow). When it fills, each DIFFERENT rune on the worn helmet / chest / legs fires its spell's Burst ONCE with
    /// <see cref="BurstContext.FromArmor"/> (Owner = the wearer, Target = the last attacker, which may be null, Item = the
    /// piece carrying that rune, ItemPower = that piece's armor value x the class burst bonus, applied once), then the
    /// charge resets to 0 (never RemoveInt, trap 18).
    ///
    /// A hit counts when it reaches Character.RPC_Damage on the wearer's own client (the owner runs it) with an attacker
    /// other than the wearer, passes vanilla's own refusals (dodge invincibility, PvP off) and is not entirely blocked.
    /// Counted in the postfix so the burst sees the state after the hit. Damage with no attacker (falls, fire and poison
    /// ticks, traps) never counts. Bursts that hurt the attacker are guarded like the weapon bursts.
    /// </summary>
    [HarmonyPatch]
    public static class ArmorCharge
    {
        private static bool _inBurst;
        private static bool _missingSpellLogged;
        private static Character _lastAttacker;

        internal static int HitsNeeded()
        {
            int hits = InscriptionsFeature.ArmorHitsToBurst != null ? InscriptionsFeature.ArmorHitsToBurst.Value : 5;
            return Mathf.Clamp(hits, 1, 63);
        }

        [HarmonyPatch(typeof(Character), "RPC_Damage")]
        [HarmonyPrefix]
        private static void RPC_Damage_Prefix(Character __instance, HitData hit, out bool __state)
        {
            __state = false;
            if (_inBurst || hit == null || !(__instance is Player player) || player != Player.m_localPlayer) return;
            try
            {
                if (player.m_nview == null || !player.m_nview.IsValid() || !player.m_nview.IsOwner()) return;
                if (player.IsDead() || player.IsTeleporting() || player.InCutscene()) return;
                if (hit.m_dodgeable && player.IsDodgeInvincible()) return;                      // vanilla's own refusals
                Character attacker = hit.GetAttacker();
                if (attacker == null || attacker == player) return;
                if (attacker.IsPlayer() && !player.IsPVPEnabled() && !hit.m_ignorePVP) return;
                if (hit.GetTotalDamage() <= 0.1f) return;
                if (ItemRunes.GetInscription(player.m_helmetItem) == null && ItemRunes.GetInscription(player.m_chestItem) == null
                    && ItemRunes.GetInscription(player.m_legItem) == null) return;               // nothing inscribed worn
                __state = true;
                _lastAttacker = attacker;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: armor charge hit check failed (non-fatal): " + ex);
            }
        }

        [HarmonyPatch(typeof(Character), "RPC_Damage")]
        [HarmonyPostfix]
        private static void RPC_Damage_Postfix(Character __instance, HitData hit, bool __state)
        {
            if (!__state) return;
            try
            {
                Player player = (Player)__instance;
                if (player == null || player.IsDead() || player.GetHealth() <= 0f) return;   // a killing blow has no armor burst
                // A hit that came to nothing (a guard soaked it up entirely) is not a hit taken: the shield charges instead
                // (RunicCharge). The HitData is modified in place by blocking, resistance and armor.
                if (hit.GetTotalDamage() <= 0.1f) return;
                AddHit(player);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: armor charge hook failed (non-fatal): " + ex);
            }
        }

        private static void AddHit(Player owner)
        {
            if (owner.m_nview == null || !owner.m_nview.IsValid() || !owner.m_nview.IsOwner()) return;
            ZDO zdo = owner.m_nview.GetZDO();
            if (zdo == null) return;

            InscriptionSync.Publish(owner);   // keeps "armor hits needed" current for the peers
            int needed = HitsNeeded();
            int charge = Mathf.Max(0, zdo.GetInt(InscriptionSync.ArmorChargeHash)) + 1;
            if (charge < needed)
            {
                zdo.Set(InscriptionSync.ArmorChargeHash, charge);
                return;
            }

            zdo.Set(InscriptionSync.ArmorChargeHash, 0);   // reset (never RemoveInt: trap 18), then fire
            Burst(owner);
        }

        /// <summary>One piece per DIFFERENT rune (the piece with the larger armor value when two carry the same one).</summary>
        private static List<ItemDrop.ItemData> PiecesToBurst(Player owner)
        {
            var best = new Dictionary<string, ItemDrop.ItemData>();
            var order = new List<string>(3);
            foreach (ItemDrop.ItemData piece in new[] { owner.m_helmetItem, owner.m_chestItem, owner.m_legItem })
            {
                RuneDef rune = ItemRunes.GetInscription(piece);
                if (rune == null || !rune.ArmorOk || !RuneCatalog.Available(rune) || !ItemRunes.IsArmor(piece)) continue;
                if (!best.TryGetValue(rune.Id, out ItemDrop.ItemData have))
                {
                    best[rune.Id] = piece;
                    order.Add(rune.Id);
                }
                else if (piece.GetArmor() > have.GetArmor()) best[rune.Id] = piece;
            }
            var list = new List<ItemDrop.ItemData>(order.Count);
            foreach (string id in order) list.Add(best[id]);
            return list;
        }

        private static void Burst(Player owner)
        {
            Character attacker = _lastAttacker;
            if (attacker != null && attacker.IsDead()) attacker = null;   // Unity-null (destroyed) -> real null above
            _lastAttacker = null;
            Vector3 point = attacker != null ? attacker.GetCenterPoint() : owner.GetCenterPoint();

            foreach (ItemDrop.ItemData piece in PiecesToBurst(owner))
            {
                RuneDef rune = ItemRunes.GetInscription(piece);
                ISpell spell = SpellRegistry.Get(rune.Id);
                if (spell == null)
                {
                    if (!_missingSpellLogged)
                    {
                        _missingSpellLogged = true;
                        Plugin.Log.LogWarning($"Runic: no spell registered for '{rune.Id}'; its armor burst does nothing (logged once).");
                    }
                    continue;
                }

                var ctx = new BurstContext
                {
                    Owner = owner,
                    Target = attacker,
                    Point = point,
                    Item = piece,
                    Rune = rune,
                    ItemPower = ArmorPower(owner, piece),
                    SkillFactor = AettSkills.Factor(owner, rune.Aett),
                    FromBlock = false,
                    FromArmor = true,
                };

                _inBurst = true;
                try
                {
                    spell.Burst(ctx);
                    RunicConfig.LogDebug($"Runic: {rune.Id} armor burst from '{piece.m_shared.m_name}' (power {ctx.ItemPower:0.#}, skill {ctx.SkillFactor:0.##}).");
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError($"Runic: the {rune.Id} armor burst threw (non-fatal): {ex}");
                }
                finally
                {
                    _inBurst = false;
                }

                // Minor client-observed XP, batched and capped per aett per minute by the server (DESIGN.md §7b).
                float xp = Mathf.Max(0f, InscriptionsFeature.BurstSkillXp.Value);
                if (xp > 0f && owner == Player.m_localPlayer) RunicAuthority.ReportXp(rune.Aett, xp);
            }
        }

        /// <summary>The piece's own armor value (quality and world level included), times the class burst bonus ONCE
        /// (SpellSword). A Burst must not apply class bonuses again (DESIGN §9 6d).</summary>
        internal static float ArmorPower(Humanoid owner, ItemDrop.ItemData piece)
        {
            if (piece?.m_shared == null) return 0f;
            // Base = the piece's armor at quality 1 (the approved base values); each upgrade above it adds
            // Armor Burst Per Upgrade (owner 2026-11-27). Vanilla's own per-level armor gain is left out so the growth is
            // exactly the configured step. Class bonus applied once, as before.
            float baseArmor = piece.GetArmor(1, piece.m_worldLevel);
            float per = InscriptionsFeature.ArmorBurstPerUpgrade != null ? InscriptionsFeature.ArmorBurstPerUpgrade.Value : 0.25f;
            float upgrade = 1f + Mathf.Max(0f, per) * Mathf.Max(0, piece.m_quality - 1);
            return Mathf.Max(0f, baseArmor * upgrade * ClassBonuses.BurstMultiplier(owner));
        }
    }
}
