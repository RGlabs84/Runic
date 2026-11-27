using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// The networked rune stone prefab (RunicIds.RuneStone).
    ///
    /// PRIMARY: our own model from the embedded bundle (<see cref="RuneStoneBundle"/>, built by unity/build-bundle.sh):
    /// a root with ZNetView (persistent), the mesh, its convex MeshCollider and <see cref="RuneStoneObject"/>, dressed
    /// in a vanilla rock material by <see cref="RuneStoneLook"/>. Built under an inactive holder so nothing wakes.
    ///
    /// FALLBACK (no bundle, a bundle that will not open, or no rock material on a client): the cloned vanilla stone
    /// below. Both register the same name/hash, so peers that took different paths still agree on the network.
    ///
    /// Vanilla's RuneStone component only lives on location
    /// prefabs (soft-referenced, not in ZNetScene) and has no ZNetView, so the visual comes from a ZNetScene
    /// donor that does: BossStone_* (ZNetView + BossStone + RuneStone + LODGroup, per the vanilla prefab dump),
    /// falling back to the plain broken gravestone. Every behaviour of the donor is stripped (its RuneStone,
    /// BossStone, ItemStand child, effects, Destructible/StaticPhysics) so the clone carries exactly ONE
    /// Hoverable/Interactable (DESIGN.md §9 trap 19): <see cref="RuneStoneObject"/>.
    /// </summary>
    internal static class RuneStonePrefab
    {
        private static readonly string[] Donors = { "BossStone_TheElder", "BossStone_Eikthyr", "GraveStone_Broken_World" };

        internal const float Scale = 0.8f;

        private static GameObject _built;   // the bundle-built prefab, when that path worked
        private static GameObject _holder;

        private static bool IsAlive(Object o) => !ReferenceEquals(o, null) && o != null;

        internal static GameObject Prefab => IsAlive(_built) ? _built : PrefabCloner.Get(RunicIds.RuneStone);

        internal static int Hash => RunicHash.Of(RunicIds.RuneStone);

        /// <summary>Registry scene stage: create once, register every pass.</summary>
        internal static void Register()
        {
            if (IsAlive(_built))
            {
                RuneStoneLook.DressPrefab(_built);   // re-resolves the donor material if the scene's changed
                PrefabCloner.RegisterInZNetScene(_built);
                return;
            }
            GameObject clone = PrefabCloner.Get(RunicIds.RuneStone);
            if (clone == null)
            {
                _built = BuildFromBundle();
                if (_built != null)
                {
                    PrefabCloner.RegisterInZNetScene(_built);
                    return;
                }
                foreach (string donor in Donors)
                {
                    if (ZNetScene.instance.GetPrefab(donor) == null) continue;
                    clone = PrefabCloner.CloneScenePrefab(donor, RunicIds.RuneStone);
                    if (clone != null)
                    {
                        Dress(clone);
                        RunicConfig.LogDebug($"World: rune stone built from donor '{donor}'.");
                        break;
                    }
                }
                if (clone == null)
                {
                    Plugin.Log.LogError("Runic: Feature Lost - rune stones. No donor prefab (" + string.Join(", ", Donors) + ") was found in ZNetScene.");
                    return;
                }
            }
            PrefabCloner.RegisterInZNetScene(clone);
        }

        /// <summary>The bundled model under our own inactive holder (PrefabCloner's rule 2: an Instantiate under an
        /// active parent would wake a ZNetView and spawn a real object at the origin). Null on any failure.</summary>
        private static GameObject BuildFromBundle()
        {
            GameObject model = RuneStoneBundle.Model;
            if (model == null || ZNetScene.instance == null) return null;
            GameObject root = null;
            try
            {
                if (!IsAlive(_holder))
                {
                    _holder = new GameObject("Runic_WorldPrefabHolder");
                    _holder.SetActive(false);   // BEFORE anything is parented to it
                    Object.DontDestroyOnLoad(_holder);
                }
                root = Object.Instantiate(model, _holder.transform, false);
                root.name = RunicIds.RuneStone;   // no "(Clone)": the hash registers must agree (PrefabCloner rule 4)
                root.transform.localPosition = Vector3.zero;
                root.transform.localRotation = Quaternion.identity;
                root.transform.localScale = Vector3.one;
                int layer = LayerMask.NameToLayer("static_solid");
                if (layer < 0) layer = 0;
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;

                ZNetView view = root.AddComponent<ZNetView>();
                view.m_persistent = true;
                view.m_distant = false;
                view.m_type = ZDO.ObjectType.Default;
                view.m_syncInitialScale = false;
                root.AddComponent<RuneStoneObject>();

                if (!RuneStoneLook.DressPrefab(root))
                {
                    Object.DestroyImmediate(root);
                    return null;
                }
                MeshFilter mf = root.GetComponent<MeshFilter>();
                RunicConfig.LogDebug($"World: rune stone built from the bundle ({mf.sharedMesh.vertexCount} verts, layer {LayerMask.LayerToName(layer)}).");
                return root;
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning($"Runic: building the rune stone from the bundle failed - using the cloned vanilla stone. {e}");
                if (root != null) Object.DestroyImmediate(root);
                return null;
            }
        }

        /// <summary>Strips the donor down to visuals + colliders + ZNetView and adds our component. The clone
        /// sits under PrefabCloner's inactive holder, so nothing here wakes up.</summary>
        private static void Dress(GameObject clone)
        {
            // BossStone's own children: its trophy ItemStand (a second Interactable) and its activation effect.
            foreach (BossStone bs in clone.GetComponentsInChildren<BossStone>(true))
            {
                if (bs.m_itemStand != null && bs.m_itemStand.gameObject != clone) Object.DestroyImmediate(bs.m_itemStand.gameObject);
                if (bs.m_activeEffect != null && bs.m_activeEffect != clone) Object.DestroyImmediate(bs.m_activeEffect);
            }

            // Everything scripted goes, except the root ZNetView. Two passes: a component another one requires
            // refuses to die first time round.
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (MonoBehaviour mb in clone.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null) continue;
                    if (mb is ZNetView && mb.gameObject == clone) continue;
                    Object.DestroyImmediate(mb);
                }
            }
            foreach (ZNetView extra in clone.GetComponentsInChildren<ZNetView>(true))
                if (extra != null && extra.gameObject != clone) Object.DestroyImmediate(extra);
            foreach (Rigidbody rb in clone.GetComponentsInChildren<Rigidbody>(true))
                Object.DestroyImmediate(rb);
            foreach (ParticleSystem ps in clone.GetComponentsInChildren<ParticleSystem>(true))
                if (ps != null && ps.gameObject != clone) ps.gameObject.SetActive(false);
            foreach (Light l in clone.GetComponentsInChildren<Light>(true))
                if (l != null) l.enabled = false;

            ZNetView view = clone.GetComponent<ZNetView>();
            if (view == null) view = clone.AddComponent<ZNetView>();
            view.m_persistent = true;
            view.m_distant = false;
            view.m_type = ZDO.ObjectType.Default;
            view.m_syncInitialScale = false;

            clone.transform.localScale = clone.transform.localScale * Scale;
            clone.AddComponent<RuneStoneObject>();
        }
    }
}
