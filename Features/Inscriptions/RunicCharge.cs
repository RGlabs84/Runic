using System;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;

namespace Wub_Runic.Features.Inscriptions
{
    /// <summary>
    /// Runic Charge (DESIGN.md §3): hits with an inscribed weapon/bow on the attacker's client, blocks and
    /// parries with an inscribed shield on the victim's (= the blocking player's own) client. When the
    /// charge reaches the hit requirement, the inscribed rune's burst fires and the charge resets to 0.
    /// The charge lives on the player's ZDO (RunicIds.ZdoCharge), written only by the owner, read by every
    /// peer for the glow and by the HUD.
    ///
    /// Attribution (stricter than YR CombatHooks' "current weapon" guess): a hit counts only when
    /// Character.Damage is called from inside the owner's own Attack.DoMeleeAttack / DoAreaAttack (the item
    /// is that Attack's weapon) or inside Projectile.OnHit of a projectile the owner fired from a bow or
    /// crossbow (the item is the projectile's m_weapon; one count per projectile even when it splashes).
    /// Aoe ticks, spell projectiles, melee spawn-on-hit projectiles and the bursts themselves never count.
    /// </summary>
    [HarmonyPatch]
    public static class RunicCharge
    {
        private static Attack _attack;
        private static Projectile _projectile;
        private static bool _projectileCounted;
        private static bool _inBurst;
        private static bool _missingSpellLogged;

        internal static int HitsNeeded(Humanoid h)
        {
            int baseHits = RunicConfig.ChargeHitsToBurst != null ? RunicConfig.ChargeHitsToBurst.Value : 5;
            return Mathf.Max(1, baseHits - ClassBonuses.ChargeHitReduction(h));
        }

        internal static int ReadCharge(Character c)
        {
            ZDO zdo = c != null && c.m_nview != null && c.m_nview.IsValid() ? c.m_nview.GetZDO() : null;
            return zdo != null ? zdo.GetInt(InscriptionSync.ChargeHash) : 0;
        }

        // ---- attack / projectile context -------------------------------------------------------------

        [HarmonyPatch(typeof(Attack), nameof(Attack.DoMeleeAttack))]
        [HarmonyPrefix]
        private static void DoMeleeAttack_Prefix(Attack __instance) => _attack = __instance;

        [HarmonyPatch(typeof(Attack), nameof(Attack.DoMeleeAttack))]
        [HarmonyFinalizer]
        private static Exception DoMeleeAttack_Finalizer(Exception __exception)
        {
            _attack = null;
            return __exception;
        }

        [HarmonyPatch(typeof(Attack), nameof(Attack.DoAreaAttack))]
        [HarmonyPrefix]
        private static void DoAreaAttack_Prefix(Attack __instance) => _attack = __instance;

        [HarmonyPatch(typeof(Attack), nameof(Attack.DoAreaAttack))]
        [HarmonyFinalizer]
        private static Exception DoAreaAttack_Finalizer(Exception __exception)
        {
            _attack = null;
            return __exception;
        }

        [HarmonyPatch(typeof(Projectile), nameof(Projectile.OnHit))]
        [HarmonyPrefix]
        private static void ProjectileOnHit_Prefix(Projectile __instance)
        {
            _projectile = __instance;
            _projectileCounted = false;
        }

        [HarmonyPatch(typeof(Projectile), nameof(Projectile.OnHit))]
        [HarmonyFinalizer]
        private static Exception ProjectileOnHit_Finalizer(Exception __exception)
        {
            _projectile = null;
            return __exception;
        }

        // ---- hits: attacker's client ----------------------------------------------------------------

        // Character.Damage is the thin sender (decompile: InvokeRPC "RPC_Damage"); it runs on the
        // attacker's client for melee (Attack.DoMeleeAttack/DoAreaAttack) and for projectiles
        // (Projectile.OnHit, owner only). Counted in the PREFIX so the burst still sees a live target.
        [HarmonyPatch(typeof(Character), nameof(Character.Damage))]
        [HarmonyPrefix]
        private static void Damage_Prefix(Character __instance, HitData hit)
        {
            if (_inBurst || hit == null || __instance == null) return;
            if (_attack == null && _projectile == null) return;
            try
            {
                Player owner = Player.m_localPlayer;
                if (owner == null) return;

                ItemDrop.ItemData item;
                if (_projectile != null)
                {
                    if (_projectileCounted || _projectile.m_owner != owner) return;
                    item = _projectile.m_weapon;
                    if (item == null || item.m_shared.m_itemType != ItemDrop.ItemData.ItemType.Bow) return;
                }
                else
                {
                    if (_attack.m_character != owner) return;
                    item = _attack.GetWeapon();
                    if (item == null || item.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Bow) return;
                }

                // Weapon charge only: an armor rune charges by hits TAKEN (ArmorCharge), never by hits dealt.
                if (ItemRunes.IsArmor(item)) return;
                RuneDef rune = ItemRunes.GetInscription(item);
                if (rune == null || !ValidTarget(owner, __instance)) return;

                if (_projectile != null) _projectileCounted = true;
                AddCharge(owner, item, rune, 1, __instance, hit.m_point, fromBlock: false);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: Runic Charge hit hook failed (non-fatal): " + ex);
            }
        }

        private static bool ValidTarget(Player owner, Character target)
        {
            if (target == owner || target.IsDead()) return false;
            if (target is Player) return SpellKit.CanHarm(owner, target);
            // Tames and other non-hostiles don't feed the charge.
            return BaseAI.IsEnemy(owner, target);
        }

        // ---- blocks and parries: the blocking player's client ----------------------------------------

        // Humanoid.BlockAttack runs inside Character.RPC_Damage, owner only, so for a player it runs on that
        // player's own client (WTCF Patches/CombatReporter.cs:1253-1275 reads blocks/parries the same way).
        //
        // Vanilla's own tests (1.0.21 Humanoid.BlockAttack 1751-1875):
        //   parry  flag  = m_timedBlockBonus > 1 && m_blockTimer != -1 && m_blockTimer < 0.25   (1762; BlockAttack
        //                  never writes m_blockTimer, so the postfix reads the value vanilla used)
        //   guard  flag3 = HaveStamina() && !AddStaggerDamage(...)                              (1794-1796)
        // BlockAttack returns true even when the guard broke (flag3 false: no damage blocked), so __result alone is
        // not "blocked". flag3 can't be recomputed in the postfix: HaveStamina() is read AFTER the block drain (1787)
        // but BEFORE a parry's own regen or second drain (1833-1850), and the stagger result is a local. So it is captured at
        // the exact point vanilla computes it: a postfix on Character.AddStaggerDamage, whose only call inside
        // BlockAttack is line 1794, immediately followed by vanilla's own HaveStamina() call.
        private static Humanoid _blocking;
        private static bool _guardKnown, _guardHeld;

        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.BlockAttack))]
        [HarmonyPrefix]
        private static void BlockAttack_Prefix(Humanoid __instance)
        {
            if (_inBurst || !(__instance is Player) || __instance != Player.m_localPlayer) return;
            _blocking = __instance;
            _guardKnown = false;
        }

        [HarmonyPatch(typeof(Character), nameof(Character.AddStaggerDamage))]
        [HarmonyPostfix]
        private static void AddStaggerDamage_Postfix(Character __instance, bool __result)
        {
            // Only the blocking player's own call; a deflection or block-charge hit on someone else (which can run
            // RPC_Damage synchronously inside BlockAttack) never matches.
            if (_blocking == null || _guardKnown || !ReferenceEquals(__instance, _blocking)) return;
            _guardKnown = true;
            _guardHeld = __instance.HaveStamina() && !__result;
        }

        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.BlockAttack))]
        [HarmonyPostfix]
        private static void BlockAttack_Postfix(Humanoid __instance, HitData hit, Character attacker, bool __result)
        {
            if (!__result || _inBurst || hit == null) return;
            try
            {
                if (!(__instance is Player player) || player != Player.m_localPlayer) return;
                ItemDrop.ItemData blocker = player.GetCurrentBlocker();
                if (blocker == null || blocker.m_shared.m_itemType != ItemDrop.ItemData.ItemType.Shield || ItemRunes.IsArmor(blocker)) return;
                RuneDef rune = ItemRunes.GetInscription(blocker);
                if (rune == null) return;

                // A guard break (out of stamina or staggered) is not a block: vanilla's flag3, captured above.
                // Fallback if the capture somehow missed (another mod skipping the call): the meter is left AT the
                // threshold when AddStaggerDamage staggers (Character.cs 2623-2626).
                bool guardHeld = ReferenceEquals(_blocking, player) && _guardKnown
                    ? _guardHeld
                    : player.HaveStamina() && player.GetStaggerPercentage() < 0.999f;
                if (!guardHeld) return;

                bool parry = blocker.m_shared.m_timedBlockBonus > 1f && player.m_blockTimer != -1f && player.m_blockTimer < 0.25f;
                int amount = parry ? Mathf.Max(1, InscriptionsFeature.ParryChargeHits.Value) : 1;
                AddCharge(player, blocker, rune, amount, attacker, hit.m_point, fromBlock: true);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: Runic Charge block hook failed (non-fatal): " + ex);
            }
        }

        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.BlockAttack))]
        [HarmonyFinalizer]
        private static Exception BlockAttack_Finalizer(Humanoid __instance, Exception __exception)
        {
            if (ReferenceEquals(__instance, _blocking))
            {
                _blocking = null;
                _guardKnown = false;
            }
            return __exception;
        }

        // ---- charge + burst --------------------------------------------------------------------------

        private static void AddCharge(Player owner, ItemDrop.ItemData item, RuneDef rune, int amount,
            Character target, Vector3 point, bool fromBlock)
        {
            if (owner.m_nview == null || !owner.m_nview.IsValid() || !owner.m_nview.IsOwner()) return;
            ZDO zdo = owner.m_nview.GetZDO();
            if (zdo == null) return;

            int needed = HitsNeeded(owner);
            int charge = Mathf.Max(0, zdo.GetInt(InscriptionSync.ChargeHash)) + amount;
            InscriptionSync.Publish(owner);   // keeps the "hits needed" peers divide by current

            if (charge < needed)
            {
                zdo.Set(InscriptionSync.ChargeHash, charge);
                return;
            }

            // Reset to 0 (never RemoveInt: trap 18), then fire.
            zdo.Set(InscriptionSync.ChargeHash, 0);
            Burst(owner, item, rune, target, point, fromBlock);
        }

        private static void Burst(Player owner, ItemDrop.ItemData item, RuneDef rune, Character target, Vector3 point, bool fromBlock)
        {
            ISpell spell = SpellRegistry.Get(rune.Id);
            if (spell == null)
            {
                if (!_missingSpellLogged)
                {
                    _missingSpellLogged = true;
                    Plugin.Log.LogWarning($"Runic: no spell registered for '{rune.Id}'; its inscription burst does nothing (logged once).");
                }
                return;
            }

            var ctx = new BurstContext
            {
                Owner = owner,
                Target = target,
                Point = point,
                Item = item,
                Rune = rune,
                ItemPower = ItemPower(owner, item),
                SkillFactor = AettSkills.Factor(owner, rune.Aett),
                FromBlock = fromBlock,
            };

            _inBurst = true;
            try
            {
                spell.Burst(ctx);
                RunicConfig.LogDebug($"Runic: {rune.Id} burst from '{item.m_shared.m_name}' (power {ctx.ItemPower:0.#}, skill {ctx.SkillFactor:0.##}, block {fromBlock}).");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Runic: the {rune.Id} burst threw (non-fatal): {ex}");
            }
            finally
            {
                _inBurst = false;
            }

            // Minor client-observed XP: a report the server batches and caps per aett per minute (DESIGN.md §7b).
            // Nothing here touches the local Skills; the server's push updates the mirror.
            float xp = Mathf.Max(0f, InscriptionsFeature.BurstSkillXp.Value);
            if (xp > 0f && owner == Player.m_localPlayer) RunicAuthority.ReportXp(rune.Aett, xp);
        }

        // 0.2.0 (DESIGN.md §3c): the burst flare is part of the GEAR's look, so it is drawn in the wearer's colour on
        // every peer from the charge falling back to 0 (InscriptionDressState.TrackCharges: a glow pulse plus a rune
        // spray). It no longer goes through RuneFx, which draws in the rune's aett colour and has no colour argument.

        /// <summary>The item's own power: total base damage for weapons/bows, base block power for shields
        /// (DESIGN.md §3). Class set bonuses are folded in here (SpellSword: all bursts; Paladin: shield
        /// bursts), so the aett spells must NOT apply BurstMultiplier/ShieldBurstMultiplier again.</summary>
        internal static float ItemPower(Humanoid owner, ItemDrop.ItemData item)
        {
            if (item?.m_shared == null) return 0f;
            float power = item.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield
                ? item.GetBaseBlockPower() * ClassBonuses.ShieldBurstMultiplier(owner)
                : item.GetDamage().GetTotalDamage();
            return Mathf.Max(0f, power * ClassBonuses.BurstMultiplier(owner));
        }
    }
}
