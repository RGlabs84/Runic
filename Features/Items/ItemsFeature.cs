using System;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Items
{
    /// <summary>
    /// Spellbook, 36 rune tablets (24 runes + 12 bind-runes), 9 Rune Shards (8 tiers + the Wastes shard), the Runic station + 7 extensions (Hammer), the station
    /// recipes and the 12 class armor sets. Everything is created through RunicRegistry stages and
    /// PrefabCloner: creation once, values re-applied on every pass and on every synced config change.
    /// </summary>
    public sealed class ItemsFeature : IRunicFeature
    {
        public string Name => "Items";

        public Type[] PatchTypes => new[] { typeof(TabletUse) };

        public void Init()
        {
            ItemsConfig.Bind();
            BasicItems.BuildLookup();
            ItemsText.AddAll();

            // Order: set effects before the armor that references them, items before recipes.
            RunicRegistry.AddItemStage("Items: armor set effects", ArmorSets.EnsureEffects);
            RunicRegistry.AddItemStage("Items: spellbook, tablets, shards", BasicItems.Ensure);
            RunicRegistry.AddItemStage("Items: class armor", ArmorSets.EnsureItems);
            RunicRegistry.AddItemStage("Items: station recipes", StationRecipes.Ensure);

            // The station needs ZNetScene; recipes run again after it so the world-load pass publishes them
            // even when ObjectDB.Awake came first and found no station.
            RunicRegistry.AddSceneStage("Items: Runic station + extensions", StationPieces.Ensure);
            RunicRegistry.AddSceneStage("Items: station recipes (after station)", StationRecipes.Ensure);

            // A ServerSync push lands after ObjectDB.Awake: re-apply config-derived values right away.
            ItemsConfig.Changed += () =>
            {
                ArmorSets.ReapplyAll();
                StationRecipes.Ensure();
            };
        }
    }
}
