// Into a single-player world without the menus (RunicAutoTest WorldEntry), then the STAGES: a flat, dry spot of the wanted
// biome found from the world generator (no zone needs to be loaded to search), the player teleported there, and the stage's
// frame computed from the sun so the camera stands on the lit side (FACTS "Light: put the camera on the sun's side").
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Splatform;
using UnityEngine;

namespace RunicFilm
{
    public partial class Film
    {
        /// <summary>A stage as found in this world: its ground origin and its frame (sun on the -Right side).</summary>
        internal sealed class StageSpot
        {
            public string Id;
            public Vector3 Origin, Fwd, Right;
            public bool Cleared;
            public Vector3 World(Vector3 local) => Origin + Right * local.x + Vector3.up * local.y + Fwd * local.z;
            public Vector3 Dir(Vector3 local) => Right * local.x + Vector3.up * local.y + Fwd * local.z;
            public Quaternion Rot(Vector3 localDir)
            {
                Vector3 d = Dir(localDir);
                d.y = 0f;
                return Quaternion.LookRotation(d.sqrMagnitude > 1e-4f ? d.normalized : Fwd);
            }
        }

        static readonly Dictionary<string, StageSpot> spots = new Dictionary<string, StageSpot>(StringComparer.OrdinalIgnoreCase);
        static StageSpot cur;
        static Vector3 spawnPoint;

        static PlayerProfile EnsureCharacter()
        {
            var profile = new PlayerProfile(CharacterFile, FileHelpers.FileSource.Local);
            if (!profile.Load())
            {
                profile = new PlayerProfile(CharacterFile, FileHelpers.FileSource.Local);
                profile.SetName(Env("RUNIC_FILM_HERO", "Runecarver"));
            }
            profile.m_firstSpawn = false;   // no Valkyrie intro
            profile.Save();
            return profile;
        }

        IEnumerator EnterWorld(Action onDone)
        {
            var profile = EnsureCharacter();
            Game.SetProfile(profile.GetFilename(), profile.m_fileSource);
            SaveSystem.ClearWorldListCache(true);

            global::World world;
            if (SaveSystem.TryGetSaveByName(WorldName, SaveDataType.World, out var save) && !save.IsDeleted)
            {
                world = global::World.LoadWorld(save);
                if (world.m_dataError != global::World.SaveDataError.None) { Log($"world {WorldName}: data error {world.m_dataError}"); yield break; }
            }
            else
            {
                world = new global::World(WorldName, worldSeed) { m_fileSource = FileHelpers.FileSource.Local };
                SaveSystem.SetSaveNumber(0u);
                world.SaveWorldFWLData(DateTime.Now);
                Log($"world {WorldName} created (seed {worldSeed}); its locations generate on the first load");
            }

            FejdStartup.instance.m_world = world;
            ZNet.m_onlineBackend = OnlineBackendType.Steamworks;
            ZNet.SetServer(true, false, false, world.m_name, "", world);
            ZNet.ResetServerHost();
            // While loading, the CPU goes to the world rather than to drawing (FACTS section 8).
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 20;
            FejdStartup.instance.LoadMainScene();

            float t0 = Time.realtimeSinceStartup;
            yield return WaitFor(() => Player.m_localPlayer != null && ZoneSystem.instance != null && ZoneSystem.instance.IsActiveAreaLoaded()
                                       && !Player.m_localPlayer.IsTeleporting(), 1200f);
            if (!waitOk) { Log("no player in a loaded world within 1200 s"); yield break; }
            Application.targetFrameRate = -1;
            Log($"in the world after {Time.realtimeSinceStartup - t0:0} s");
            yield return Sec(8f);
            Player p = Player.m_localPlayer;
            p.SetGodMode(true);
            p.SetGhostMode(true);
            spawnPoint = p.transform.position;
            onDone();
        }

        // ------------------------------------------------------------------------------------------ stages

        IEnumerator EnsureStage(ShotList list, string id)
        {
            if (!list.Stages.TryGetValue(id ?? "", out StageDef def)) throw new Exception("unknown stage " + id);
            ApplyLight(def, null, null);
            if (spots.TryGetValue(id, out StageSpot have))
            {
                if (cur != have || Vector3.Distance(Player.m_localPlayer.transform.position, have.Origin) > 60f)
                    yield return TeleportTo(have.Origin);
                cur = have;
                yield break;
            }

            Vector3 near = spawnPoint;
            if (!string.IsNullOrEmpty(def.NearStage) && spots.TryGetValue(def.NearStage, out StageSpot other)) near = other.Origin;
            bool ok = FindSpot(def, near, out Vector3 at);
            // A bog is rarely flat and dry: relax step by step (rougher ground, shallow water at the edge, a smaller biome
            // margin) rather than lose the shots; the log says which pass found the spot.
            for (int pass = 1; !ok && pass <= 2; pass++)
            {
                var loose = new StageDef
                {
                    Id = def.Id, Biome = def.Biome, MinDistance = def.MinDistance,
                    FlatRadius = def.FlatRadius * (pass == 1 ? 0.8f : 0.6f),
                    FlatTolerance = def.FlatTolerance * (pass == 1 ? 1.7f : 2.5f),
                    MinAboveWater = pass == 1 ? Mathf.Min(def.MinAboveWater, -0.3f) : Mathf.Min(def.MinAboveWater, -0.6f),
                    MaxAboveWater = def.MaxAboveWater + (pass == 1 ? 3f : 8f),
                    BiomeRadius = def.BiomeRadius * (pass == 1 ? 0.6f : 0.4f),
                };
                ok = FindSpot(loose, near, out at);
                Log($"stage {id}: strict search found nothing; relaxed pass {pass} (flat {loose.FlatTolerance:0.0} m over {loose.FlatRadius:0} m, " +
                    $"{loose.MinAboveWater:0.0}-{loose.MaxAboveWater:0} m above the sea, biome {loose.BiomeRadius:0} m): {(ok ? "found" : "nothing")}");
            }
            if (!ok)
                throw new Exception($"no {def.Biome} spot for stage {id} (flat {def.FlatTolerance} m over {def.FlatRadius} m, {def.MinAboveWater}-{def.MaxAboveWater} m above the sea)");
            Log($"stage {id}: {def.Biome} at {V(at)}, {Vector3.Distance(spawnPoint, at):0} m from the spawn");
            yield return TeleportTo(at);

            // The real ground, now that the zone is loaded, and the stage's frame from the actual sun at the stage's hour.
            var spot = new StageSpot { Id = id, Origin = OnGround(at) };
            yield return Frames(3);
            Vector3 sun = SunDirFlat();
            spot.Right = -sun;                                       // the sun on the -x side
            spot.Fwd = Vector3.Cross(spot.Right, Vector3.up).normalized;
            spots[id] = spot;
            cur = spot;
            Log($"stage {id}: origin {V(spot.Origin)}, action axis {V(spot.Fwd)}, sun from {V(sun)}");
            if (def.ClearRadius > 0f)
            {
                int n = ClearVegetation(spot.Origin + spot.Fwd * (def.ClearRadius * 0.3f), def.ClearRadius);
                Log($"stage {id}: cleared {n} trees/rocks/bushes within {def.ClearRadius} m");
            }
        }

        /// <summary>The horizontal direction TOWARD the sun (or moon): EnvMan's light points from the sky into the scene.</summary>
        static Vector3 SunDirFlat()
        {
            Light l = EnvMan.instance != null ? EnvMan.instance.m_dirLight : null;
            Vector3 d = l != null ? -l.transform.forward : Vector3.right;
            d.y = 0f;
            return d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.right;
        }

        static bool FindSpot(StageDef def, Vector3 near, out Vector3 found)
        {
            WorldGenerator wg = WorldGenerator.instance;
            float water = ZoneSystem.instance.m_waterLevel;
            found = Vector3.zero;
            if (wg == null) return false;
            const float step = 48f;
            for (float r = 0f; r <= 7000f; r += step)
            {
                int n = Mathf.Max(1, Mathf.CeilToInt(2f * Mathf.PI * r / step));
                for (int k = 0; k < n; k++)
                {
                    float a = k * 2f * Mathf.PI / n;
                    float x = near.x + Mathf.Cos(a) * r, z = near.z + Mathf.Sin(a) * r;
                    if (def.MinDistance > 0f && new Vector2(x - spawnPoint.x, z - spawnPoint.z).magnitude < def.MinDistance) continue;
                    // Stages never share ground: one stage's cleared arena must not show up in another's shots.
                    if (spots.Values.Any(s => new Vector2(x - s.Origin.x, z - s.Origin.z).magnitude < 150f)) continue;
                    if (!SpotOk(def, wg, water, x, z)) continue;
                    found = new Vector3(x, wg.GetHeight(x, z), z);
                    return true;
                }
            }
            return false;
        }

        static bool SpotOk(StageDef def, WorldGenerator wg, float water, float x, float z)
        {
            if (wg.GetBiome(x, z) != def.Biome) return false;
            for (int j = 0; j < 8; j++)
            {
                float b = j * Mathf.PI / 4f;
                if (wg.GetBiome(x + Mathf.Cos(b) * def.BiomeRadius, z + Mathf.Sin(b) * def.BiomeRadius) != def.Biome) return false;
            }
            float h0 = wg.GetHeight(x, z);
            float lo = h0, hi = h0;
            for (int ring = 1; ring <= 2; ring++)
                for (int j = 0; j < 8; j++)
                {
                    float b = j * Mathf.PI / 4f + ring * 0.39f;
                    float h = wg.GetHeight(x + Mathf.Cos(b) * def.FlatRadius * ring / 2f, z + Mathf.Sin(b) * def.FlatRadius * ring / 2f);
                    lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
                }
            if (hi - lo > def.FlatTolerance) return false;
            return lo - water >= def.MinAboveWater && h0 - water >= 0.15f && h0 - water <= def.MaxAboveWater;   // the centre always dry
        }

        IEnumerator TeleportTo(Vector3 at)
        {
            Player p = Player.m_localPlayer;
            Quaternion rot = p.transform.rotation;
            if (!p.TeleportTo(at + Vector3.up * 1.0f, rot, true))
            {
                yield return Sec(3f);
                p.TeleportTo(at + Vector3.up * 1.0f, rot, true);
            }
            yield return Frames(2);
            yield return WaitFor(() => !p.IsTeleporting() && ZoneSystem.instance.IsActiveAreaLoaded(), 240f);
            if (!waitOk) Log("teleport: still loading after 240 s");
            yield return Sec(4f);   // the objects round the player instantiate over a few seconds
        }

        // ------------------------------------------------------------------------------------------ light

        static GameObject fillGo;

        /// <summary>The stage's hour and weather (EnvMan's debug overrides, as the autotest's phase G), and its fill light.</summary>
        static void ApplyLight(StageDef def, float? day, string env)
        {
            EnvMan e = EnvMan.instance;
            if (e != null)
            {
                e.m_debugTimeOfDay = true;
                e.m_debugTime = day ?? def.Day;
                e.m_debugEnv = env ?? def.Env ?? "";
            }
            float fill = def.Fill;
            if (fill <= 0f) { if (fillGo != null) fillGo.SetActive(false); return; }
            if (fillGo == null)
            {
                fillGo = new GameObject("RunicFilm_Fill");
                UnityEngine.Object.DontDestroyOnLoad(fillGo);
                var l = fillGo.AddComponent<Light>();
                l.type = LightType.Point;
                l.shadows = LightShadows.None;
                l.range = 28f;
            }
            fillGo.SetActive(true);
            var light = fillGo.GetComponent<Light>();
            light.intensity = fill;
            light.color = def.FillColor;
        }

        /// <summary>Called every frame by the camera: the fill light rides 3 m above and 1 m behind the camera.</summary>
        static void PlaceFill(Vector3 camPos, Quaternion camRot)
        {
            if (fillGo != null && fillGo.activeSelf) fillGo.transform.position = camPos + Vector3.up * 3f - camRot * Vector3.forward;
        }

        // ------------------------------------------------------------------------------------------ vegetation

        static readonly Collider[] overlap = new Collider[512];

        /// <summary>Trees, logs, rocks, bushes and pickables round a point, removed the way a player removes them
        /// (ZNetScene.Destroy on the owner, VALHEIM-CLIENT-TEST-DRIVER-FACTS section 4). Never a piece, a creature, an item
        /// or a Runic object.</summary>
        static int ClearVegetation(Vector3 center, float radius)
        {
            int n = Physics.OverlapSphereNonAlloc(center, radius, overlap, ~0, QueryTriggerInteraction.Collide);
            var gone = new HashSet<GameObject>();
            for (int i = 0; i < n; i++)
            {
                GameObject root = VegetationRoot(overlap[i]);
                if (root != null && gone.Add(root)) Remove(root);
            }
            return gone.Count;
        }

        /// <summary>Clears a capsule (the camera's path, or its line of sight to the subject).</summary>
        static int ClearCapsule(Vector3 a, Vector3 b, float radius)
        {
            int n = Physics.OverlapCapsuleNonAlloc(a, b, radius, overlap, ~0, QueryTriggerInteraction.Collide);
            var gone = new HashSet<GameObject>();
            for (int i = 0; i < n; i++)
            {
                GameObject root = VegetationRoot(overlap[i]);
                if (root != null && gone.Add(root)) Remove(root);
            }
            return gone.Count;
        }

        static GameObject VegetationRoot(Collider c)
        {
            if (c == null) return null;
            if (c.GetComponentInParent<Character>() != null || c.GetComponentInParent<Piece>() != null || c.GetComponentInParent<ItemDrop>() != null) return null;
            if (c.GetComponentInParent<Wub_Runic.Features.World.RuneStoneObject>() != null) return null;
            if (c.GetComponentInParent<Location>() != null) return null;   // dungeon entrances, camps: never cut into a location
            Component v = (Component)c.GetComponentInParent<TreeBase>() ?? (Component)c.GetComponentInParent<TreeLog>()
                ?? (Component)c.GetComponentInParent<Destructible>() ?? (Component)c.GetComponentInParent<MineRock>()
                ?? (Component)c.GetComponentInParent<MineRock5>() ?? (Component)c.GetComponentInParent<Pickable>();
            if (v == null) return null;
            ZNetView nv = v.GetComponentInParent<ZNetView>();
            return nv != null ? nv.gameObject : null;
        }

        // ------------------------------------------------------------------------------------------ helpers

        internal static string V(Vector3 v) => $"({v.x.ToString("0.0", IC)}, {v.y.ToString("0.0", IC)}, {v.z.ToString("0.0", IC)})";

        static float Ground(Vector3 p) => ZoneSystem.instance.GetGroundHeight(p);

        static Vector3 OnGround(Vector3 p) => new Vector3(p.x, Ground(p), p.z);

        static void Face(Vector3 dir)
        {
            Player p = Player.m_localPlayer;
            if (p == null || dir.sqrMagnitude < 1e-6f) return;
            dir.Normalize();
            var flat = new Vector3(dir.x, 0f, dir.z);
            if (flat.sqrMagnitude < 1e-6f) flat = p.transform.forward;
            p.m_lookYaw = Quaternion.LookRotation(flat.normalized);
            p.m_lookPitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg, -89f, 89f);
            p.SetLookDir(dir);
            p.transform.rotation = Quaternion.LookRotation(flat.normalized);
        }

        static void PutHero(Vector3 at, Vector3 faceDir)
        {
            Player p = Player.m_localPlayer;
            if (p == null) return;
            at = OnGround(at) + Vector3.up * 0.05f;
            p.transform.position = at;
            if (p.m_body != null) { p.m_body.position = at; p.m_body.linearVelocity = Vector3.zero; }
            Face(faceDir);
        }

        static GameObject Spawn(string prefabName, Vector3 pos, Quaternion rot)
        {
            GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(prefabName) : null;
            if (prefab == null) { Log("no prefab " + prefabName); return null; }
            return UnityEngine.Object.Instantiate(prefab, pos, rot);
        }

        static void Remove(GameObject go)
        {
            if (go == null) return;
            var nv = go.GetComponent<ZNetView>();
            if (nv != null && nv.IsValid())
            {
                if (!nv.IsOwner()) nv.ClaimOwnership();
                ZNetScene.instance.Destroy(go);
            }
            else UnityEngine.Object.Destroy(go);
        }

        static GameObject PlacePiece(string prefabName, Vector3 pos, Quaternion rot)
        {
            GameObject go = Spawn(prefabName, OnGround(pos), rot);
            if (go == null) return null;
            Piece piece = go.GetComponent<Piece>();
            Player p = Player.m_localPlayer;
            try
            {
                if (piece != null && p != null)
                    piece.SetCreator(p.GetPlayerID(), PlatformManager.DistributionPlatform.LocalUser.PlatformUserID);
            }
            catch (Exception e) { Log("SetCreator: " + e.Message); }
            return go;
        }

        static ItemDrop.ItemData Give(string prefab, int amount)
        {
            Player p = Player.m_localPlayer;
            return p.GetInventory().AddItem(prefab, amount, 1, 0, p.GetPlayerID(), p.GetPlayerName(), false);
        }
    }
}
