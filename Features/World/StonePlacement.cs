using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// Where rune stones come from (DESIGN.md §2). Both hooks run only on the machine that GENERATES a zone (the
    /// dedicated server in Ghost mode, a host in Full mode), exactly once per location, and write the stones
    /// as persistent ZDOs directly (BetterWorlds DungeonChests.PlanChests shape), so it works where no object
    /// is instantiated. Existing dungeons and camps are never revisited.
    ///
    /// (a) Dungeons: a DungeonGenerator.Save postfix. In 1.0.21 Save runs inside Generate(int, SpawnMode) right
    ///     after the rooms are placed and before Ghost mode destroys them, so m_placedRooms still stand and
    ///     their colliders can be raycast (interiors sit at y > 2500: only room colliders find a floor, §9 trap
    ///     17). The generator ZDO gets RunicIds.ZdoDungeonSeeded = 1 so a regenerate never seeds twice - set only
    ///     once the count and the prefab checks pass, so a world started with 0 stones or before the prefab was
    ///     registered is not marked done.
    ///     BetterWorlds (no dependency): a BW dungeon reset (BetterWorlds.Dungeons Core/DungeonReset.cs) spawns the
    ///     interior again through the same location call, so a NEW generator ZDO (unflagged) runs this postfix and
    ///     gets fresh stones, while the old interior's stones go with it (we register no DungeonApi.AddKeepRule, Api/
    ///     DungeonApi.cs:100). Stones therefore refresh on a reset, like the chests do. Deliberate (DESIGN.md §2).
    /// (b) Camps: a ZoneSystem.SpawnLocation postfix (Full/Ghost only; the Client mode is the LocationProxy
    ///     rebuilding visuals; never for the dev 'location' command, see <see cref="IsDevSpawn"/>). The server has no
    ///     terrain there, so the stone is written near the centre at the WORLD's ground height there
    ///     (WorldGenerator.GetHeight: libs-Tools MASTER_IMPLEMENTATIONS "Ground height that works headless";
    ///     VALtima Moongates/MoongateSeeder.cs:67), never the location centre's y, with <see cref="ZdoNeedsSnap"/>,
    ///     and the first owner with a body seats it (<see cref="RuneStoneObject"/>).
    /// Runes: <see cref="WorldTiers.StoneRunes"/>, the chests' pool weighted toward the area's own tier.
    /// </summary>
    [HarmonyPatch]
    internal static class StonePlacement
    {
        /// <summary>Stone ZDO int: 1 while a camp stone still has to be seated on the ground by its owner.
        /// (Feature-local persistent key; requested for RunicIds.)</summary>
        internal const string ZdoNeedsSnap = RunicIds.ZdoStoneSnap;

        // Own RNG: SpawnLocation re-seeds UnityEngine.Random for the zone and does not restore it.
        private static readonly System.Random Rng = new System.Random();

        // ---------------------------------------------------------------- (a) dungeons

        [HarmonyPatch(typeof(DungeonGenerator), "Save")]
        [HarmonyPostfix]
        private static void DungeonGenerator_Save_Postfix(DungeonGenerator __instance)
        {
            try
            {
                if (__instance == null || ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null) return;
                if (__instance.m_algorithm != DungeonGenerator.Algorithm.Dungeon) return;
                // A dungeon spawned by the dev 'location' command generates synchronously inside
                // TestSpawnLocation: no stones, same as camps (decided 2026-11-17 - no farming stones by command).
                if (_devSpawn) return;
                ZNetView view = __instance.m_nview;
                ZDO gen = view != null ? view.GetZDO() : null;
                if (gen == null || gen.GetInt(RunicIds.ZdoDungeonSeeded, 0) != 0) return;

                int count = WorldConfig.StonesPerDungeon.Value;
                if (count <= 0 || !PrefabReady()) return;   // not marked: a later regenerate may still seed it
                gen.Set(RunicIds.ZdoDungeonSeeded, 1);

                List<KeyValuePair<Vector3, Quaternion>> spots = FindFloorSpots(DungeonGenerator.m_placedRooms, count, __instance.m_generatedSeed);
                int tier = WorldTiers.TierAt(__instance.transform.position);
                // A dungeon's generator sits in the sky above its entrance, but the biome lookup is by x,z only: a Wastes tomb's
                // stones draw from the Wastes pool (T7 plus the Wastes spells).
                List<RuneDef> runes = WorldTiers.StoneRunes(tier, spots.Count, Rng, WorldTiers.IsWastesSpot(__instance.transform.position));
                int made = 0;
                for (int i = 0; i < spots.Count && i < runes.Count; i++)
                    if (CreateStone(spots[i].Key, spots[i].Value, runes[i], false) != null) made++;
                RunicConfig.LogDebug($"World: dungeon '{__instance.name}' (tier {tier}) got {made}/{count} rune stone(s).");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: placing rune stones in a new dungeon failed: " + ex);
            }
        }

        private static readonly RaycastHit[] Hits = new RaycastHit[32];
        private static readonly Collider[] Overlaps = new Collider[32];

        /// <summary>Up to <paramref name="want"/> floor points, one per room, in rooms that are neither the entrance,
        /// an end cap nor a divider, picked in a seed-shuffled order.</summary>
        private static List<KeyValuePair<Vector3, Quaternion>> FindFloorSpots(List<Room> placed, int want, int seed)
        {
            var spots = new List<KeyValuePair<Vector3, Quaternion>>();
            if (placed == null || placed.Count == 0) return spots;
            Physics.SyncTransforms();   // the rooms were just instantiated

            var roomSet = new HashSet<Room>();
            var candidates = new List<Room>();
            foreach (Room r in placed)
            {
                if (r == null) continue;
                roomSet.Add(r);
                if (!r.m_entrance && !r.m_endCap && !r.m_divider) candidates.Add(r);
            }
            var shuffle = new System.Random(seed ^ 0x52554E45);
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = shuffle.Next(i + 1);
                Room t = candidates[i]; candidates[i] = candidates[j]; candidates[j] = t;
            }

            foreach (Room r in candidates)
            {
                if (spots.Count >= want) break;
                Vector3 size = r.m_size;
                Vector3[] offsets =
                {
                    Vector3.zero,
                    new Vector3(size.x * 0.25f, 0f, 0f), new Vector3(-size.x * 0.25f, 0f, 0f),
                    new Vector3(0f, 0f, size.z * 0.25f), new Vector3(0f, 0f, -size.z * 0.25f),
                };
                foreach (Vector3 off in offsets)
                {
                    Vector3 at = r.transform.position + r.transform.rotation * off;
                    if (!FloorAt(at, size.y, roomSet, out Vector3 floor)) continue;
                    bool tooClose = false;
                    foreach (var s in spots) if (Vector3.Distance(s.Key, floor) < 4f) { tooClose = true; break; }
                    if (tooClose) continue;
                    Quaternion yaw = Quaternion.Euler(0f, shuffle.Next(0, 16) * 22.5f, 0f);
                    spots.Add(new KeyValuePair<Vector3, Quaternion>(floor, yaw));
                    break;
                }
            }
            return spots;
        }

        /// <summary>The floor of a placed room under a point (from just under the room box's top to 2 m below its
        /// bottom), level enough (normal.y >= 0.75), with a stone's space above it free of anything solid.</summary>
        private static bool FloorAt(Vector3 roomCentre, float roomHeight, HashSet<Room> rooms, out Vector3 floor)
        {
            floor = Vector3.zero;
            float half = Mathf.Max(1f, roomHeight * 0.5f);
            Vector3 from = roomCentre + Vector3.up * (half - 0.3f);
            int n = Physics.RaycastNonAlloc(from, Vector3.down, Hits, half * 2f + 2f, ~0, QueryTriggerInteraction.Ignore);
            bool found = false;
            float bestDist = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = Hits[i];
                if (h.normal.y < 0.75f || h.collider == null) continue;
                Room owner = h.collider.GetComponentInParent<Room>();
                if (owner == null || !rooms.Contains(owner)) continue;
                if (h.distance < bestDist) { bestDist = h.distance; floor = h.point; found = true; }   // the first floor down
            }
            if (!found) return false;
            int m = Physics.OverlapBoxNonAlloc(floor + Vector3.up * 1.2f, new Vector3(0.6f, 0.9f, 0.6f), Overlaps, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < m; i++)
            {
                Collider c = Overlaps[i];
                if (c == null || c.GetComponent<DungeonGenerator>() != null) continue;   // the generator's own test boxes
                return false;   // a wall, pillar, prop or the ceiling where the stone would stand
            }
            return true;
        }

        // ---------------------------------------------------------------- (b) camps

        // True while ZoneSystem.TestSpawnLocation (the dev console 'location' command, 1.0.21 decompile 44403-44413 ->
        // 115998) runs. It calls SpawnLocation(..., Full, ..., cheated: !PlayerProfile.s_bypassCheatChecks) (116040),
        // so the cheated flag alone misses a bypass-cheat-checks host; this flag catches that path too.
        private static bool _devSpawn;

        [HarmonyPatch(typeof(ZoneSystem), "TestSpawnLocation")]
        [HarmonyPrefix]
        private static void ZoneSystem_TestSpawnLocation_Prefix() => _devSpawn = true;

        [HarmonyPatch(typeof(ZoneSystem), "TestSpawnLocation")]
        [HarmonyFinalizer]
        private static Exception ZoneSystem_TestSpawnLocation_Finalizer(Exception __exception)
        {
            _devSpawn = false;
            return __exception;
        }

        /// <summary>A location spawned by a dev command (cheated, or inside TestSpawnLocation): no camp stones.</summary>
        private static bool IsDevSpawn(bool cheated) => cheated || _devSpawn;

        [HarmonyPatch(typeof(ZoneSystem), "SpawnLocation",
            new[] { typeof(ZoneSystem.ZoneLocation), typeof(int), typeof(Vector3), typeof(Quaternion), typeof(ZoneSystem.SpawnMode), typeof(List<GameObject>), typeof(bool) })]
        [HarmonyPostfix]
        private static void ZoneSystem_SpawnLocation_Postfix(ZoneSystem.ZoneLocation location, Vector3 pos, ZoneSystem.SpawnMode mode, bool cheated)
        {
            try
            {
                if (mode == ZoneSystem.SpawnMode.Client || location == null) return;
                if (IsDevSpawn(cheated)) return;
                if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null || WorldGenerator.instance == null) return;
                // ZoneSystem setup copies m_prefab.Name into m_prefabName for every live location (1.0.21); the
                // SoftReference itself is out of reach (no SoftReferenceableAssets reference in the csproj).
                string name = location.m_prefabName;
                if (!WorldTiers.IsCamp(name)) return;
                int count = WorldConfig.StonesPerCamp.Value;
                if (count <= 0 || !PrefabReady()) return;

                int tier = WorldTiers.TierAt(pos);
                List<RuneDef> runes = WorldTiers.StoneRunes(tier, count, Rng, WorldTiers.IsWastesSpot(pos));
                float radius = Mathf.Clamp(location.m_exteriorRadius * 0.4f, 5f, 12f);
                int made = 0;
                for (int i = 0; i < runes.Count; i++)
                {
                    float ang = (float)(Rng.NextDouble() * Math.PI * 2.0);
                    Vector3 p = pos + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * radius;
                    p.y = WorldGenerator.instance.GetHeight(p.x, p.z);   // headless-safe world height; the owner seats it exactly
                    Quaternion yaw = Quaternion.Euler(0f, Rng.Next(0, 360), 0f);
                    if (CreateStone(p, yaw, runes[i], true) != null) made++;
                }
                RunicConfig.LogDebug($"World: camp '{name}' (tier {tier}) got {made} rune stone(s).");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: placing rune stones at a new camp failed: " + ex);
            }
        }

        // ---------------------------------------------------------------- the ZDO

        /// <summary>The stone prefab is in the scene's table, so clients can build it from the ZDO (VALtima
        /// Moongates/MoongateSeeder.cs:108: a prefab the clients cannot resolve is retried by them for ever).</summary>
        private static bool PrefabReady() => ZNetScene.instance != null && ZNetScene.instance.HasPrefab(RuneStonePrefab.Hash);

        /// <summary>A persistent rune stone ZDO, written key by key; the engine hands it to the nearest client,
        /// which builds the object from it.</summary>
        internal static ZDO CreateStone(Vector3 pos, Quaternion rot, RuneDef rune, bool needsSnap)
        {
            if (rune == null || ZDOMan.instance == null || !PrefabReady()) return null;
            int hash = RuneStonePrefab.Hash;
            ZDO z = ZDOMan.instance.CreateNewZDO(pos, hash);
            z.SetPrefab(hash);                 // CreateNewZDO does not store it
            z.SetPosition(pos);
            z.SetRotation(rot);
            z.Persistent = true;               // ZNetView.Awake does not re-apply the prefab's flag to a ZDO it adopts
            z.Distant = false;
            z.Type = ZDO.ObjectType.Default;
            z.Set(RunicIds.ZdoStoneRune, rune.Id);
            z.Set(ZdoNeedsSnap, needsSnap ? 1 : 0);
            ZDOMan.instance.SetDirtySector(z);
            return z;
        }
    }
}
