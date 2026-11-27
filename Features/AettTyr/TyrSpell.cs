using BepInEx.Configuration;
using Wub_Runic.Core;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>Shared plumbing for the eight Tyr spells: rune lookup, config section, default cooldown, and the
    /// hook the feature's one item stage calls to (re)build each spell's status effects (Core.Spells.SpellEffects).</summary>
    public abstract class TyrSpell : ISpell
    {
        protected TyrSpell(string runeId)
        {
            RuneId = runeId;
            Rune = RuneCatalog.Get(runeId);
        }

        public string RuneId { get; }
        protected RuneDef Rune { get; }

        public virtual float BaseCooldown
            => SpellRegistry.DefaultCooldown(Rune != null ? Rune.Cooldown : CooldownClass.Medium);

        public abstract bool Cast(SpellContext ctx);
        public abstract void Burst(BurstContext ctx);

        /// <summary>
        /// Creates/re-configures this spell's status effects with SpellEffects.Ensure. Runs on EVERY registration pass
        /// (AettTyrFeature's item stage), so config-derived values are re-applied (FEATURES.md rule 3). Set values only.
        /// </summary>
        internal virtual void BuildEffects()
        {
        }

        protected string Section => "AettTyr - " + RuneId;

        protected ConfigEntry<float> Cfg(string key, float value, string description)
            => RunicConfig.Synced(Section, key, value, description);

        protected ConfigEntry<bool> Cfg(string key, bool value, string description)
            => RunicConfig.Synced(Section, key, value, description);
    }
}
