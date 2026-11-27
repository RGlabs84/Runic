using UnityEngine;

namespace Wub_Runic.Core.Spells
{
    /// <summary>
    /// The one scaling contract for every spell and burst (DESIGN.md §2 Skills, §5 classes, §9 6d). Replaces the three
    /// identical copies FreyrKit.SpellPower/BurstScale/BurstPower/AllyRadius, HeimdallKit.SpellScale/BurstScale/
    /// BurstAmount and TyrKit.SpellPower/BurstScale/BurstAmount/AllyRadius.
    /// </summary>
    public static class SpellScaling
    {
        /// <summary>Spell strength multiplier: (1 + skill factor) x the Mage set's spell power.</summary>
        public static float SpellPower(SpellContext ctx)
        {
            if (ctx == null) return 1f;
            return (1f + Mathf.Clamp01(ctx.SkillFactor)) * ClassBonuses.SpellPowerMultiplier(ctx.Caster);
        }

        /// <summary>Burst multiplier WITHOUT the item power: (1 + skill factor) only. The SpellSword/Paladin burst
        /// bonuses are already inside <see cref="BurstContext.ItemPower"/> (Inscriptions applies them, DESIGN.md §9 6d),
        /// so a burst that does not use ItemPower gets no set bonus, and nothing here multiplies them in again.</summary>
        public static float BurstScale(BurstContext ctx)
            => ctx == null ? 1f : 1f + Mathf.Clamp01(ctx.SkillFactor);

        /// <summary>Burst amount: ItemPower x share x (1 + skill factor). Never negative.</summary>
        public static float BurstAmount(BurstContext ctx, float share)
        {
            if (ctx == null) return 0f;
            return Mathf.Max(0f, ctx.ItemPower) * Mathf.Max(0f, share) * BurstScale(ctx);
        }

        /// <summary>Ally radius with the Paladin set's bonus.</summary>
        public static float AllyRadius(Humanoid caster, float radius)
            => Mathf.Max(0f, radius) * ClassBonuses.AllyRadiusMultiplier(caster);
    }

    /// <summary>
    /// The one message helper for spells. Center, because the cast pipeline's own refusals use Center
    /// (Features/Casting/CastPipeline.cs) and a spell's "no target" is the answer to the same key press.
    ///
    /// MASTER_IMPLEMENTATIONS pattern 32: the centre message is ONE slot and the last writer in a frame wins
    /// (MessageHud.ShowMessage(Center) just replaces m_messageCenterText.text). So: say one thing per action, after the
    /// action (if the action makes vanilla speak, e.g. SetPVP, put vanilla's $msg_ token on its own line with
    /// <see cref="Tell(Character, string[])"/>), and only to the LOCAL player - a spell never writes into another
    /// player's centre slot, where it would wipe their own feedback. Effects landing on others announce themselves
    /// through the status effect's own m_startMessage, which vanilla shows on the target's machine.
    /// </summary>
    public static class SpellMessages
    {
        public static void Tell(Character who, string token)
        {
            if (who == null || string.IsNullOrEmpty(token) || who != Player.m_localPlayer) return;
            who.Message(MessageHud.MessageType.Center, token);
        }

        /// <summary>One combined centre message, one line per token (ShowMessage localizes the whole text).</summary>
        public static void Tell(Character who, params string[] lines)
        {
            if (lines == null || lines.Length == 0) return;
            Tell(who, string.Join("\n", lines));
        }
    }
}
