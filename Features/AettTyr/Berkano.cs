using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Berkano, "Birch Bloom" (T2, M): a burst heal on the ally player under the crosshair, else on the
    /// caster. Character.Heal routes itself to the target's owner (RPC_Heal), so remote allies heal
    /// correctly. Burst: a small self heal from the item's power.
    /// vfx_Potion_health_medium is a looping networked status start effect: SpellFx.Play gives it a lifetime
    /// (the old TyrFx spawned it with none, so every cast leaked one for good).
    /// </summary>
    public sealed class Berkano : TyrSpell
    {
        private readonly ConfigEntry<float> _flat;
        private readonly ConfigEntry<float> _percent;
        private readonly ConfigEntry<float> _range;
        private readonly ConfigEntry<float> _burstShare;

        public Berkano() : base("Berkano")
        {
            _flat = Cfg("Heal Flat", 25f, "Flat health restored, before skill/class scaling.");
            _percent = Cfg("Heal Percent Of Max", 0.15f, "Extra heal as a fraction of the target's max health, before skill/class scaling.");
            _range = Cfg("Ally Range", 30f, "Maximum distance to an ally under the crosshair (x Paladin ally radius). Farther or no ally: heals the caster.");
            _burstShare = Cfg("Burst Heal Share", 0.15f, "Burst self heal as a share of the item's power (damage or block power).");
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            Character target = caster;
            if (ctx.AimTarget is Player ally && ally != caster && !ally.IsDead()
                && Vector3.Distance(caster.transform.position, ally.transform.position) <= SpellScaling.AllyRadius(caster, _range.Value))
                target = ally;

            float max = target.GetMaxHealth();
            if (max <= 0f || target.GetHealth() >= max - 0.5f)
            {
                SpellMessages.Tell(caster, target == caster ? "$runic_msg_berkano_full" : "$runic_msg_berkano_allyfull");
                return false;
            }

            float amount = (_flat.Value + _percent.Value * max) * SpellScaling.SpellPower(ctx);
            target.Heal(amount, true);
            SpellFx.Play(target.transform.position, "vfx_Potion_health_medium", "vfx_HealthUpgrade");
            SpellFx.Play(target.transform.position, "sfx_Potion_health_medium", "sfx_Potion_health_Start");
            SpellRunes.CastGlyph(caster, RuneId);
            SpellRunes.Burst(target.GetCenterPoint(), RuneId);
            return true;
        }

        public override void Burst(BurstContext ctx)
        {
            Character owner = ctx.Owner;
            if (owner == null || owner.IsDead()) return;
            float amount = SpellScaling.BurstAmount(ctx, _burstShare.Value);
            if (amount <= 0f) return;
            owner.Heal(amount, true);
            SpellFx.Play(owner.transform.position, "vfx_Potion_health_medium", "vfx_HealthUpgrade");
            // On armor the burst's Point is where the wearer was hit: draw the rune on the wearer instead.
            SpellRunes.Proc(ctx, RuneId, ctx.FromArmor ? owner : null);
        }
    }
}
