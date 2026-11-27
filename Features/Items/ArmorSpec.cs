using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Wub_Runic.Core;

namespace Wub_Runic.Features.Items
{
    /// <summary>
    /// The owner-approved class armour (ASSET-001 helmets, ASSET-002 plate kits, final look approved 2026-11-18) as data, read
    /// from the files the approved Blender renders were made from, embedded in Runic.dll (Runic.csproj):
    ///   - unity/blender/armor_attach.json  (Runic.Data.armor_attach.json): per piece the bone, the anchor's local transform,
    ///     the slot order and worn_with (helmet / chest / legs); "_kits" names each class/tier's vanilla base donors;
    ///   - unity/blender/armor_materials.json (Runic.Data.armor_materials.json): per piece and slot the material key, per key
    ///     the Custom/Creature settings and textures;
    ///   - unity/blender/out/armor/repaint/repaint.json (Runic.Data.armor_repaint.json): the class repaint's constants and
    ///     the base texture each body mask was made for;
    ///   - unity/blender/out/armor/textures/*.png (Runic.ArmorTex.*) and out/armor/repaint/masks/*.png (Runic.ArmorMask.*).
    /// Only the CHOSEN pieces are read (<c>&lt;Class&gt;_T&lt;t&gt;_&lt;part&gt;</c>; the _A/_B/_v1/_v2 alternates are skipped).
    /// Parsing is pure data and runs on a dedicated server too; textures are only decoded on a client.
    /// </summary>
    internal static class ArmorSpec
    {
        internal const string AttachResource = "Runic.Data.armor_attach.json";
        internal const string MaterialsResource = "Runic.Data.armor_materials.json";
        internal const string RepaintResource = "Runic.Data.armor_repaint.json";
        internal const string TexPrefix = "Runic.ArmorTex.";
        internal const string MaskPrefix = "Runic.ArmorMask.";

        private static readonly Regex Chosen = new Regex(@"^(Mage|SpellSword|Paladin)_T([1-4])_(helmet|belt|gorget|(?:mantle|pauldron|tasset|bracer)_[lr])$");

        internal sealed class Piece
        {
            public string Name;           // e.g. Paladin_T4_pauldron_l (= the bundle mesh; the prefab is Name + "_Model")
            public RunicClass Class;
            public int Tier;
            public string Part;
            public string WornWith;       // helmet | chest | legs
            public string Bone;           // the rig bone (plates); "Helmet_attach" for helmets
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Scale;
            public string[] Slots;        // submesh order
            public string[] MaterialKeys; // per slot, keys of Materials
            public int Tris;
            public bool IsHelmet => Part == "helmet";
            public string Prefab => Name + "_Model";
        }

        internal sealed class MaterialDef
        {
            public string Key;
            public string Albedo, Normal, MetalMask, EmissionMap;   // texture names; EmissionMap null = black
            public Vector2 ST;
            public Vector3 Color, Emission;                         // linear (DESIGN §9 25)
            public float Metallic, Glossiness, MetalGloss;
        }

        internal sealed class TextureDef
        {
            public string Name;
            public bool Srgb, Normal;
            public FilterMode Filter;
            public int W, H;
        }

        internal sealed class RepaintConstants
        {
            public int Size;
            public float Fine, Soft, GrainClamp, ShadeMin, ShadeMax, SteelGrain, AccentShadeMin, AccentShadeMax, EdgeFactor;
            public float RefFloor, RefDefault, AccentEmissionStrength;
            public int BlurLow, BlurFine, BlurSteel;
            public Vector3 Steel;
            public readonly Dictionary<string, Dictionary<string, Vector3>> ClassColours = new Dictionary<string, Dictionary<string, Vector3>>();
            public readonly Dictionary<string, Vector3> FurTone = new Dictionary<string, Vector3>();
            public readonly Dictionary<string, string> SleeveColour = new Dictionary<string, string>();
            public readonly Dictionary<string, Vector3> AccentGlow = new Dictionary<string, Vector3>();   // "SpellSword_T4"
            public readonly Dictionary<string, string> BodyBaseTexture = new Dictionary<string, string>(); // "Mage_T1_chest" -> texture name
            public readonly HashSet<string> ExtraMasks = new HashSet<string>();                              // "Mage|FenringArmor_d"
        }

        private static bool _tried;
        private static bool _ok;
        private static readonly List<Piece> _pieces = new List<Piece>();
        private static readonly Dictionary<string, MaterialDef> _materials = new Dictionary<string, MaterialDef>();
        private static readonly Dictionary<string, TextureDef> _textures = new Dictionary<string, TextureDef>();
        private static readonly Dictionary<string, string[]> _kits = new Dictionary<string, string[]>();
        private static RepaintConstants _repaint;
        private static readonly Dictionary<string, Vector3> _tints = new Dictionary<string, Vector3>();

        /// <summary>The class tint (armor_materials.json class_palette.&lt;Class&gt;.tint: icons and the tinted fallback), or null.</summary>
        internal static Color? Tint(RunicClass c)
        {
            Load();
            return _tints.TryGetValue(c.ToString(), out Vector3 t) ? new Color(t.x, t.y, t.z, 1f) : (Color?)null;
        }

        internal static IReadOnlyList<Piece> Pieces { get { Load(); return _pieces; } }
        internal static IReadOnlyDictionary<string, MaterialDef> Materials { get { Load(); return _materials; } }
        internal static IReadOnlyDictionary<string, TextureDef> Textures { get { Load(); return _textures; } }
        internal static RepaintConstants Repaint { get { Load(); return _repaint; } }

        /// <summary>True when the piece manifest and the material table were read (the repaint constants may still be missing).</summary>
        internal static bool Ready { get { Load(); return _ok; } }

        internal static string Key(RunicClass c, int tier) => $"{c}_T{tier}";

        /// <summary>The pieces of one class/tier worn with the given item slot (helmet / chest / legs).</summary>
        internal static List<Piece> PiecesFor(RunicClass c, int tier, string wornWith)
        {
            var list = new List<Piece>();
            foreach (Piece p in Pieces)
                if (p.Class == c && p.Tier == tier && p.WornWith == wornWith) list.Add(p);
            return list;
        }

        /// <summary>The kit's vanilla base donors {chest, legs} from armor_attach.json "_kits", or null.</summary>
        internal static string[] KitDonors(RunicClass c, int tier)
        {
            Load();
            return _kits.TryGetValue(Key(c, tier), out string[] d) ? d : null;
        }

        // ---------------------------------------------------------------- embedded files

        internal static byte[] Bytes(string resource)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if (s == null) return null;
                var buf = new byte[s.Length];
                int read = 0;
                while (read < buf.Length)
                {
                    int n = s.Read(buf, read, buf.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                return read == buf.Length ? buf : null;
            }
        }

        private static JObject Json(string resource)
        {
            byte[] b = Bytes(resource);
            return b == null ? null : JObject.Parse(System.Text.Encoding.UTF8.GetString(b));
        }

        private static Vector3 V3(JToken t, Vector3 dflt = default)
        {
            if (!(t is JArray a) || a.Count < 3) return dflt;
            return new Vector3((float)a[0], (float)a[1], (float)a[2]);
        }

        private static void Load()
        {
            if (_tried) return;
            _tried = true;
            try
            {
                JObject attach = Json(AttachResource);
                JObject mats = Json(MaterialsResource);
                if (attach == null || mats == null)
                {
                    Plugin.Log.LogWarning($"Runic: the class armour data ('{AttachResource}' / '{MaterialsResource}') is not embedded: the armour keeps the tinted vanilla look.");
                    return;
                }

                if (mats["class_palette"] is JObject pal)
                    foreach (KeyValuePair<string, JToken> kv in pal)
                        if (kv.Value is JObject e && e["tint"] is JArray) _tints[kv.Key] = V3(e["tint"]);

                foreach (KeyValuePair<string, JToken> kv in (JObject)mats["textures"])
                {
                    var t = (JObject)kv.Value;
                    string imp = (string)t["import"] ?? "";
                    JArray size = t["size"] as JArray;
                    _textures[kv.Key] = new TextureDef
                    {
                        Name = kv.Key,
                        Srgb = imp.StartsWith("sRGB", StringComparison.OrdinalIgnoreCase),
                        Normal = imp.StartsWith("normal", StringComparison.OrdinalIgnoreCase),
                        Filter = ((string)t["filter"]) == "point" ? FilterMode.Point : FilterMode.Bilinear,
                        W = size != null ? (int)size[0] : 0,
                        H = size != null ? (int)size[1] : 0,
                    };
                }

                foreach (KeyValuePair<string, JToken> kv in (JObject)mats["materials"])
                {
                    var m = (JObject)kv.Value;
                    string em = (string)m["emission_map"];
                    JArray st = m["ST"] as JArray;
                    float gloss = (float?)m["glossiness"] ?? 0.4f;
                    _materials[kv.Key] = new MaterialDef
                    {
                        Key = kv.Key,
                        Albedo = (string)m["albedo"],
                        Normal = (string)m["normal"],
                        MetalMask = (string)m["metal_mask"],
                        // "black (no glow: ...)" in the table means a black emission map.
                        EmissionMap = em != null && _textures.ContainsKey(em) ? em : null,
                        ST = st != null ? new Vector2((float)st[0], (float)st[1]) : Vector2.one,
                        Color = V3(m["color"], Vector3.one),
                        Emission = V3(m["emission_color"]),
                        Metallic = (float?)m["metallic"] ?? 0f,
                        Glossiness = gloss,
                        MetalGloss = (float?)m["metal_gloss"] ?? gloss,
                    };
                }

                var pieceMats = (JObject)mats["pieces"];
                foreach (KeyValuePair<string, JToken> kv in attach)
                {
                    Match match = Chosen.Match(kv.Key);
                    if (!match.Success) continue;
                    var e = (JObject)kv.Value;
                    var slots = ((JArray)e["slots"]).ToObject<string[]>();
                    var slotMats = pieceMats?[kv.Key]?["slots"] as JObject;
                    if (slotMats == null) throw new InvalidDataException($"{kv.Key}: no entry in armor_materials.json pieces");
                    var keys = new string[slots.Length];
                    for (int i = 0; i < slots.Length; i++)
                    {
                        keys[i] = (string)slotMats[slots[i]];
                        if (keys[i] == null || !_materials.ContainsKey(keys[i]))
                            throw new InvalidDataException($"{kv.Key}: slot {slots[i]} has no material ({keys[i] ?? "none"})");
                    }
                    JArray r = (JArray)e["localRotation"];
                    string part = match.Groups[3].Value;
                    _pieces.Add(new Piece
                    {
                        Name = kv.Key,
                        Class = (RunicClass)Enum.Parse(typeof(RunicClass), match.Groups[1].Value),
                        Tier = int.Parse(match.Groups[2].Value),
                        Part = part,
                        WornWith = (string)e["worn_with"] ?? throw new InvalidDataException($"{kv.Key}: no worn_with"),
                        Bone = part == "helmet" ? "Helmet_attach" : (string)e["parent"],
                        Position = V3(e["localPosition"]),
                        Rotation = new Quaternion((float)r[0], (float)r[1], (float)r[2], (float)r[3]),
                        Scale = V3(e["localScale"], Vector3.one),
                        Slots = slots,
                        MaterialKeys = keys,
                        Tris = (int?)e["tris"] ?? 0,
                    });
                }
                if (attach["_kits"] is JObject kits)
                    foreach (KeyValuePair<string, JToken> kv in kits)
                        _kits[kv.Key] = ((JArray)kv.Value["base_donors"]).ToObject<string[]>();

                if (_pieces.Count != 60)
                    Plugin.Log.LogWarning($"Runic: armor_attach.json lists {_pieces.Count} chosen armour pieces (expected 60).");
                _ok = _pieces.Count > 0;
                LoadRepaint();
                RunicConfig.LogDebug($"Items: class armour data: {_pieces.Count} pieces, {_materials.Count} materials, {_textures.Count} textures, " +
                                     $"repaint {(_repaint != null ? "v2 masks" : "MISSING")}.");
            }
            catch (Exception e)
            {
                _pieces.Clear();
                _ok = false;
                Plugin.Log.LogWarning($"Runic: the class armour data could not be read - the armour keeps the tinted vanilla look. {e.Message}");
            }
        }

        private static void LoadRepaint()
        {
            JObject rep = Json(RepaintResource);
            if (rep == null || !(rep["runtime"] is JObject k) || (int?)rep["mask_format"]?["version"] != 2)
            {
                Plugin.Log.LogWarning($"Runic: '{RepaintResource}' is missing or not mask format v2: the armour base layer keeps the tinted vanilla look.");
                return;
            }
            var c = new RepaintConstants
            {
                Size = (int)k["size"],
                Fine = (float)k["fine"],
                Soft = (float)k["soft"],
                GrainClamp = (float)k["grain_clamp"],
                ShadeMin = (float)k["shade_clamp"][0],
                ShadeMax = (float)k["shade_clamp"][1],
                BlurLow = (int)k["blur_low"],
                BlurFine = (int)k["blur_fine"],
                BlurSteel = (int)k["blur_steel"],
                SteelGrain = (float)k["steel_grain"],
                Steel = V3(k["steel"]),
                AccentShadeMin = (float)k["accent_shade"][0],
                AccentShadeMax = (float)k["accent_shade"][1],
                EdgeFactor = (float)k["edge_factor"],
                RefFloor = (float)k["ref_floor"],
                RefDefault = (float)k["ref_default"],
                AccentEmissionStrength = (float?)k["accent_emission_strength"] ?? 2f,
            };
            foreach (KeyValuePair<string, JToken> kv in (JObject)k["class_colours"])
            {
                var d = new Dictionary<string, Vector3>();
                foreach (KeyValuePair<string, JToken> col in (JObject)kv.Value)
                    if (col.Value is JArray) d[col.Key] = V3(col.Value);
                c.ClassColours[kv.Key] = d;
            }
            foreach (KeyValuePair<string, JToken> kv in (JObject)k["fur_tone"]) c.FurTone[kv.Key] = V3(kv.Value);
            foreach (KeyValuePair<string, JToken> kv in (JObject)k["sleeve_colour"]) c.SleeveColour[kv.Key] = (string)kv.Value;
            foreach (KeyValuePair<string, JToken> kv in (JObject)k["accent_glow"]) c.AccentGlow[kv.Key] = V3(kv.Value);
            foreach (KeyValuePair<string, JToken> kv in rep)
                if (kv.Value is JObject o && o["base_texture"] != null) c.BodyBaseTexture[kv.Key] = (string)o["base_texture"];
            if (rep["extras"] is JObject extras)
                foreach (KeyValuePair<string, JToken> kv in extras)
                    c.ExtraMasks.Add(kv.Key.Split('|')[0] + "|" + (string)kv.Value["texture"]);
            _repaint = c;
        }
    }
}
