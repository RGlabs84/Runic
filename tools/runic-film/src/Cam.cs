// The free camera: a Harmony postfix on GameCamera.LateUpdate puts the game's own camera (and its sky camera's field of view)
// on the shot's path, after the game has placed it, so every post effect and the sky still render as in play.
// A path is eased keys (FACTS "Camera paths": a 0.7 s cosine ramp at each end, linear progress in between, so a frame at N %
// of a clip is about N % along the path), Catmull-Rom between keys. A key may hang off a live anchor (the hero, a foe, the
// held weapon), smoothed so a ragdoll or a swing never jerks the frame. The camera never goes under the terrain or the sea.
// Its clock is the CAPTURE clock (frame / 60), not game time, so slow motion slows the action and never the camera.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RunicFilm
{
    internal sealed class CamRig
    {
        readonly List<CamKey> keys;
        readonly float dur, smooth;
        readonly Film.StageSpot stage;
        readonly Func<int, Character> foe;
        Vector3 sPos, sLook;
        bool primed;
        public Vector3 Pos, Look;
        public float Fov = 50f, Roll;

        internal CamRig(List<CamKey> keys, float dur, float smooth, Film.StageSpot stage, Func<int, Character> foe)
        {
            this.keys = keys;
            this.dur = Mathf.Max(0.1f, dur);
            this.smooth = smooth;
            this.stage = stage;
            this.foe = foe;
        }

        /// <summary>Eased time: a cosine velocity ramp over the first and last <paramref name="ramp"/> seconds, constant
        /// speed between, normalised so the warped clock also ends at <paramref name="d"/>.</summary>
        internal static float Ease(float t, float d, float ramp = 0.7f)
        {
            t = Mathf.Clamp(t, 0f, d);
            float r = Mathf.Min(ramp, d * 0.5f);
            if (r <= 1e-4f) return t;
            float S = d - r;   // the distance travelled at unit top speed
            float s;
            if (t < r) s = 0.5f * (t - r / Mathf.PI * Mathf.Sin(Mathf.PI * t / r));
            else if (t > d - r)
            {
                float u = d - t;
                s = S - 0.5f * (u - r / Mathf.PI * Mathf.Sin(Mathf.PI * u / r));
            }
            else s = r * 0.5f + (t - r);
            return s / S * d;
        }

        internal Vector3 Resolve(Anchor a)
        {
            if (a == null) return stage.Origin;
            Vector3 off = stage.Dir(a.V);
            Player p = Player.m_localPlayer;
            switch (a.Space)
            {
                case "hero":
                    return (p != null ? p.transform.position : stage.Origin) + off;
                case "weapon":
                case "left":
                case "shield":
                {
                    GameObject held = null;
                    if (p != null && p.m_visEquipment != null)
                        held = a.Space == "weapon" ? p.m_visEquipment.m_rightItemInstance : p.m_visEquipment.m_leftItemInstance;   // left = shield or bow
                    if (held != null)
                    {
                        // The weapon's own mesh only: an inscribed item also carries the rune's particle/trail renderers,
                        // whose bounds can sit metres from the blade (the S20 montage once framed nothing but ferns).
                        Renderer r = held.GetComponentsInChildren<Renderer>()
                            .FirstOrDefault(x => x is MeshRenderer || x is SkinnedMeshRenderer);
                        Vector3 at = r != null ? r.bounds.center : held.transform.position;
                        if (p != null && Vector3.Distance(at, p.transform.position + Vector3.up) > 2.0f)
                            at = held.transform.position;
                        if (p != null && Vector3.Distance(at, p.transform.position + Vector3.up) > 2.0f)
                            at = p.transform.position + Vector3.up * 1.1f;
                        return at + off;
                    }
                    return (p != null ? p.transform.position + Vector3.up : stage.Origin) + off;
                }
                default:
                    int i = a.Foe;
                    if (i >= 0)
                    {
                        Character c = foe(i);
                        if (c != null) return c.transform.position + off;
                        return stage.World(a.V);
                    }
                    return stage.World(a.V);
            }
        }

        static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float u)
        {
            float u2 = u * u, u3 = u2 * u;
            return 0.5f * (2f * p1 + (-p0 + p2) * u + (2f * p0 - 5f * p1 + 4f * p2 - p3) * u2 + (-p0 + 3f * p1 - 3f * p2 + p3) * u3);
        }

        bool Live(Anchor a) => a != null && a.Space != "stage";

        internal void Eval(float t)
        {
            if (keys == null || keys.Count == 0) { Pos = stage.World(new Vector3(-6f, 2f, -2f)); Look = stage.Origin + Vector3.up; return; }
            float tw = Ease(t, dur);
            int n = keys.Count;
            int i = 0;
            while (i < n - 2 && tw > keys[i + 1].T) i++;
            CamKey k1 = keys[i], k2 = keys[Mathf.Min(i + 1, n - 1)];
            CamKey k0 = keys[Mathf.Max(i - 1, 0)], k3 = keys[Mathf.Min(i + 2, n - 1)];
            float span = k2.T - k1.T;
            float u = n == 1 || span <= 1e-4f ? 0f : Mathf.Clamp01((tw - k1.T) / span);
            Vector3 pos = CatmullRom(Resolve(k0.Pos), Resolve(k1.Pos), Resolve(k2.Pos), Resolve(k3.Pos), u);
            Vector3 look = CatmullRom(Resolve(k0.Look), Resolve(k1.Look), Resolve(k2.Look), Resolve(k3.Look), u);
            Fov = Mathf.Lerp(k1.Fov, k2.Fov, u);
            Roll = Mathf.Lerp(k1.Roll, k2.Roll, u);

            bool live = Live(k1.Pos) || Live(k2.Pos) || Live(k1.Look) || Live(k2.Look);
            if (!primed || !live || smooth <= 0f)
            {
                sPos = pos; sLook = look; primed = true;
            }
            else
            {
                float a = 1f - Mathf.Exp(-(1f / 60f) / smooth);
                sPos = Vector3.Lerp(sPos, pos, a);
                sLook = Vector3.Lerp(sLook, look, a);
            }
            Pos = KeepAboveGround(sPos);
            Look = sLook;
        }

        static Vector3 KeepAboveGround(Vector3 p)
        {
            if (ZoneSystem.instance == null) return p;
            float g = ZoneSystem.instance.GetGroundHeight(p);
            float min = Mathf.Max(g + 0.35f, ZoneSystem.instance.m_waterLevel + 0.3f);
            if (p.y < min) p.y = min;
            return p;
        }
    }

    public partial class Film
    {
        /// <summary>The active rig (null = the game's own camera) and the capture clock it reads.</summary>
        internal static CamRig Rig;
        internal static float ShotT;
        static bool camAimOverride;

        static void GameCameraLateUpdatePostfix(GameCamera __instance)
        {
            if (Rig == null || camAimOverride || __instance == null) return;
            try
            {
                Rig.Eval(ShotT);
                Vector3 dir = Rig.Look - Rig.Pos;
                if (dir.sqrMagnitude < 1e-6f) dir = __instance.transform.forward;
                Quaternion rot = Quaternion.LookRotation(dir.normalized, Vector3.up) * Quaternion.Euler(0f, 0f, Rig.Roll);
                __instance.transform.SetPositionAndRotation(Rig.Pos, rot);
                if (__instance.m_camera != null) __instance.m_camera.fieldOfView = Rig.Fov;
                if (__instance.m_skyCamera != null) __instance.m_skyCamera.fieldOfView = Rig.Fov;
                PlaceFill(Rig.Pos, rot);
            }
            catch (Exception e)
            {
                Log("camera: " + e.Message);
                Rig = null;
            }
        }

        /// <summary>CastPipeline.Aim casts its crosshair ray from the GameCamera. For the moment of TryCast the camera sits
        /// behind the hero's eye looking at the aim point, exactly as the player's own third-person camera would; the film
        /// camera is back on its path before the frame renders (LateUpdate).</summary>
        static T WithAimCamera<T>(Vector3 aimPoint, Func<T> call)
        {
            GameCamera gc = GameCamera.instance;
            Player p = Player.m_localPlayer;
            if (gc == null || p == null) return call();
            Transform ct = gc.transform;
            Vector3 keepPos = ct.position;
            Quaternion keepRot = ct.rotation;
            Vector3 eye = p.m_eye != null ? p.m_eye.position : p.transform.position + Vector3.up * 1.6f;
            Vector3 dir = aimPoint - eye;
            if (dir.sqrMagnitude < 1e-4f) dir = p.transform.forward;
            dir.Normalize();
            camAimOverride = true;
            try
            {
                ct.SetPositionAndRotation(eye - dir * 2.5f, Quaternion.LookRotation(dir));   // the ray passes through the eye
                return call();
            }
            finally
            {
                ct.SetPositionAndRotation(keepPos, keepRot);
                camAimOverride = false;
            }
        }
    }
}
