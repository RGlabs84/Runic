// Builds runic_assets, the AssetBundle Runic.dll embeds (csproj: Assets/Bundles/** -> Runic.Bundles.<file>).
// Run through unity/build-bundle.sh (Blender -> FBX -> this -> copy). Unity 6000.0.61f1, StandaloneWindows64: the
// editor and target Valheim 1.0.21's bundles are built with, as TerroritySmellatory / YggdrasilsReckoning do (a
// StandaloneWindows64 bundle loads on Linux clients too: SKINNED-CHARACTER-BUNDLE-FACTS §6).
//
// What goes in, and what deliberately does not:
//   - Assets/Runic/RuneStone.fbx  (meshes "RuneStone", 3 submeshes Stone/Groove/Panel, and "RuneStone_Collider")
//   - Assets/Runic/Runic_RuneStoneModel.prefab: MeshFilter + MeshRenderer (3 EMPTY material slots) + a convex
//     MeshCollider on the collider mesh. No scripts, no shaders, no materials, no textures: Runic dresses the stone
//     at runtime from a Valheim donor material (VANILLA-PIECE-INTEROP-FACTS §8), so the bundle carries nothing
//     that could turn pink or fail to resolve a MonoScript.
//   - Assets/Runic/Station/<Name>.fbx for the Runic station and its 7 extensions (Runic_Station, Runic_Station_Ext2..8),
//     exported by unity/blender/make_station.py from the owner-approved geometry (unity/blender/approved/v2). Each one
//     becomes Assets/Runic/Station/<Name>.asset (the mesh with its submeshes re-ordered by SlotTag, see Canonical
//     below) and Assets/Runic/Station/<Name>_Model.prefab: MeshFilter + MeshRenderer (one EMPTY material slot per
//     model slot) + a convex MeshCollider on <Name>_Collider. Geometry only, like the rune stone:
//     Features/Items/StationLook.cs dresses every slot at runtime from the vanilla donor materials in
//     unity/blender/station_materials.json (shipped inside Runic.dll as Runic.Data.station_materials.json).
//   - Assets/Runic/Armor/<Class>_T<t>_<part>.fbx: the 60 chosen class-armour pieces (see "the class armour" below).
// The artefact is checked by OPENING it and listing what is inside, not by the exit code.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class BuildRunicBundle
{
    private const string Fbx = "Assets/Runic/RuneStone.fbx";
    private const string PrefabPath = "Assets/Runic/Runic_RuneStoneModel.prefab";
    private const string PrefabName = "Runic_RuneStoneModel";
    private const string MeshAssetPath = "Assets/Runic/RuneStone.asset";   // file name = mesh name (CreateAsset renames the mesh to it)
    private const string MeshName = "RuneStone";
    private const string ColliderName = "RuneStone_Collider";
    private const string BundleName = "runic_assets";

    // The Runic station and its extensions, with each model's slot count (the slot lists in make_station.py and the
    // per-model keys of station_materials.json, in that order: SlotTag = UV1.x = the index in that list).
    private const string StationDir = "Assets/Runic/Station";
    private static readonly (string Name, int Slots)[] StationModels =
    {
        ("Runic_Station", 8),        // Wood, Stone, Metal, Cloth, Bone, Glyph_Freyr, Glyph_Heimdall, Glyph_Tyr
        ("Runic_Station_Ext2", 6),   // Wood, Stone, Metal, Cloth, Bone, Glyph
        ("Runic_Station_Ext3", 6),   // Wood, Stone, Metal, Cloth, Bone, Glyph
        ("Runic_Station_Ext4", 5),   // Wood, Stone, Metal, Cloth, Glyph
        ("Runic_Station_Ext5", 4),   // Wood, Metal, Cloth, Glyph
        ("Runic_Station_Ext6", 6),   // Wood, Stone, Metal, Cloth, Bone, Glyph
        ("Runic_Station_Ext7", 5),   // Wood, Stone, Metal, Cloth, Glyph
        ("Runic_Station_Ext8", 5),   // Wood, Stone, Metal, Cloth, Glyph
    };
    private static string StationFbx(string name) => $"{StationDir}/{name}.fbx";
    private static string StationMeshPath(string name) => $"{StationDir}/{name}.asset";
    private static string StationPrefabPath(string name) => $"{StationDir}/{name}_Model.prefab";
    internal static string StationPrefabName(string name) => name + "_Model";
    private const string OutputFolder = "Build";

    [MenuItem("Runic/Build runic_assets")]
    public static void Build()
    {
        // HEADLESS-AND-EMPTY-SERVER-FACTS §1: nothing here blits a texture today, but the guard costs nothing and
        // stops a future texture bake from silently shipping blank.
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Debug.LogWarning("[RunicBundle] no graphics device (-nographics): fine for meshes only, NOT for any texture bake");

        if (!File.Exists(Fbx)) throw new Exception($"[RunicBundle] {Fbx} missing: run unity/blender/make_runestone.py first");
        AssetDatabase.ImportAsset(Fbx, ImportAssetOptions.ForceUpdate);
        ConfigureModel();

        Mesh mesh = SubAsset<Mesh>(MeshName);
        Mesh collider = SubAsset<Mesh>(ColliderName);
        if (mesh == null || collider == null) throw new Exception($"[RunicBundle] meshes not found in {Fbx}: {string.Join(", ", AssetDatabase.LoadAllAssetsAtPath(Fbx).Select(a => a.GetType().Name + ":" + a.name))}");
        Report(mesh);
        mesh = Canonical(mesh);
        Report(mesh);
        Debug.Log($"[RunicBundle] collider mesh: {collider.vertexCount} verts, {collider.triangles.Length / 3} tris, bounds {collider.bounds.size}");

        MakePrefab(mesh, collider);

        var assets = new List<string> { PrefabPath, MeshAssetPath };
        foreach (var (name, slots) in StationModels)
            assets.AddRange(BuildStationModel(name, slots));
        foreach (ArmorPiece piece in ReadArmorPieces())
            assets.AddRange(BuildArmorPiece(piece));

        Directory.CreateDirectory(OutputFolder);
        // The prefabs and their canonical meshes; the collider meshes come along as the prefabs' dependencies. The FBX
        // files themselves are NOT listed, so their importer-ordered meshes never ship beside the canonical ones.
        var build = new AssetBundleBuild { assetBundleName = BundleName, assetNames = assets.ToArray() };
        AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(OutputFolder, new[] { build },
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, BuildTarget.StandaloneWindows64);
        string path = Path.Combine(OutputFolder, BundleName);
        long bytes = File.Exists(path) ? new FileInfo(path).Length : 0;
        if (manifest == null || bytes == 0) throw new Exception("[RunicBundle] the bundle is missing or empty after the build: see the errors above");
        Verify(path, bytes);
    }

    private static void ConfigureModel()
    {
        var mi = AssetImporter.GetAtPath(Fbx) as ModelImporter;
        if (mi == null) throw new Exception($"[RunicBundle] {Fbx} did not import as a model");
        mi.globalScale = 1f;                    // Blender exported FBX_SCALE_ALL: 1 unit = 1 m
        mi.useFileScale = true;
        mi.bakeAxisConversion = false;          // the axis turn is already baked into the vertices by the exporter
        mi.animationType = ModelImporterAnimationType.None;
        mi.importAnimation = false;
        mi.importCameras = false;
        mi.importLights = false;
        mi.importBlendShapes = false;
        mi.materialImportMode = ModelImporterMaterialImportMode.None;
        mi.isReadable = true;                   // the mod measures the panel from the vertices at runtime
        mi.meshCompression = ModelImporterMeshCompression.Off;
        mi.importNormals = ModelImporterNormals.Calculate;
        mi.normalCalculationMode = ModelImporterNormalCalculationMode.AreaAndAngleWeighted;
        mi.normalSmoothingAngle = 50f;          // weathered body smooth, groove walls crisp
        mi.importTangents = ModelImporterTangents.CalculateMikk;
        mi.weldVertices = true;
        mi.optimizeMeshPolygons = true;
        mi.optimizeMeshVertices = true;
        mi.generateSecondaryUV = false;         // UV1 carries the panel square: keep it
        mi.SaveAndReimport();
    }

    private static T SubAsset<T>(string name) where T : UnityEngine.Object =>
        AssetDatabase.LoadAllAssetsAtPath(Fbx).OfType<T>().FirstOrDefault(a => a.name == name);

    private static void Report(Mesh mesh)
    {
        Bounds b = mesh.bounds;
        Debug.Log($"[RunicBundle] mesh {mesh.name}: {mesh.vertexCount} verts, {mesh.triangles.Length / 3} tris, {mesh.subMeshCount} submeshes, " +
                  $"bounds min {b.min.ToString("F3")} max {b.max.ToString("F3")}, readable {mesh.isReadable}, uv2 {(mesh.uv2 != null && mesh.uv2.Length > 0)}");
        if (mesh.subMeshCount != 3) throw new Exception($"[RunicBundle] expected 3 submeshes (Stone, Groove, Panel), got {mesh.subMeshCount}");
        if (b.size.y < b.size.x || b.size.y < b.size.z) throw new Exception($"[RunicBundle] the stone is not standing on +Y: size {b.size}");
        if (b.size.y < 1.8f || b.size.y > 2.6f) throw new Exception($"[RunicBundle] unexpected height {b.size.y:F3} m: an FBX unit-scale problem?");
        Vector3[] v = mesh.vertices, n = mesh.normals;
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            int[] tri = mesh.GetTriangles(s);
            var used = new HashSet<int>(tri);
            Vector3 c = Vector3.zero, nn = Vector3.zero;
            foreach (int i in used) { c += v[i]; nn += n[i]; }
            c /= Math.Max(1, used.Count);
            Debug.Log($"[RunicBundle]   submesh {s}: {tri.Length / 3} tris, centre {c.ToString("F3")}, mean normal {nn.normalized.ToString("F2")}");
        }
    }

    // Unity's FBX import does NOT keep Blender's material-slot order for the submeshes (measured: Groove and Panel
    // came out swapped). Re-order them into a mesh asset by what they ARE, so the runtime can trust
    // 0 = Stone, 1 = Groove, 2 = Panel: Stone has the most triangles, Panel is the one whose UV1 spans the unit
    // square (the Blender script puts every other face at UV1 = 0,0), Groove is the rest.
    private static Mesh Canonical(Mesh src)
    {
        Vector2[] uv1 = src.uv2;
        if (uv1 == null || uv1.Length != src.vertexCount) throw new Exception("[RunicBundle] the mesh has no UV1 (PanelUV) channel");
        int stone = -1, panel = -1, groove = -1;
        int most = -1;
        for (int s = 0; s < src.subMeshCount; s++)
        {
            int n = src.GetTriangles(s).Length;
            if (n > most) { most = n; stone = s; }
        }
        for (int s = 0; s < src.subMeshCount; s++)
        {
            if (s == stone) continue;
            float span = src.GetTriangles(s).Select(i => uv1[i]).Max(u => Mathf.Max(u.x, u.y));
            if (span > 0.9f && panel < 0) panel = s; else groove = s;
        }
        if (stone < 0 || panel < 0 || groove < 0) throw new Exception($"[RunicBundle] could not identify the submeshes (stone {stone}, groove {groove}, panel {panel})");
        Debug.Log($"[RunicBundle] FBX submesh order: stone {stone}, groove {groove}, panel {panel} -> canonical 0, 1, 2");
        Mesh m = UnityEngine.Object.Instantiate(src);
        m.name = MeshName;
        m.subMeshCount = 3;
        m.SetTriangles(src.GetTriangles(stone), 0, false);
        m.SetTriangles(src.GetTriangles(groove), 1, false);
        m.SetTriangles(src.GetTriangles(panel), 2, false);
        m.RecalculateBounds();
        m.UploadMeshData(false);   // keep it readable
        if (AssetDatabase.LoadAssetAtPath<Mesh>(MeshAssetPath) != null) AssetDatabase.DeleteAsset(MeshAssetPath);
        AssetDatabase.CreateAsset(m, MeshAssetPath);
        AssetDatabase.SaveAssets();
        return AssetDatabase.LoadAssetAtPath<Mesh>(MeshAssetPath);
    }

    private static void MakePrefab(Mesh mesh, Mesh collider)
    {
        var go = new GameObject(PrefabName);
        try
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = new Material[3];       // filled at runtime from a Valheim donor
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = collider;
            mc.convex = true;
            PrefabUtility.SaveAsPrefabAsset(go, PrefabPath, out bool ok);
            if (!ok) throw new Exception($"[RunicBundle] could not save {PrefabPath}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
        AssetDatabase.ImportAsset(PrefabPath, ImportAssetOptions.ForceUpdate);
    }

    // ------------------------------------------------------------------------------------------ the Runic station

    /// <summary>One station model: import settings, the SlotTag-ordered mesh asset and the geometry-only prefab. Returns
    /// the asset paths to put in the bundle.</summary>
    private static string[] BuildStationModel(string name, int slots)
    {
        string fbx = StationFbx(name);
        if (!File.Exists(fbx)) throw new Exception($"[RunicBundle] {fbx} missing: run unity/blender/make_station.py first");
        AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceUpdate);
        ConfigureStationModel(fbx);
        Mesh[] meshes = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Mesh>().ToArray();
        Mesh src = meshes.FirstOrDefault(m => m.name == name);
        Mesh collider = meshes.FirstOrDefault(m => m.name == name + "_Collider");
        if (src == null || collider == null)
            throw new Exception($"[RunicBundle] {fbx}: meshes '{name}' and '{name}_Collider' expected, found: {string.Join(", ", meshes.Select(m => m.name))}");
        Mesh mesh = StationCanonical(src, name, slots);
        ReportStation(mesh, collider, slots);
        MakeModelPrefab(StationPrefabName(name), StationPrefabPath(name), mesh, collider, slots);
        return new[] { StationPrefabPath(name), StationMeshPath(name) };
    }

    private static void ConfigureStationModel(string fbx)
    {
        var mi = AssetImporter.GetAtPath(fbx) as ModelImporter;
        if (mi == null) throw new Exception($"[RunicBundle] {fbx} did not import as a model");
        mi.globalScale = 1f;                    // FBX_SCALE_ALL: 1 unit = 1 m
        mi.useFileScale = true;
        mi.bakeAxisConversion = false;          // the exporter baked Z-up -> Y-up into the vertices
        mi.animationType = ModelImporterAnimationType.None;
        mi.importAnimation = false;
        mi.importCameras = false;
        mi.importLights = false;
        mi.importBlendShapes = false;
        mi.importVisibility = false;
        mi.materialImportMode = ModelImporterMaterialImportMode.None;   // the runtime assigns the donor materials
        mi.isReadable = true;                   // the runtime checks the slot tags; the MeshCollider cooks from it
        mi.meshCompression = ModelImporterMeshCompression.Off;   // UV0 carries world-scaled tiling and the glyph depth
        // The approved shading: make_station.py smooths every face and marks edges sharp above 50 degrees, and the FBX
        // carries those split normals. Importing them keeps the look of the approved renders.
        mi.importNormals = ModelImporterNormals.Import;
        mi.importTangents = ModelImporterTangents.CalculateMikk;   // Custom/Piece uses the donor normal maps
        mi.weldVertices = true;
        mi.optimizeMeshPolygons = true;
        mi.optimizeMeshVertices = true;
        mi.generateSecondaryUV = false;         // UV1 carries the SlotTag: keep it
        mi.SaveAndReimport();
    }

    // Unity's FBX import does not keep Blender's slot order for the submeshes (measured on the rune stone). Every
    // vertex of a station model carries its slot index in UV1.x (SlotTag, make_station.py), so the submeshes are put
    // back in slot order by that tag: submesh i = slot i of the model's slot list, for certain.
    private static Mesh StationCanonical(Mesh src, string name, int slots)
    {
        Vector2[] tag = src.uv2;
        if (tag == null || tag.Length != src.vertexCount) throw new Exception($"[RunicBundle] {name}: no UV1 (SlotTag) channel");
        var bySlot = new int[slots][];
        var order = new List<string>();
        for (int s = 0; s < src.subMeshCount; s++)
        {
            int[] tri = src.GetTriangles(s);
            if (tri.Length == 0) continue;
            var tags = new HashSet<int>(tri.Select(i => Mathf.RoundToInt(tag[i].x)));
            if (tags.Count != 1) throw new Exception($"[RunicBundle] {name}: imported submesh {s} mixes slot tags {string.Join(",", tags)}");
            int t = tags.First();
            if (t < 0 || t >= slots) throw new Exception($"[RunicBundle] {name}: slot tag {t} outside 0..{slots - 1}");
            if (bySlot[t] != null) throw new Exception($"[RunicBundle] {name}: two imported submeshes carry slot tag {t}");
            bySlot[t] = tri;
            order.Add($"{s}->{t}");
        }
        for (int t = 0; t < slots; t++)
            if (bySlot[t] == null) throw new Exception($"[RunicBundle] {name}: no faces carry slot tag {t}");
        Debug.Log($"[RunicBundle] {name}: FBX submesh -> slot: {string.Join(" ", order)}");
        Mesh m = UnityEngine.Object.Instantiate(src);
        m.name = name;
        m.subMeshCount = slots;
        for (int t = 0; t < slots; t++) m.SetTriangles(bySlot[t], t, false);
        m.RecalculateBounds();
        m.UploadMeshData(false);   // keep it readable
        string path = StationMeshPath(name);
        if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null) AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(m, path);
        AssetDatabase.SaveAssets();
        return AssetDatabase.LoadAssetAtPath<Mesh>(path);
    }

    private static void ReportStation(Mesh mesh, Mesh collider, int slots)
    {
        Bounds b = mesh.bounds;
        Vector3[] v = mesh.vertices, n = mesh.normals;
        Vector2[] tag = mesh.uv2;
        var parts = new List<string>();
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            int[] tri = mesh.GetTriangles(s);
            var used = new HashSet<int>(tri);
            if (used.Any(i => Mathf.RoundToInt(tag[i].x) != s)) throw new Exception($"[RunicBundle] {mesh.name}: submesh {s} is not slot {s}");
            Vector3 c = Vector3.zero, nn = Vector3.zero;
            foreach (int i in used) { c += v[i]; nn += n[i]; }
            c /= Math.Max(1, used.Count);
            parts.Add($"{s}: {tri.Length / 3} tris centre {c.ToString("F2")} mean normal {nn.normalized.ToString("F2")}");
        }
        Debug.Log($"[RunicBundle] station mesh {mesh.name}: {mesh.vertexCount} verts, {mesh.triangles.Length / 3} tris, {mesh.subMeshCount} submeshes, " +
                  $"bounds min {b.min.ToString("F3")} max {b.max.ToString("F3")}, readable {mesh.isReadable}, normals {n.Length}, tangents {mesh.tangents.Length}\n    " +
                  string.Join("\n    ", parts));
        int ctris = collider.triangles.Length / 3;
        Debug.Log($"[RunicBundle] station collider {collider.name}: {collider.vertexCount} verts, {ctris} tris, bounds {collider.bounds.size.ToString("F3")}");
        if (mesh.subMeshCount != slots) throw new Exception($"[RunicBundle] {mesh.name}: {mesh.subMeshCount} submeshes, expected {slots}");
        if (b.size.y < 0.9f || b.size.y > 2.6f) throw new Exception($"[RunicBundle] {mesh.name}: unexpected height {b.size.y:F3} m (an FBX axis or unit problem?)");
        if (Mathf.Abs(b.min.y) > 0.05f) throw new Exception($"[RunicBundle] {mesh.name}: the origin is not at ground level (min y {b.min.y:F3})");
        if (ctris == 0 || ctris > 255) throw new Exception($"[RunicBundle] {collider.name}: {ctris} tris, a convex MeshCollider allows 1..255");
    }

    private static void MakeModelPrefab(string prefabName, string prefabPath, Mesh mesh, Mesh collider, int slots)
    {
        var go = new GameObject(prefabName);
        try
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = new Material[slots];   // filled at runtime from the Valheim donors
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = collider;
            mc.convex = true;
            PrefabUtility.SaveAsPrefabAsset(go, prefabPath, out bool ok);
            if (!ok) throw new Exception($"[RunicBundle] could not save {prefabPath}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
        AssetDatabase.ImportAsset(prefabPath, ImportAssetOptions.ForceUpdate);
    }

    private static void VerifyStation(AssetBundle bundle, List<string> problems)
    {
        foreach (var (name, slots) in StationModels)
        {
            var prefab = bundle.LoadAsset<GameObject>(StationPrefabName(name));
            if (prefab == null) { problems.Add($"no prefab '{StationPrefabName(name)}'"); continue; }
            var mf = prefab.GetComponent<MeshFilter>();
            var mr = prefab.GetComponent<MeshRenderer>();
            var mc = prefab.GetComponent<MeshCollider>();
            Mesh m = mf != null ? mf.sharedMesh : null;
            if (m == null) { problems.Add($"{name}: no mesh"); continue; }
            if (m.name != name) problems.Add($"{name}: mesh is '{m.name}'");
            if (!m.isReadable) problems.Add($"{name}: mesh not readable");
            if (m.subMeshCount != slots) problems.Add($"{name}: {m.subMeshCount} submeshes, expected {slots}");
            else
            {
                Vector2[] tag = m.uv2;
                for (int s = 0; s < slots; s++)
                    if (m.GetTriangles(s).Any(i => Mathf.RoundToInt(tag[i].x) != s)) problems.Add($"{name}: submesh {s} is not slot {s}");
            }
            if (mr == null || mr.sharedMaterials.Length != slots) problems.Add($"{name}: renderer has {(mr != null ? mr.sharedMaterials.Length : -1)} material slots, expected {slots}");
            if (mc == null || mc.sharedMesh == null || !mc.convex || mc.sharedMesh.name != name + "_Collider") problems.Add($"{name}: no convex collider on '{name}_Collider'");
            if (prefab.GetComponents<MonoBehaviour>().Length > 0) problems.Add($"{name}: prefab carries a MonoBehaviour");
            Debug.Log($"[RunicBundle] prefab {prefab.name}: mesh {m.name} ({m.vertexCount} verts, {m.subMeshCount} submeshes, bounds {m.bounds.size.ToString("F2")}), collider {mc?.sharedMesh?.name} convex {mc?.convex}");
        }
    }

    private static void Verify(string path, long bytes)
    {
        AssetBundle.UnloadAllAssetBundles(true);
        var bundle = AssetBundle.LoadFromFile(path);
        if (bundle == null) throw new Exception("[RunicBundle] the built bundle does not open");
        var problems = new List<string>();
        try
        {
            string[] names = bundle.GetAllAssetNames();
            Debug.Log($"[RunicBundle] built {path}: {bytes} bytes, {names.Length} asset(s): {string.Join(", ", names)}");
            var all = bundle.LoadAllAssets();
            Debug.Log($"[RunicBundle] objects: {string.Join(", ", all.Select(o => o.GetType().Name + ":" + o.name))}");
            if (all.Any(o => o is MonoScript || o is Shader || o is Material || o is Texture))
                problems.Add("the bundle carries a script, shader, material or texture: it must carry geometry only");
            var prefab = bundle.LoadAsset<GameObject>(PrefabName);
            var mf = prefab != null ? prefab.GetComponent<MeshFilter>() : null;
            var mc = prefab != null ? prefab.GetComponent<MeshCollider>() : null;
            if (prefab == null) problems.Add($"no prefab '{PrefabName}'");
            else
            {
                if (mf == null || mf.sharedMesh == null) problems.Add("prefab has no mesh");
                else if (mf.sharedMesh.subMeshCount != 3) problems.Add($"prefab mesh has {mf.sharedMesh.subMeshCount} submeshes");
                else if (!mf.sharedMesh.isReadable) problems.Add("prefab mesh is not readable");
                if (mc == null || mc.sharedMesh == null) problems.Add("prefab has no MeshCollider mesh");
                if (prefab.GetComponents<MonoBehaviour>().Length > 0) problems.Add("prefab carries a MonoBehaviour");
                Debug.Log($"[RunicBundle] prefab {prefab.name}: mesh {mf?.sharedMesh?.name} ({mf?.sharedMesh?.vertexCount} verts), collider {mc?.sharedMesh?.name} convex {mc?.convex}");
            }
            var meshes = all.OfType<Mesh>().Select(m => m.name).ToArray();
            if (!meshes.Contains(MeshName)) problems.Add($"no mesh '{MeshName}' in the bundle: {string.Join(", ", meshes)}");
            if (mc != null && mc.sharedMesh != null && mc.sharedMesh.name != ColliderName) problems.Add($"the collider mesh is '{mc.sharedMesh.name}'");
            if (mf != null && mf.sharedMesh != null && mf.sharedMesh.subMeshCount == 3)
            {
                Vector2[] uv1 = mf.sharedMesh.uv2;
                float span = mf.sharedMesh.GetTriangles(2).Select(i => uv1[i]).Max(u => Mathf.Max(u.x, u.y));
                if (span < 0.9f) problems.Add("submesh 2 is not the panel (its UV1 does not span the unit square)");
            }
            VerifyStation(bundle, problems);
            VerifyArmor(bundle, problems);
        }
        finally
        {
            bundle.Unload(true);
        }
        if (problems.Count > 0) throw new Exception("[RunicBundle] the bundle is wrong:\n  " + string.Join("\n  ", problems));
        Debug.Log("[RunicBundle] bundle verified");
    }

    // ------------------------------------------------------------------------------------------ the class armour

    // ASSET-001/002 (owner-approved 2026-11-17/18): the 60 chosen pieces, copied by build-bundle.sh from unity/blender/out/armor
    // into Assets/Runic/Armor, listed in unity/ArmorPieces.tsv (name, slots, slot_tris, worn_with, bone; from armor_attach.json).
    // Each becomes Assets/Runic/Armor/<name>.asset (the mesh, submesh i = slot i of the manifest's slot list) and
    // <name>_Model.prefab: MeshFilter + MeshRenderer with one EMPTY material slot per slot, no collider (worn pieces never
    // collide; VisEquipment disables colliders on attachments anyway). Features/Items/ArmorModels.cs builds the materials.
    // The armour FBX files carry no SlotTag channel: their submeshes are identified by the FBX material NAMES (make_armor.py
    // names each material after its slot), read from the importer's own materials, and every submesh's triangle count must
    // equal the manifest's slot_tris. The importer's materials stay inside the FBX asset and never reach the bundle (the
    // prefab references only the new mesh; Verify fails on any Material in the bundle).
    private const string ArmorDir = "Assets/Runic/Armor";
    internal static string ArmorPrefabName(string name) => name + "_Model";

    private sealed class ArmorPiece
    {
        public string Name;
        public string[] Slots;
        public int[] Tris;
    }

    private static List<ArmorPiece> ReadArmorPieces()
    {
        string tsv = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "ArmorPieces.tsv");
        if (!File.Exists(tsv)) throw new Exception($"[RunicBundle] {tsv} missing: run unity/build-bundle.sh (it writes the armour piece list)");
        var list = new List<ArmorPiece>();
        foreach (string line in File.ReadAllLines(tsv))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string[] f = line.Split('\t');
            if (f.Length < 3) throw new Exception($"[RunicBundle] bad ArmorPieces.tsv line: {line}");
            list.Add(new ArmorPiece { Name = f[0], Slots = f[1].Split(','), Tris = f[2].Split(',').Select(int.Parse).ToArray() });
        }
        if (list.Count != 60) throw new Exception($"[RunicBundle] expected 60 armour pieces in ArmorPieces.tsv, found {list.Count}");
        return list;
    }

    private static string[] BuildArmorPiece(ArmorPiece p)
    {
        string fbx = $"{ArmorDir}/{p.Name}.fbx";
        if (!File.Exists(fbx)) throw new Exception($"[RunicBundle] {fbx} missing: build-bundle.sh copies it from unity/blender/out/armor");
        AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceUpdate);
        var mi = AssetImporter.GetAtPath(fbx) as ModelImporter;
        if (mi == null) throw new Exception($"[RunicBundle] {fbx} did not import as a model");
        mi.globalScale = 1f;                    // FBX_SCALE_ALL: 1 unit = 1 m (Visual-space metres under the anchor)
        mi.useFileScale = true;
        mi.bakeAxisConversion = false;          // the exporter baked the axis turn into the vertices (like the rune stone)
        mi.animationType = ModelImporterAnimationType.None;
        mi.importAnimation = false;
        mi.importCameras = false;
        mi.importLights = false;
        mi.importBlendShapes = false;
        mi.importVisibility = false;
        // Materials ARE imported, only to read their names (= the slot names) in submesh order; nothing references them.
        mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
        mi.materialName = ModelImporterMaterialName.BasedOnMaterialName;
        mi.materialSearch = ModelImporterMaterialSearch.Local;
        mi.isReadable = true;
        mi.meshCompression = ModelImporterMeshCompression.Off;   // UV0 carries the tiling and the glyph depth
        mi.importNormals = ModelImporterNormals.Import;          // the approved shading (make_armor.py's face/edge smoothing)
        mi.importTangents = ModelImporterTangents.CalculateMikk; // Custom/Creature samples our normal maps
        mi.weldVertices = true;
        mi.optimizeMeshPolygons = true;
        mi.optimizeMeshVertices = true;
        mi.generateSecondaryUV = false;
        mi.SaveAndReimport();

        var root = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
        if (root == null) throw new Exception($"[RunicBundle] {fbx}: no model root");
        // SKINNED-CHARACTER-BUNDLE-FACTS §2: list EVERY renderer; a second one is stray geometry.
        Renderer[] rs = root.GetComponentsInChildren<Renderer>(true);
        if (rs.Length != 1 || !(rs[0] is MeshRenderer))
            throw new Exception($"[RunicBundle] {p.Name}: expected one MeshRenderer, found {string.Join(", ", rs.Select(r => r.GetType().Name + ":" + r.name))}");
        var mr0 = (MeshRenderer)rs[0];
        Mesh src = mr0.GetComponent<MeshFilter>()?.sharedMesh;
        if (src == null) throw new Exception($"[RunicBundle] {p.Name}: no mesh");
        Matrix4x4 m = root.transform.worldToLocalMatrix * mr0.transform.localToWorldMatrix;
        if (!Near(m, Matrix4x4.identity)) throw new Exception($"[RunicBundle] {p.Name}: the mesh node is not at identity in the FBX ({m})");

        string[] names = mr0.sharedMaterials.Select(x => x != null ? x.name.Split('.')[0].Trim() : "").ToArray();
        if (names.Length != src.subMeshCount) throw new Exception($"[RunicBundle] {p.Name}: {src.subMeshCount} submeshes but {names.Length} materials");
        var bySlot = new int[p.Slots.Length][];
        var order = new List<string>();
        for (int s = 0; s < names.Length; s++)
        {
            int t = Array.IndexOf(p.Slots, names[s]);
            if (t < 0) throw new Exception($"[RunicBundle] {p.Name}: submesh {s} has material '{names[s]}', not one of the slots {string.Join(",", p.Slots)}");
            if (bySlot[t] != null) throw new Exception($"[RunicBundle] {p.Name}: two submeshes carry slot {names[s]}");
            bySlot[t] = src.GetTriangles(s);
            order.Add($"{s}:{names[s]}->{t}");
        }
        for (int t = 0; t < p.Slots.Length; t++)
        {
            if (bySlot[t] == null) throw new Exception($"[RunicBundle] {p.Name}: no submesh for slot {p.Slots[t]}");
            if (bySlot[t].Length / 3 != p.Tris[t])
                throw new Exception($"[RunicBundle] {p.Name}: slot {p.Slots[t]} has {bySlot[t].Length / 3} tris, armor_attach.json says {p.Tris[t]}");
        }
        Mesh mesh = UnityEngine.Object.Instantiate(src);
        mesh.name = p.Name;
        mesh.subMeshCount = p.Slots.Length;
        for (int t = 0; t < p.Slots.Length; t++) mesh.SetTriangles(bySlot[t], t, false);
        mesh.RecalculateBounds();
        mesh.UploadMeshData(false);   // keep it readable
        string meshPath = $"{ArmorDir}/{p.Name}.asset";
        if (AssetDatabase.LoadAssetAtPath<Mesh>(meshPath) != null) AssetDatabase.DeleteAsset(meshPath);
        AssetDatabase.CreateAsset(mesh, meshPath);
        AssetDatabase.SaveAssets();
        mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        Bounds b = mesh.bounds;
        Debug.Log($"[RunicBundle] armour {p.Name}: {mesh.vertexCount} verts, {mesh.triangles.Length / 3} tris, slots {string.Join(" ", order)}, " +
                  $"bounds centre {b.center.ToString("F4")} size {b.size.ToString("F3")}, normals {mesh.normals.Length}, tangents {mesh.tangents.Length}");
        // Plates are centred on their own bounding box (FACTS 8b); helmets are modelled in Helmet_attach space.
        if (!p.Name.EndsWith("_helmet") && b.center.magnitude > 0.002f)
            throw new Exception($"[RunicBundle] {p.Name}: a plate is not centred on its bounds ({b.center.ToString("F4")}): an axis or export problem?");
        if (b.size.magnitude < 0.05f || b.size.magnitude > 1.5f)
            throw new Exception($"[RunicBundle] {p.Name}: unexpected size {b.size.ToString("F3")} m (an FBX unit problem?)");

        string prefabPath = $"{ArmorDir}/{ArmorPrefabName(p.Name)}.prefab";
        var go = new GameObject(ArmorPrefabName(p.Name));
        try
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = new Material[p.Slots.Length];   // filled at runtime (armor_materials.json)
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;
            PrefabUtility.SaveAsPrefabAsset(go, prefabPath, out bool ok);
            if (!ok) throw new Exception($"[RunicBundle] could not save {prefabPath}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
        AssetDatabase.ImportAsset(prefabPath, ImportAssetOptions.ForceUpdate);
        return new[] { prefabPath, meshPath };
    }

    private static bool Near(Matrix4x4 a, Matrix4x4 b)
    {
        for (int i = 0; i < 16; i++) if (Mathf.Abs(a[i] - b[i]) > 1e-4f) return false;
        return true;
    }

    private static void VerifyArmor(AssetBundle bundle, List<string> problems)
    {
        int ok = 0;
        foreach (ArmorPiece p in ReadArmorPieces())
        {
            var prefab = bundle.LoadAsset<GameObject>(ArmorPrefabName(p.Name));
            if (prefab == null) { problems.Add($"no prefab '{ArmorPrefabName(p.Name)}'"); continue; }
            Mesh m = prefab.GetComponent<MeshFilter>()?.sharedMesh;
            var mr = prefab.GetComponent<MeshRenderer>();
            if (m == null) { problems.Add($"{p.Name}: no mesh"); continue; }
            if (m.name != p.Name) problems.Add($"{p.Name}: mesh is '{m.name}'");
            if (!m.isReadable) problems.Add($"{p.Name}: mesh not readable");
            if (m.subMeshCount != p.Slots.Length) problems.Add($"{p.Name}: {m.subMeshCount} submeshes, expected {p.Slots.Length}");
            else
                for (int t = 0; t < p.Slots.Length; t++)
                    if (m.GetTriangles(t).Length / 3 != p.Tris[t]) problems.Add($"{p.Name}: submesh {t} ({p.Slots[t]}) has {m.GetTriangles(t).Length / 3} tris, expected {p.Tris[t]}");
            if (mr == null || mr.sharedMaterials.Length != p.Slots.Length) problems.Add($"{p.Name}: renderer has {(mr != null ? mr.sharedMaterials.Length : -1)} slots");
            if (prefab.GetComponentsInChildren<Collider>(true).Length > 0) problems.Add($"{p.Name}: carries a collider");
            if (prefab.GetComponents<MonoBehaviour>().Length > 0) problems.Add($"{p.Name}: carries a MonoBehaviour");
            ok++;
        }
        Debug.Log($"[RunicBundle] armour: {ok} of 60 piece prefabs checked");
    }
}
