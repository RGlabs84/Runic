// RunicFilm: films the Runic hype video INSIDE the real Valheim client, unattended (README.md in this folder).
// Forked from tools/runic-autotest (RunicAutoTest: the world load, Flat, the quit and the watchdog), with the capture rules of
// libs-Tools/VALHEIM-IN-GAME-FILMING-FACTS.md: frame-exact (Time.captureFramerate + a grab at WaitForEndOfFrame), every
// graphics dial at the top, motion blur / depth of field / chromatic aberration off, no overlays (HUD, minimap, the raven).
//
// Inert unless RUNIC_FILM_OUT is set. Every effect it films is Runic's own: casts go through CastPipeline.TryCast (what
// Alt+1 calls, server-approved), swings through Humanoid.StartAttack (Runic Charge counts them in its own Character.Damage
// hook), inscriptions through InscriptionCost.RequestInscribe, the rune stone through RuneStoneObject.Interact.
// The shots themselves are DATA: shots.json (RUNIC_FILM_SHOTLIST), read at start, so a camera path changes without a build.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace RunicFilm
{
    [BepInPlugin("wubarrk.runicfilm", "Runic Film", "0.1.0")]
    [BepInDependency("wubarrk.Runic")]
    public partial class Film : BaseUnityPlugin
    {
        internal static string Out, ClipDir;
        internal static ManualLogSource L;
        internal static Film Self;
        internal static Harmony H;
        internal static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        static bool finished;
        static float timeoutSeconds = 7200f;
        static DateTime startedUtc;
        static Coroutine mainRoutine;
        static readonly List<string> statusLines = new List<string>();

        const string WorldName = "RunicFilm";
        const string CharacterFile = "runicfilm";
        static string worldSeed = "RunicTest01";

        /// <summary>Shot ids to film (RUNIC_FILM_SHOTS, comma separated; empty or "all" = every shot in the list).</summary>
        static HashSet<string> wanted;

        void Awake()
        {
            Out = Environment.GetEnvironmentVariable("RUNIC_FILM_OUT");
            L = Logger;
            if (string.IsNullOrEmpty(Out))
            {
                Logger.LogInfo("RunicFilm is inert: RUNIC_FILM_OUT is not set.");
                return;
            }
            Self = this;
            startedUtc = DateTime.UtcNow;
            ClipDir = Path.Combine(Out, "clips");
            Directory.CreateDirectory(Out);
            Directory.CreateDirectory(ClipDir);
            if (float.TryParse(Env("RUNIC_FILM_TIMEOUT", ""), NumberStyles.Float, IC, out float t) && t > 60f) timeoutSeconds = t;
            worldSeed = Env("RUNIC_FILM_SEED", worldSeed);
            string shots = Env("RUNIC_FILM_SHOTS", "all").Trim();
            if (shots.Length > 0 && shots != "all")
                wanted = new HashSet<string>(shots.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0), StringComparer.OrdinalIgnoreCase);

            H = new Harmony("wubarrk.runicfilm");
            InstallPatches();

            var backstop = new System.Threading.Thread(() =>
            {
                System.Threading.Thread.Sleep(TimeSpan.FromSeconds(timeoutSeconds + 180f));
                try { File.AppendAllText(Path.Combine(Out, "driver.log"), "backstop: the game did not quit in time; killing it\n"); } catch { }
                System.Diagnostics.Process.GetCurrentProcess().Kill();
            }) { IsBackground = true, Name = "RunicFilm backstop" };
            backstop.Start();

            // Nothing that touches the engine runs here (FACTS: an engine setting from Awake crashed the Vulkan thread).
            mainRoutine = StartCoroutine(Main());
            StartCoroutine(Watchdog());
        }

        internal static string Env(string name, string fallback)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrEmpty(v) ? fallback : v;
        }

        // ------------------------------------------------------------------------------------------ logging

        static string T => Time.realtimeSinceStartup.ToString("0.0", IC).PadLeft(7);

        internal static void Log(string s)
        {
            L.LogInfo(s);
            try { File.AppendAllText(Path.Combine(Out, "driver.log"), $"[{T}] {s}\n"); } catch { }
        }

        /// <summary>One line per shot in shots.tsv: id, verdict (OK / FAIL / SKIP), frames, detail.</summary>
        internal static void Status(string id, string verdict, int frames, string detail)
        {
            detail = (detail ?? "").Replace("\t", " ").Replace("\n", " | ");
            string line = $"{id}\t{verdict}\t{frames}\t{detail}";
            statusLines.Add(line);
            Log("SHOT " + line);
            try { File.WriteAllText(Path.Combine(Out, "shots.tsv"), "shot\tverdict\tframes\tdetail\n" + string.Join("\n", statusLines) + "\n"); } catch { }
        }

        internal static void Cmd(string text)
        {
            Log("> " + text);
            try { Console.instance.TryRunCommand(text, false, true); }
            catch (Exception e) { Log("command threw: " + e.Message); }
        }

        static void Patch(Type type, string method, Type[] args, string prefix = null, string postfix = null, string finalizer = null)
        {
            try
            {
                MethodInfo target = args != null ? AccessTools.Method(type, method, args) : AccessTools.Method(type, method);
                if (target == null) { Log($"patch: {type.Name}.{method} not found"); return; }
                H.Patch(target,
                    prefix: prefix != null ? new HarmonyMethod(typeof(Film), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(Film), postfix) : null,
                    finalizer: finalizer != null ? new HarmonyMethod(typeof(Film), finalizer) : null);
            }
            catch (Exception e) { Log($"patch {type.Name}.{method} failed: {e}"); }
        }

        // ------------------------------------------------------------------------------------------ coroutine helpers

        static bool waitOk;

        static IEnumerator WaitFor(Func<bool> cond, float timeout)
        {
            float start = Time.realtimeSinceStartup;
            while (true)
            {
                bool ok = false;
                try { ok = cond(); } catch { }
                if (ok) { waitOk = true; yield break; }
                if (Time.realtimeSinceStartup - start > timeout) { waitOk = false; yield break; }
                yield return null;
            }
        }

        static IEnumerator Sec(float s) { yield return new WaitForSecondsRealtime(s); }

        /// <summary>Waits a number of rendered frames (the clock of a capture: one frame = 1/60 s of game time).</summary>
        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        /// <summary>BCAutoTest's Flat: nested IEnumerators on one coroutine, an exception at any depth ends this one only.</summary>
        static IEnumerator Flat(IEnumerator inner, string what, Action<Exception> onError = null)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(inner);
            while (stack.Count > 0)
            {
                if (finished) yield break;
                object current = null;
                bool more;
                try
                {
                    more = stack.Peek().MoveNext();
                    if (more) current = stack.Peek().Current;
                }
                catch (Exception e)
                {
                    Log($"{what} threw: {e}");
                    onError?.Invoke(e);
                    yield break;
                }
                if (!more) { stack.Pop(); continue; }
                if (current is IEnumerator nested) { stack.Push(nested); continue; }
                yield return current;
            }
        }

        // ------------------------------------------------------------------------------------------ main

        IEnumerator Main()
        {
            Log($"RunicFilm: output in {Out}; overall timeout {timeoutSeconds:0} s; shots {(wanted == null ? "all" : string.Join(",", wanted))}");
            ShotList list = ShotList.Load(Env("RUNIC_FILM_SHOTLIST", Path.Combine(Out, "shots.json")));
            if (list == null)
            {
                Status("-", "FAIL", 0, "no shot list (RUNIC_FILM_SHOTLIST)");
                yield return Quit("no shot list");
                yield break;
            }
            Log($"shot list: {list.Shots.Count} shots, {list.Stages.Count} stages");

            yield return WaitFor(() => FejdStartup.instance != null, 300f);
            if (!waitOk)
            {
                Status("-", "FAIL", 0, "FejdStartup never appeared within 300 s");
                yield return Quit("no main menu");
                yield break;
            }
            StartCoroutine(Mute());
            yield return Sec(4f);
            MaxGraphics();

            bool entered = false;
            yield return Flat(EnterWorld(() => entered = true), "enter world");
            if (!entered || Player.m_localPlayer == null)
            {
                Status("-", "FAIL", 0, "could not enter the world");
                yield return Quit("no world");
                yield break;
            }

            bool prepared = false;
            yield return Flat(Prepare(list, () => prepared = true), "prepare");
            if (!prepared) Log("WARNING: preparation incomplete (see above); filming anyway");

            foreach (ShotDef shot in list.Shots)
            {
                if (finished) yield break;
                if (wanted != null && !wanted.Contains(shot.Id)) continue;
                if (Player.m_localPlayer == null) { Status(shot.Id, "SKIP", 0, "no player"); continue; }
                string err = null;
                yield return Flat(RunShot(list, shot), "shot " + shot.Id, e => err = e.Message);
                if (err != null)
                {
                    StopCapture();
                    Status(shot.Id, "FAIL", 0, "threw: " + err);
                    yield return Flat(AfterShot(), "after " + shot.Id);
                }
            }
            yield return Quit();
        }

        static void WriteDone(string why)
        {
            int ok = statusLines.Count(l => l.Split('\t')[1] == "OK");
            string text = $"RunicFilm: {ok} of {statusLines.Count} shots OK in {(DateTime.UtcNow - startedUtc).TotalSeconds:0} s" + (why != null ? " - " + why : "");
            try { File.WriteAllText(Path.Combine(Out, "done.txt"), text + "\n"); } catch { }
            Log("DONE " + text + "; quitting");
        }

        IEnumerator Quit(string why = null)
        {
            if (finished) yield break;
            finished = true;
            StopCapture();
            WriteDone(why);
            if (Game.instance != null && Player.m_localPlayer != null)
            {
                try { Game.instance.Logout(true, true); } catch (Exception e) { Log("logout threw: " + e.Message); }
                float t0 = Time.realtimeSinceStartup;
                while (ZNet.instance != null && Time.realtimeSinceStartup - t0 < 60f) yield return new WaitForSecondsRealtime(0.5f);
                yield return new WaitForSecondsRealtime(2f);
            }
            Log("Application.Quit");
            Application.Quit();
            yield return new WaitForSecondsRealtime(30f);
            Log("still running 30 s after Quit: killing the process");
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        }

        IEnumerator Watchdog()
        {
            while (!finished)
            {
                if ((DateTime.UtcNow - startedUtc).TotalSeconds > timeoutSeconds)
                {
                    Log($"overall timeout after {timeoutSeconds:0} s; quitting");
                    if (mainRoutine != null) StopCoroutine(mainRoutine);
                    yield return Quit("overall timeout");
                    yield break;
                }
                yield return new WaitForSecondsRealtime(1f);
            }
        }

        /// <summary>The game's sound is not recorded (a frame-exact take runs slower than real time), so it is muted.</summary>
        IEnumerator Mute()
        {
            while (true)
            {
                AudioListener.volume = 0f;
                yield return new WaitForSecondsRealtime(0.5f);
            }
        }
    }
}
