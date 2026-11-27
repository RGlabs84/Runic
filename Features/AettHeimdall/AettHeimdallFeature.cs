using System;
using System.Collections.Generic;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettHeimdall
{
    /// <summary>Heimdall's aett: the 8 ice-blue/white runes (DESIGN.md §4) and, since 0.2.0, its 4 bind-runes (§4b). Each rune is one ISpell in its own file.</summary>
    public sealed class AettHeimdallFeature : IRunicFeature
    {
        public string Name => "AettHeimdall";

        public Type[] PatchTypes => Type.EmptyTypes;

        public void Init()
        {
            // Shared spell kit (FEATURES.md "Spell kit"): binds the status clamps, tooltip tokens and the effect broadcast.
            SpellCore.Init();

            RunicWords.Add("$runic_heimdall_notarget", "No target for that spell");
            RunicWords.Add("$runic_heimdall_fullhealth", "You are already at full health");
            RunicWords.Add("$runic_heimdall_nofoes", "No foes in range");

            var spells = new List<HeimdallSpell>
            {
                new IsaSpell(),
                new EihwazSpell(),
                new NauthizSpell(),
                new HagalazSpell(),
                new JeraSpell(),
                new PerthroSpell(),
                new AlgizSpell(),
                new SowiloSpell(),
                // 0.2.0 bind-runes (DESIGN.md §4b), appended in catalog order.
                new GjallarCallSpell(),
                new FrostLanceSpell(),
                new WardensAegisSpell(),
                new SiroccoSpell(),
            };

            foreach (HeimdallSpell spell in spells)
            {
                try
                {
                    spell.Init();
                    SpellRegistry.Register(spell);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError($"Runic: Feature Lost - Heimdall spell '{spell.RuneId}' failed to initialise. Reason: {ex}");
                }
            }
        }
    }

    /// <summary>Common shape of a Heimdall rune: config/words/stages in Init, then Cast + Burst.</summary>
    internal abstract class HeimdallSpell : ISpell
    {
        /// <summary>Config section prefix (unchanged, so existing config files stay valid).</summary>
        internal const string SectionPrefix = "AettHeimdall - ";

        /// <summary>The largest legitimate cast power: SpellScaling.SpellPower = (1 + skill 1.0) x Mage 1.15 = 2.3,
        /// rounded up. Receiver-side cap for magnitudes/durations a cast sends (a modified client sends more).</summary>
        internal const float MaxCastPower = 2.5f;

        /// <summary>The largest legitimate SpellScaling.BurstScale: 1 + skill 1.0.</summary>
        internal const float MaxBurstScale = 2f;

        public abstract string RuneId { get; }

        public virtual float BaseCooldown
        {
            get
            {
                RuneDef def = RuneCatalog.Get(RuneId);
                return def != null ? SpellRegistry.DefaultCooldown(def.Cooldown) : 60f;
            }
        }

        protected string Section => SectionPrefix + RuneId;

        /// <summary>Bind config, add words and registry stages. Runs once in Plugin.Awake.</summary>
        public abstract void Init();

        public abstract bool Cast(SpellContext ctx);

        public abstract void Burst(BurstContext ctx);
    }
}
