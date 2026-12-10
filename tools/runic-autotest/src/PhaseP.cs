// Phase P (0.3.1): runes on PAIRED weapons (ticket-0041, 2026-12-10: "Early Axes Rune Particle Placement").
// Vanilla draws a pair (dual axes, fists, Skoll and Hati) as ONE skinned model, item child "attach_skin", parented to the
// character's root, not to a hand (VisEquipment.AttachItem). RuneBlade measured that model from its own origin, so the runes
// came out at the player's feet. Measured here against the live hand bones, never against RuneBlade's own numbers:
//   P1 per weapon: one rune emitter by each hand, within a blade's length of it;
//   P2 per weapon: the live runes are round the hands, and both hands have some;
//   P3 unequipped: no emitter is left behind on the body;
//   P4 control: a one-handed axe still has exactly one emitter, by the right hand.
// Pictures: P-<prefab> for all 14, and P-AxeEarly-drip, the look in the report.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Wub_Runic.Core;

namespace RunicAutoTest
{
    public partial class AutoTest
    {
        /// <summary>Every player weapon whose model is "attach_skin" (1.0.32: 14, two of them recipe-less copies of Skoll and Hati).</summary>
        static readonly string[] PairedWeapons =
        {
            "AxeEarly", "AxeBerzerkr", "AxeBerzerkrBlood", "AxeBerzerkrLightning", "AxeBerzerkrNature", "KnifeSkollAndHati",
            "FW_KnifeSkollAndHati", "SP_KnifeSkollAndHati",
            "FistBjornClaw", "FistBjornUndeadClaw", "FistFenrirClaw", "FistGold", "FistGold_BloodLightning", "FistGold_FrostFire",
        };

        const float PReach = 0.75f;   // the longest pair's far blade edge is 0.74 m from its hand bone

        static Transform PBone(Player p, string name) =>
            p.m_visEquipment.m_bodyModel.bones.FirstOrDefault(b => b != null && b.name == name);

        static List<ParticleSystem> PEmitters(Player p) =>
            p.GetComponentsInChildren<ParticleSystem>(true).Where(s => s != null && s.gameObject.name == "Runic_RuneBlade").ToList();

        IEnumerator PhaseP()
        {
            Player p = Player.m_localPlayer;
            ResetPlayer();
            Transform left = PBone(p, "LeftHand"), right = PBone(p, "RightHand");
            Check(left != null && right != null, "P the body's hand bones", $"LeftHand {left != null}, RightHand {right != null}");
            if (left == null || right == null) yield break;

            // Any other attach_skin weapon (a game update, another mod) is named, so the list above cannot go stale in silence.
            var found = ObjectDB.instance.m_items.Where(g => g != null && ItemRunes.CanBeInscribed(g.GetComponent<ItemDrop>()?.m_itemData)
                    && !ItemRunes.IsArmor(g.GetComponent<ItemDrop>().m_itemData) && PIsSkinned(g) && PIsPlayerItem(g))
                .Select(g => g.name).ToList();
            var unknown = found.Except(PairedWeapons).ToList();
            Check(PairedWeapons.All(found.Contains) && unknown.Count == 0, "P0 the list of paired weapons is the game's",
                $"{found.Count} inscribable attach_skin weapons in ObjectDB, {PairedWeapons.Length} listed; not listed: {(unknown.Count == 0 ? "none" : string.Join(", ", unknown))}");

            EnvMan env = EnvMan.instance;
            if (env != null) { env.m_debugTimeOfDay = true; env.m_debugTime = 0.37f; env.m_debugEnv = "Clear"; }
            yield return Sec(2f);
            foreach (string prefab in PairedWeapons) yield return PWeapon(p, prefab, "Gebo", left, right, "P-" + prefab);
            yield return PWeapon(p, "AxeEarly", "Isa", left, right, "P-AxeEarly-drip");

            // the control
            ItemDrop.ItemData axe = Give("AxeFlint", 1);
            ItemRunes.Inscribe(axe, "Gebo");
            p.EquipItem(axe);
            yield return WaitFor(() => PEmitters(p).Count > 0, 6f);
            yield return Sec(1f);
            List<ParticleSystem> one = PEmitters(p);
            float d = one.Count > 0 ? Vector3.Distance(one[0].transform.position, right.position) : -1f;
            Check(one.Count == 1 && d < 1.0f, "P4 a one-handed axe keeps its one emitter", $"AxeFlint: {one.Count} emitter(s), {d:0.00} m from the right hand");
            yield return LFrontShot(p, "P-control-AxeFlint", 1f);
            p.UnequipItem(axe, false);
            p.GetInventory().RemoveItem(axe);
            if (env != null) { env.m_debugTimeOfDay = false; env.m_debugEnv = ""; }
        }

        static bool PIsSkinned(GameObject item)
        {
            foreach (Transform c in item.transform)
            {
                if (c.name == "attach") return false;   // VisEquipment takes the first of the two
                if (c.name == "attach_skin") return true;
            }
            return false;
        }

        static bool PIsPlayerItem(GameObject item)
        {
            var s = item.GetComponent<ItemDrop>().m_itemData.m_shared;
            return s.m_icons != null && s.m_icons.Length > 0 && s.m_name.StartsWith("$item_", StringComparison.Ordinal);
        }

        IEnumerator PWeapon(Player p, string prefab, string runeId, Transform left, Transform right, string shot)
        {
            string label = runeId == "Gebo" ? prefab : $"{prefab} ({runeId})";
            ResetPlayer();
            ItemDrop.ItemData item = Give(prefab, 1);
            if (item == null || !ItemRunes.Inscribe(item, runeId)) { Result("FAIL", "P1 " + label, item == null ? "could not be given" : "could not be inscribed"); yield break; }
            p.EquipItem(item);
            yield return WaitFor(() => p.m_visEquipment.m_rightItemInstance != null && PEmitters(p).Count > 0, 6f);
            yield return Sec(2f);

            List<ParticleSystem> em = PEmitters(p);
            GameObject held = p.m_visEquipment.m_rightItemInstance;
            float dl = em.Count == 0 ? -1f : em.Min(e => Vector3.Distance(e.transform.position, left.position));
            float dr = em.Count == 0 ? -1f : em.Min(e => Vector3.Distance(e.transform.position, right.position));
            float feet = p.transform.position.y;
            string where = string.Join(", ", em.Select(e =>
            {
                Vector3 q = p.transform.InverseTransformPoint(e.transform.position);
                return $"({q.x:0.00} {q.y:0.00} {q.z:0.00})";
            }));
            Check(em.Count == 2 && dl >= 0f && dl < PReach && dr >= 0f && dr < PReach && em.Distinct().Count() == 2
                  && em.OrderBy(e => Vector3.Distance(e.transform.position, left.position)).First() != em.OrderBy(e => Vector3.Distance(e.transform.position, right.position)).First(),
                "P1 one emitter by each hand: " + label,
                $"model {(held != null ? held.name : "none")}; {em.Count} emitter(s) at {where} from the feet (x right, y up, z ahead); nearest to the left hand {dl:0.00} m, right {dr:0.00} m (limit {PReach})");

            int all = 0, near = 0, nl = 0, nr = 0, low = 0;
            for (int i = 0; i < 8; i++)
            {
                foreach (ParticleSystem s in em)
                {
                    if (s == null) continue;
                    var buf = new ParticleSystem.Particle[s.main.maxParticles];
                    int n = s.GetParticles(buf);
                    bool local = s.main.simulationSpace == ParticleSystemSimulationSpace.Local;
                    for (int k = 0; k < n; k++)
                    {
                        Vector3 at = local ? s.transform.TransformPoint(buf[k].position) : buf[k].position;
                        float a = Vector3.Distance(at, left.position), b = Vector3.Distance(at, right.position);
                        all++;
                        if (at.y - feet < 0.15f) low++;
                        if (Mathf.Min(a, b) > 1.0f) continue;
                        near++;
                        if (a < b) nl++; else nr++;
                    }
                }
                yield return Sec(0.15f);
            }
            // Drip falls away on purpose: only the swirl, which stays on the steel, is held to the count.
            if (runeId == "Gebo")
                Check(all > 0 && near >= 0.9f * all && nl >= 0.2f * all && nr >= 0.2f * all, "P2 the runes are round both hands: " + label,
                    $"{near} of {all} sampled runes within 1.0 m of a hand ({nl} nearer the left, {nr} nearer the right); {low} at foot height");
            yield return LFrontShot(p, shot, 1f);

            p.UnequipItem(item, false);
            yield return Sec(1f);
            int leftOver = PEmitters(p).Count;
            Check(leftOver == 0, "P3 nothing left on the body: " + label, $"{leftOver} emitter(s) after unequipping");
            p.GetInventory().RemoveItem(item);
        }
    }
}
