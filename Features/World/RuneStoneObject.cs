using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// The one Hoverable/Interactable on a rune stone. The rune is fixed at creation in the ZDO string
    /// RunicIds.ZdoStoneRune and shown on hover (rune, aett, tier). Use asks the server to consume it
    /// (<see cref="StoneReading"/>); a known rune needs a second Use within a few seconds to break it.
    ///
    /// Camp stones are written by a server that has no terrain under them, so they carry
    /// <see cref="StonePlacement.ZdoNeedsSnap"/>: the first OWNER whose zone and heightmap are ready seats the
    /// stone on the ground, writes the ZDO position and clears the flag (to 0, DESIGN.md §9 trap 18). Other
    /// peers just follow the ZDO position until then (no Rigidbody, no ZSyncTransform: the stone never moves
    /// after that). SNAPTOGROUND-AND-REMOTE-ZONE-LOADING-FACTS §7: a machine with a body sites it.
    /// </summary>
    public class RuneStoneObject : MonoBehaviour, Hoverable, Interactable
    {
        internal const float DoubleUseSeconds = 5f;

        private ZNetView _nview;
        private bool _tinted;
        private float _nextTick;

        private void Awake()
        {
            _nview = GetComponent<ZNetView>();
        }

        private void Start()
        {
            TintForAett();
        }

        private ZDO Zdo => _nview != null && _nview.IsValid() ? _nview.GetZDO() : null;

        internal RuneDef Rune
        {
            get
            {
                ZDO z = Zdo;
                return z != null ? RuneCatalog.Get(z.GetString(RunicIds.ZdoStoneRune, "")) : null;
            }
        }

        // ---------------------------------------------------------------- hover / use

        public string GetHoverName() => WorldWords.Stone;

        public float GetHoverOffset() => 0f;

        public string GetHoverText()
        {
            RuneDef rune = Rune;
            if (rune == null) return WorldWords.Stone;
            string text = WorldWords.Stone + "\n<color=orange>" + rune.Label + "</color>  " + WorldWords.AettToken(rune.Aett)
                          + "  " + WorldWords.Tier + " " + rune.Tier + (rune.WastesOnly ? " (" + WorldWords.Wastes + ")" : "");
            Player me = Player.m_localPlayer;
            if (me != null && PlayerRunes.IsLearned(me, rune.Id))
                text += "\n<color=#aaaaaa>" + WorldWords.Known + "</color>\n[<color=yellow><b>$KEY_Use</b></color>] " + WorldWords.Break;
            else
                text += "\n[<color=yellow><b>$KEY_Use</b></color>] " + WorldWords.Read;
            return Localization.instance != null ? Localization.instance.Localize(text) : text;
        }

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold) return false;
            Player me = user as Player;
            if (me == null || me != Player.m_localPlayer) return false;
            ZDO z = Zdo;
            RuneDef rune = Rune;
            if (z == null || rune == null) return false;
            return StoneReading.RequestFromClient(me, z.m_uid, rune);
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;

        // ---------------------------------------------------------------- camp stones: seat on the ground

        private void Update()
        {
            if (Time.time < _nextTick) return;
            _nextTick = Time.time + 0.5f;
            ZDO z = Zdo;
            if (z == null) return;
            if (!_tinted) TintForAett();
            if (z.GetInt(StonePlacement.ZdoNeedsSnap, 0) == 0)
            {
                if ((transform.position - z.GetPosition()).sqrMagnitude > 0.01f) transform.position = z.GetPosition();
                enabled = false;   // seated: nothing left to do this life
                return;
            }
            if (!_nview.IsOwner())
            {
                if ((transform.position - z.GetPosition()).sqrMagnitude > 0.01f) transform.position = z.GetPosition();
                return;
            }
            TrySnap(z);
        }

        private int _snapAttempts;
        private readonly System.Collections.Generic.List<Material> _ownMaterials = new System.Collections.Generic.List<Material>();

        private void OnDestroy()
        {
            // r.materials made per-renderer copies; destroy them with the stone or they leak per load (review).
            foreach (Material m in _ownMaterials)
                if (m != null) Destroy(m);
            _ownMaterials.Clear();
        }

        private void TrySnap(ZDO z)
        {
            ZoneSystem zs = ZoneSystem.instance;
            Vector3 origin = z.GetPosition();
            if (zs == null || !zs.IsZoneLoaded(origin)) return;
            Heightmap hm = Heightmap.FindHeightmap(origin);
            if (hm == null || hm.HaveQueuedRebuild()) return;

            int solid = zs.m_solidRayMask;
            int terrain = zs.m_terrainRayMask;
            Vector3 best = Vector3.zero;
            bool found = false;
            if (++_snapAttempts > 40)
            {
                // ~20 s of loaded terrain with no usable ground (steep cliff): stop trying, at the ground height the
                // libs-Tools way ("Ground height that works headless": GetGroundHeight for a loaded zone, else
                // WorldGenerator.GetHeight), never a height taken from the location or a nearby object.
                Vector3 fallback = origin;
                if (zs.GetGroundHeight(fallback, out float h)) fallback.y = h;
                else if (WorldGenerator.instance != null) fallback.y = WorldGenerator.instance.GetHeight(fallback.x, fallback.z);
                transform.position = fallback;
                z.SetPosition(fallback);
                z.Set(StonePlacement.ZdoNeedsSnap, 0);
                return;
            }

            // The written point first, then a ring around it: the spot must be bare ground (the highest solid
            // hit is the terrain itself, so not a roof, wall or rock) and fairly level.
            for (int i = 0; i < 17 && !found; i++)
            {
                Vector3 p = origin;
                if (i > 0)
                {
                    float ang = (i - 1) * 45f * Mathf.Deg2Rad;
                    float r = i <= 8 ? 3f : 6f;
                    p += new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                }
                if (!FirstHit(p, solid, out RaycastHit hit)) continue;
                if (hit.normal.y < 0.8f) continue;
                if (hit.collider == null || hit.collider.GetComponentInParent<Heightmap>() == null) continue;
                best = hit.point;
                found = true;
            }
            if (!found)
            {
                if (!FirstHit(origin, terrain, out RaycastHit hit)) return;
                best = hit.point;
            }

            best.y -= 0.05f;   // sink the foot a touch so it never floats on a slope
            transform.position = best;
            z.SetPosition(best);
            z.Set(StonePlacement.ZdoNeedsSnap, 0);
            RunicConfig.LogDebug($"World: rune stone seated at {best}.");
        }

        private static readonly RaycastHit[] Hits = new RaycastHit[16];

        /// <summary>The highest hit straight down through a point, ignoring this stone's own colliders.</summary>
        private bool FirstHit(Vector3 p, int mask, out RaycastHit best)
        {
            best = default;
            Vector3 top = new Vector3(p.x, p.y + 60f, p.z);
            int n = Physics.RaycastNonAlloc(top, Vector3.down, Hits, 200f, mask, QueryTriggerInteraction.Ignore);
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = Hits[i];
                if (h.collider == null || h.collider.transform.IsChildOf(transform)) continue;
                if (!found || h.distance < best.distance) { best = h; found = true; }
            }
            return found;
        }

        // ---------------------------------------------------------------- look

        private void TintForAett()
        {
            RuneDef rune = Rune;
            if (rune == null) return;
            _tinted = true;
            if (Wub_Runic.Core.Vfx.RuneVisuals.Headless) return;   // no GPU: nothing to draw
            // Our bundled model: shared aett groove material + the rune's glyph on the panel (RuneStoneLook).
            try
            {
                if (RuneStoneLook.Apply(this, rune)) return;
            }
            catch (System.Exception ex)
            {
                RunicConfig.LogDebug("World: stone glyph failed: " + ex.Message);
                return;
            }
            // The cloned vanilla stone (fallback): tint its own emissive materials.
            Color c;
            switch (rune.Aett)
            {
                case Aett.Freyr: c = new Color(0.9f, 0.75f, 0.25f); break;    // gold/green
                case Aett.Heimdall: c = new Color(0.45f, 0.75f, 1f); break;   // ice-blue/white
                default: c = new Color(0.9f, 0.15f, 0.12f); break;            // crimson/iron
            }
            try
            {
                foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                {
                    if (r is ParticleSystemRenderer) continue;
                    Material[] mats = r.materials;   // instantiates copies once per renderer
                    _ownMaterials.AddRange(mats);
                    foreach (Material m in mats)
                    {
                        if (m == null || !m.HasProperty("_EmissionColor")) continue;
                        m.EnableKeyword("_EMISSION");
                        m.SetColor("_EmissionColor", c * 1.5f);
                    }
                }
            }
            catch (System.Exception ex)
            {
                RunicConfig.LogDebug("World: stone tint failed: " + ex.Message);
            }
        }
    }
}
