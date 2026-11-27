using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Mending Light (Gebo+Wunjo bind-rune, T7, M): a big heal on ONE ally (the one under the crosshair, else the most
    /// wounded in range, else yourself) that also clears burning and poison. Burst: clears one such effect from the wearer.
    ///
    /// HEAL: <c>Character.Heal</c> routes itself to the target's owner (RPC_Heal), like Gebo and Berkano.
    /// CLEANSE: status effects can only be removed by their owner and vanilla has no remove RPC (DESIGN.md §9 5). Instead of
    /// Wunjo's request-to-server round trip, the cleanse IS a status effect applied by hash (<see cref="SE_MendingPurge"/>):
    /// SEMan routes it to the target's owner, whose own client removes the listed effects the moment it lands and lets the
    /// marker lapse. No extra RPC, nothing for a remote client to forge beyond what any by-hash effect already allows.
    /// </summary>
    internal sealed class MendingLightSpell : FreyrSpellBase
    {
        public const string PurgeName = "Runic_SE_MendingPurge";
        private const string DefaultCleanse = "Burning,Poison";

        private ConfigEntry<float> _range;
        private ConfigEntry<float> _flat;
        private ConfigEntry<float> _percent;
        private ConfigEntry<string> _cleanse;

        public override string RuneId => "MendingLight";

        protected override void Bind()
        {
            _range = Cfg("Range", 30f, "Farthest ally the heal can reach, in metres (Paladin set: x1.5).");
            _flat = Cfg("Heal Flat", 70f, "Flat health restored, before skill and Mage scaling.");
            _percent = Cfg("Heal Percent Of Max", 0.25f, "Extra heal as a fraction of the ally's maximum health, before skill and Mage scaling.");
            _cleanse = Cfg("Cleansed Effects", DefaultCleanse,
                "Comma-separated status effect names (the effect's .name) the spell and its burst remove. Unknown names are ignored.");

            RunicWords.Add(Tok + "_allyfull", "Nobody here needs mending.");
            RunicWords.Add(Tok + "_purge", "Mending Light");
            RunicWords.Add(Tok + "_cleansed", "Mending Light clears the affliction.");
        }

        public override void ItemStage()
        {
            SpellEffects.Ensure<SE_MendingPurge>(PurgeName, se =>
            {
                se.m_name = Tok + "_purge";
                se.m_tooltip = "";
                se.m_ttl = 0.6f;
                se.Names = _cleanse.Value;
                se.Notice = Tok + "_cleansed";
            });
        }

        public override bool Cast(SpellContext ctx)
        {
            Player caster = ctx.Caster;
            if (caster == null || caster.IsDead()) return false;

            float range = SpellScaling.AllyRadius(caster, _range.Value);
            Player target = ctx.AimTarget as Player;
            if (target == null || target.IsDead() || (target.transform.position - caster.transform.position).sqrMagnitude > range * range)
                target = MostWounded(caster, range);
            if (target == null) target = caster;

            // Only refuse the lonely case where there is truly nothing to mend (a remote ally's afflictions are unknown here).
            if (target == caster && caster.GetHealth() >= caster.GetMaxHealth() - 0.5f && !HasAffliction(caster))
            {
                SpellMessages.Tell(caster, Tok + "_allyfull");
                return false;
            }

            float amount = (Mathf.Max(0f, _flat.Value) + Mathf.Max(0f, _percent.Value) * target.GetMaxHealth()) * SpellScaling.SpellPower(ctx);
            target.Heal(amount, true);
            SpellStatus.ApplyBaseDuration(target, SpellEffects.Hash(PurgeName));

            SpellFx.Play(caster.GetCenterPoint(), Quaternion.identity, "fx_DvergerMage_Support_start", "vfx_offering");
            SpellFx.Play(target.GetCenterPoint(), Quaternion.identity, "fx_DvergerMage_Support_hit", "vfx_HealthUpgrade");
            SpellFx.Play(target.transform.position, Quaternion.identity, "sfx_dverger_heal_finish", "sfx_greydwarf_shaman_heal");
            Vector3 toward = target.transform.position - caster.transform.position;
            SpellRunes.CastGlyph(caster, RuneId, 0.8f, toward.sqrMagnitude > 0.01f ? toward : ctx.AimDirection);
            SpellRunes.Burst(target.GetCenterPoint(), RuneId, 1.1f);
            SpellRunes.Aura(target, RuneId, 4f, SpellRunes.AuraScaleFor(target));
            return true;
        }

        /// <summary>The ally (not the caster) in range with the lowest health share, or null if none is wounded.</summary>
        private static Player MostWounded(Player caster, float range)
        {
            Player best = null;
            float bestShare = 0.999f;
            foreach (Player p in SpellTargets.AlliesInRange(caster, caster.transform.position, range, includeCaster: false))
            {
                float share = p.GetHealth() / Mathf.Max(1f, p.GetMaxHealth());
                if (share < bestShare)
                {
                    bestShare = share;
                    best = p;
                }
            }
            return best;
        }

        private bool HasAffliction(Character c)
        {
            SEMan seman = c.GetSEMan();
            if (seman == null) return false;
            foreach (int hash in SE_MendingPurge.Parse(_cleanse.Value))
                if (seman.HaveStatusEffect(hash)) return true;
            return false;
        }

        public override void Burst(BurstContext ctx)
        {
            // Armor bursts and weapon bursts both run on the wearer's own client, where their effects live.
            if (!(ctx.Owner is Player owner) || owner != Player.m_localPlayer || owner.IsDead()) return;
            SEMan seman = owner.GetSEMan();
            if (seman == null) return;
            foreach (int hash in SE_MendingPurge.Parse(_cleanse.Value))
            {
                if (!seman.RemoveStatusEffect(hash, quiet: true)) continue;
                SpellFx.Play(owner.GetCenterPoint(), Quaternion.identity, "fx_DvergerMage_Support_hit", "vfx_HealthUpgrade");
                SpellRunes.Proc(ctx, RuneId, owner);
                return;   // "one": a single damage-over-time effect per burst
            }
        }
    }

    /// <summary>
    /// The cleanse of Mending Light as a status effect. It is applied by hash, so SEMan routes it to the target's owner,
    /// and it acts in <see cref="SetLevel"/>, which SEMan calls right after adding it (and again on a refresh): the owner's
    /// own SEMan removes the listed effects, then this marker lapses. (Removing from inside UpdateStatusEffect would break
    /// SEMan.Update's index loop, so it is never done there.)
    /// </summary>
    public class SE_MendingPurge : StatusEffect
    {
        /// <summary>Comma-separated status effect names to remove. Set on the template every pass from config.</summary>
        public string Names = "Burning,Poison";
        /// <summary>Token shown (top left, on the cleansed player's own screen) when something was actually removed.</summary>
        public string Notice = "";

        private static readonly Dictionary<string, List<int>> Parsed = new Dictionary<string, List<int>>();

        public override void SetLevel(int itemLevel, float skillLevel)
        {
            base.SetLevel(itemLevel, skillLevel);
            if (m_character == null) return;
            SEMan seman = m_character.GetSEMan();
            if (seman == null) return;
            bool any = false;
            foreach (int hash in Parse(Names))
            {
                if (hash == NameHash()) continue;
                if (seman.RemoveStatusEffect(hash, quiet: true)) any = true;
            }
            if (any && !string.IsNullOrEmpty(Notice)) m_character.Message(MessageHud.MessageType.TopLeft, Notice);
        }

        internal static List<int> Parse(string raw)
        {
            raw = raw ?? "";
            if (Parsed.TryGetValue(raw, out List<int> list)) return list;
            list = new List<int>();
            foreach (string part in raw.Split(','))
            {
                string n = part.Trim();
                if (n.Length > 0) list.Add(n.GetStableHashCode());
            }
            Parsed[raw] = list;
            return list;
        }
    }
}
