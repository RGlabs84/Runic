using System.Collections.Generic;
using UnityEngine;

namespace Wub_Runic.Core
{
    /// <summary>
    /// Jotunn-free prefab cloning and registration. This is the highest-risk code in the mod:
    /// no working Jotunn-free item-cloning implementation existed anywhere in this workspace to
    /// copy, so every rule below is derived from the decompiled assembly and is load-bearing.
    ///
    /// THE FIVE THINGS THAT WILL BITE (all verified against assembly_valheim.decompiled.cs):
    ///
    /// 1. ZNetScene.m_prefabs IS READ EXACTLY ONCE, inside ZNetScene.Awake (:69607). Adding to it
    ///    afterwards registers NOTHING. Every runtime lookup goes through the private
    ///    m_namedPrefabs dictionary (:69588) via GetPrefab(hash) (:69707). We must write that
    ///    dictionary directly - which is only possible because the csproj publicizes
    ///    assembly_valheim.
    ///
    /// 2. Object.Instantiate AT RUNTIME PRODUCES A LIVE SCENE OBJECT, not an inert template.
    ///    ZNetView.Awake (:70233) reaches CreateNewZDO (:70281) and AddInstance (:70298), so a real
    ///    networked entity spawns at world origin and replicates to every peer. ItemDrop.Awake also
    ///    leaks it into a static list and ItemDrop.Start calls Save(). The only workaround is to
    ///    parent the clone under a GameObject that was SetActive(false) BEFORE anything was
    ///    parented to it, so no Awake ever fires. ZNetView.m_forceDisableInit is NOT an
    ///    alternative - it DESTROYS the ZNetView (:70235-70239), and a template without a ZNetView
    ///    can never be dropped or spawned.
    ///
    /// 3. A DUPLICATE NAME HASH BRICKS THE GAME. ZNetScene.Awake uses m_namedPrefabs.Add (:69609)
    ///    and ObjectDB.UpdateRegisters uses m_itemByHash.Add (:90534) - both throw
    ///    ArgumentException on a duplicate, and ZNetScene.Awake aborting means the ZDOMan hookup
    ///    and the SpawnObject RPC never register. Every name is collision-checked before use.
    ///
    /// 4. THE NAME MAY NOT CONTAIN '(' OR ' '. ItemDrop's GetPrefabName (:59236-59245) truncates at
    ///    the first one, while ZNetScene and ObjectDB hash the string in full - so the two
    ///    registers disagree and m_dropPrefab silently ends up null. Instantiate appends "(Clone)",
    ///    so renaming immediately is mandatory, not cosmetic.
    ///
    /// 5. NEVER hand-assign m_shared from the donor. ObjectDB.m_itemByData is keyed by the
    ///    SharedData OBJECT REFERENCE and written with an indexer (:90538), so sharing an instance
    ///    silently overwrites the donor's mapping. Unity's Instantiate already deep-copies the
    ///    [Serializable] ItemData/SharedData, which is exactly what we want.
    /// </summary>
    public static class PrefabCloner
    {
        private const string HolderName = "Runic_PrefabContainer";

        private static GameObject _holder;

        /// <summary>Every clone we have made, by name. Clones are created once and reused across
        /// every re-entrant registration pass.</summary>
        private static readonly Dictionary<string, GameObject> Clones = new Dictionary<string, GameObject>();

        private static bool IsAlive(Object o) => !ReferenceEquals(o, null) && o != null;

        /// <summary>Names already reported as lost: registration re-runs every pass (and on every config change), so
        /// an unconditional "Feature Lost" would repeat forever (WoV logs once).</summary>
        private static readonly HashSet<string> Reported = new HashSet<string>();

        private static void LogLostOnce(string newName, string message)
        {
            if (Reported.Add(newName)) Plugin.Log.LogError(message);
        }

        /// <summary>
        /// The inactive, never-destroyed parent that keeps clones from waking up.
        /// SetActive(false) happens BEFORE anything is parented - a child parented to an active
        /// object runs its Awake immediately, and deactivating afterwards is too late.
        /// </summary>
        private static GameObject Holder
        {
            get
            {
                if (IsAlive(_holder)) return _holder;

                _holder = new GameObject(HolderName);
                _holder.SetActive(false);
                Object.DontDestroyOnLoad(_holder);
                return _holder;
            }
        }

        /// <summary>Retrieves a clone made earlier in this session, or null.</summary>
        public static GameObject Get(string prefabName)
        {
            GameObject go;
            if (Clones.TryGetValue(prefabName, out go) && IsAlive(go)) return go;
            return null;
        }

        public static IEnumerable<GameObject> AllClones => Clones.Values;

        /// <summary>
        /// Rejects a name that the two hash registers would disagree about. Returns false and logs
        /// rather than throwing, so one bad definition costs one item instead of the whole mod.
        /// </summary>
        private static bool IsNameSafe(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                Plugin.Log.LogError("Runic: refusing to clone with an empty prefab name.");
                return false;
            }

            if (name.IndexOf('(') >= 0 || name.IndexOf(' ') >= 0)
            {
                Plugin.Log.LogError(
                    $"Runic: refusing to register prefab '{name}' - a prefab name may not contain '(' or a space. " +
                    "ItemDrop truncates at the first one while ZNetScene and ObjectDB hash the whole string, " +
                    "so the registers would disagree and the item would silently lose its drop prefab.");
                return false;
            }

            return true;
        }

        /// <summary>
        /// True when some OTHER object already owns this name's hash. Our own clone owning it is
        /// fine and expected on a re-entrant pass.
        /// </summary>
        private static bool IsHashTakenByForeignObject(string name)
        {
            int hash = RunicHash.Of(name);
            GameObject ours = Get(name);

            if (ObjectDB.instance != null)
            {
                GameObject existing = ObjectDB.instance.GetItemPrefab(hash);
                if (IsAlive(existing) && existing != ours)
                {
                    Plugin.Log.LogError($"Runic: name collision - ObjectDB already has an item named '{name}'. Skipping to avoid corrupting the vanilla entry.");
                    return true;
                }
            }

            if (ZNetScene.instance != null && ZNetScene.instance.m_namedPrefabs != null)
            {
                GameObject existing;
                if (ZNetScene.instance.m_namedPrefabs.TryGetValue(hash, out existing)
                    && IsAlive(existing) && existing != ours)
                {
                    Plugin.Log.LogError($"Runic: name collision - ZNetScene already has a prefab named '{name}'. Skipping to avoid replacing it.");
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Clones a donor that lives in ObjectDB (i.e. an inventory item). Returns the existing
        /// clone unchanged if one was already made - creation is once-only even though the
        /// registration pass around it is re-entrant.
        /// </summary>
        public static GameObject CloneItem(string donorName, string newName)
        {
            GameObject existing = Get(newName);
            if (existing != null) return existing;

            if (!IsNameSafe(newName)) return null;

            if (ObjectDB.instance == null)
            {
                RunicConfig.LogDebug($"CloneItem('{newName}') deferred: ObjectDB.instance is null.");
                return null;
            }

            GameObject donor = ObjectDB.instance.GetItemPrefab(donorName);
            if (!IsAlive(donor))
            {
                LogLostOnce(newName, $"Runic: Feature Lost - '{newName}'. Donor item prefab '{donorName}' was not found in ObjectDB. It may have been renamed by a game update or overridden by another mod.");
                return null;
            }

            if (IsHashTakenByForeignObject(newName)) return null;

            return Adopt(donor, newName);
        }

        /// <summary>
        /// Clones a donor that lives in ZNetScene but not ObjectDB (world objects: ore veins,
        /// crafting stations, projectiles).
        /// </summary>
        public static GameObject CloneScenePrefab(string donorName, string newName)
        {
            GameObject existing = Get(newName);
            if (existing != null) return existing;

            if (!IsNameSafe(newName)) return null;

            if (ZNetScene.instance == null)
            {
                RunicConfig.LogDebug($"CloneScenePrefab('{newName}') deferred: ZNetScene.instance is null.");
                return null;
            }

            GameObject donor = ZNetScene.instance.GetPrefab(donorName);
            if (!IsAlive(donor))
            {
                LogLostOnce(newName, $"Runic: Feature Lost - '{newName}'. Donor scene prefab '{donorName}' was not found in ZNetScene.");
                return null;
            }

            if (IsHashTakenByForeignObject(newName)) return null;

            return Adopt(donor, newName);
        }

        /// <summary>
        /// The actual instantiate-and-rename. Parenting to the inactive holder in the Instantiate
        /// call itself (rather than afterwards) is what guarantees no component Awake ever runs.
        /// </summary>
        private static GameObject Adopt(GameObject donor, string newName)
        {
            GameObject clone = Object.Instantiate(donor, Holder.transform, false);

            // Instantiate names the clone "<donor>(Clone)". That parenthesis is exactly the
            // character that desynchronises the two hash registers, so this rename is mandatory
            // and must happen before anything hashes the object.
            clone.name = newName;

            Clones[newName] = clone;
            RunicConfig.LogDebug($"Cloned '{donor.name}' -> '{newName}'.");
            return clone;
        }

        /// <summary>
        /// Adds a clone to ObjectDB.m_items and rebuilds the hash registers.
        ///
        /// UpdateRegisters is private in vanilla (:90528) and is reachable only through the
        /// publicized assembly. It must be called after any m_items change or
        /// ObjectDB.GetItemPrefab(hash) will not find the new entry - which leaves m_dropPrefab
        /// null on every instance and silently destroys the item on the next inventory save.
        /// </summary>
        public static bool RegisterInObjectDb(GameObject clone)
        {
            if (!IsAlive(clone) || ObjectDB.instance == null) return false;

            // ObjectDB.GetAllItems dereferences GetComponent<ItemDrop>() with no null check
            // (:90603), so a GameObject without one in m_items is a latent NullReferenceException
            // in unrelated vanilla code.
            if (clone.GetComponent<ItemDrop>() == null)
            {
                Plugin.Log.LogError($"Runic: refusing to add '{clone.name}' to ObjectDB.m_items - it has no ItemDrop component, which would crash ObjectDB.GetAllItems.");
                return false;
            }

            if (ObjectDB.instance.m_items.Contains(clone)) return true;   // already registered

            ObjectDB.instance.m_items.Add(clone);
            ObjectDB.instance.UpdateRegisters();
            RunicConfig.LogDebug($"Registered '{clone.name}' in ObjectDB.");
            return true;
        }

        /// <summary>
        /// Adds a clone to ZNetScene so it can be spawned from a network hash.
        ///
        /// Writing m_namedPrefabs is the part that actually matters; m_prefabs is appended only so
        /// other mods enumerating it see our content. Without the dictionary entry, a dedicated
        /// server hits ZNetScene.CreateObjectsSorted (:69798-69804), fails to resolve the prefab,
        /// and calls ZDOMan.DestroyZDO - PERMANENTLY deleting the dropped item for everyone.
        /// </summary>
        public static bool RegisterInZNetScene(GameObject clone)
        {
            if (!IsAlive(clone) || ZNetScene.instance == null) return false;

            int hash = RunicHash.Of(clone.name);

            if (ZNetScene.instance.m_namedPrefabs == null)
            {
                Plugin.Log.LogError("Runic: ZNetScene.m_namedPrefabs is null; cannot register prefabs.");
                return false;
            }

            GameObject existing;
            if (ZNetScene.instance.m_namedPrefabs.TryGetValue(hash, out existing))
            {
                if (existing == clone) return true;   // already ours

                Plugin.Log.LogError($"Runic: hash collision registering '{clone.name}' in ZNetScene - the slot is held by '{(IsAlive(existing) ? existing.name : "a destroyed object")}'. Skipping.");
                return false;
            }

            if (!ZNetScene.instance.m_prefabs.Contains(clone))
                ZNetScene.instance.m_prefabs.Add(clone);

            ZNetScene.instance.m_namedPrefabs.Add(hash, clone);
            RunicConfig.LogDebug($"Registered '{clone.name}' in ZNetScene (hash {hash}).");
            return true;
        }

        /// <summary>
        /// True once ObjectDB is genuinely populated.
        ///
        /// The first ObjectDB.Awake fires from FejdStartup against an EMPTY item list, before
        /// CopyOtherDB populates it. A registration pass that runs then would find no donors and,
        /// worse, any "only do this once" latch set on that pass would suppress the real one.
        /// Probing for a known-vanilla item is the reliable readiness test.
        /// </summary>
        public static bool IsObjectDbReady()
        {
            return ObjectDB.instance != null
                && ObjectDB.instance.m_items != null
                && ObjectDB.instance.m_items.Count > 0
                && ObjectDB.instance.GetItemPrefab("Wood") != null;
        }
    }
}
