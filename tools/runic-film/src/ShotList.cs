// The shot list as data (shots.json): stages, the inscribed arsenal, the class sets, and every shot's hero, foes, camera keys,
// cues and slow-motion windows. Read once at start (Newtonsoft, which the game ships). Positions are STAGE coordinates:
// x = right of the action axis (the sun is on the -x side), y = up from the stage's ground, z = along the action axis.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace RunicFilm
{
    internal sealed class StageDef
    {
        public string Id;
        public Heightmap.Biome Biome = Heightmap.Biome.Meadows;
        public float FlatRadius = 10f, FlatTolerance = 2f;   // ground within FlatTolerance m over FlatRadius
        public float MinAboveWater = 1f, MaxAboveWater = 80f;
        public float BiomeRadius = 40f;                       // the same biome this far round the spot
        public float Day = 0.72f;                             // EnvMan debug day fraction
        public string Env = "Clear";                          // EnvMan debug environment
        public float ClearRadius;                             // clear vegetation this far round the origin (0 = corridors only)
        public float Fill;                                    // camera-side fill light intensity (0 = none)
        public Color FillColor = new Color(1f, 0.93f, 0.85f);
        public float MinDistance;                             // from the world spawn: keeps stages apart
        public string NearStage;                              // search near another stage's spot (same biome region)
    }

    internal sealed class ArmDef { public string Item; public string Rune; }

    internal sealed class FoeDef
    {
        public string Prefab;
        public Vector3 At;
        public float Hp;           // 0 = the prefab's own
        public float Awake = -1f;  // shot time the AI wakes (-1 = never: it stands)
        public int Level = 1;
        public float FaceYaw;      // degrees round the stage's up, 0 = facing the hero
    }

    internal sealed class Anchor
    {
        public string Space = "stage";   // stage | hero | foeN | weapon (right hand) | left / shield (left hand: shield or bow)
        public Vector3 V;
        public int Foe => Space.StartsWith("foe") && int.TryParse(Space.Substring(3), out int i) ? i : -1;
    }

    internal sealed class CamKey
    {
        public float T;
        public Anchor Pos, Look;
        public float Fov = 50f;
        public float Roll;
    }

    internal sealed class Cue
    {
        public float T;
        public string Do;          // cast | attack | attack2 | block | unblock | wake | sleep | book | slot | detail | closebook | read | marker | face
        public string Rune;
        public string At;          // foeN | stage:x,y,z | hero | ahead
        public int Slot;
        public string Name;
    }

    internal sealed class SlowMo
    {
        public string On;          // an event name ("burst", "cast:Sowilo") or null for a fixed time
        public float T;
        public float Delay;        // after the event
        public float Scale = 0.35f;
        public float Len = 1.2f;   // video seconds
    }

    internal sealed class ShotDef
    {
        public string Id, Draft, Stage, Class, Weapon, Shield, Note, Precharge;
        public float Dur = 3f, Settle = 2.5f;
        public Vector3 Hero = Vector3.zero, Face = new Vector3(0f, 0f, 1f);
        public bool HideHero, Fight = true;
        public List<FoeDef> Foes = new List<FoeDef>();
        public List<CamKey> Cam = new List<CamKey>();
        public float CamSmooth = 0.2f;
        public List<Cue> Cues = new List<Cue>();
        public List<SlowMo> Slow = new List<SlowMo>();
        public string Stone;             // rune of a Runic_RuneStone placed for this shot
        public Vector3 StoneAt;
        public bool StoneRevoke;         // revoke the stone's rune first, so reading it teaches it
        public bool Station;             // the station and its 7 extensions stand at this stage's origin
        public float? Day;               // overrides the stage's
        public string Env;
    }

    internal sealed class ShotList
    {
        public Dictionary<string, StageDef> Stages = new Dictionary<string, StageDef>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ArmDef> Arsenal = new Dictionary<string, ArmDef>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> SetTier = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public List<ShotDef> Shots = new List<ShotDef>();
        public float UiScale = 1.35f;

        internal static ShotList Load(string path)
        {
            try
            {
                if (!File.Exists(path)) { Film.Log("shot list not found: " + path); return null; }
                JObject j = JObject.Parse(File.ReadAllText(path));
                var list = new ShotList();
                list.UiScale = (float?)j["uiScale"] ?? list.UiScale;
                foreach (var p in (j["stages"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
                {
                    var o = (JObject)p.Value;
                    var s = new StageDef { Id = p.Name };
                    if (o["biome"] != null) s.Biome = (Heightmap.Biome)Enum.Parse(typeof(Heightmap.Biome), (string)o["biome"], true);
                    s.FlatRadius = F(o, "flatRadius", s.FlatRadius);
                    s.FlatTolerance = F(o, "flatTolerance", s.FlatTolerance);
                    s.MinAboveWater = F(o, "minAboveWater", s.MinAboveWater);
                    s.MaxAboveWater = F(o, "maxAboveWater", s.MaxAboveWater);
                    s.BiomeRadius = F(o, "biomeRadius", s.BiomeRadius);
                    s.Day = F(o, "day", s.Day);
                    s.Env = (string)o["env"] ?? s.Env;
                    s.ClearRadius = F(o, "clear", 0f);
                    s.Fill = F(o, "fill", 0f);
                    if (o["fillColor"] is JArray fc && fc.Count >= 3) s.FillColor = new Color((float)fc[0], (float)fc[1], (float)fc[2]);
                    s.MinDistance = F(o, "minDistance", 0f);
                    s.NearStage = (string)o["near"];
                    list.Stages[s.Id] = s;
                }
                foreach (var p in (j["arsenal"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
                    list.Arsenal[p.Name] = new ArmDef { Item = (string)p.Value["item"], Rune = (string)p.Value["rune"] };
                // Class set tiers: the shot list's default, overridden by RUNIC_FILM_SETS="SpellSword:4,Paladin:3,Mage:4".
                foreach (var p in (j["setTier"] as JObject)?.Properties() ?? Enumerable.Empty<JProperty>())
                    list.SetTier[p.Name] = (int)p.Value;
                foreach (string kv in Film.Env("RUNIC_FILM_SETS", "").Split(',').Where(x => x.Contains(":")))
                {
                    var a = kv.Split(':');
                    if (int.TryParse(a[1], out int tier)) list.SetTier[a[0].Trim()] = tier;
                }
                foreach (JObject o in (j["shots"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                    list.Shots.Add(ParseShot(o));
                return list;
            }
            catch (Exception e)
            {
                Film.Log("shot list did not parse: " + e);
                return null;
            }
        }

        static ShotDef ParseShot(JObject o)
        {
            var s = new ShotDef
            {
                Id = (string)o["id"],
                Draft = (string)o["draft"] ?? "",
                Stage = (string)o["stage"],
                Class = (string)o["class"],
                Weapon = (string)o["weapon"],
                Shield = (string)o["shield"],
                Note = (string)o["note"] ?? "",
                Precharge = (string)o["precharge"],
                Dur = F(o, "dur", 3f),
                Settle = F(o, "settle", 2.5f),
                HideHero = (bool?)o["hideHero"] ?? false,
                Fight = (bool?)o["fight"] ?? true,
                CamSmooth = F(o, "camSmooth", 0.2f),
                Stone = (string)o["stone"],
                StoneRevoke = (bool?)o["stoneRevoke"] ?? false,
                Station = (bool?)o["station"] ?? false,
                Day = (float?)o["day"],
                Env = (string)o["env"],
            };
            if (o["hero"] is JArray h) s.Hero = V3(h);
            if (o["face"] is JArray f) s.Face = V3(f);
            if (o["stoneAt"] is JArray sa) s.StoneAt = V3(sa);
            foreach (JObject fo in (o["foes"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                var foe = new FoeDef { Prefab = (string)fo["prefab"], At = V3((JArray)fo["at"]), Hp = F(fo, "hp", 0f), Awake = F(fo, "awake", -1f), FaceYaw = F(fo, "faceYaw", 0f) };
                foe.Level = (int?)fo["level"] ?? 1;
                // "count" + "spread": a pack round "at" (deterministic ring, so a refilm stages the same pack).
                int count = (int?)fo["count"] ?? 1;
                float spread = F(fo, "spread", 1.6f);
                for (int i = 0; i < count; i++)
                {
                    var c = new FoeDef { Prefab = foe.Prefab, Hp = foe.Hp, Awake = foe.Awake, Level = foe.Level, FaceYaw = foe.FaceYaw, At = foe.At };
                    if (count > 1)
                    {
                        float a = i * 2.39996f;   // golden angle
                        float r = spread * Mathf.Sqrt((i + 0.5f) / count);
                        c.At += new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                    }
                    s.Foes.Add(c);
                }
            }
            foreach (JObject k in (o["cam"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                s.Cam.Add(new CamKey { T = F(k, "t", 0f), Pos = Anc(k["pos"]), Look = Anc(k["look"]), Fov = F(k, "fov", 50f), Roll = F(k, "roll", 0f) });
            s.Cam.Sort((a, b) => a.T.CompareTo(b.T));
            foreach (JObject c in (o["cues"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                s.Cues.Add(new Cue { T = F(c, "t", 0f), Do = (string)c["do"], Rune = (string)c["rune"], At = (string)c["at"], Slot = (int?)c["slot"] ?? 0, Name = (string)c["name"] });
            s.Cues.Sort((a, b) => a.T.CompareTo(b.T));
            foreach (JObject c in (o["slowmo"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                s.Slow.Add(new SlowMo { On = (string)c["on"], T = F(c, "t", 0f), Delay = F(c, "delay", 0f), Scale = F(c, "scale", 0.35f), Len = F(c, "len", 1.2f) });
            return s;
        }

        static float F(JObject o, string key, float fallback) => o[key] != null && o[key].Type != JTokenType.Null ? (float)o[key] : fallback;

        static Vector3 V3(JArray a) => new Vector3((float)a[0], (float)a[1], (float)a[2]);

        /// <summary>["stage"|"hero"|"foe0"|"weapon"|"shield", x, y, z]</summary>
        static Anchor Anc(JToken t)
        {
            if (!(t is JArray a) || a.Count < 4) return new Anchor();
            return new Anchor { Space = ((string)a[0]).ToLowerInvariant(), V = new Vector3((float)a[1], (float)a[2], (float)a[3]) };
        }
    }
}
