using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Vfx;

namespace Wub_Runic.Features.Inscriptions
{
    /// <summary>
    /// How the inscription glow reaches every screen (YR ImbueSync.cs, DESIGN.md §7). VisEquipment only
    /// replicates item hash + quality, and a remote player's ItemData never exists on this client, so the
    /// owner publishes packed ints on its own player ZDO where vanilla publishes the hashes
    /// (Humanoid.SetupVisEquipment), and every peer reads them, plus the two charge ints, in the per-frame
    /// VisEquipment.UpdateEquipmentVisuals pass and dresses whatever instance sits in each slot.
    ///
    /// Packed layouts (0.2.0: 36 runes need 6 bits per slot; rune index 1..36, 0 = none):
    ///   <see cref="RunicIds.ZdoInscribed2"/>      bits 0-5 right hand, 6-11 left hand, 12-17 right back, 18-23 left back,
    ///                                              bits 24-29 hits needed to burst (weapons).
    ///   <see cref="RunicIds.ZdoArmorInscribed"/>  bits 0-5 helmet, 6-11 chest, 12-17 legs, bits 18-23 armor hits needed.
    /// The old 5-bit <see cref="RunicIds.ZdoInscribed"/> is no longer written (every peer runs 0.2.0: ModRequired).
    /// Every glow, trail, flare and spark is drawn in the WEARER's colour (<see cref="RunicGlowColor.For"/>).
    /// </summary>
    [HarmonyPatch]
    public static class InscriptionSync
    {
        internal static readonly int Inscribed2Hash = RunicIds.ZdoInscribed2.GetStableHashCode();
        internal static readonly int ArmorInscribedHash = RunicIds.ZdoArmorInscribed.GetStableHashCode();
        internal static readonly int ChargeHash = RunicIds.ZdoCharge.GetStableHashCode();
        internal static readonly int ArmorChargeHash = RunicIds.ZdoArmorCharge.GetStableHashCode();

        internal const int SlotRight = 0, SlotLeft = 1, SlotRightBack = 2, SlotLeftBack = 3;
        internal const int ArmorHelmet = 0, ArmorChest = 1, ArmorLegs = 2;

        private static Dictionary<string, int> _indexById;

        private static readonly Dictionary<VisEquipment, InscriptionDressState> States = new Dictionary<VisEquipment, InscriptionDressState>();
        private static readonly HashSet<VisEquipment> Ignored = new HashSet<VisEquipment>();
        private static bool _headlessLogged;
        private static bool _warned;
        private static int _prune;

        // ---- rune index <-> packed int ----------------------------------------------------------------

        internal static int IndexOf(ItemDrop.ItemData item)
        {
            RuneDef rune = ItemRunes.GetInscription(item);
            if (rune == null) return 0;
            if (_indexById == null)
            {
                _indexById = new Dictionary<string, int>();
                for (int i = 0; i < RuneCatalog.All.Length; i++) _indexById[RuneCatalog.All[i].Id] = i + 1;
            }
            return _indexById.TryGetValue(rune.Id, out int idx) ? idx : 0;
        }

        internal static RuneDef RuneAt(int index)
            => index >= 1 && index <= RuneCatalog.All.Length ? RuneCatalog.All[index - 1] : null;

        internal static int Pack(int right, int left, int rightBack, int leftBack, int needed)
            => (right & 63) | ((left & 63) << 6) | ((rightBack & 63) << 12) | ((leftBack & 63) << 18)
               | ((Mathf.Clamp(needed, 0, 63) & 63) << 24);

        internal static int Slot(int packed, int slot) => (packed >> (slot * 6)) & 63;

        internal static int Needed(int packed) => Mathf.Max(1, (packed >> 24) & 63);

        internal static int PackArmor(int helmet, int chest, int legs, int needed)
            => (helmet & 63) | ((chest & 63) << 6) | ((legs & 63) << 12) | ((Mathf.Clamp(needed, 0, 63) & 63) << 18);

        internal static int ArmorSlot(int packed, int slot) => (packed >> (slot * 6)) & 63;

        internal static int ArmorNeeded(int packed) => Mathf.Max(1, (packed >> 18) & 63);

        internal static int PackFor(Humanoid h)
        {
            if (h == null) return 0;
            return Pack(IndexOf(h.m_rightItem), IndexOf(h.m_leftItem), IndexOf(h.m_hiddenRightItem),
                IndexOf(h.m_hiddenLeftItem), RunicCharge.HitsNeeded(h));
        }

        /// <summary>Only ARMOR counts here: a rune on a hand item is never packed as armor and vice versa.</summary>
        internal static int PackArmorFor(Humanoid h)
        {
            if (h == null) return 0;
            int helmet = ArmorIndexOf(h.m_helmetItem), chest = ArmorIndexOf(h.m_chestItem), legs = ArmorIndexOf(h.m_legItem);
            return (helmet | chest | legs) == 0 ? 0 : PackArmor(helmet, chest, legs, ArmorCharge.HitsNeeded());
        }

        private static int ArmorIndexOf(ItemDrop.ItemData item) => ItemRunes.IsArmor(item) ? IndexOf(item) : 0;

        // ---- owner: publish ---------------------------------------------------------------------------

        /// <summary>Owner-only. Always written (0 = nothing inscribed, never RemoveInt: trap 18); compared
        /// first so an unchanged value does not dirty the ZDO revision. Also publishes the glow colour.</summary>
        internal static void Publish(Humanoid h)
        {
            if (!(h is Player player) || h.m_nview == null || !h.m_nview.IsValid() || !h.m_nview.IsOwner()) return;
            ZDO zdo = h.m_nview.GetZDO();
            if (zdo == null) return;
            int packed = PackFor(h);
            if (zdo.GetInt(Inscribed2Hash) != packed) zdo.Set(Inscribed2Hash, packed);
            int armor = PackArmorFor(h);
            if (zdo.GetInt(ArmorInscribedHash) != armor) zdo.Set(ArmorInscribedHash, armor);
            // No inscribed armor worn any more: a half-filled armor charge must not wait for the next piece.
            if (armor == 0 && zdo.GetInt(ArmorChargeHash) != 0) zdo.Set(ArmorChargeHash, 0);
            RunicGlowColor.Publish(player);
        }

        // Player.SetupVisEquipment calls base first (decompile 15519), so one patch on Humanoid covers it.
        // It runs on every equip/unequip/hide and armor change, which is also when HitsNeeded can change.
        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.SetupVisEquipment))]
        [HarmonyPostfix]
        private static void SetupVisEquipment_Postfix(Humanoid __instance, bool isRagdoll)
        {
            if (isRagdoll) return;
            try { Publish(__instance); }
            catch (Exception ex) { Plugin.Log.LogWarning("Runic: publishing inscriptions failed (visuals only): " + ex.Message); }
        }

        // ---- every peer: read + dress -----------------------------------------------------------------

        // No `is local player` gate anywhere in here: remote players are the point (DESIGN.md §7).
        [HarmonyPatch(typeof(VisEquipment), nameof(VisEquipment.UpdateEquipmentVisuals))]
        [HarmonyPostfix]
        private static void UpdateEquipmentVisuals_Postfix(VisEquipment __instance)
        {
            if (__instance == null || !__instance.m_isPlayer) return;
            if (InscriptionGlow.Headless)
            {
                if (!_headlessLogged)
                {
                    _headlessLogged = true;
                    Plugin.Log.LogInfo("Runic: no graphics device / dedicated server - inscription glow skipped here.");
                }
                return;
            }
            if (Ignored.Contains(__instance)) return;

            try
            {
                if (!States.TryGetValue(__instance, out InscriptionDressState state) || state == null)
                {
                    // m_isPlayer is also true on armor stands and player-rig NPCs; the Player component decides.
                    if (__instance.GetComponent<Player>() == null) { Ignored.Add(__instance); return; }
                    // Never `GetComponent() ?? AddComponent()`: `??` skips Unity's == and a destroyed component
                    // is fake-null, so it would be returned instead of a fresh one (Runic.md §7).
                    state = __instance.gameObject.GetComponent<InscriptionDressState>();
                    if (state == null) state = __instance.gameObject.AddComponent<InscriptionDressState>();
                    States[__instance] = state;
                    if (++_prune % 16 == 0) Prune();
                }

                ReadState(__instance, out int packed, out int charge, out int armorPacked, out int armorCharge);
                Color colour = RunicGlowColor.For(state.Wearer);
                state.TrackCharges(charge, armorCharge, packed, armorPacked, colour);

                int needed = Needed(packed);
                float fraction = Mathf.Clamp01(charge / (float)needed);
                float flare = state.WeaponFlare;

                bool changed = false;
                changed |= state.Sync(SlotRight, RuneAt(Slot(packed, SlotRight)), __instance.m_rightItemInstance, true, __instance.m_currentRightItemQuality, fraction, colour, flare);
                changed |= state.Sync(SlotLeft, RuneAt(Slot(packed, SlotLeft)), __instance.m_leftItemInstance, true, __instance.m_currentLeftItemQuality, fraction, colour, flare);
                changed |= state.Sync(SlotRightBack, RuneAt(Slot(packed, SlotRightBack)), __instance.m_rightBackItemInstance, false, __instance.m_currentRightBackItemQuality, fraction, colour, flare);
                changed |= state.Sync(SlotLeftBack, RuneAt(Slot(packed, SlotLeftBack)), __instance.m_leftBackItemInstance, false, __instance.m_currentLeftBackItemQuality, fraction, colour, flare);

                // Armor (0.2.0): brightens with the charge in steps, flares on the burst; the class set adds sparks.
                int armorNeeded = ArmorNeeded(armorPacked);
                float armorLevel = armorNeeded > 1 ? Mathf.Clamp01(armorCharge / (armorNeeded - 1f)) : 0f;
                float armorFlare = state.ArmorFlare;
                changed |= state.SyncArmor(ArmorHelmet, RuneAt(ArmorSlot(armorPacked, ArmorHelmet)), __instance, colour, armorLevel, armorFlare);
                changed |= state.SyncArmor(ArmorChest, RuneAt(ArmorSlot(armorPacked, ArmorChest)), __instance, colour, armorLevel, armorFlare);
                changed |= state.SyncArmor(ArmorLegs, RuneAt(ArmorSlot(armorPacked, ArmorLegs)), __instance, colour, armorLevel, armorFlare);
                state.SyncSparks(__instance, armorPacked, armorCharge, armorNeeded, colour);

                // Our light/renderers must join the player's LODGroup or they draw while the body is culled.
                if (changed) __instance.UpdateLodgroup();
            }
            catch (Exception ex)
            {
                if (!_warned)
                {
                    _warned = true;
                    Plugin.Log.LogWarning("Runic: inscription glow failed (visuals only, logged once): " + ex);
                }
            }
        }

        private static void ReadState(VisEquipment vis, out int packed, out int charge, out int armorPacked, out int armorCharge)
        {
            ZDO zdo = vis.m_nview != null && vis.m_nview.IsValid() ? vis.m_nview.GetZDO() : null;
            if (zdo != null)
            {
                packed = zdo.GetInt(Inscribed2Hash);
                charge = zdo.GetInt(ChargeHash);
                armorPacked = zdo.GetInt(ArmorInscribedHash);
                armorCharge = zdo.GetInt(ArmorChargeHash);
                return;
            }
            // No ZDO: the character-select preview. The Humanoid's own items are right here.
            Humanoid h = vis.GetComponent<Humanoid>();
            packed = PackFor(h);
            armorPacked = PackArmorFor(h);
            charge = 0;
            armorCharge = 0;
        }

        /// <summary>The Runic class armor set the ZDO's three worn pieces make (Mage / SpellSword / Paladin), or null:
        /// all three present and of one class, by prefab name ("Runic_Armor_Mage_T2_Chest"). Read from the replicated
        /// item hashes, so it works for remote players. Tier may differ between the pieces (like the set bonus).</summary>
        internal static string ClassSetOf(VisEquipment vis)
        {
            ZDO zdo = vis.m_nview != null && vis.m_nview.IsValid() ? vis.m_nview.GetZDO() : null;
            int helmet, chest, legs;
            if (zdo != null)
            {
                helmet = zdo.GetInt(ZDOVars.s_helmetItem);
                chest = zdo.GetInt(ZDOVars.s_chestItem);
                legs = zdo.GetInt(ZDOVars.s_legItem);
            }
            else return null;
            string a = ClassOf(helmet), b = ClassOf(chest), c = ClassOf(legs);
            return a != null && a == b && a == c ? a : null;
        }

        private static readonly Dictionary<int, string> ClassByHash = new Dictionary<int, string>();

        private static string ClassOf(int itemHash)
        {
            if (itemHash == 0 || ObjectDB.instance == null) return null;
            if (ClassByHash.TryGetValue(itemHash, out string have)) return have;
            GameObject prefab = ObjectDB.instance.GetItemPrefab(itemHash);
            if (prefab == null) return null;   // not cached: the ObjectDB may still be filling
            string cls = null;
            string[] parts = prefab.name.Split('_');   // Runic_Armor_<Class>_T<tier>_<Slot>
            if (parts.Length == 5 && parts[0] == "Runic" && parts[1] == "Armor") cls = parts[2];
            ClassByHash[itemHash] = cls;
            return cls;
        }

        private static void Prune()
        {
            var dead = new List<VisEquipment>();
            foreach (KeyValuePair<VisEquipment, InscriptionDressState> kv in States)
                if (kv.Key == null || kv.Value == null) dead.Add(kv.Key);
            foreach (VisEquipment v in dead) States.Remove(v);
            Ignored.RemoveWhere(v => v == null);
        }
    }

    /// <summary>Per-player cache of what each slot wears, so a slot is re-dressed only when its rune or
    /// its item instance changes (Unity == on instances: a destroyed one is fake-null). The charge
    /// fraction is pushed every frame but the glow only re-applies when it actually moves, and
    /// RuneBlade.Apply only rebuilds its particles when the rune changes (charge is a cheap re-tune).
    /// Rune particles go on HAND items only (weapon, shield, bow/crossbow): a sheathed item keeps just
    /// the dimmed glow. 0.2.0: also the three armor slots, the burst flare (a charge dropping to 0 on any peer) and the
    /// class set's sparks. Every colour is the wearer's. 0.2.2: the glow on the item's own surface (weapons and armor) is
    /// built only with the local Item Glow setting on; a slot is re-dressed when that setting flips.</summary>
    public sealed class InscriptionDressState : MonoBehaviour
    {
        private const float FlareSeconds = 0.8f;

        private readonly RuneDef[] _runes = new RuneDef[4];
        private readonly GameObject[] _instances = new GameObject[4];
        private readonly RuneGlow[] _glows = new RuneGlow[4];
        // The Item Glow setting each slot was last dressed under: flipping it in the config re-dresses the slot.
        private readonly bool[] _surface = new bool[4];
        private readonly bool[] _armorSurface = new bool[3];
        private readonly bool[] _bladed = new bool[4];
        private readonly bool[] _broken = new bool[4];   // threw once on this instance: leave it bare
        private readonly RuneDef[] _bladeRune = new RuneDef[4];
        private readonly Color32[] _bladeColour = new Color32[4];

        // armor: per slot (helmet, chest, legs) the rune lit and the instances it was dressed on
        private readonly RuneDef[] _armorRunes = new RuneDef[3];
        private readonly List<GameObject>[] _armorInstances = { new List<GameObject>(), new List<GameObject>(), new List<GameObject>() };
        private readonly List<ArmorGlow>[] _armorGlows = { new List<ArmorGlow>(), new List<ArmorGlow>(), new List<ArmorGlow>() };
        private readonly List<GameObject> _scratch = new List<GameObject>();

        private ParticleSystem _sparks;
        private bool _sparksOn;
        private Player _wearer;
        private bool _wearerKnown;
        private int _lastCharge = -1, _lastArmorCharge = -1;
        private float _weaponFlareAt = -100f, _armorFlareAt = -100f;

        /// <summary>The player this state dresses (null for the character-select preview's rig without a Player).</summary>
        internal Character Wearer
        {
            get
            {
                if (!_wearerKnown) { _wearer = GetComponent<Player>(); _wearerKnown = true; }
                return _wearer;
            }
        }

        internal float WeaponFlare => Flare(_weaponFlareAt);
        internal float ArmorFlare => Flare(_armorFlareAt);

        private static float Flare(float at) => Mathf.Clamp01(1f - (Time.time - at) / FlareSeconds);

        /// <summary>Every peer sees the same ZDO ints, so every peer sees the same burst: the charge falling back to 0
        /// from above 0 is the burst (the owner resets it only on a burst, and writes 0 when the gear comes off). The
        /// flare is a glow pulse plus a spray in the wearer's colour, drawn locally by each peer.</summary>
        internal void TrackCharges(int charge, int armorCharge, int packed, int armorPacked, Color colour)
        {
            if (_lastCharge >= 0 && _lastCharge > 0 && charge == 0 && packed != 0)
            {
                _weaponFlareAt = Time.time;
                GearFx.Spray(WeaponPoint(), colour);
            }
            if (_lastArmorCharge >= 0 && _lastArmorCharge > 0 && armorCharge == 0 && armorPacked != 0)
            {
                _armorFlareAt = Time.time;
                GearFx.Spray(transform.position + Vector3.up * 1.1f, colour, 1f);
            }
            _lastCharge = charge;
            _lastArmorCharge = armorCharge;
        }

        private Vector3 WeaponPoint()
        {
            for (int i = 0; i < _instances.Length; i++)
                if (_instances[i] != null && _runes[i] != null) return _instances[i].transform.position;
            return transform.position + Vector3.up * 1.1f;
        }

        internal bool Sync(int slot, RuneDef rune, GameObject instance, bool hand, int quality, float fraction, Color colour, float flare)
        {
            bool sameInstance = _instances[slot] == instance;
            bool surface = InscriptionsFeature.ItemGlowOn;
            if (sameInstance && _runes[slot] == rune && _surface[slot] == surface)
            {
                if (_glows[slot] != null) _glows[slot].SetCharge(fraction, colour, flare);
                return Runes(slot, rune, instance, hand, fraction, colour);
            }

            bool changed = false;
            if (_glows[slot] != null)
            {
                _glows[slot].Undress();
                changed = true;
            }
            if (_bladed[slot])
            {
                // Same instance, rune gone: strip it. A replaced instance took its RuneBlade with it.
                if (_instances[slot] != null) RuneBlade.Remove(_instances[slot]);
                _bladed[slot] = false;
                changed = true;
            }
            _glows[slot] = null;
            _broken[slot] = false;
            _instances[slot] = instance;
            _runes[slot] = rune;
            _surface[slot] = surface;

            if (rune != null && instance != null)
            {
                _glows[slot] = InscriptionGlow.Dress(instance, rune, hand, quality, fraction, colour);
                if (_glows[slot] != null) changed = true;
            }
            changed |= Runes(slot, rune, instance, hand, fraction, colour);
            return changed;
        }

        /// <summary>Keeps the rune particles on a hand slot in step with rune, charge and the local toggle, in the
        /// wearer's colour (RuneBlade builds its runes in the aett's: its renderer's material is swapped for ours).
        /// True when particles were added or removed (the caller then refreshes the LOD group).</summary>
        private bool Runes(int slot, RuneDef rune, GameObject instance, bool hand, float fraction, Color colour)
        {
            bool want = hand && rune != null && instance != null && InscriptionsFeature.RuneParticlesOn;
            if (!want)
            {
                if (!_bladed[slot]) return false;
                if (instance != null) RuneBlade.Remove(instance);
                _bladed[slot] = false;
                return true;
            }

            if (_broken[slot]) return false;
            bool fresh = !_bladed[slot];
            try
            {
                if (fresh) InscriptionGlow.EnsureMeshProxy(instance);
                RuneBlade.Apply(instance, rune.Id, fraction);   // cheap when nothing moved
                _bladed[slot] = true;
                Color32 c32 = colour;
                if (fresh || _bladeRune[slot] != rune || !_bladeColour[slot].Equals(c32))
                {
                    RecolourBlade(instance, colour);
                    _bladeRune[slot] = rune;
                    _bladeColour[slot] = c32;
                }
                return fresh;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Runic: rune particles on '{instance.name}' failed (visuals only): {ex.Message}");
                _broken[slot] = true;   // don't retry (and log) every frame
                try { RuneBlade.Remove(instance); } catch { /* best effort */ }
                return _bladed[slot];
            }
        }

        private static void RecolourBlade(GameObject instance, Color colour)
        {
            Material mat = RuneMaterials.Get(colour);
            if (mat == null) return;
            foreach (ParticleSystemRenderer r in instance.GetComponentsInChildren<ParticleSystemRenderer>(true))
                if (r != null && r.gameObject.name == "Runic_RuneBlade") r.sharedMaterial = mat;
        }

        // ---- armor -------------------------------------------------------------------------------------

        /// <summary>The instances VisEquipment holds for one armor slot: the helmet's one attach object, or the chest /
        /// legs list (one per attach_&lt;joint&gt; child, and any attach_skin mesh).</summary>
        private List<GameObject> InstancesOf(VisEquipment vis, int slot)
        {
            _scratch.Clear();
            if (slot == InscriptionSync.ArmorHelmet)
            {
                if (vis.m_helmetItemInstance != null) _scratch.Add(vis.m_helmetItemInstance);
            }
            else
            {
                List<GameObject> src = slot == InscriptionSync.ArmorChest ? vis.m_chestItemInstances : vis.m_legItemInstances;
                if (src != null)
                    foreach (GameObject go in src)
                        if (go != null) _scratch.Add(go);
            }
            return _scratch;
        }

        private static bool SameInstances(List<GameObject> a, List<GameObject> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        internal bool SyncArmor(int slot, RuneDef rune, VisEquipment vis, Color colour, float level, float flare)
        {
            List<GameObject> now = InstancesOf(vis, slot);
            bool surface = InscriptionsFeature.ItemGlowOn;
            bool same = _armorRunes[slot] == rune && _armorSurface[slot] == surface && SameInstances(_armorInstances[slot], now);
            if (same)
            {
                foreach (ArmorGlow g in _armorGlows[slot])
                    if (g != null) g.Apply(colour, level, flare);
                return false;
            }

            bool changed = false;
            foreach (ArmorGlow g in _armorGlows[slot])
                if (g != null) { g.Undress(); changed = true; }
            _armorGlows[slot].Clear();
            _armorRunes[slot] = rune;
            _armorSurface[slot] = surface;
            _armorInstances[slot].Clear();
            _armorInstances[slot].AddRange(now);

            // 0.2.2: armor is lit only with Item Glow on. Off, the piece keeps its own look; the burst spray and the
            // class-set sparks (below) are the armor's rune effects.
            if (rune != null && surface)
                foreach (GameObject go in now)
                {
                    ArmorGlow g = ArmorGlow.Dress(go, colour, level, flare);
                    if (g != null) { _armorGlows[slot].Add(g); changed = true; }
                }
            return changed;
        }

        /// <summary>Slow rune sparks round the wearer: a full inscribed class set (all three pieces inscribed, one class)
        /// while the armor charge is at its last step (the next hit taken bursts; the charge is never published full, the
        /// owner resets it in the same moment, so "full" is this armed step). The local Rune Particles toggle and the
        /// glow intensity apply.</summary>
        internal void SyncSparks(VisEquipment vis, int armorPacked, int armorCharge, int armorNeeded, Color colour)
        {
            bool want = false;
            if (InscriptionsFeature.RuneParticlesOn && (InscriptionsFeature.GlowIntensity == null || InscriptionsFeature.GlowIntensity.Value > 0f)
                && armorCharge >= 1 && armorCharge >= armorNeeded - 1
                && InscriptionSync.ArmorSlot(armorPacked, 0) != 0 && InscriptionSync.ArmorSlot(armorPacked, 1) != 0
                && InscriptionSync.ArmorSlot(armorPacked, 2) != 0)
                want = InscriptionSync.ClassSetOf(vis) != null;

            if (want)
            {
                if (_sparks == null)
                {
                    _sparks = GearFx.Sparks(transform, colour);
                    _sparksOn = _sparks != null;
                    if (_sparks == null) return;
                }
                GearFx.SetSparkColour(_sparks, colour);
                if (!_sparksOn)
                {
                    var em = _sparks.emission;
                    em.enabled = true;
                    _sparks.Play();
                    _sparksOn = true;
                }
            }
            else if (_sparks != null && _sparksOn)
            {
                var em = _sparks.emission;
                em.enabled = false;   // the live runes finish their rise
                _sparksOn = false;
            }
        }

        private void OnDestroy()
        {
            if (_sparks != null) Destroy(_sparks.gameObject);
        }
    }
}
