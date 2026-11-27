using System;
using Wub_Runic.Core;
using Wub_Runic.Core.Spells;

namespace Wub_Runic.Features.AettTyr
{
    /// <summary>
    /// Tyr's aett (DESIGN.md §4, §4b): the eight Tyr runes and the four 0.2.0 bind-runes as ISpells, their status effects and visuals.
    /// Colour identity crimson/iron, drawn from vanilla effect prefabs only, through the shared spell kit
    /// (Core/Spells, FEATURES.md "Spell kit"). No patches: the kit's broadcast replaced TyrFx's routed RPCs.
    /// </summary>
    public sealed class AettTyrFeature : IRunicFeature
    {
        private TyrSpell[] _spells = new TyrSpell[0];

        public string Name => "AettTyr";

        public Type[] PatchTypes => Type.EmptyTypes;

        public void Init()
        {
            // Kit config (status clamps), tooltip tokens and the effect broadcast. Idempotent across aetts.
            SpellCore.Init();
            AddWords();

            // Spells bind their config in their constructors.
            var othala = new Othala();
            _spells = new TyrSpell[]
            {
                new Tiwaz(),
                new Berkano(),
                new Laguz(),
                new Ehwaz(),
                new Mannaz(),
                new Ingwaz(),
                new Dagaz(),
                othala,
                // 0.2.0 bind-runes (DESIGN.md §4b), appended in catalog order.
                new StormSurge(),
                new TyrsOath(),
                new SunforgeBrand(),
                new RallyingLight(),
            };
            foreach (ISpell s in _spells) SpellRegistry.Register(s);

            // Server authority (DESIGN.md §7b): a cancelled/failed Homecoming may cut its own cooldown once.
            othala.DeclareCancelRule();

            RunicRegistry.AddItemStage("AettTyr status effects", BuildEffects);
        }

        // One item stage for the whole feature (FEATURES.md "Spell kit" coverage: TyrEffects.AddBuilder/RunStage).
        private void BuildEffects()
        {
            foreach (TyrSpell s in _spells)
            {
                try { s.BuildEffects(); }
                catch (Exception ex) { Plugin.Log.LogError($"Runic: Feature Lost - {s.RuneId} status effect failed to build. Reason: " + ex); }
            }
        }

        private static void AddWords()
        {
            // Spell names (RuneDef.NameToken).
            RunicWords.Add("$runic_spell_tiwaz", "Tyr's Mark");
            RunicWords.Add("$runic_spell_berkano", "Birch Bloom");
            RunicWords.Add("$runic_spell_laguz", "Undertow");
            RunicWords.Add("$runic_spell_ehwaz", "Sleipnir's Stride");
            RunicWords.Add("$runic_spell_mannaz", "Kinship");
            RunicWords.Add("$runic_spell_ingwaz", "Seed of Ing");
            RunicWords.Add("$runic_spell_dagaz", "Dawnbreak");
            RunicWords.Add("$runic_spell_othala", "Homecoming");

            // Shared. (Mark/damage tooltip lines now come from the kit's ScaledStats tokens.)
            RunicWords.Add("$runic_msg_tyr_notarget", "No foe in sight");

            // Tiwaz.
            RunicWords.Add("$runic_se_tiwaz", "Tyr's Mark");
            RunicWords.Add("$runic_se_tiwaz_tip", "Marked by Tyr: every blow lands harder.");

            // Berkano.
            RunicWords.Add("$runic_msg_berkano_full", "You are already whole");
            RunicWords.Add("$runic_msg_berkano_allyfull", "Your ally is already whole");

            // Ehwaz.
            RunicWords.Add("$runic_msg_ehwaz_blocked", "No footing for the stride");
            RunicWords.Add("$runic_se_ehwaz", "Sleipnir's Stride");
            RunicWords.Add("$runic_se_ehwaz_tip", "Eight-legged speed carries you.");

            // Mannaz.
            RunicWords.Add("$runic_se_mannaz", "Kinship");
            RunicWords.Add("$runic_se_mannaz_tip", "Your kin's war cry steels your arm.");

            // Ingwaz.
            RunicWords.Add("$runic_msg_tyr_toofar", "Too far away");

            // Dagaz.
            RunicWords.Add("$runic_se_dagaz", "Blinded");
            RunicWords.Add("$runic_se_dagaz_tip", "Dawn's glare: no foe can be found.");

            // Storm Surge.
            RunicWords.Add("$runic_se_stormsurge", "Shocked");
            RunicWords.Add("$runic_se_stormsurge_tip", "Lightning through wet skin: stunned and still.");

            // Tyr's Oath.
            RunicWords.Add("$runic_se_tyrsoath", "Tyr's Oath");
            RunicWords.Add("$runic_se_tyrsoath_tip", "You stand sworn beside your kin: blows land softer.");
            RunicWords.Add("$runic_se_tyrsoath_armor", "Oathkeeper");
            RunicWords.Add("$runic_se_tyrsoath_armor_tip", "The oath hardens your own hide.");
            RunicWords.Add("$runic_se_tyrsoath_burst", "Oath's Echo");
            RunicWords.Add("$runic_se_tyrsoath_burst_tip", "A brief echo of Tyr's oath: blows land softer.");

            // Rallying Light.
            RunicWords.Add("$runic_se_rallyingpurge", "Rallying Light");
            RunicWords.Add("$runic_msg_rallying_cleansed", "Rallying Light washes your afflictions away.");
            RunicWords.Add("$runic_se_rallyingshield", "Rallied");
            RunicWords.Add("$runic_se_rallyingshield_tip", "Tyr's light stands around you: almost nothing can hurt you.");
            RunicWords.Add("$runic_se_rallyingburst", "Rally's Echo");
            RunicWords.Add("$runic_se_rallyingburst_tip", "A brief flare of Tyr's light turns blows aside.");

            // Othala.
            RunicWords.Add("$runic_se_othala", "Homecoming");
            RunicWords.Add("$runic_se_othala_tip", "Stand still. The hearth calls you home.");
            RunicWords.Add("$runic_msg_othala_noportals", "This world forbids such journeys");
            RunicWords.Add("$runic_msg_othala_items", "You carry things that cannot travel home");
            RunicWords.Add("$runic_msg_othala_nobed", "You have no bed to return to");
            RunicWords.Add("$runic_msg_othala_failed", "The way home is closed for now");
            RunicWords.Add("$runic_msg_othala_hit", "Homecoming broken by a blow");
            RunicWords.Add("$runic_msg_othala_attack", "Homecoming broken by your attack");
            RunicWords.Add("$runic_msg_othala_moved", "Homecoming broken: you moved");
        }
    }
}
