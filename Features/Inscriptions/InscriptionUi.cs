using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Inscriptions
{
    /// <summary>
    /// Where the player sees an inscription outside the station (port of YR ImbueUi.cs): a block at the end
    /// of the item tooltip, and a small aett-coloured badge on inventory cells (player and chest grids) and
    /// hotbar slots. The item NAME (m_shared.m_name) is shared by every copy of the item, so it is never
    /// touched.
    /// </summary>
    [HarmonyPatch]
    public static class InscriptionUi
    {
        private const string BadgeName = "Runic_InscrBadge";
        private static Sprite _disc;

        // ---- tooltip ----------------------------------------------------------------------------------

        // The static overload is where every display path ends (inventory, chest, crafting preview); the
        // instance overload forwards to it. `appending` is vanilla's recursive call for m_appendToolTip and
        // `crafting` is the recipe preview (a fresh, never-inscribed item): print in neither.
        [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetTooltip),
            typeof(ItemDrop.ItemData), typeof(int), typeof(bool), typeof(float), typeof(int), typeof(bool))]
        [HarmonyPostfix]
        private static void GetTooltip_Postfix(ItemDrop.ItemData item, bool crafting, bool appending, ref string __result)
        {
            if (appending || crafting || item == null) return;
            try
            {
                RuneDef rune = ItemRunes.GetInscription(item);
                if (rune == null) return;
                string hex = ColorUtility.ToHtmlStringRGB(InscriptionsFeature.AettColor(rune.Aett));
                bool shield = item.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield;
                bool armor = ItemRunes.IsArmor(item);
                int needed = armor ? ArmorCharge.HitsNeeded() : RunicCharge.HitsNeeded(Player.m_localPlayer);
                string spellBound = SpellRegistry.Get(rune.Id) != null
                    ? ""
                    : "\n<color=#888888>$runic_inscr_unknown_spell</color>";
                string charge = armor ? "$runic_inscr_charge_taken" : shield ? "$runic_inscr_charge_blocks" : "$runic_inscr_charge_hits";
                __result +=
                    $"\n\n<color=#{hex}>{(armor ? "$runic_inscr_tooltip_armor" : "$runic_inscr_tooltip")}: {rune.Label} ({rune.NameToken})</color>" +
                    $"\n{InscriptionsFeature.AettName(rune.Aett)} · T{rune.Tier}" +
                    $"\n{(armor ? "$runic_inscr_burst_armor" : "$runic_inscr_burst")}: <color=#{hex}>{rune.BurstTextToken}</color>" +
                    $"\n<color=orange>{needed}</color> {charge}" +
                    (armor ? "\n$runic_inscr_armor_note" : "") +
                    spellBound;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Runic: inscription tooltip failed (cosmetic): " + ex.Message);
            }
        }

        // ---- inventory badge --------------------------------------------------------------------------

        // Runs for the player grid AND container grids. Cells are recreated when the grid resizes, so the
        // badge is found by name every pass; every badge goes off first, then on for inscribed items.
        [HarmonyPatch(typeof(InventoryGrid), nameof(InventoryGrid.UpdateGui))]
        [HarmonyPostfix]
        private static void UpdateGui_Postfix(InventoryGrid __instance)
        {
            if (__instance == null || __instance.m_inventory == null || __instance.m_elements == null) return;
            try
            {
                foreach (InventoryElement e in __instance.m_elements)
                {
                    Image badge = FindBadge(e != null ? e.transform : null);
                    if (badge != null) badge.enabled = false;
                }
                int width = __instance.m_inventory.GetWidth();
                foreach (ItemDrop.ItemData item in __instance.m_inventory.GetAllItems())
                {
                    RuneDef rune = ItemRunes.GetInscription(item);
                    if (rune == null) continue;
                    InventoryElement e = __instance.GetElement(item.m_gridPos.x, item.m_gridPos.y, width);
                    if (e == null) continue;
                    Image badge = FindBadge(e.transform);
                    if (badge == null) badge = MakeBadge(e.transform);   // Unity ==, never `??` (Runic.md §7)
                    if (badge == null) continue;
                    badge.color = InscriptionsFeature.AettColor(rune.Aett);
                    badge.enabled = true;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Runic: inventory inscription badge failed (cosmetic): " + ex.Message);
            }
        }

        // ---- hotbar badge -----------------------------------------------------------------------------

        [HarmonyPatch(typeof(HotkeyBar), nameof(HotkeyBar.UpdateIcons))]
        [HarmonyPostfix]
        private static void UpdateIcons_Postfix(HotkeyBar __instance)
        {
            if (__instance == null || __instance.m_elements == null || __instance.m_items == null) return;
            try
            {
                foreach (HotkeyBar.ElementData e in __instance.m_elements)
                {
                    Image badge = FindBadge(e != null && e.m_go != null ? e.m_go.transform : null);
                    if (badge != null) badge.enabled = false;
                }
                foreach (ItemDrop.ItemData item in __instance.m_items)
                {
                    RuneDef rune = ItemRunes.GetInscription(item);
                    if (rune == null) continue;
                    int x = item.m_gridPos.x;
                    if (x < 0 || x >= __instance.m_elements.Count) continue;
                    HotkeyBar.ElementData e = __instance.m_elements[x];
                    if (e == null || e.m_go == null) continue;
                    Image badge = FindBadge(e.m_go.transform);
                    if (badge == null) badge = MakeBadge(e.m_go.transform);   // Unity ==, never `??` (Runic.md §7)
                    if (badge == null) continue;
                    badge.color = InscriptionsFeature.AettColor(rune.Aett);
                    badge.enabled = true;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Runic: hotbar inscription badge failed (cosmetic): " + ex.Message);
            }
        }

        // ---- badge ------------------------------------------------------------------------------------

        private static Image FindBadge(Transform cell)
        {
            if (cell == null) return null;
            Transform t = cell.Find(BadgeName);
            return t != null ? t.GetComponent<Image>() : null;
        }

        private static Image MakeBadge(Transform cell)
        {
            Sprite disc = Disc();
            if (disc == null) return null;
            var go = new GameObject(BadgeName, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(cell, false);
            go.transform.SetAsLastSibling();
            var rt = (RectTransform)go.transform;
            // Top-right corner: vanilla puts durability/quality/stack bottom and left.
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-4f, -4f);
            rt.sizeDelta = new Vector2(11f, 11f);
            Image img = go.GetComponent<Image>();
            img.sprite = disc;
            img.raycastTarget = false;   // the cell's own click/drag handlers sit underneath
            return img;
        }

        // A soft white diamond with a dark rim (a rune-cut mark), built once; Image.color tints it per aett.
        private static Sprite Disc()
        {
            if (_disc != null) return _disc;
            const int n = 24;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                name = "Runic_InscrBadge", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var px = new Color[n * n];
            float half = n / 2f;
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = (Mathf.Abs(x + 0.5f - half) + Mathf.Abs(y + 0.5f - half)) / half;   // diamond
                float a = Mathf.Clamp01((1f - d) * 6f);
                float rim = Mathf.Clamp01((d - 0.6f) * 3f);
                float v = 1f - rim * 0.65f;
                px[y * n + x] = new Color(v, v, v, a);
            }
            tex.SetPixels(px);
            tex.Apply(false);
            _disc = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            _disc.hideFlags = HideFlags.HideAndDontSave;
            return _disc;
        }
    }
}
