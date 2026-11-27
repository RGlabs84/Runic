using BepInEx.Configuration;
using Wub_Runic.Core;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>One Freyr rune: the ISpell contract plus this feature's own setup hooks.</summary>
    internal interface IFreyrSpell : ISpell
    {
        /// <summary>Bind config and add text. Runs once from AettFreyrFeature.Init.</summary>
        void Setup();

        /// <summary>Create/refresh status effects (SpellEffects.Ensure). Runs on EVERY item pass (ObjectDB populated).</summary>
        void ItemStage();

        /// <summary>Create/refresh networked prefabs. Runs on EVERY scene pass (ZNetScene up).</summary>
        void SceneStage();
    }

    /// <summary>Common config + text plumbing for the Freyr spells.</summary>
    internal abstract class FreyrSpellBase : IFreyrSpell
    {
        /// <summary>Config section prefix ("AettFreyr - Thurisaz"). Unchanged from FreyrKit so existing config files stay valid.</summary>
        public const string SectionPrefix = "AettFreyr - ";

        private ConfigEntry<float> _cooldown;

        public abstract string RuneId { get; }

        protected RuneDef Rune => RuneCatalog.Get(RuneId);

        protected string Section => SectionPrefix + RuneId;

        /// <summary>Token prefix for this rune's extra text, e.g. "$runic_freyr_thurisaz".</summary>
        protected string Tok => "$runic_freyr_" + RuneId.ToLowerInvariant();

        public float BaseCooldown => _cooldown != null ? _cooldown.Value : SpellRegistry.DefaultCooldown(Rune.Cooldown);

        public void Setup()
        {
            _cooldown = RunicConfig.Synced(Section, "Base Cooldown", SpellRegistry.DefaultCooldown(Rune.Cooldown),
                "Seconds before the global cooldown multiplier and the Mage set bonus.");
            // Description lines for the spellbook/tooltips (the name itself is RuneDef.NameToken).
            RunicWords.Add(Rune.NameToken + "_desc", Rune.SpellText);
            RunicWords.Add(Rune.NameToken + "_burst", Rune.BurstText);
            Bind();
        }

        /// <summary>Bind this spell's own config entries and words.</summary>
        protected abstract void Bind();

        public virtual void ItemStage() { }

        public virtual void SceneStage() { }

        public abstract bool Cast(SpellContext ctx);

        public abstract void Burst(BurstContext ctx);

        protected ConfigEntry<T> Cfg<T>(string key, T value, string description)
            => RunicConfig.Synced(Section, key, value, description);
    }
}
