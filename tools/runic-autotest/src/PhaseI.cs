// Phase I: the class armour (ASSET-001 helmets, ASSET-002 plates + base-layer repaint; Features/Items/Armor*.cs).
// Each class/tier set in turn on the test player: our helmet on Helmet_attach with the donor's helmet visual gone and the
// hair hidden, every plate on its bone at the manifest transform, the shared Custom/Creature materials, the repainted body
// textures and extras, then unequip removes everything. Screenshots front and back per class and tier through the real game
// camera (post-processing included), at a fixed distance with the camera on the sun's side.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Features.Items;

namespace RunicAutoTest
{
    public partial class AutoTest
    {
        const float ArmorShotDistance = 3.3f;    // metres from the player's root, fixed for every shot
        const float ArmorShotHeight = 0.98f;     // look-at height above the feet (mid-figure)

        IEnumerator PhaseI()
        {
            Player p = Player.m_localPlayer;
            ResetPlayer();
            p.UnequipAllItems();
            yield return Sec(0.5f);
            VisEquipment ve = p.m_visEquipment;
            int hairBefore = ve.m_hairItem;
            Result("INFO", "armour data", $"{ArmorSpec.Pieces.Count} pieces, {ArmorSpec.Materials.Count} materials, repaint {(ArmorSpec.Repaint != null ? "v2" : "MISSING")}; " +
                                          $"bundle armour prefabs {RunicBundle.AssetNames.Count(n => n.Contains("/armor/") && n.EndsWith("_model.prefab"))}; hair item {hairBefore}");

            // T4 base swap is visual only: the gameplay numbers equal the Deep North items' (× the class armour multiplier).
            foreach (var (cls, slot, dn) in new[] { (RunicClass.Mage, "Chest", "ArmorDeepNorthMageChest"), (RunicClass.Mage, "Legs", "ArmorDeepNorthMagelegs"),
                                                     (RunicClass.Paladin, "Chest", "ArmorDeepNorthHeavyChest"), (RunicClass.Paladin, "Legs", "ArmorDeepNorthHeavylegs") })
            {
                var ours = ObjectDB.instance.GetItemPrefab(RunicIds.Armor(cls, 4, slot))?.GetComponent<ItemDrop>()?.m_itemData?.m_shared;
                var don = ObjectDB.instance.GetItemPrefab(dn)?.GetComponent<ItemDrop>()?.m_itemData?.m_shared;
                if (ours == null || don == null) { Result("FAIL", $"T4 stats {cls} {slot}", "item or donor missing"); continue; }
                float mult = ItemsConfig.ArmorMultiplier(cls);
                bool ok = Mathf.Approximately(ours.m_armor, don.m_armor * mult) && Mathf.Approximately(ours.m_armorPerLevel, don.m_armorPerLevel * mult)
                          && ours.m_weight == don.m_weight && ours.m_maxDurability == don.m_maxDurability && ours.m_durabilityPerLevel == don.m_durabilityPerLevel
                          && ours.m_movementModifier == don.m_movementModifier && ours.m_maxQuality == don.m_maxQuality
                          && ours.m_heatResistanceModifier == don.m_heatResistanceModifier && ours.m_equipStatusEffect == don.m_equipStatusEffect
                          && ours.m_damageModifiers.Count == don.m_damageModifiers.Count;
                string look = ours.m_armorMaterial != null ? ours.m_armorMaterial.name : "-";
                Check(ok, $"T4 stats {cls} {slot} = {dn}",
                    $"armor {ours.m_armor} (donor {don.m_armor} x {mult}), per level {ours.m_armorPerLevel}, weight {ours.m_weight}/{don.m_weight}, durability {ours.m_maxDurability}/{don.m_maxDurability} " +
                    $"+{ours.m_durabilityPerLevel}, move {ours.m_movementModifier}/{don.m_movementModifier}, heat {ours.m_heatResistanceModifier}/{don.m_heatResistanceModifier}, " +
                    $"eitr {ours.m_eitrRegenModifier}, quality {ours.m_maxQuality}, mods {ours.m_damageModifiers.Count}; body material {look}");
            }

            EnvMan env = EnvMan.instance;
            if (env != null) { env.m_debugTimeOfDay = true; env.m_debugTime = 0.37f;   /* morning: a lower sun than noon, no blown-out ivory and steel */ env.m_debugEnv = "Clear"; }
            yield return Sec(3f);

            foreach (RunicClass cls in Classes)
                for (int tier = 1; tier <= 4; tier++)
                {
                    var items = ArmorSlots.Select(s => Give(RunicIds.Armor(cls, tier, s), 1)).ToList();
                    if (items.Any(x => x == null))
                    {
                        Result("FAIL", $"armour {cls} T{tier}", "could not give all three pieces");
                        foreach (var x in items.Where(x => x != null)) p.GetInventory().RemoveItem(x);
                        continue;
                    }
                    foreach (var x in items) p.EquipItem(x, false);
                    yield return Sec(0.8f);
                    CheckWorn(p, cls, tier, hairBefore);
                    yield return ArmorShots(p, $"I-{cls}-T{tier}");

                    foreach (var x in items) p.UnequipItem(x, false);
                    yield return Sec(0.8f);
                    CheckRemoved(p, cls, tier);
                    foreach (var x in items) p.GetInventory().RemoveItem(x);
                }

            if (env != null) { env.m_debugTimeOfDay = false; env.m_debugEnv = ""; }
            foreach (var kv in ArmorRepaint.Report.OrderBy(k => k.Key)) Result("INFO", "repaint " + kv.Key, kv.Value);
            DumpRepaintTextures();
            ResetPlayer();
            Face(Fwd);
        }

        /// <summary>Every repainted texture and its vanilla source, read back to &lt;out&gt;/img/tex/ for the look comparison
        /// against unity/blender/out/armor/repaint/preview + extras_preview (the approved previews).</summary>
        static void DumpRepaintTextures()
        {
            Type ic = Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule");
            var enc = ic?.GetMethod("EncodeToPNG", new[] { typeof(Texture2D) });
            if (enc == null) { Log("tex dump: no EncodeToPNG"); return; }
            string dir = System.IO.Path.Combine(Img, "tex");
            System.IO.Directory.CreateDirectory(dir);
            int n = 0;
            var sources = new HashSet<string>(ArmorSpec.Repaint.ExtraMasks.Select(x => x.Split('|')[1]).Concat(ArmorSpec.Repaint.BodyBaseTexture.Values));
            var done = new HashSet<string>();
            foreach (Texture t in Resources.FindObjectsOfTypeAll<Texture2D>())
            {
                if (t == null || t.name.Contains("_glow_")) continue;
                if (!t.name.Contains("_runic_") && !(sources.Contains(t.name) && done.Add(t.name))) continue;
                try
                {
                    Color32[] px = ArmorLook.ReadBack(t, Vector2.one, Vector2.zero, t.width, t.height);
                    var tmp = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false);
                    tmp.SetPixels32(px);
                    tmp.Apply();
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, t.name + ".png"), (byte[])enc.Invoke(null, new object[] { tmp }));
                    UnityEngine.Object.Destroy(tmp);
                    n++;
                }
                catch (Exception e) { Log("tex dump " + t.name + ": " + e.Message); }
            }
            Result("INFO", "repainted textures dumped", $"{n} PNG in {dir}");
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        static List<Transform> OurPieces(VisEquipment ve)
            => ve.m_visual.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.StartsWith(ArmorModels.PieceObjectPrefix) && !t.name.EndsWith(ArmorModels.AnchorSuffix)).ToList();

        void CheckWorn(Player p, RunicClass cls, int tier, int hairBefore)
        {
            VisEquipment ve = p.m_visEquipment;
            string tag = $"armour {cls} T{tier}";

            // --- helmet: ours on Helmet_attach, nothing of the donor's helmet, hair hidden
            ArmorSpec.Piece hp = ArmorSpec.PiecesFor(cls, tier, "helmet").FirstOrDefault();
            GameObject hi = ve.m_helmetItemInstance;
            Transform ourHelm = hi != null && hp != null ? FindDeep(hi.transform, ArmorModels.PieceObjectPrefix + hp.Name) : null;
            var foreign = hi != null ? hi.GetComponentsInChildren<Renderer>(true).Where(r => r.enabled && !r.name.StartsWith(ArmorModels.PieceObjectPrefix)).Select(r => r.name).ToList() : new List<string>();
            float sc = ourHelm != null ? ourHelm.lossyScale.x / ve.m_helmet.lossyScale.x : 0f;
            Check(hi != null && ourHelm != null && hi.transform.parent == ve.m_helmet && foreign.Count == 0 && Mathf.Abs(sc - 1f) < 0.01f,
                $"{tag}: helmet on Helmet_attach, donor visual hidden",
                $"instance {(hi != null ? hi.name : "none")} under {(hi != null && hi.transform.parent != null ? hi.transform.parent.name : "-")}, ours {(ourHelm != null ? ourHelm.name : "MISSING")}, " +
                $"scale vs Helmet_attach {sc:0.000}, other renderers [{string.Join(", ", foreign)}]");
            var helmShared = ObjectDB.instance.GetItemPrefab(RunicIds.Armor(cls, tier, "Helmet"))?.GetComponent<ItemDrop>()?.m_itemData?.m_shared;
            Check(helmShared != null && helmShared.m_helmetHideHair == ItemDrop.ItemData.HelmetHairType.Hidden && (hairBefore == 0 || ve.m_hairItemInstance == null),
                $"{tag}: hair hidden", $"m_helmetHideHair {helmShared?.m_helmetHideHair}, hair instance {(ve.m_hairItemInstance != null ? ve.m_hairItemInstance.name : "none")} (hair item {hairBefore})");

            // --- plates: every chest/legs piece on its bone at the manifest transform (attach_<bone> at unit local scale)
            var plates = ArmorSpec.PiecesFor(cls, tier, "chest").Concat(ArmorSpec.PiecesFor(cls, tier, "legs")).ToList();
            var bad = new List<string>();
            int okPlates = 0;
            foreach (ArmorSpec.Piece pc in plates)
            {
                Transform mesh = FindDeep(ve.m_visual.transform, ArmorModels.PieceObjectPrefix + pc.Name);
                Transform anchor = mesh != null ? mesh.parent : null;
                Transform attach = anchor != null ? anchor.parent : null;
                Transform bone = attach != null ? attach.parent : null;
                if (mesh == null) { bad.Add(pc.Name + " missing"); continue; }
                if (bone == null || bone.name != pc.Bone) { bad.Add($"{pc.Name} on '{(bone != null ? bone.name : "-")}' not {pc.Bone}"); continue; }
                float dp = (anchor.localPosition - pc.Position).magnitude, dr = Quaternion.Angle(anchor.localRotation, pc.Rotation);
                float ratio = mesh.lossyScale.x / (bone.lossyScale.x * pc.Scale.x);
                if (dp > 1e-4f || dr > 0.05f || Mathf.Abs(ratio - 1f) > 0.01f || attach.localPosition.sqrMagnitude > 1e-8f)
                { bad.Add($"{pc.Name}: offset {dp:0.00000}, angle {dr:0.00}, scale ratio {ratio:0.000}"); continue; }
                okPlates++;
            }
            Check(bad.Count == 0 && plates.Count > 0, $"{tag}: plates on their bones",
                $"{okPlates} of {plates.Count} [{string.Join(", ", plates.Select(x => x.Name.Substring(x.Name.IndexOf('_', x.Name.IndexOf('_') + 1) + 1) + "@" + x.Bone))}]" +
                (bad.Count > 0 ? "; " + string.Join("; ", bad) : "") + $"; bone LeftArm lossy {FindDeep(ve.m_visual.transform, "LeftArm")?.lossyScale.x:0.0}");

            // --- materials: shared, Custom/Creature, one per slot, the table's keys
            var matBad = new List<string>();
            int slots = 0;
            foreach (ArmorSpec.Piece pc in plates.Concat(hp != null ? new[] { hp } : new ArmorSpec.Piece[0]))
            {
                Transform t = pc.IsHelmet ? ourHelm : FindDeep(ve.m_visual.transform, ArmorModels.PieceObjectPrefix + pc.Name);
                MeshRenderer mr = t != null ? t.GetComponent<MeshRenderer>() : null;
                if (mr == null) { matBad.Add(pc.Name + " no renderer"); continue; }
                Material[] ms = mr.sharedMaterials;
                if (ms.Length != pc.Slots.Length) { matBad.Add($"{pc.Name}: {ms.Length} materials for {pc.Slots.Length} slots"); continue; }
                for (int i = 0; i < ms.Length; i++)
                {
                    slots++;
                    if (ms[i] == null || ms[i].shader == null || ms[i].shader.name != ArmorModels.Shader || ms[i] != ArmorModels.BuiltMaterial(pc.MaterialKeys[i]))
                        matBad.Add($"{pc.Name}[{pc.Slots[i]}]: {(ms[i] != null ? ms[i].name + "/" + ms[i].shader?.name : "null")}");
                    else if (ms[i].GetTexture("_MainTex") == null || ms[i].GetTexture("_EmissionMap") == null)
                        matBad.Add($"{pc.Name}[{pc.Slots[i]}]: maps missing");
                }
            }
            Check(matBad.Count == 0 && slots > 0, $"{tag}: materials", $"{slots} slots, {ArmorModels.Shader}, shared per key" + (matBad.Count > 0 ? "; " + string.Join("; ", matBad.Take(6)) : ""));

            // --- no broken shader anywhere on the player (hot pink = null / InternalErrorShader / unsupported): every renderer
            // under the player's visual (body, helmet, plates, the base layer's vanilla extras, hair), every material slot.
            var broken = new List<string>();
            int checkedMats = 0;
            foreach (Renderer r in ve.m_visual.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || r.GetType().Name == "ParticleSystemRenderer") continue;
                foreach (Material m in r.sharedMaterials)
                {
                    checkedMats++;
                    Shader sh = m != null ? m.shader : null;
                    bool ours = r.name.StartsWith(ArmorModels.PieceObjectPrefix);
                    if (m == null || sh == null || sh.name == "Hidden/InternalErrorShader" || !sh.isSupported
                        || (ours && sh.name != ArmorModels.Shader))
                        broken.Add($"{r.name}: {(m != null ? m.name : "null material")} / {(sh != null ? sh.name + (sh.isSupported ? "" : " (unsupported)") : "null shader")}");
                }
            }
            Check(broken.Count == 0 && checkedMats > 0, $"{tag}: no broken shader on the player",
                $"{checkedMats} material slots on enabled renderers" + (broken.Count > 0 ? "; " + string.Join("; ", broken.Take(8)) : ""));

            // --- body: the repainted textures on the player's body material
            Material body = ve.m_bodyModel.material;
            string chest = RunicIds.Armor(cls, tier, "Chest"), legs = RunicIds.Armor(cls, tier, "Legs");
            Texture ct = body.GetTexture("_ChestTex"), lt = body.GetTexture("_LegsTex");
            Texture wc = ArmorLook.BodyTextureFor(chest, true), wl = ArmorLook.BodyTextureFor(legs, false);
            Check(ct != null && ct == wc && lt != null && lt == wl && ArmorLook.IsRepainted(chest) && ArmorLook.IsRepainted(legs),
                $"{tag}: body textures repainted",
                $"_ChestTex {(ct != null ? ct.name + " " + ct.width + "px" : "null")} (ours {(wc != null ? wc.name : "none")}), _LegsTex {(lt != null ? lt.name + " " + lt.width + "px" : "null")} (ours {(wl != null ? wl.name : "none")}); " +
                $"{(ArmorRepaint.Report.TryGetValue("body:" + ArmorRepaint.BodyKey(cls, tier, true), out string rc) ? rc : "")}");
            ArmorLook.ExtrasReport.TryGetValue(chest, out string xc);
            ArmorLook.ExtrasReport.TryGetValue(legs, out string xl);
            Result("INFO", $"{tag}: base extras", $"chest: {xc ?? "none"}; legs: {xl ?? "none"}");
        }

        void CheckRemoved(Player p, RunicClass cls, int tier)
        {
            VisEquipment ve = p.m_visEquipment;
            List<Transform> left = OurPieces(ve);
            Material body = ve.m_bodyModel.material;
            Texture ct = body.GetTexture("_ChestTex"), lt = body.GetTexture("_LegsTex");
            bool bodyClear = ct != ArmorLook.BodyTextureFor(RunicIds.Armor(cls, tier, "Chest"), true) && lt != ArmorLook.BodyTextureFor(RunicIds.Armor(cls, tier, "Legs"), false);
            Check(left.Count == 0 && ve.m_helmetItemInstance == null && bodyClear, $"armour {cls} T{tier}: unequip removes everything",
                $"{left.Count} of our pieces left [{string.Join(", ", left.Select(t => t.name))}], helmet instance {(ve.m_helmetItemInstance != null ? "still there" : "none")}, " +
                $"body _ChestTex {(ct != null ? ct.name : "null")}, _LegsTex {(lt != null ? lt.name : "null")}");
        }

        /// <summary>Front and back of the player through the game's own camera (GameCamera paused so it stays put), the camera
        /// always on the sun's side at <see cref="ArmorShotDistance"/>: the player turns, not the light.</summary>
        IEnumerator ArmorShots(Player p, string name)
        {
            GameCamera gc = GameCamera.instance;
            Camera cam = gc != null ? gc.m_camera : null;
            if (cam == null) { Log("armour shots: no game camera"); yield break; }
            Vector3 sunDir = RenderSettings.sun != null ? RenderSettings.sun.transform.forward : Vector3.down;
            var toSun = new Vector3(-sunDir.x, 0f, -sunDir.z);
            if (toSun.sqrMagnitude < 1e-4f) toSun = Fwd;
            toSun.Normalize();
            float fov = cam.fieldOfView;
            foreach (var (view, face) in new[] { ("front", toSun), ("back", -toSun) })
            {
                ResetPlayer();
                Face(face);
                yield return Sec(0.6f);
                Face(face);
                gc.enabled = false;
                try
                {
                    Vector3 at = p.transform.position + Vector3.up * ArmorShotHeight;
                    Vector3 from = at + toSun * ArmorShotDistance + Vector3.up * 0.25f;
                    cam.transform.position = from;
                    cam.transform.rotation = Quaternion.LookRotation(at - from);
                    cam.fieldOfView = 50f;
                }
                catch (Exception e) { Log("armour shots: " + e.Message); }
                yield return Shot($"{name}-{view}", null);
                cam.fieldOfView = fov;
                gc.enabled = true;
            }
            Face(Fwd);
        }
    }
}
