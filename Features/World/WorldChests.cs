using System.Collections.Generic;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// 0.2.2 (owner 2026-12-06): Runic's chest loot is for chests the WORLD made. Other mods put the crypt and camp chest
    /// prefabs in the build menu; a chest a player places keeps its loot table, so every placed chest was a free Runic roll.
    ///
    /// The test: the chest ZDO's <c>creator</c> (ZDOVars.s_creator) is not 0. Vanilla writes it in Piece.SetCreator, called by
    /// Player.PlacePiece for every piece a player places (1.0.32 Player.cs:3113, Piece.cs:429-438); world generation never
    /// writes it (ZoneSystem.PlaceVegetation / SpawnLocation and DungeonGenerator.PlaceRoom only Instantiate). It is read
    /// from the ZDO, not from Piece.GetCreator(), so it also works on a dedicated server, where the chest has no GameObject.
    ///
    /// THE TRAP, and why the roll is not made at the fill: Player.PlacePiece calls Object.Instantiate FIRST (Player.cs:3103).
    /// Container.Awake runs inside that call and fills the chest at once (Container.cs:93-97, the placing client owns the new
    /// ZDO: ZDOMan.cs:738). SetCreator comes ten lines LATER. At the fill, a chest a player is placing still reads creator 0,
    /// exactly like a world chest. So Runic never rolls during a fill; it rolls on the owner's next Container.CheckForChanges
    /// (an Invoke: it cannot run inside the call that placed the chest), where the creator is readable
    /// (<see cref="ChestTablets"/>). That also covers a build mod that instantiates the chest itself and sets the creator
    /// right after (blueprint mods), with no hook on Player.PlacePiece.
    ///
    /// Not covered (nothing on the ZDO tells these from a world chest, see STATUS.md): a chest spawned with the creator left
    /// at 0 (the <c>spawn</c> devcommand, a build mod that never calls SetCreator, or one that writes it a frame later).
    /// </summary>
    internal static class WorldChests
    {
        /// <summary>True for a chest a player built. A null ZDO counts as not built (nothing to judge).</summary>
        internal static bool IsPlayerBuilt(ZDO zdo) => zdo != null && zdo.GetLong(ZDOVars.s_creator, 0L) != 0L;

        internal static bool IsPlayerBuilt(Container c)
        {
            ZNetView view = c != null ? c.m_nview : null;
            return view != null && view.IsValid() && IsPlayerBuilt(view.GetZDO());
        }

        private static readonly List<ZDO> ZoneBuffer = new List<ZDO>();
        private static readonly HashSet<ZoneSystem.SectorIndex> Visited = new HashSet<ZoneSystem.SectorIndex>();

        /// <summary>
        /// For a roll that has no chest instance, only the chest prefab and a position (HearthShare's server-side Roll): the
        /// chest ZDO standing there, looked up in the ZDO table with vanilla's per-zone query (the RunicServer.StationNear way),
        /// and whether a player built it. No chest found there = false (the roll goes on as before).
        /// </summary>
        internal static bool IsPlayerBuiltAt(Container prefab, Vector3 at)
        {
            ZDOMan man = ZDOMan.instance;
            if (man == null) return false;
            int hash = prefab != null ? RunicHash.Of(global::Utils.GetPrefabName(prefab.gameObject)) : 0;
            ZoneBuffer.Clear();
            Visited.Clear();
            man.FindObjects(ZoneSystem.GetZone(at), ZoneBuffer, Visited);
            ZDO best = null;
            float bestSqr = 0.25f;   // within half a metre: HearthShare passes the chest ZDO's own position
            foreach (ZDO z in ZoneBuffer)
            {
                if (z == null || (hash != 0 && z.GetPrefab() != hash)) continue;
                float sqr = (z.GetPosition() - at).sqrMagnitude;
                if (sqr > bestSqr) continue;
                best = z;
                bestSqr = sqr;
            }
            ZoneBuffer.Clear();
            return IsPlayerBuilt(best);
        }

        // ---- the debug line, once per chest and session --------------------------------------------------------------

        private static readonly HashSet<ZDOID> Said = new HashSet<ZDOID>();

        /// <summary>Debug line for a chest skipped because a player built it. The top-up looks at every loaded chest every
        /// second, so one line per chest and session, not one per look.</summary>
        internal static void SaySkipped(Container c, string why)
        {
            ZNetView view = c != null ? c.m_nview : null;
            ZDO zdo = view != null && view.IsValid() ? view.GetZDO() : null;
            if (zdo == null) return;
            if (Said.Count > 4096) Said.Clear();
            if (!Said.Add(zdo.m_uid)) return;
            string chest = global::Utils.GetPrefabName(c.gameObject);   // not inside the braces: "::" reads as a format colon there
            RunicConfig.LogDebug($"World: chest {chest} at {c.transform.position:F0} was built by a player " +
                                 $"(creator {zdo.GetLong(ZDOVars.s_creator, 0L)}): no Runic loot ({why}).");
        }

        internal static void SaySkipped(string chest, Vector3 at, string why)
        {
            RunicConfig.LogDebug($"World: chest {chest} at {at:F0} was built by a player: no Runic loot ({why}).");
        }
    }
}
