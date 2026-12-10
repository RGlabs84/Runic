using System;
using System.Collections.Generic;
using UnityEngine;

namespace Wub_Runic.Core.Vfx
{
    /// <summary>
    /// Where the blades of a PAIRED weapon are (0.3.1, reported by HolySpacePapa: runes of the Early Axes at the feet).
    /// Vanilla draws a pair as ONE skinned model, the item's "attach_skin" child, which VisEquipment.AttachItem parents to the
    /// character's root (1.0.32 VisEquipment.cs:1388) and re-binds to the body's bones. Its transform is therefore the feet,
    /// its MeleeWeaponTrail points sit by the feet too, and its mesh bounds are one box across both hands.
    /// The halves are weighted to the bones "LeftHand" and "RightHand", so each blade is a fixed segment in that bone's space.
    /// All but one (FistFenrirClaw) of the vanilla meshes are not readable at runtime, so the segments were measured offline from the 1.0.32 bundles:
    /// the vertices each hand bone owns, taken through the mesh's bind pose. Stale once a game update remodels one of them.
    /// </summary>
    internal static class RunePair
    {
        /// <summary>The player rig's bones are in centimetres (bone scale about 100): the numbers below are metres.</summary>
        internal const float BoneUnit = 0.01f;

        internal readonly struct Blade
        {
            internal readonly Transform Bone;
            internal readonly Vector3 Base, Tip;
            internal readonly float Width;
            internal Blade(Transform bone, Vector3 from, Vector3 tip, float width) { Bone = bone; Base = from; Tip = tip; Width = width; }
        }

        private readonly struct Half
        {
            internal readonly Vector3 Base, Tip;
            internal readonly float Width;
            internal Half(float bx, float by, float bz, float tx, float ty, float tz, float width)
            { Base = new Vector3(bx, by, bz); Tip = new Vector3(tx, ty, tz); Width = width; }
        }

        private readonly struct Pair
        {
            internal readonly Half Left, Right;
            internal Pair(Half left, Half right) { Left = left; Right = right; }
        }

        // Hand bone space: axes and knives run along X (outward: - on the right hand, + on the left), claws along Y (past the
        // knuckles). An axe's segment is its head, a knife's its blade, a claw's everything in front of the knuckles.
        private static readonly Pair Early = new Pair(new Half(0.32f, 0.19f, 0.07f, 0.58f, 0.19f, 0.07f, 0.26f), new Half(-0.32f, 0.19f, 0.07f, -0.58f, 0.19f, 0.07f, 0.26f));
        private static readonly Pair Berzerkr = new Pair(new Half(0.33f, 0.19f, 0.06f, 0.64f, 0.19f, 0.06f, 0.30f), new Half(-0.40f, 0.20f, 0.06f, -0.74f, 0.20f, 0.06f, 0.30f));
        private static readonly Pair BerzerkrLightning = new Pair(new Half(0.32f, 0.19f, 0.07f, 0.63f, 0.19f, 0.07f, 0.30f), new Half(-0.32f, 0.19f, 0.07f, -0.62f, 0.19f, 0.07f, 0.30f));
        private static readonly Pair BerzerkrNature = new Pair(new Half(0.40f, 0.20f, 0.06f, 0.73f, 0.20f, 0.06f, 0.30f), new Half(-0.40f, 0.20f, 0.06f, -0.74f, 0.20f, 0.06f, 0.30f));
        private static readonly Pair SkollAndHati = new Pair(new Half(0.10f, 0.07f, 0.05f, 0.41f, 0.12f, 0.06f, 0.10f), new Half(-0.10f, 0.11f, 0.04f, -0.42f, 0.15f, 0.05f, 0.06f));
        private static readonly Pair Bjorn = new Pair(new Half(0.01f, 0.08f, -0.06f, 0.01f, 0.32f, -0.06f, 0.18f), new Half(-0.01f, 0.08f, -0.06f, -0.01f, 0.32f, -0.06f, 0.18f));
        private static readonly Pair BjornUndead = new Pair(new Half(0.01f, 0.10f, -0.05f, 0.01f, 0.39f, -0.01f, 0.10f), new Half(-0.01f, 0.10f, -0.05f, -0.01f, 0.39f, -0.01f, 0.10f));
        private static readonly Pair Fenrir = new Pair(new Half(0f, 0.10f, -0.05f, 0.01f, 0.38f, -0.05f, 0.10f), new Half(0f, 0.12f, -0.05f, -0.01f, 0.49f, -0.05f, 0.10f));
        private static readonly Pair Gold = new Pair(new Half(0f, 0.06f, 0f, 0f, 0.18f, 0f, 0.18f), new Half(0f, 0.04f, 0f, 0f, 0.17f, 0f, 0.18f));

        private static readonly Dictionary<string, Pair> ByPrefab = new Dictionary<string, Pair>(StringComparer.Ordinal)
        {
            ["AxeEarly"] = Early,
            ["AxeBerzerkr"] = Berzerkr,
            ["AxeBerzerkrBlood"] = Berzerkr,
            ["AxeBerzerkrLightning"] = BerzerkrLightning,
            ["AxeBerzerkrNature"] = BerzerkrNature,
            ["KnifeSkollAndHati"] = SkollAndHati,
            ["FW_KnifeSkollAndHati"] = SkollAndHati,   // the game's two recipe-less copies, same model
            ["SP_KnifeSkollAndHati"] = SkollAndHati,
            ["FistBjornClaw"] = Bjorn,
            ["FistBjornUndeadClaw"] = BjornUndead,
            ["FistFenrirClaw"] = Fenrir,
            ["FistGold"] = Gold,
            ["FistGold_BloodLightning"] = Gold,
            ["FistGold_FrostFire"] = Gold,
        };

        /// <summary>A held item drawn as a skinned model on the character's root (Instantiate adds "(Clone)").</summary>
        internal static bool IsPair(GameObject itemInstance) =>
            itemInstance != null && itemInstance.name.StartsWith("attach_skin", StringComparison.Ordinal);

        /// <summary>Both blades on the wearer's hand bones; empty when the body has no such bones (then no runes are drawn,
        /// rather than runes in the wrong place). A pair this table does not know (another mod's) takes the vanilla pair with
        /// the same hold.</summary>
        internal static List<Blade> BladesOf(GameObject itemInstance)
        {
            var blades = new List<Blade>(2);
            VisEquipment vis = itemInstance.GetComponentInParent<VisEquipment>();
            if (vis == null || vis.m_bodyModel == null) return blades;
            Pair pair = PairFor(itemInstance == vis.m_leftItemInstance ? vis.m_currentLeftItemHash : vis.m_currentRightItemHash);
            foreach (Transform bone in vis.m_bodyModel.bones)
            {
                if (bone == null) continue;
                if (bone.name == "LeftHand") blades.Add(new Blade(bone, pair.Left.Base, pair.Left.Tip, pair.Left.Width));
                else if (bone.name == "RightHand") blades.Add(new Blade(bone, pair.Right.Base, pair.Right.Tip, pair.Right.Width));
            }
            return blades;
        }

        private static Pair PairFor(int itemHash)
        {
            GameObject prefab = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(itemHash) : null;
            if (prefab == null) return Bjorn;
            if (ByPrefab.TryGetValue(prefab.name, out Pair pair)) return pair;
            ItemDrop drop = prefab.GetComponent<ItemDrop>();
            switch (drop != null ? drop.m_itemData.m_shared.m_animationState : ItemDrop.ItemData.AnimationState.Unarmed)
            {
                case ItemDrop.ItemData.AnimationState.DualAxes: return Early;
                case ItemDrop.ItemData.AnimationState.Knives: return SkollAndHati;
                default: return Bjorn;
            }
        }
    }
}
