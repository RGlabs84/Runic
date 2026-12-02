using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// DESIGN.md §2/§10: of the creatures, Rune Shards drop from starred monsters only (not bosses, not tames, not players);
    /// since 0.2.1 dungeon and camp chests roll shards too (ChestLoot). Level 2 =
    /// 1 star, level 3+ = 2 stars. Shard tier = the biome tier where it died (Ocean = nearest land, WorldTiers.TierAt); in The
    /// Wastes (only when it is installed) it is the Wastes shard.
    ///
    /// Hook choice, decided against the 1.0.21 decompile (libs-Tools/1.0/DECOMPILED/assembly_valheim.decompiled.cs):
    /// this stays a postfix on CharacterDrop.GenerateDropList rather than BWH's Character.OnDeath owner spawn
    /// (BlightedHeart/BlightedHeartLoot.cs:11-19, used for boss tablets in BossDrops.cs), because:
    ///  - GenerateDropList runs exactly once per death, on the owner, with no extra guard: either from
    ///    CharacterDrop.OnDeath (5275-5283, via m_onDeath below Character.OnDeath's owner gate at 3104) or from
    ///    Ragdoll.Setup -> SaveLootList (17694-17696), and Character.OnDeath switches the first off with
    ///    SetDropsEnabled(false) whenever the ragdoll takes the loot (3151-3156). Its only callers are those two.
    ///  - The shard rides with the creature's own loot: same spot and same moment (ragdoll creatures drop their loot
    ///    when the corpse dissolves, Ragdoll.DestroyNow 17630 -> SpawnLoot 17711; an OnDeath spawn would pop the shard out of a
    ///    corpse that drops the rest seconds later), and vanilla stamps m_worldLevel / m_cheated on it (DropItems
    ///    5382-5406, or the ragdoll's saved list).
    ///  - An OnDeath prefix fires on every machine holding the instance (CharacterAnimEvent.Die 4912-4915) and needs
    ///    its own owner gate, de-duplication and cheat flag: more to get wrong for no gain on an ordinary monster.
    /// The one weakness of the postfix is a third-party mod calling GenerateDropList to PREVIEW loot; the owner and
    /// IsDead guards below make such a call on a living or remote creature roll nothing (both vanilla callers run on
    /// the owner after CheckDeath set m_isDead, 3039-3043).
    /// Rolled here with Random, not as an m_drops entry, so the 1.0.21 pseudo-random counter (chance &lt;= 0.3, 5300)
    /// never applies.
    /// </summary>
    [HarmonyPatch]
    internal static class ShardDrops
    {
        [HarmonyPatch(typeof(CharacterDrop), nameof(CharacterDrop.GenerateDropList))]
        [HarmonyPostfix]
        private static void GenerateDropList_Postfix(CharacterDrop __instance, List<KeyValuePair<GameObject, int>> __result)
        {
            try
            {
                if (__instance == null || __result == null) return;
                Character c = __instance.m_character;
                if (c == null || c.IsPlayer() || c.IsBoss() || c.IsTamed() || !c.IsDead()) return;
                ZNetView view = c.m_nview;
                if (view == null || !view.IsValid() || !view.IsOwner()) return;
                int level = c.GetLevel();
                if (level < 2) return;

                float chance = level >= 3 ? WorldConfig.ShardChanceTwoStar.Value : WorldConfig.ShardChanceOneStar.Value;
                if (chance <= 0f || UnityEngine.Random.value > chance) return;

                // A starred creature that dies IN The Wastes drops the Wastes shard instead of a tier shard (0.2.0, DESIGN.md §4c).
                // WastesCompat.IsWastesAt is false without The Wastes, so nothing changes there.
                string shardName = WorldTiers.IsWastesSpot(c.transform.position)
                    ? RunicIds.ShardWastes
                    : RunicIds.Shard(WorldTiers.TierAt(c.transform.position));
                GameObject shard = WorldTiers.ItemPrefab(shardName);
                if (shard == null) return;
                __result.Add(new KeyValuePair<GameObject, int>(shard, 1));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: shard drop roll failed: " + ex.Message);
            }
        }
    }
}
