using System;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.World
{
    /// <summary>
    /// The embedded AssetBundle "runic_assets" (built by unity/build-bundle.sh, embedded by the csproj as
    /// Runic.Bundles.runic_assets). It carries geometry only: the prefab <see cref="ModelName"/> = MeshFilter
    /// (mesh "RuneStone", submeshes 0 Stone / 1 Groove / 2 Panel, readable) + MeshRenderer with three EMPTY material
    /// slots + a convex MeshCollider. No scripts, shaders or textures; <see cref="RuneStoneLook"/> dresses it from a
    /// vanilla donor material.
    ///
    /// The bundle itself is opened once by <see cref="RunicBundle"/> (Core; the Runic station's models share it). Any
    /// failure is logged and leaves <see cref="Model"/> null, and <see cref="RuneStonePrefab"/> falls back to the cloned
    /// vanilla stone.
    /// </summary>
    internal static class RuneStoneBundle
    {
        internal const string ResourceName = RunicBundle.ResourceName;
        internal const string ModelName = "Runic_RuneStoneModel";

        private static bool _tried;
        private static GameObject _model;

        private static bool IsAlive(UnityEngine.Object o) => !ReferenceEquals(o, null) && o != null;

        /// <summary>The bundled stone prefab (an asset: never activate or modify it, instantiate it), or null.</summary>
        internal static GameObject Model
        {
            get
            {
                Load();
                return IsAlive(_model) ? _model : null;
            }
        }

        private static void Load()
        {
            if (_tried) return;
            _tried = true;
            try
            {
                // Core opens the bundle once for every feature (the Items station models live in it too).
                if (RunicBundle.Bundle == null) return;   // Core already said why
                GameObject model = RunicBundle.Get<GameObject>(ModelName);
                string problem = Check(model);
                if (problem != null)
                {
                    Plugin.Log.LogWarning($"Runic: the bundled rune stone is unusable ({problem}); assets: [{string.Join(", ", RunicBundle.AssetNames)}] - using the cloned vanilla stone.");
                    return;
                }
                _model = model;
                Mesh mesh = model.GetComponent<MeshFilter>().sharedMesh;
                RunicConfig.LogDebug($"World: '{ModelName}' from '{ResourceName}': mesh {mesh.name} " +
                                     $"{mesh.vertexCount} verts, {mesh.subMeshCount} submeshes, bounds {mesh.bounds.size}.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Runic: loading the rune stone from '{ResourceName}' failed - rune stones use the cloned vanilla stone. {e}");
                _model = null;
            }
        }

        private static string Check(GameObject model)
        {
            if (model == null) return $"no prefab '{ModelName}'";
            MeshFilter mf = model.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return "no mesh";
            if (mf.sharedMesh.subMeshCount != 3) return $"{mf.sharedMesh.subMeshCount} submeshes, expected 3";
            if (!mf.sharedMesh.isReadable) return "mesh not readable";
            if (model.GetComponent<MeshRenderer>() == null) return "no MeshRenderer";
            MeshCollider mc = model.GetComponent<MeshCollider>();
            if (mc == null || mc.sharedMesh == null) return "no collider";
            return null;
        }
    }
}
