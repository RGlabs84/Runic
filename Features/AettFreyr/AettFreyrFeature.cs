using System;
using System.Collections.Generic;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettFreyr
{
    /// <summary>
    /// Freyr's aett: the eight runes Thurisaz, Fehu, Kenaz, Uruz, Raidho, Ansuz, Gebo, Wunjo (DESIGN.md §4) and, since 0.2.0, the four
    /// bind-runes Bramble Blight, Chain Lightning, Oasis Bloom and Mending Light (§4b).
    /// Each is an <see cref="ISpell"/> in its own file; this class binds their config, adds their registry
    /// stages and registers them with <see cref="SpellRegistry"/>. Every spell is built on the shared spell kit
    /// (Core/Spells, FEATURES.md "Spell kit"); <see cref="SpellCore.Init"/> runs first so its synced clamps and the
    /// effect broadcast exist before any spell binds.
    /// </summary>
    public sealed class AettFreyrFeature : IRunicFeature
    {
        private static readonly List<IFreyrSpell> Spells = new List<IFreyrSpell>();

        public string Name => "AettFreyr";

        public Type[] PatchTypes => new[] { typeof(FreyrPatches) };

        public void Init()
        {
            SpellCore.Init();

            Spells.Clear();
            Spells.Add(new ThurisazSpell());
            Spells.Add(new FehuSpell());
            Spells.Add(new KenazSpell());
            Spells.Add(new UruzSpell());
            Spells.Add(new RaidhoSpell());
            Spells.Add(new AnsuzSpell());
            Spells.Add(new GeboSpell());
            Spells.Add(new WunjoSpell());

            // 0.2.0 bind-runes (DESIGN.md §4b), appended in catalog order.
            Spells.Add(new BrambleBlightSpell());
            Spells.Add(new ChainLightningSpell());
            Spells.Add(new OasisBloomSpell());
            Spells.Add(new MendingLightSpell());

            foreach (IFreyrSpell spell in Spells)
            {
                spell.Setup();
                SpellRegistry.Register(spell);
            }

            // Each spell guarded on its own so one broken rune never costs the others.
            RunicRegistry.AddItemStage("AettFreyr status effects", () =>
            {
                foreach (IFreyrSpell spell in Spells)
                    Guard(spell, "status effects", spell.ItemStage);
            });
            RunicRegistry.AddSceneStage("AettFreyr prefabs", () =>
            {
                foreach (IFreyrSpell spell in Spells)
                    Guard(spell, "prefabs", spell.SceneStage);
            });
        }

        private static void Guard(IFreyrSpell spell, string what, Action run)
        {
            try
            {
                run();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Runic: Feature Lost - {spell.RuneId} {what}. That spell may misbehave this session. Reason: {ex}");
            }
        }
    }
}
