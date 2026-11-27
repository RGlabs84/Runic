// Clear the shot's spot FIRST (the owner, 2026-11-18: "when you go to shot a spot, clear it first").
// Before every take: one circle round the hero, the foes and every camera point (plus a margin) is cleared of
//   - every world-vegetation object (ZoneSystem.m_vegetation's own prefab list: the swamp giants, stumps, logs, bushes that
//     the TreeBase/Destructible filter missed in take 2), and
//   - the ground clutter (ferns, grass): ClutterSystem is told to skip that circle (a postfix on its GetGroundInfo, which
//     only the clutter placement calls) and to rebuild the patches there.
// Characters, pieces, item drops, rune stones and locations are never touched (VegetationRoot's guards).
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RunicFilm
{
    public partial class Film
    {
        const float SpotMargin = 3.0f, SpotMaxRadius = 32f;

        static Vector3 grassFreeCentre;
        static float grassFreeRadius;      // 0 = none
        static HashSet<string> vegNames;

        internal static void HookClutter()
        {
            Patch(typeof(ClutterSystem), nameof(ClutterSystem.GetGroundInfo), null, postfix: nameof(GetGroundInfoPostfix));
        }

        static void GetGroundInfoPostfix(Vector3 p, ref bool __result)
        {
            if (!__result || grassFreeRadius <= 0f) return;
            float dx = p.x - grassFreeCentre.x, dz = p.z - grassFreeCentre.z;
            if (dx * dx + dz * dz < grassFreeRadius * grassFreeRadius) __result = false;
        }

        /// <summary>The prefab names the world generator places as vegetation (trees, bushes, rocks, logs, stumps...).</summary>
        static bool IsWorldVegetation(GameObject root)
        {
            if (vegNames == null)
            {
                vegNames = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
                if (ZoneSystem.instance != null)
                    foreach (var v in ZoneSystem.instance.m_vegetation)
                        if (v != null && v.m_prefab != null) vegNames.Add(v.m_prefab.name);
                Log($"clear-spot: {vegNames.Count} world-vegetation prefab names");
            }
            return root != null && vegNames.Contains(Utils.GetPrefabName(root));
        }

        /// <summary>Where a camera anchor will stand once the hero is placed (the rig itself reads the hero where he is now).</summary>
        static Vector3 PlannedAnchor(ShotDef shot, Anchor a)
        {
            if (a == null) return cur.Origin;
            Vector3 hero = cur.World(shot.Hero);
            switch (a.Space)
            {
                case "stage": return cur.World(a.V);
                case "hero": return hero + cur.Dir(a.V);
                case "weapon": case "left": case "shield": return hero + Vector3.up + cur.Dir(a.V);
                default:
                    int i = a.Foe;
                    if (i >= 0 && i < shot.Foes.Count) return cur.World(shot.Foes[i].At) + cur.Dir(a.V);
                    return hero + cur.Dir(a.V);
            }
        }

        /// <summary>Clears the circle the take plays in; returns the objects removed.</summary>
        static int ClearShotSpot(ShotDef shot)
        {
            var pts = new List<Vector3> { cur.World(shot.Hero) };
            pts.AddRange(shot.Foes.Select(f => cur.World(f.At)));
            foreach (CamKey k in shot.Cam) pts.Add(PlannedAnchor(shot, k.Pos));
            // the camera's view toward its subject: the near part of each look line (the far forest stays as the backdrop)
            foreach (CamKey k in shot.Cam)
                pts.Add(Vector3.Lerp(PlannedAnchor(shot, k.Pos), PlannedAnchor(shot, k.Look), 0.85f));

            Vector3 c = Vector3.zero;
            foreach (Vector3 p in pts) c += p;
            c /= pts.Count;
            c.y = 0f;
            float r = 0f;
            foreach (Vector3 p in pts) r = Mathf.Max(r, new Vector2(p.x - c.x, p.z - c.z).magnitude);
            r = Mathf.Min(r + SpotMargin, SpotMaxRadius);
            Vector3 centre = OnGround(new Vector3(c.x, cur.Origin.y, c.z));

            // world vegetation: a tall overlap capsule so a tree whose collider is only in its trunk or crown is caught
            var gone = new HashSet<GameObject>();
            int n = Physics.OverlapCapsuleNonAlloc(centre + Vector3.down * 4f, centre + Vector3.up * 12f, r, overlap, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                Collider col = overlap[i];
                if (col == null) continue;
                GameObject root = VegetationRoot(col);
                if (root == null)
                {
                    if (col.GetComponentInParent<Character>() != null || col.GetComponentInParent<Piece>() != null ||
                        col.GetComponentInParent<ItemDrop>() != null || col.GetComponentInParent<Location>() != null ||
                        col.GetComponentInParent<Wub_Runic.Features.World.RuneStoneObject>() != null) continue;
                    ZNetView nv = col.GetComponentInParent<ZNetView>();
                    if (nv != null && IsWorldVegetation(nv.gameObject)) root = nv.gameObject;
                }
                if (root != null && gone.Add(root)) Remove(root);
            }

            // ground clutter: skip the circle, rebuild the patches there
            grassFreeCentre = centre;
            grassFreeRadius = r;
            if (ClutterSystem.instance != null) ClutterSystem.instance.ResetGrass(centre, r + 8f);

            Log($"{shot.Id}: spot cleared first: {gone.Count} trees/rocks/bushes and the ground clutter within {r:0.0} m of {V(centre)}");
            return gone.Count;
        }
    }
}
