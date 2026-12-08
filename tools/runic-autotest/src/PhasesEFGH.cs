// Phase E (inscription), F (rune stone), G (station + extensions), H (save).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;
using Wub_Runic.Core.Vfx;
using Wub_Runic.Features.Inscriptions;
using Wub_Runic.Features.Items;
using Wub_Runic.Features.World;

namespace RunicAutoTest
{
    public partial class AutoTest
    {
        static CraftingStation station;

        /// <summary>The Runic station 4 m ahead (inside the server's 6 m Inscribe Station Range), placed once.</summary>
        static CraftingStation EnsureStation()
        {
            if (station != null) return station;
            // The test world is kept between runs, and every run placed its station on the same spot: stations piled up
            // there, and each extension attaches to the nearest one, so this run's station got only some of them (phase L
            // "Needs station level 6" with 4 extensions attached, 2026-12-08 diag-BEGL). Earlier runs' Runic pieces go first.
            Vector3 spot = Origin + Fwd * 4f;
            int cleared = 0;
            foreach (Piece old in UnityEngine.Object.FindObjectsByType<Piece>(FindObjectsSortMode.None))
            {
                if (old == null || Vector3.Distance(old.transform.position, spot) > 12f) continue;
                string n = Utils.GetPrefabName(old.gameObject);
                if (n != RunicIds.Station && !n.StartsWith("Runic_Station_Ext", StringComparison.Ordinal)) continue;
                ZNetView v = old.GetComponent<ZNetView>();
                if (v != null && v.IsValid()) { v.ClaimOwnership(); v.Destroy(); cleared++; }
            }
            if (cleared > 0) Result("INFO", "earlier runs' station pieces removed", $"{cleared} Runic station piece(s) within 12 m of the spot");
            GameObject go = PlacePiece(RunicIds.Station, spot, Quaternion.LookRotation(-Fwd));
            station = go != null ? go.GetComponent<CraftingStation>() : null;
            return station;
        }

        // ------------------------------------------------------------------------------------------ E: inscription

        IEnumerator PhaseE()
        {
            Player p = Player.m_localPlayer;
            ResetPlayer();
            RuneDef rune = RuneCatalog.Get("Thurisaz");   // tier 1: a level-1 station is enough
            CraftingStation cs = EnsureStation();
            Check(cs != null, "place Runic station", cs != null ? $"at {V(cs.transform.position)}, m_name {cs.m_name}" : "Runic_Station could not be instantiated");
            if (cs == null) yield break;
            yield return Sec(1.5f);
            Check(PlayerRunes.IsLearned(p, rune.Id), "rune learned (mirror)", rune.Id);

            ItemDrop.ItemData sword = Give("SwordIron", 1);
            Check(sword != null && ItemRunes.CanBeInscribed(sword), "give SwordIron", sword == null ? "AddItem returned null" : $"CanBeInscribed {ItemRunes.CanBeInscribed(sword)}");
            if (sword == null) yield break;

            // The cost (shards of the rune's tier + the tier's material, from Inscriptions' synced config), given to the player.
            var cost = InscriptionCost.Cost(p, rune);
            foreach (var line in cost)
                if (line.Need > 0 && !line.Missing) Give(line.Prefab, line.Need);
            cost = InscriptionCost.Cost(p, rune);
            Check(InscriptionCost.CanAfford(p, rune), "cost in the inventory", string.Join(", ", cost.Select(l => $"{l.Prefab} {l.Have}/{l.Need}{(l.Missing ? " MISSING PREFAB" : "")}")));

            // Open the station the way the player does (CraftingStation.Interact -> SetCraftingStation + InventoryGui.Show).
            // Bypasses, test only: this instance's use distance (the tester stands 4 m away) and the roof check (the nocost
            // cheat flag, which CraftingStation.CheckUsable honours). The server's own range check is untouched.
            float useDistance = cs.m_useDistance;
            bool noCost = p.m_noPlacementCost;
            cs.m_useDistance = 10f;
            p.m_noPlacementCost = true;
            cs.Interact(p, false, false);
            yield return Sec(0.5f);
            string how = "CraftingStation.Interact";
            if (p.GetCurrentCraftingStation() != cs)
            {
                p.SetCraftingStation(cs);
                InventoryGui.instance.Show(null, 3);
                how = "SetCraftingStation + InventoryGui.Show (Interact did not open it)";
                yield return Sec(0.5f);
            }
            Check(InscriptionCost.CurrentRunicStation(p) == cs, "at the Runic station", $"{how}; station level {cs.GetLevel()}");

            // The real inscribe: local checks, RunicAuthority.RequestInscribe, spend + ItemRunes.Inscribe on approval.
            bool done = false, ok = false;
            string msg = null;
            bool sent = InscriptionCost.RequestInscribe(p, sword, rune, (o, m) => { done = true; ok = o; msg = m; }, out string why);
            Check(sent, "RequestInscribe sent", sent ? "waiting for the server" : "not sent: " + Localize(why));
            if (sent)
            {
                yield return WaitFor(() => done, 10f);
                Check(waitOk && ok, "server approved + inscribed", waitOk ? $"ok {ok}: {Localize(msg)}" : "no callback within 10 s");
            }
            InventoryGui.instance.Hide();
            cs.m_useDistance = useDistance;
            p.m_noPlacementCost = noCost;

            RuneDef on = ItemRunes.GetInscription(sword);
            Check(on != null && on.Id == rune.Id, "inscription on the item", $"ItemRunes.GetInscription = {on?.Id ?? "none"}; costs left {string.Join(", ", InscriptionCost.Cost(p, rune).Select(l => $"{l.Prefab} {l.Have}"))}");

            bool eq = p.EquipItem(sword);
            yield return WaitFor(() => p.m_visEquipment != null && p.m_visEquipment.m_rightItemInstance != null
                                       && p.m_visEquipment.m_rightItemInstance.GetComponent<RuneBlade>() != null, 6f);
            GameObject held = p.m_visEquipment != null ? p.m_visEquipment.m_rightItemInstance : null;
            RuneBlade blade = held != null ? held.GetComponent<RuneBlade>() : null;
            Check(eq && blade != null && blade._rune == rune.Id, "RuneBlade on the held sword",
                $"equipped {eq}, right-hand instance {(held != null ? held.name : "none")}, RuneBlade {(blade != null ? "rune " + blade._rune : "MISSING")}, " +
                $"RuneGlow {(held != null && held.GetComponent<RuneGlow>() != null)}, player ZDO {RunicIds.ZdoInscribed} {PlayerZdo?.GetInt(RunicIds.ZdoInscribed)}");
            // 0.2.2: with Item Glow off (the default) the inscribed item keeps its own materials; the rune shows as particles.
            int recoloured = held == null ? -1 : held.GetComponentsInChildren<Renderer>(true)
                .Where(r => r != null)
                .SelectMany(r => r.sharedMaterials).Count(m => m != null && m.name.EndsWith("_RunicInscr", StringComparison.Ordinal));
            RuneGlow glow = held != null ? held.GetComponent<RuneGlow>() : null;
            bool glowOn = InscriptionsFeature.ItemGlowOn;
            Check(held != null && (glowOn ? recoloured > 0 : recoloured == 0 && (glow == null || !glow.Surface)),
                glowOn ? "inscribed sword is lit (Item Glow on)" : "inscribed sword keeps its own materials (Item Glow off)",
                $"Item Glow {(glowOn ? "on" : "off")}; {recoloured} recoloured material(s); RuneGlow {(glow == null ? "none" : glow.Surface ? "with surface layers" : "trail colour only")}");
            Face(Fwd);
            yield return Sec(1f);
            yield return Shot("E-inscribed-sword", null);
            Face(-Fwd + Vector3.down * 0.3f);   // the camera behind the player, looking back over the sword hand
            yield return Shot("E-inscribed-sword-back", null);
            Face(Fwd);
        }

        static string Localize(string token) => token == null ? "" : Localization.instance != null ? Localization.instance.Localize(token) : token;

        // ------------------------------------------------------------------------------------------ F: rune stone

        IEnumerator PhaseF()
        {
            Player p = Player.m_localPlayer;
            ResetPlayer();
            const string runeId = "Isa";
            Cmd("runic_revoke me " + runeId);
            yield return WaitFor(() => !RunicMirror.Learned.Contains(runeId), 8f);
            Check(waitOk, "revoke " + runeId + " first", $"mirror knows {runeId}: {RunicMirror.Learned.Contains(runeId)}; server: {RunicAuthority.ServerIsLearned(HostUid, runeId)}");

            Vector3 at = OnGround(Origin + Right * 3.5f + Fwd * 1.5f);
            GameObject go = Spawn(RunicIds.RuneStone, at, Quaternion.LookRotation(Origin - at));
            ZNetView nv = go != null ? go.GetComponent<ZNetView>() : null;
            Check(nv != null && nv.IsValid(), "spawn Runic_RuneStone", go == null ? "not in ZNetScene" : $"ZDO valid {nv != null && nv.IsValid()}");
            if (nv == null || !nv.IsValid()) yield break;
            nv.GetZDO().Set(RunicIds.ZdoStoneRune, runeId);   // what StonePlacement writes when it places one
            ZDOID id = nv.GetZDO().m_uid;
            var stone = go.GetComponent<RuneStoneObject>();
            yield return Sec(2f);
            string hover = stone != null ? stone.GetHoverText() : "";
            Check(stone != null && stone.Rune?.Id == runeId && hover.Contains(runeId), "stone holds the rune", $"RuneStoneObject.Rune {stone?.Rune?.Id}; hover '{hover.Replace("\n", " / ")}'");
            yield return Shot("F-rune-stone", go.transform.position + Vector3.up * 1.2f);

            // Diagnose the panel glyph (first run: the groove glowed but the panel showed no glyph).
            Transform glyphT = go.transform.Find("Runic_Glyph");
            MeshFilter modelMf = null;
            foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
                if (mf.transform != glyphT && mf.sharedMesh != null) { modelMf = mf; break; }
            string glyphInfo = glyphT == null ? "NO Runic_Glyph child" :
                $"child active {glyphT.gameObject.activeInHierarchy}; mesh {glyphT.GetComponent<MeshFilter>()?.sharedMesh?.name} " +
                $"verts {glyphT.GetComponent<MeshFilter>()?.sharedMesh?.vertexCount}; renderer enabled {glyphT.GetComponent<MeshRenderer>()?.enabled}; " +
                $"shader '{glyphT.GetComponent<MeshRenderer>()?.sharedMaterial?.shader?.name}'; queue {glyphT.GetComponent<MeshRenderer>()?.sharedMaterial?.renderQueue}; " +
                $"local pos {glyphT.GetComponent<MeshFilter>()?.sharedMesh?.bounds.center:F2} size {glyphT.GetComponent<MeshFilter>()?.sharedMesh?.bounds.size:F2}";
            string modelInfo = modelMf == null ? "no model mesh" :
                $"model '{modelMf.sharedMesh.name}' readable {modelMf.sharedMesh.isReadable}, submeshes {modelMf.sharedMesh.subMeshCount}, " +
                $"materials [{string.Join(", ", System.Array.ConvertAll(modelMf.GetComponent<MeshRenderer>()?.sharedMaterials ?? new Material[0], m => m == null ? "null" : m.shader.name))}]";
            Check(glyphT != null, "stone panel glyph", glyphInfo + " | " + modelInfo);

            // A close, square-on look at the panel: 2.6 m in front of the stone's face (+Z), at panel height. Move the
            // rigidbody too: physics overwrites a bare transform.position on the next step.
            Vector3 face = OnGround(go.transform.position + go.transform.forward * 2.6f);
            p.transform.position = face;
            if (p.m_body != null) { p.m_body.position = face; p.m_body.linearVelocity = Vector3.zero; }
            p.transform.rotation = Quaternion.LookRotation(-go.transform.forward);
            yield return Sec(0.8f);
            yield return Shot("F-rune-stone-closeup", go.transform.position + Vector3.up * 1.1f);

            // (The solid-quad probe that swapped this glyph to a magenta Sprites/Default quad was removed on 2026-11-18: the
            // glyph bug it split was fixed long ago, the closeup above covers it, and hot pink on screen reads as a broken shader.)
            MeshRenderer glyphR = glyphT != null ? glyphT.GetComponent<MeshRenderer>() : null;
            if (glyphR != null)
            {
                Material keep = glyphR.sharedMaterial;
                Log($"glyph material: shader {keep?.shader?.name}, mainTexture {keep?.mainTexture?.name} " +
                    $"{(keep?.mainTexture != null ? keep.mainTexture.width + "x" + keep.mainTexture.height : "")}, " +
                    $"_TintColor {(keep != null && keep.HasProperty("_TintColor") ? keep.GetColor("_TintColor").ToString() : "n/a")}, " +
                    $"_Color {(keep != null && keep.HasProperty("_Color") ? keep.GetColor("_Color").ToString() : "n/a")}");
            }

            // The client read path: Interactable.Interact -> StoneReading.RequestFromClient -> the server learns + destroys.
            int msgMark = MessageMark();
            bool asked = stone.Interact(p, false, false);
            Check(asked, "Interact sent the read request", $"returned {asked}");
            // The instance goes a frame or more after its ZDO (ZNetScene removes it on its next update), so wait for both.
            yield return WaitFor(() => ZDOMan.instance.GetZDO(id) == null && go == null && RunicMirror.Learned.Contains(runeId), 10f);
            Check(ZDOMan.instance.GetZDO(id) == null && go == null, "stone consumed", $"ZDO gone {ZDOMan.instance.GetZDO(id) == null}, instance gone {go == null}");
            Check(RunicMirror.Learned.Contains(runeId) && RunicAuthority.ServerIsLearned(HostUid, runeId), "rune learned from the stone",
                $"mirror {RunicMirror.Learned.Contains(runeId)}, server {RunicAuthority.ServerIsLearned(HostUid, runeId)}; messages: {string.Join(" / ", MessagesSince(msgMark))}");
            if (go != null) Remove(go);
        }

        // ------------------------------------------------------------------------------------------ G: station level

        IEnumerator PhaseG()
        {
            Player p = Player.m_localPlayer;
            ResetPlayer();
            CraftingStation cs = EnsureStation();
            if (cs == null) { Result("FAIL", "Runic station", "could not be placed"); yield break; }
            Vector3 c = cs.transform.position;
            var placed = new List<GameObject>();
            // Seven extensions on the far half-circle, 2.5 m from the station (StationExtension.m_maxStationDistance is 5 m
            // on the vanilla donors), so none stands on the tester.
            for (int tier = 2; tier <= 8; tier++)
            {
                float deg = -90f + (tier - 2) * 30f;
                Vector3 dir = Quaternion.Euler(0f, deg, 0f) * Fwd;
                GameObject ext = PlacePiece(RunicIds.StationExtension(tier), c + dir * 2.5f, Quaternion.LookRotation(-dir));
                if (ext == null) Result("FAIL", "place " + RunicIds.StationExtension(tier), "could not be instantiated");
                else placed.Add(ext);
            }
            yield return Sec(3f);   // CraftingStation re-reads its extensions every 2 s (GetExtensions timer)
            int level = cs.GetLevel();
            var info = placed.Where(x => x != null).Select(x =>
            {
                var se = x.GetComponent<StationExtension>();
                return $"{x.name.Replace("(Clone)", "")} {Vector3.Distance(x.transform.position, c):0.0}/{(se != null ? se.m_maxStationDistance : 0f):0.#} m" +
                       $"{(se != null && se.m_craftingStation != null && se.m_craftingStation.m_name == cs.m_name ? "" : " WRONG STATION")}";
            });
            Check(level == 8, "station level 8", $"CraftingStation.GetLevel() = {level}; {placed.Count(x => x != null)} extensions standing: {string.Join(", ", info)}");

            // --- ASSET-003: our own models on every piece (Features/Items/StationLook.cs)
            var pieces = new List<GameObject> { cs.gameObject };
            pieces.AddRange(placed.Where(x => x != null));
            foreach (GameObject go in pieces)
            {
                string n = go.name.Replace("(Clone)", "");
                List<string> bad = StationVisualProblems(go, out string what);
                Check(bad.Count == 0, "own model: " + n, bad.Count == 0 ? what : string.Join("; ", bad));
            }

            // --- build-menu icons: ours on all 8 (station.png, station_ext<tier>.png via ItemIcons), never the donors'
            foreach (string n in new[] { RunicIds.Station }.Concat(Enumerable.Range(2, 7).Select(RunicIds.StationExtension)))
            {
                GameObject prefab = ZNetScene.instance.GetPrefab(n);
                Sprite icon = prefab != null ? prefab.GetComponent<Piece>()?.m_icon : null;
                string want = "Runic_Icon_" + (n == RunicIds.Station ? "station.png" : "station_ext" + n.Substring(n.Length - 1) + ".png");
                Check(icon != null && icon.name == want, "own icon: " + n,
                    $"m_icon '{(icon != null ? icon.name : "null")}' ({(icon != null && icon.texture != null ? icon.texture.width + "x" + icon.texture.height : "-")}), expected '{want}'");
            }
            yield return BuildMenuShot();

            // DESIGN §9 25: does Material.SetColor sRGB-decode here? (StationLook writes its colours with SetVector either way.)
            Shader piece = Shader.Find(StationLook.PieceShader);
            if (piece != null)
            {
                var probe = new Material(piece);
                probe.SetColor("_Color", new Color(0.5f, 0.5f, 0.5f, 1f));
                Result("INFO", "SetColor colour space", $"{QualitySettings.activeColorSpace}: SetColor(0.5) stored as {probe.GetVector("_Color").x:0.###}");
                UnityEngine.Object.Destroy(probe);
            }

            // --- one damage / repair cycle (WearNTear.Damage -> RPC_Damage on the owner, then WearNTear.Repair)
            GameObject victim = placed.FirstOrDefault(x => x != null) ?? cs.gameObject;
            yield return DamageRepair(victim);

            // --- screenshots by day (clear weather, noon), then dusk for the glow
            EnvMan env = EnvMan.instance;
            if (env != null) { env.m_debugTimeOfDay = true; env.m_debugTime = 0.5f; env.m_debugEnv = "Clear"; }
            yield return Sec(4f);
            ResetPlayer();
            yield return Shot("G-station-level8", c + Vector3.up * 0.8f);
            yield return StationCloseups();
            if (env != null) { env.m_debugTime = 0.78f; }
            yield return Sec(3f);
            ResetPlayer();
            yield return Shot("G-station-dusk", c + Vector3.up * 0.8f);
            if (env != null) { env.m_debugTimeOfDay = false; env.m_debugEnv = ""; }
            ResetPlayer();
            Face(Fwd);
        }

        /// <summary>The Hammer's build menu on the Crafting tab, HUD on, so the 8 Runic icons can be seen in the game's own UI.
        /// Test-only: the nocost flag lists every piece (Player.UpdateAvailablePiecesList), restored afterwards.</summary>
        IEnumerator BuildMenuShot()
        {
            Player p = Player.m_localPlayer;
            bool noCost = p.m_noPlacementCost;
            ItemDrop.ItemData hammer = null;
            bool opened = false;
            try
            {
                p.m_noPlacementCost = true;
                hammer = Give("Hammer", 1);
                if (hammer != null) p.EquipItem(hammer, false);
            }
            catch (Exception e) { Log("build menu setup: " + e.Message); }
            yield return Sec(1f);
            try
            {
                p.UpdateAvailablePiecesList();
                p.SetBuildCategory(Piece.PieceCategory.Crafting);
                if (!Hud.IsPieceSelectionVisible()) Hud.instance.TogglePieceSelection();
            }
            catch (Exception e) { Log("build menu open: " + e.Message); }
            yield return Sec(1.5f);
            opened = Hud.IsPieceSelectionVisible();
            int shown = 0;
            try
            {
                // Test only: the 1.0.21 build menu opens on "Show All" and its search matches one name at a time, so hide
                // every button but the Runic pieces; the grid closes up and the 8 icons sit together in the game's own UI.
                foreach (BuildUiPieceButton b in Hud.instance.m_buildUi.m_pieceButtons)
                {
                    bool ours = b != null && b.Piece != null && b.Piece.gameObject.name.StartsWith(RunicIds.Station);
                    if (b != null) b.gameObject.SetActive(ours);
                    if (ours) shown++;
                }
            }
            catch (Exception e) { Log("build menu filter: " + e.Message); }
            yield return Sec(0.8f);
            if (opened) yield return Shot("G-build-menu-runic", null, keepHud: true);
            Result(opened && shown == 8 ? "INFO" : "WARN", "build menu screenshot",
                opened ? $"img/G-build-menu-runic.png (Hammer menu, {shown} Runic piece buttons shown, the rest hidden for the picture)" : "the piece selection did not open; no screenshot");
            try
            {
                Hud.HidePieceSelection();
                if (hammer != null) { p.UnequipItem(hammer, false); p.GetInventory().RemoveItem(hammer); }
            }
            catch (Exception e) { Log("build menu close: " + e.Message); }
            p.m_noPlacementCost = noCost;
            yield return Sec(0.5f);
        }

        /// <summary>Our model on a placed station piece: the visual child with the bundled mesh, every material Custom/Piece with
        /// a texture (a bilinear copy), the glyph slots with the ramp, shared with the template, our convex hull on the
        /// piece layer, and no donor renderer drawing.</summary>
        static List<string> StationVisualProblems(GameObject go, out string what)
        {
            var bad = new List<string>();
            what = "";
            string name = go.name.Replace("(Clone)", "");
            Transform vis = go.transform.Find(StationLook.VisualChild);
            if (vis == null) { bad.Add($"no '{StationLook.VisualChild}' child (vanilla look)"); return bad; }
            var mf = vis.GetComponent<MeshFilter>();
            var mr = vis.GetComponent<MeshRenderer>();
            var mc = vis.GetComponent<MeshCollider>();
            Mesh mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null || mesh.name != name) bad.Add($"mesh '{(mesh != null ? mesh.name : "none")}', expected '{name}'");
            if (mr == null || !mr.enabled || !vis.gameObject.activeInHierarchy) bad.Add("our renderer is not drawing");
            if (mc == null || !mc.enabled || !mc.convex || mc.sharedMesh == null || mc.sharedMesh.name != name + "_Collider")
                bad.Add("no convex hull collider");
            if (LayerMask.LayerToName(vis.gameObject.layer) != "piece") bad.Add($"layer {LayerMask.LayerToName(vis.gameObject.layer)}, not piece");

            int slots = 0, glyphs = 0, bilinear = 0;
            Material[] mats = mr != null ? mr.sharedMaterials : new Material[0];
            if (mesh != null && mats.Length != mesh.subMeshCount) bad.Add($"{mats.Length} materials for {mesh.subMeshCount} submeshes");
            foreach (Material m in mats)
            {
                slots++;
                if (m == null) { bad.Add("a null material"); continue; }
                if (m.shader == null || m.shader.name != StationLook.PieceShader) bad.Add($"{m.name}: shader {m.shader?.name}");
                Texture t = m.mainTexture;
                if (t == null) bad.Add($"{m.name}: no _MainTex");
                else if (t.filterMode == FilterMode.Bilinear && t.name.EndsWith("_RunicBilinear")) bilinear++;
                if (m.name.Contains("_Glyph"))
                {
                    glyphs++;
                    Texture e = m.GetTexture("_EmissionMap");
                    Vector4 ec = m.GetVector("_EmissionColor");
                    if (e == null || e.name != "Runic_GlyphRamp") bad.Add($"{m.name}: _EmissionMap {e?.name}");
                    if (Mathf.Max(ec.x, Mathf.Max(ec.y, ec.z)) < 1f) bad.Add($"{m.name}: _EmissionColor {ec} not HDR");
                }
            }
            if (bilinear != slots) bad.Add($"{slots - bilinear} of {slots} albedos are not the bilinear copies");
            GameObject template = PrefabCloner.Get(name);
            MeshRenderer tmr = template != null ? template.transform.Find(StationLook.VisualChild)?.GetComponent<MeshRenderer>() : null;
            if (tmr == null || !tmr.sharedMaterials.SequenceEqual(mats)) bad.Add("materials are not the template's shared ones");

            // No donor renderer may draw. The area marker (CraftingStation.m_areaMarker) is vanilla UI and stays.
            CraftingStation st = go.GetComponent<CraftingStation>();
            Transform marker = st != null && st.m_areaMarker != null ? st.m_areaMarker.transform : null;
            var drawing = go.GetComponentsInChildren<Renderer>(false)
                .Where(r => r.enabled && r.gameObject.activeInHierarchy && !r.transform.IsChildOf(vis)
                            && (marker == null || !r.transform.IsChildOf(marker)))
                .Select(r => $"{r.GetType().Name}:{r.name}").ToList();
            if (drawing.Count > 0) bad.Add("donor renderers still drawing: " + string.Join(", ", drawing));
            var lights = go.GetComponentsInChildren<Light>(false).Where(l => l.enabled).Select(l => l.name).ToList();
            if (lights.Count > 0) bad.Add("donor lights on: " + string.Join(", ", lights));
            var solid = go.GetComponentsInChildren<Collider>(true).Where(x => !x.isTrigger && x != mc).Select(x => x.name).ToList();
            if (solid.Count > 0) bad.Add("donor solid colliders left: " + string.Join(", ", solid));

            what = $"mesh {mesh?.name} ({mesh?.vertexCount} verts), {slots} Custom/Piece materials ({glyphs} glyph), {bilinear}/{slots} bilinear albedos, " +
                   $"hull {mc?.sharedMesh?.name}; materials: {string.Join(" ", mats.Select(m => m != null ? m.name.Replace("Runic_" + name + "_", "") + "=" + m.mainTexture?.name : "null"))}";
            return bad;
        }

        IEnumerator DamageRepair(GameObject go)
        {
            string name = go.name.Replace("(Clone)", "");
            WearNTear wnt = go.GetComponent<WearNTear>();
            if (wnt == null) { Result("FAIL", "damage/repair " + name, "no WearNTear"); yield break; }
            ZNetView nv = go.GetComponent<ZNetView>();
            float Health() => nv != null && nv.IsValid() ? nv.GetZDO().GetFloat(ZDOVars.s_health, wnt.m_health) : -1f;
            float h0 = Health(), max = wnt.m_health;
            var hit = new HitData { m_point = go.transform.position + Vector3.up, m_dir = Vector3.down, m_toolTier = 100 };
            hit.m_damage.m_blunt = max * 0.3f;
            hit.m_damage.m_slash = max * 0.3f;
            wnt.Damage(hit);
            yield return Sec(1f);
            float h1 = Health();
            string how = "WearNTear.Damage (blunt + slash)";
            if (!(h1 < h0))
            {
                wnt.ApplyDamage(max * 0.5f);   // resistances ate it: the direct owner path
                how = "WearNTear.ApplyDamage (Damage was resisted)";
                yield return Sec(1f);
                h1 = Health();
            }
            List<string> worn = StationVisualProblems(go, out _);
            Check(h1 < h0 && h1 > 0f && worn.Count == 0, "damage " + name,
                $"{how}: health {h0:0}/{max:0} -> {h1:0} ({wnt.GetHealthPercentage():P0}); worn look: {(worn.Count == 0 ? "our model only" : string.Join("; ", worn))}");
            yield return Shot("G-damaged-" + name, go.transform.position + Vector3.up * 0.7f);
            bool asked = wnt.Repair();
            yield return Sec(1.5f);
            float h2 = Health();
            List<string> after = StationVisualProblems(go, out _);
            Check(asked && Mathf.Approximately(h2, max) && after.Count == 0, "repair " + name,
                $"WearNTear.Repair() {asked}: health {h1:0} -> {h2:0}/{max:0}; look: {(after.Count == 0 ? "our model only" : string.Join("; ", after))}");
        }

        /// <summary>The 8 models in a row 10 m behind the tester, each facing the camera, like the approved lineup; one overview
        /// and one close-up each (the player's own body hidden for the close-ups). Removed afterwards.</summary>
        IEnumerator StationCloseups()
        {
            Player p = Player.m_localPlayer;
            var names = new List<string> { RunicIds.Station };
            names.AddRange(Enumerable.Range(2, 7).Select(RunicIds.StationExtension));
            Vector3 row = Origin - Fwd * 12f;
            var lineup = new List<GameObject>();
            for (int k = 0; k < names.Count; k++)
                lineup.Add(PlacePiece(names[k], row + Right * ((k - 3.5f) * 2.7f), Quaternion.LookRotation(Fwd)));
            yield return Sec(2f);
            float dist0 = GameCamera.instance != null ? GameCamera.instance.m_distance : 4f;

            void Stand(Vector3 at, Vector3 look)
            {
                p.transform.position = at;
                if (p.m_body != null) { p.m_body.position = at; p.m_body.velocity = Vector3.zero; }
                AimAt(look);
            }

            Stand(OnGround(row + Fwd * 10f) + Vector3.up * 0.2f, row + Vector3.up * 0.9f);
            yield return Sec(1.5f);
            yield return Shot("G-lineup-day", row + Vector3.up * 0.9f);

            var hidden = p.GetComponentsInChildren<Renderer>(false).Where(r => r.enabled).ToList();
            foreach (Renderer r in hidden) r.enabled = false;
            try
            {
                if (GameCamera.instance != null) GameCamera.instance.m_distance = 1.2f;
            }
            catch { }
            for (int k = 0; k < lineup.Count; k++)
            {
                GameObject go = lineup[k];
                if (go == null) continue;
                Vector3 piece = go.transform.position;
                Vector3 front = (go.transform.forward * 2.4f + go.transform.right * 1.3f);
                Vector3 look = piece + Vector3.up * 0.8f;
                Stand(OnGround(piece + front) + Vector3.up * 0.1f, look);
                yield return Sec(1.2f);
                yield return Shot("G-closeup-" + names[k], look);
            }
            foreach (Renderer r in hidden) if (r != null) r.enabled = true;
            if (GameCamera.instance != null) GameCamera.instance.m_distance = dist0;
            foreach (GameObject go in lineup) Remove(go);
            yield return Sec(0.5f);
        }

        // ------------------------------------------------------------------------------------------ H: save

        IEnumerator PhaseH()
        {
            string world = ZNet.World != null ? ZNet.World.m_name : WorldName;
            string path = RunicStore.PathFor(world);
            DateTime before = DateTime.UtcNow.AddSeconds(-1);
            Cmd("save");
            yield return null;
            yield return null;   // the client's save thread starts a frame later (FACTS section 3)
            yield return WaitFor(() => !ZNet.instance.IsSaving(), 120f);
            Check(waitOk, "world save finished", $"ZNet.IsSaving false: {waitOk}");
            yield return Sec(1f);
            bool exists = File.Exists(path);
            DateTime written = exists ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            Check(exists, "<world>.runic.json exists", $"{path}{(exists ? $", {new FileInfo(path).Length} bytes, written {(written >= before ? "by this save" : "BEFORE this save (" + written.ToString("u") + ")")}" : "")}");
            if (!exists) yield break;
            try { File.Copy(path, Path.Combine(Out, Path.GetFileName(path)), true); } catch { }

            string key = HostKey;
            JObject json = JObject.Parse(File.ReadAllText(path));
            var rec = json["players"]?[key ?? ""] as JObject;
            Check(rec != null, "this player's record in the file", $"key {key}; players in file: {string.Join(", ", (json["players"] as JObject)?.Properties().Select(x => x.Name) ?? new string[0])}");
            if (rec != null)
            {
                int learned = (rec["learned"] as JArray)?.Count ?? -1;
                string levels = string.Join("/", (rec["level"] as JArray)?.Select(x => x.ToString()) ?? new string[0]);
                Check(learned == RuneCatalog.All.Length, "saved record contents", $"name {rec["name"]}, learned {learned}, level {levels}, cooldowns {(rec["cooldowns"] as JObject)?.Count ?? 0}");
            }
        }
    }
}
