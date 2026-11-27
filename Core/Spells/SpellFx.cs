using System;
using System.Collections.Generic;
using UnityEngine;
using Wub_Runic.Core.Authority;
using Wub_Runic.Core.Vfx;
using Object = UnityEngine.Object;

namespace Wub_Runic.Core.Spells
{
    /// <summary>
    /// Vanilla effect prefabs for spells, seen by every peer (DESIGN.md §7). Ported from YR
    /// Bosses/Elements/ElementVfx.cs:224-379 (SpawnVanillaFx, CloneLocal, StripGameplay, RecolourParticles, Recolour),
    /// replacing FreyrKit.Fx/FindPrefab, HeimdallKit.Fx and TyrFx.Play/PlayTinted/Tint.
    ///
    /// Two ways to show an effect:
    ///  - <see cref="Play"/>: a ZNetScene prefab with a ZNetView (every vanilla effect prefab has one) is instantiated
    ///    ONCE, on this machine (the caster's - spells and bursts run once there), and replicates as a networked
    ///    object. Its lifetime is enforced (<see cref="EnsureLifetime"/>): the old kits only added TimedDestruction to
    ///    prefabs WITHOUT a ZNetView, so looping networked effects (vfx_Potion_health_medium, vfx_MeadStrength - status
    ///    start effects meant to be removed by RemoveStartEffects) were never destroyed. A prefab without a ZNetView is
    ///    broadcast instead and drawn locally by every peer.
    ///  - <see cref="PlayTinted(Vector3, Quaternion, Color, float, float, string[])"/>: a server-relayed broadcast
    ///    (<see cref="SpellFxNet"/>, Core RunicRpc); each peer with
    ///    a GPU clones the prefab LOCALLY (ZNetView disabled, gameplay stripped) and recolours its particles toward the
    ///    aett colour. A tint on a networked instance would show only on the machine that applied it (TyrFx's dead path).
    /// Visual only: nothing here throws into gameplay.
    /// </summary>
    public static class SpellFx
    {
        /// <summary>Default seconds before a spawned effect is removed (YR VanillaFxTimeout).</summary>
        public const float DefaultLifetime = 6f;

        private static readonly HashSet<string> MissingWarned = new HashSet<string>();

        /// <summary>No GPU (dedicated server, -nographics) or no local player (between worlds): nobody to draw for
        /// (YR ElementVfx.Headless + Core RuneVisuals.Headless).</summary>
        public static bool Headless =>
            RuneVisuals.Headless || Player.m_localPlayer == null || (ZNet.instance != null && ZNet.instance.IsDedicated());

        // ---- prefab lookup ---------------------------------------------------------------------------------------

        /// <summary>
        /// The first ZNetScene prefab found among <paramref name="names"/> (fallbacks for names that may not exist in
        /// 1.0.21). Warns ONCE per name set when none exists (YR ElementVfx.cs:229-235), then stays quiet.
        /// </summary>
        public static GameObject FindPrefab(params string[] names)
        {
            if (ZNetScene.instance == null || names == null || names.Length == 0) return null;
            foreach (string n in names)
            {
                if (string.IsNullOrEmpty(n)) continue;
                GameObject go = ZNetScene.instance.GetPrefab(n);
                if (go != null) return go;
            }
            string key = string.Join("/", names);
            if (MissingWarned.Add(key))
                Plugin.Log.LogWarning($"Runic: none of the effect prefabs [{string.Join(", ", names)}] exist; that visual is skipped this session.");
            return null;
        }

        public static Quaternion RandomYaw() => Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);

        // ---- networked (spawn once, here) ------------------------------------------------------------------------

        /// <summary>Plays the first prefab found, for every peer, with the default lifetime.</summary>
        public static void Play(Vector3 pos, Quaternion rot, params string[] names)
            => Spawn(pos, rot, DefaultLifetime, 1f, names);

        public static void Play(Vector3 pos, params string[] names)
            => Spawn(pos, Quaternion.identity, DefaultLifetime, 1f, names);

        /// <summary>
        /// Port of YR SpawnVanillaFx (ElementVfx.cs:224-256) for code that runs ONCE, on the caster: a networked prefab
        /// is instantiated here (this machine owns its ZDO) and removed after <paramref name="lifetime"/> seconds; a
        /// local-only prefab is broadcast so every peer draws its own copy. <paramref name="scale"/> on a networked
        /// prefab goes through ZNetView.SetLocalScale, which replicates only if the prefab has m_syncInitialScale
        /// (1.0.21); otherwise remote peers see it unscaled. Returns the local instance (null if broadcast/missing).
        /// </summary>
        public static GameObject Spawn(Vector3 pos, Quaternion rot, float lifetime, float scale, params string[] names)
        {
            try
            {
                GameObject prefab = FindPrefab(names);
                if (prefab == null) return null;

                if (prefab.GetComponent<ZNetView>() == null)
                {
                    SpellFxNet.Broadcast(prefab, pos, rot, lifetime, scale, tint: false, colour: Color.white, strength: 0f);
                    return null;
                }

                GameObject go = Object.Instantiate(prefab, pos, rot);
                if (!Mathf.Approximately(scale, 1f))
                {
                    Vector3 s = prefab.transform.localScale * Mathf.Clamp(scale, 0.1f, 6f);
                    ZNetView nview = go.GetComponent<ZNetView>();
                    if (nview != null && nview.IsValid()) nview.SetLocalScale(s);
                    else go.transform.localScale = s;
                }
                EnsureLifetime(go, lifetime);
                return go;
            }
            catch (Exception ex)
            {
                RunicConfig.LogDebug("Runic: spell effect failed (visual only): " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Makes sure an effect instance goes away. TimedDestruction.DestroyNow (1.0.21) destroys a networked object
        /// through ZNetScene on its owner and a plain one with Object.Destroy, so it is correct for both kinds:
        ///  - none on the prefab: add one and trigger it (Awake already ran inside AddComponent, so trigger by hand -
        ///    YR ElementVfx.cs:242-248);
        ///  - one that is not m_triggerOnAwake: nothing would ever trigger it, so trigger it now;
        ///  - one that triggers on awake: the prefab's own lifetime stands.
        /// </summary>
        public static void EnsureLifetime(GameObject go, float lifetime = DefaultLifetime)
        {
            if (go == null) return;
            lifetime = Mathf.Clamp(lifetime, 0.2f, 60f);
            TimedDestruction timed = go.GetComponent<TimedDestruction>();
            if (timed == null)
            {
                timed = go.AddComponent<TimedDestruction>();
                timed.m_timeout = lifetime;
                timed.Trigger();
            }
            else if (!timed.m_triggerOnAwake)
            {
                timed.Trigger(lifetime);
            }
        }

        // ---- tinted (local copy on every peer) -------------------------------------------------------------------

        /// <summary>
        /// Every peer draws a LOCAL copy of the first prefab found, its particles and lights pulled toward
        /// <paramref name="colour"/> (<paramref name="strength"/> 1 = YR's full recolour, alpha envelopes kept).
        /// Peers more than 64 m away skip it.
        /// </summary>
        public static void PlayTinted(Vector3 pos, Quaternion rot, Color colour, float lifetime, float strength, params string[] names)
        {
            try
            {
                GameObject prefab = FindPrefab(names);
                if (prefab == null) return;
                SpellFxNet.Broadcast(prefab, pos, rot, lifetime, 1f, tint: true, colour: colour, strength: strength);
            }
            catch (Exception ex)
            {
                RunicConfig.LogDebug("Runic: tinted spell effect failed (visual only): " + ex.Message);
            }
        }

        /// <summary>Tinted toward the aett's primary colour (RuneVisuals.Primary), default lifetime, half strength
        /// (TyrFx's TintStrength 0.5: reads as the aett while keeping the effect's own light).</summary>
        public static void PlayTinted(Vector3 pos, Quaternion rot, Aett aett, params string[] names)
            => PlayTinted(pos, rot, RuneVisuals.Primary(aett), DefaultLifetime, 0.5f, names);

        public static void PlayTinted(Vector3 pos, Aett aett, params string[] names)
            => PlayTinted(pos, Quaternion.identity, aett, names);

        // ---- local clones (YR CloneLocal / StripGameplay) --------------------------------------------------------

        /// <summary>
        /// A LOCAL copy of a whole ZNetScene effect prefab at pos/rot, never networked. The copy is made inactive, with
        /// ZNetView.m_forceDisableInit set (ZNetView.Awake then destroys itself before creating a ZDO - YR's
        /// "placement-ghost idiom", ElementVfx.cs:259-263), stripped of gameplay while still inactive so no stripped
        /// component ever runs, then activated. Destroyed after <paramref name="lifetime"/>. Null when headless.
        /// </summary>
        public static GameObject CloneLocal(GameObject prefab, Vector3 pos, Quaternion rot, float lifetime = DefaultLifetime)
        {
            if (prefab == null || Headless) return null;
            GameObject go = null;
            bool wasActive = prefab.activeSelf;
            bool prior = ZNetView.m_forceDisableInit;
            try
            {
                ZNetView.m_forceDisableInit = true;
                if (wasActive) prefab.SetActive(false);
                go = Object.Instantiate(prefab, pos, rot);
            }
            finally
            {
                if (wasActive) prefab.SetActive(true);
                ZNetView.m_forceDisableInit = prior;
            }
            if (go == null) return null;

            try
            {
                go.name = "Runic_" + prefab.name;
                StripGameplay(go, keepPresentation: true);
                go.SetActive(true);
                Object.Destroy(go, Mathf.Clamp(lifetime, 0.2f, 60f));
                return go;
            }
            catch (Exception ex)
            {
                Object.Destroy(go);
                RunicConfig.LogDebug($"Runic: local copy of '{prefab.name}' failed (visual only): {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Straight port of YR CloneLocal (ElementVfx.cs:258-300): a local copy of a CHILD of a vanilla item/scene
        /// prefab, parented under <paramref name="parent"/> at its authored local transform, decoration-stripped
        /// (no audio, meshes or camera shake). For persistent decorations on an object; null if missing or headless.
        /// </summary>
        public static GameObject CloneLocalChild(string prefabName, string childPath, Transform parent)
        {
            if (Headless || parent == null || ObjectDB.instance == null) return null;
            try
            {
                GameObject donor = ObjectDB.instance.GetItemPrefab(prefabName);
                if (donor == null) donor = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(prefabName) : null;
                Transform child = donor != null ? donor.transform.Find(childPath) : null;
                if (child == null)
                {
                    string key = prefabName + "/" + childPath;
                    if (MissingWarned.Add(key))
                        Plugin.Log.LogWarning($"Runic: effect '{key}' not found; that decoration is skipped this session.");
                    return null;
                }

                GameObject go;
                bool prior = ZNetView.m_forceDisableInit;
                ZNetView.m_forceDisableInit = true;
                try { go = Object.Instantiate(child.gameObject, parent, false); }
                finally { ZNetView.m_forceDisableInit = prior; }

                go.name = "Runic_" + child.name;
                StripGameplay(go, keepPresentation: false);
                go.SetActive(true);
                return go;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Runic: could not clone '{prefabName}/{childPath}' (visuals only). Reason: {ex}");
                return null;
            }
        }

        /// <summary>
        /// Removes everything from a local copy that could act on the world (port of YR StripGameplay,
        /// ElementVfx.cs:302-337): an Aoe child that survived a local clone damages the local player, an EffectArea
        /// warms them, a Demister clears mist; physics, networking and the prefab's own TimedDestruction go too.
        /// DestroyImmediate, so nothing gets a frame to act. <paramref name="keepPresentation"/> keeps what a whole
        /// effect needs to look and sound like itself (meshes, ZSFX/AudioSource, CamShaker - each peer had exactly one
        /// of those from the networked original too); YR's decoration case passes false.
        /// </summary>
        public static void StripGameplay(GameObject go, bool keepPresentation)
        {
            if (go == null) return;
            foreach (Component c in go.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                switch (c)
                {
                    case Aoe _:
                    case EffectArea _:
                    case Demister _:
                    case ParticleSystemForceField _:
                    case Collider _:
                    case Rigidbody _:
                    case TimedDestruction _:
                    case ZSyncTransform _:
                    case ZNetView _:
                    case Projectile _:
                    case SpawnAbility _:
                    case TerrainOp _:
                    case TerrainModifier _:
                        Object.DestroyImmediate(c);
                        break;
                    case CamShaker _:
                    case ZSFX _:
                    case AudioSource _:
                    case MeshRenderer _:
                    case MeshFilter _:
                        if (!keepPresentation) Object.DestroyImmediate(c);
                        break;
                }
            }
        }

        // ---- recolour (YR RecolourParticles / Recolour) ----------------------------------------------------------

        /// <summary>
        /// Recolours every ParticleSystem under <paramref name="root"/>: start colour, colour over lifetime and trail
        /// colours, keeping each gradient's alpha envelope (YR ElementVfx.cs:339-360, after Iron Gate's
        /// ParticleIntensityScaler.SetGradientColor). main.startColor alone is defeated by gradient-driven systems
        /// (MistsofAvalor's in-play finding), and TwoGradients is handled (TyrFx left it untouched). Lights under the
        /// root are pulled toward the colour too. LOCAL instances only: never call it on a shared prefab.
        /// </summary>
        public static void RecolourParticles(GameObject root, Color colour, float strength = 1f)
        {
            if (root == null) return;
            strength = Mathf.Clamp01(strength);
            foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (ps == null) continue;
                var main = ps.main;
                main.startColor = Recolour(main.startColor, colour, strength);
                var col = ps.colorOverLifetime;
                if (col.enabled) col.color = Recolour(col.color, colour, strength);
                var trails = ps.trails;
                if (trails.enabled)
                {
                    trails.colorOverLifetime = Recolour(trails.colorOverLifetime, colour, strength);
                    trails.colorOverTrail = Recolour(trails.colorOverTrail, colour, strength);
                }
            }
            foreach (Light l in root.GetComponentsInChildren<Light>(true))
                if (l != null) l.color = Color.Lerp(l.color, colour, strength);
        }

        /// <summary>YR ElementVfx.Recolour (ElementVfx.cs:362-383) with a blend strength (1 = YR exactly).</summary>
        public static ParticleSystem.MinMaxGradient Recolour(ParticleSystem.MinMaxGradient g, Color c, float strength = 1f)
        {
            switch (g.mode)
            {
                case ParticleSystemGradientMode.Color:
                    g.color = Blend(g.color, c, strength);
                    break;
                case ParticleSystemGradientMode.TwoColors:
                    g.colorMin = Blend(g.colorMin, c, strength);
                    g.colorMax = Blend(g.colorMax, c, strength);
                    break;
                case ParticleSystemGradientMode.Gradient:
                case ParticleSystemGradientMode.RandomColor:
                    g.gradient = RecolourGradient(g.gradient, c, strength);
                    break;
                case ParticleSystemGradientMode.TwoGradients:
                    g.gradientMin = RecolourGradient(g.gradientMin, c, strength);
                    g.gradientMax = RecolourGradient(g.gradientMax, c, strength);
                    break;
            }
            return g;
        }

        // Keeps the original alpha (YR KeepAlpha), blending rgb toward c.
        private static Color Blend(Color original, Color c, float strength)
        {
            Color rgb = Color.Lerp(original, c, strength);
            return new Color(rgb.r, rgb.g, rgb.b, original.a);
        }

        private static Gradient RecolourGradient(Gradient g, Color c, float strength)
        {
            if (g == null) return null;
            GradientColorKey[] keys = g.colorKeys;
            for (int i = 0; i < keys.Length; i++) keys[i].color = Blend(keys[i].color, c, strength);
            var copy = new Gradient { mode = g.mode };
            copy.SetKeys(keys, g.alphaKeys);
            return copy;
        }
    }

    /// <summary>
    /// The broadcast behind <see cref="SpellFx.PlayTinted(Vector3, Quaternion, Color, float, float, string[])"/> and
    /// local-only prefabs, on Core's server-relayed <see cref="RunicRpc.Broadcast"/> (client -> server -> every other
    /// player on each connection's own ZRpc; the sender's own copy runs next frame) - the same transport as
    /// Core.Vfx.RuneFx, so no routed RPC a client could forge or a whitelist could kick for (MASTER pattern 31).
    /// Registered from <see cref="SpellCore.Init"/>, before any connection exists. The server relays only well-formed
    /// effects of known ZNetScene prefabs near the sender; every receiver clamps what it reads again.
    /// </summary>
    public static class SpellFxNet
    {
        public const string Rpc = "Runic_Spell_Fx";
        private const float CullDistance = 64f;
        private const float MaxSenderDistance = 150f;
        private static bool _registered;

        public static void EnsureRegistered()
        {
            if (_registered) return;
            _registered = true;
            RunicRpc.RegisterBroadcast(Rpc, OnBroadcast, ServerAccepts);
        }

        private struct Wire
        {
            public int Hash;
            public Vector3 Pos;
            public Quaternion Rot;
            public float Lifetime;
            public float Scale;
            public bool Tint;
            public Color Colour;
            public float Strength;
        }

        internal static void Broadcast(GameObject prefab, Vector3 pos, Quaternion rot, float lifetime, float scale,
                                       bool tint, Color colour, float strength)
        {
            var w = new Wire
            {
                Hash = prefab.name.GetStableHashCode(),
                Pos = pos,
                Rot = rot,
                Lifetime = lifetime,
                Scale = scale,
                Tint = tint,
                Colour = colour,
                Strength = strength,
            };
            EnsureRegistered();
            var pkg = new ZPackage();
            pkg.Write(w.Hash);
            pkg.Write(w.Pos);
            pkg.Write(w.Rot);
            pkg.Write(w.Lifetime);
            pkg.Write(w.Scale);
            pkg.Write(w.Tint);
            pkg.Write(w.Colour.r);
            pkg.Write(w.Colour.g);
            pkg.Write(w.Colour.b);
            pkg.Write(w.Strength);
            if (!RunicRpc.Broadcast(Rpc, pkg)) Draw(Clamp(w));   // not registered: draw our own copy
        }

        /// <summary>Reads one effect; false for a malformed one or a prefab ZNetScene does not know.</summary>
        private static bool TryRead(ZPackage pkg, out Wire w)
        {
            w = new Wire
            {
                Hash = pkg.ReadInt(),
                Pos = pkg.ReadVector3(),
                Rot = pkg.ReadQuaternion(),
                Lifetime = pkg.ReadSingle(),
                Scale = pkg.ReadSingle(),
                Tint = pkg.ReadBool(),
                Colour = new Color(pkg.ReadSingle(), pkg.ReadSingle(), pkg.ReadSingle()),
                Strength = pkg.ReadSingle(),
            };
            if (!Finite(w.Pos.x) || !Finite(w.Pos.y) || !Finite(w.Pos.z)) return false;
            if (!Finite(w.Rot.x) || !Finite(w.Rot.y) || !Finite(w.Rot.z) || !Finite(w.Rot.w)) return false;
            if (ZNetScene.instance == null || ZNetScene.instance.GetPrefab(w.Hash) == null) return false;
            w = Clamp(w);
            return true;
        }

        // Clamp what a peer can ask us to draw: these values come off the wire.
        private static Wire Clamp(Wire w)
        {
            w.Lifetime = Finite(w.Lifetime) ? Mathf.Clamp(w.Lifetime, 0.2f, 30f) : SpellFx.DefaultLifetime;
            w.Scale = Finite(w.Scale) ? Mathf.Clamp(w.Scale, 0.1f, 6f) : 1f;
            w.Strength = Finite(w.Strength) ? Mathf.Clamp01(w.Strength) : 0f;
            w.Colour = new Color(Clamp01(w.Colour.r), Clamp01(w.Colour.g), Clamp01(w.Colour.b), 1f);
            if (w.Rot.x == 0f && w.Rot.y == 0f && w.Rot.z == 0f && w.Rot.w == 0f) w.Rot = Quaternion.identity;
            return w;
        }

        private static float Clamp01(float f) => Finite(f) ? Mathf.Clamp01(f) : 1f;

        private static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        /// <summary>Server: relay only drawable effects, and only near the sender's character.</summary>
        private static bool ServerAccepts(RunicSender who, ZPackage pkg)
        {
            if (!TryRead(pkg, out Wire w)) return false;
            return who == null || !who.TryGetPosition(out Vector3 at) || Vector3.Distance(at, w.Pos) <= MaxSenderDistance;
        }

        private static void OnBroadcast(ZPackage pkg)
        {
            try
            {
                if (TryRead(pkg, out Wire w)) Draw(w);
            }
            catch (Exception ex)
            {
                RunicConfig.LogDebug("Runic: spell effect broadcast failed (visual only): " + ex.Message);
            }
        }

        private static void Draw(Wire w)
        {
            if (SpellFx.Headless || ZNetScene.instance == null) return;
            if (Vector3.Distance(Player.m_localPlayer.transform.position, w.Pos) > CullDistance) return;
            GameObject prefab = ZNetScene.instance.GetPrefab(w.Hash);
            if (prefab == null) return;

            GameObject go = SpellFx.CloneLocal(prefab, w.Pos, w.Rot, w.Lifetime);
            if (go == null) return;
            if (!Mathf.Approximately(w.Scale, 1f)) go.transform.localScale = prefab.transform.localScale * w.Scale;
            if (w.Tint && w.Strength > 0f) SpellFx.RecolourParticles(go, w.Colour, w.Strength);
        }
    }
}
