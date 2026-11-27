// Frame-exact capture (FACTS "Capture"): Time.captureFramerate = 60, so every rendered frame is exactly 1/60 s of game time
// whatever the machine does; at WaitForEndOfFrame the finished back buffer is read (Texture2D.ReadPixels, CoreModule, no
// ScreenCaptureModule needed) and piped as raw RGB into an ffmpeg process (its own clean environment: no doorstop preload),
// on a writer thread with a small queue so the encoder and the game overlap. The encode size IS the capture size (FACTS: a
// mismatch turned 1440p takes into 1080p).
// Also here: every graphics dial at the top (motion blur, depth of field and chromatic aberration OFF), and the overlays
// removed (HUD, minimap, the tutorial raven every 30 frames).
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Unity.Collections;
using UnityEngine;

namespace RunicFilm
{
    internal sealed class Recorder
    {
        readonly string path;
        readonly int w, h;
        Process ff;
        Stream stdin;
        Thread writer;
        readonly BlockingCollection<byte[]> queue = new BlockingCollection<byte[]>(6);
        readonly ConcurrentBag<byte[]> pool = new ConcurrentBag<byte[]>();
        Texture2D tex;
        volatile string writeError;
        public int Frames { get; private set; }
        public string Error => writeError;
        public string Path => path;

        internal Recorder(string path, int w, int h) { this.path = path; this.w = w; this.h = h; }

        internal bool Start()
        {
            string exe = Film.Env("RUNIC_FILM_FFMPEG", "ffmpeg");
            string crf = Film.Env("RUNIC_FILM_CRF", "14");
            string preset = Film.Env("RUNIC_FILM_PRESET", "fast");
            // Unity's read-back is bottom-up: vflip. yuv420p + faststart for the edit.
            string args = $"-y -hide_banner -loglevel error -f rawvideo -pix_fmt rgb24 -s {w}x{h} -r 60 -i - " +
                          $"-vf vflip -c:v libx264 -preset {preset} -crf {crf} -pix_fmt yuv420p -movflags +faststart \"{path}\"";
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            // The game runs with doorstop preloaded into every child: never into ffmpeg.
            foreach (string k in new[] { "LD_PRELOAD", "LD_LIBRARY_PATH", "DOORSTOP_ENABLED", "DOORSTOP_TARGET_ASSEMBLY", "DOORSTOP_ENABLE",
                                         "DOORSTOP_INVOKE_DLL_PATH", "DOORSTOP_CORLIB_OVERRIDE_PATH", "DOORSTOP_MONO_DLL_SEARCH_PATH_OVERRIDE" })
                if (psi.EnvironmentVariables.ContainsKey(k)) psi.EnvironmentVariables.Remove(k);
            try
            {
                ff = Process.Start(psi);
                stdin = ff.StandardInput.BaseStream;
                string errPath = path + ".ffmpeg.log";
                ff.ErrorDataReceived += (_, e) => { if (e.Data != null) try { File.AppendAllText(errPath, e.Data + "\n"); } catch { } };
                ff.BeginErrorReadLine();
            }
            catch (Exception e)
            {
                Film.Log("ffmpeg did not start: " + e.Message);
                return false;
            }
            tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            writer = new Thread(WriteLoop) { IsBackground = true, Name = "RunicFilm writer" };
            writer.Start();
            return true;
        }

        void WriteLoop()
        {
            try
            {
                foreach (byte[] buf in queue.GetConsumingEnumerable())
                {
                    if (writeError == null)
                    {
                        try { stdin.Write(buf, 0, buf.Length); }
                        catch (Exception e) { writeError = e.Message; }
                    }
                    pool.Add(buf);
                }
            }
            catch (Exception e) { writeError = e.Message; }
        }

        /// <summary>At WaitForEndOfFrame: the finished frame, back buffer to the queue.</summary>
        internal void Grab()
        {
            if (tex == null) return;
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            NativeArray<byte> raw = tex.GetRawTextureData<byte>();
            if (!pool.TryTake(out byte[] buf) || buf.Length != raw.Length) buf = new byte[raw.Length];
            raw.CopyTo(buf);
            queue.Add(buf);
            Frames++;
        }

        /// <summary>Ends the take: drain the queue, close ffmpeg's input, wait for the file.</summary>
        internal bool Finish()
        {
            try { queue.CompleteAdding(); } catch { }
            try { writer?.Join(120000); } catch { }
            try { stdin?.Flush(); stdin?.Close(); } catch { }
            bool ok = false;
            try { ok = ff != null && ff.WaitForExit(180000) && ff.ExitCode == 0; } catch { }
            if (tex != null) UnityEngine.Object.Destroy(tex);
            tex = null;
            return ok && writeError == null && File.Exists(path);
        }
    }

    public partial class Film
    {
        static Recorder rec;

        static void StopCapture()
        {
            Time.captureFramerate = 0;
            Game.m_timeScale = 1f;
            if (rec != null) { try { rec.Finish(); } catch { } rec = null; }
        }

        /// <summary>Every dial at its top, motion blur / depth of field / chromatic aberration off, vsync off, no frame cap
        /// (GraphicsSettingsManager, the 1.0.21 settings path; saved to the fake HOME's prefs only).</summary>
        static void MaxGraphics()
        {
            try
            {
                GraphicsSettingsManager g = GraphicsSettingsManager.Instance;
                if (g == null) { Log("graphics: no GraphicsSettingsManager"); return; }
                GraphicsSettingsState s = g.CurrentPlayerSettingsRaw;
                foreach (GraphicsSettingInt k in new[] { GraphicsSettingInt.Vegetation, GraphicsSettingInt.LOD, GraphicsSettingInt.Lights,
                             GraphicsSettingInt.ShadowQuality, GraphicsSettingInt.PointLights, GraphicsSettingInt.PointLightShadows,
                             GraphicsSettingInt.SSAO, GraphicsSettingInt.ClothQuality, GraphicsSettingInt.SimulationDistance })
                {
                    try { s.SetValue(k, k.GetRange().m_maxValue); } catch (Exception e) { Log($"graphics: {k}: {e.Message}"); }
                }
                s.m_target3DResolutionVertical = int.MaxValue;              // native, no upscaler
                s.m_upscalingAlgorithm = UpscalingAlgorithm.Bilinear;
                s.m_presentSettings.m_vsync = false;
                s.m_presentSettings.m_fpsLimit = -1;
                s.m_distantShadows = true;
                s.m_tesselation = true;
                s.m_bloom = true;
                s.m_sunShafts = true;
                s.m_softParticles = true;
                s.m_antiAliasing = true;
                s.m_anisotropicTextures = true;
                s.m_depthOfField = false;
                s.m_motionBlur = false;
                s.m_chromaticAberration = false;
                g.SaveAndApplyGraphicsSettingsCustom(ref s);
                QualitySettings.vSyncCount = 0;
                Log($"graphics: max (vegetation {s.m_vegetation}, lod {s.m_lod}, shadows {s.m_shadowQuality}, ssao {s.m_ssao}); " +
                    "motion blur, DoF, chromatic aberration off; screen " + Screen.width + "x" + Screen.height);
            }
            catch (Exception e) { Log("graphics: " + e); }
        }

        /// <summary>Nothing but the game world on screen (FACTS "Overlays to remove").</summary>
        static void HideOverlays(int frame)
        {
            if (Hud.instance != null) Hud.instance.m_userHidden = true;
            if (Minimap.instance != null && Minimap.instance.m_smallRoot != null && Minimap.instance.m_smallRoot.activeSelf)
                Minimap.instance.m_smallRoot.SetActive(false);
            if (frame % 30 == 0)
            {
                Raven.m_tutorialsEnabled = false;
                foreach (Raven r in UnityEngine.Object.FindObjectsByType<Raven>(FindObjectsSortMode.None))
                    if (r != null && r.gameObject.activeSelf) r.gameObject.SetActive(false);
                if (Console.instance != null && Console.IsVisible()) Console.instance.m_chatWindow.gameObject.SetActive(false);
            }
        }
    }
}
