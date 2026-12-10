// RunicAutoTest: drives the real Valheim CLIENT unattended through Runic's in-game checks, in a single-player world
// (the host IS the server, so Runic's server authority runs in this process). Inert unless RUNIC_AUTOTEST_OUT is set.
// Ported from Better Continents' BCAutoTest (tools/_precedent/bc-autotest/BCAutoTest/Plugin.cs: the wait for
// FejdStartup, the profile, the world load without menus, the mute, the console capture, Flat, the screenshots) and
// DwarvenDefender's DDPlaytest (no engine setting touched from Awake, reflection screenshots, kill as the last resort).
// Facts: libs-Tools/VALHEIM-CLIENT-TEST-DRIVER-FACTS.md.
//
// Phases (README.md): A boot, B authority, C items, D casting, E inscriptions, F world (rune stone), G station, I class armour, H save.
// Every phase logs PASS / FAIL / WARN / SKIP / INFO lines to <out>/results.tsv + results.txt (and the BepInEx log),
// runs inside Flat (an exception fails that phase, never the run), and a hard overall timeout quits the game.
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

namespace RunicAutoTest
{
    [BepInPlugin("wubarrk.runicautotest", "Runic AutoTest", "0.1.0")]
    [BepInDependency("wubarrk.Runic")]
    public partial class AutoTest : BaseUnityPlugin
    {
        internal static string Out, Img;
        internal static ManualLogSource L;
        internal static AutoTest Self;
        internal static Harmony H;
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        static readonly List<string> results = new List<string>();
        static int pass, fail, warn, skip;
        static string phase = "-";
        static bool finished;
        static float timeoutSeconds = 1800f;
        static DateTime startedUtc;
        static Coroutine mainRoutine;

        static string saveDir, saveRefusal;

        const string WorldName = "RunicAutoTest";
        const string WorldSeed = "RunicTest01";
        const string CharacterFile = "runicautotest";

        void Awake()
        {
            Out = Environment.GetEnvironmentVariable("RUNIC_AUTOTEST_OUT");
            L = Logger;
            if (string.IsNullOrEmpty(Out))
            {
                Logger.LogInfo("RunicAutoTest is inert: RUNIC_AUTOTEST_OUT is not set.");
                return;
            }
            Self = this;
            startedUtc = DateTime.UtcNow;
            Img = Path.Combine(Out, "img");
            Directory.CreateDirectory(Out);
            Directory.CreateDirectory(Img);
            if (float.TryParse(Environment.GetEnvironmentVariable("RUNIC_AUTOTEST_TIMEOUT") ?? "", NumberStyles.Float, IC, out float t) && t > 60f)
                timeoutSeconds = t;

            // Every character and world this run makes goes to the run's own save folder (BlightedHeart's bh-autotest pattern,
            // libs-Tools VALHEIM-CLIENT-TEST-DRIVER-FACTS.md): a fresh character and world each run, and the owner's real saves
            // are never touched. Utils.SetSaveDataPath is what the dedicated server's -savedir calls; the client never parses
            // -savedir, so the driver sets it. The kept test character and world leaked state between runs (2026-12-08: leftover
            // items made the character encumbered, stations stacked on one spot, J and L failed); refuse to run without it.
            saveDir = Environment.GetEnvironmentVariable("RUNIC_AUTOTEST_SAVEDIR");
            if (!string.IsNullOrEmpty(saveDir))
            {
                Directory.CreateDirectory(saveDir);
                Utils.SetSaveDataPath(saveDir);
            }
            else
                saveRefusal = "RUNIC_AUTOTEST_SAVEDIR is not set: the run would use the owner's real saves and a character kept from earlier runs";

            ErrorWatch.Install();
            H = new Harmony("wubarrk.runicautotest");
            Patch(typeof(Terminal), nameof(Terminal.AddString), new[] { typeof(string) }, postfix: nameof(OnConsolePostfix));
            Patch(typeof(Player), nameof(Player.Message), new[] { typeof(MessageHud.MessageType), typeof(string), typeof(int), typeof(Sprite), typeof(bool) }, postfix: nameof(OnMessagePostfix));

            // Last resort if the main thread itself hangs: a plain thread kills the process (the launcher kills too).
            var backstop = new System.Threading.Thread(() =>
            {
                System.Threading.Thread.Sleep(TimeSpan.FromSeconds(timeoutSeconds + 120f));
                try { File.AppendAllText(Path.Combine(Out, "driver.log"), "backstop: the game did not quit in time; killing it\n"); } catch { }
                System.Diagnostics.Process.GetCurrentProcess().Kill();
            }) { IsBackground = true, Name = "RunicAutoTest backstop" };
            backstop.Start();

            // The dedicated server's half of the two-party test (Multiplayer.cs): no menus, no player; its saves go to -savedir.
            if (MpRole == "server")
            {
                mainRoutine = StartCoroutine(MpServerMain());
                StartCoroutine(Watchdog());
                return;
            }

            // Nothing that touches the engine runs here (DDPlaytest: setting engine state from Awake crashed the
            // graphics thread). Main waits for FejdStartup first.
            mainRoutine = StartCoroutine(Main());
            StartCoroutine(Watchdog());
        }

        // ------------------------------------------------------------------------------------------ logging and results

        static string T => Time.realtimeSinceStartup.ToString("0.0", IC).PadLeft(7);

        internal static void Log(string s)
        {
            L.LogInfo(s);
            try { File.AppendAllText(Path.Combine(Out, "driver.log"), $"[{T}] {s}\n"); } catch { }
        }

        internal static void Result(string verdict, string name, string detail)
        {
            switch (verdict)
            {
                case "PASS": pass++; break;
                case "FAIL": fail++; break;
                case "WARN": warn++; break;
                case "SKIP": skip++; break;
            }
            detail = (detail ?? "").Replace("\r", " ").Replace("\n", " | ").Replace("\t", " ");
            string line = $"{verdict}\t{phase}\t{name}\t{detail}";
            results.Add(line);
            Log("RESULT " + line);
            try
            {
                File.WriteAllText(Path.Combine(Out, "results.tsv"), "verdict\tphase\tcheck\tdetail\n" + string.Join("\n", results) + "\n");
                File.WriteAllText(Path.Combine(Out, "results.txt"), Summary() + "\n\n" + string.Join("\n", results.Select(Pretty)) + "\n");
            }
            catch { }
        }

        static string Pretty(string tsv)
        {
            var c = tsv.Split('\t');
            return c.Length < 4 ? tsv : $"{c[0],-4}  {c[1]}  {c[2]}: {c[3]}";
        }

        static string Summary() =>
            $"RunicAutoTest: {pass} pass, {fail} fail, {warn} warn, {skip} skip (phase {phase}, {(DateTime.UtcNow - startedUtc).TotalSeconds:0} s)";

        internal static void Check(bool ok, string name, string detail) => Result(ok ? "PASS" : "FAIL", name, detail);

        static readonly List<string> consoleLines = new List<string>();
        static int ConsoleMark() { lock (consoleLines) return consoleLines.Count; }
        static List<string> ConsoleSince(int mark) { lock (consoleLines) return consoleLines.Skip(mark).ToList(); }

        static void OnConsolePostfix(string text)
        {
            if (Out == null || text == null) return;
            lock (consoleLines) consoleLines.Add(text);
            try { File.AppendAllText(Path.Combine(Out, "console.log"), $"[{T}] {text}\n"); } catch { }
        }

        static readonly List<string> messages = new List<string>();
        static void OnMessagePostfix(Player __instance, MessageHud.MessageType type, string msg)
        {
            if (Out == null || __instance != Player.m_localPlayer || string.IsNullOrEmpty(msg)) return;
            string shown = Localization.instance != null ? Localization.instance.Localize(msg) : msg;
            lock (messages) messages.Add(shown);
            try { File.AppendAllText(Path.Combine(Out, "messages.log"), $"[{T}] {type}: {shown}\n"); } catch { }
        }
        static int MessageMark() { lock (messages) return messages.Count; }
        static List<string> MessagesSince(int mark) { lock (messages) return messages.Skip(mark).ToList(); }

        static void Patch(Type type, string method, Type[] args, string prefix = null, string postfix = null, string finalizer = null)
        {
            try
            {
                MethodInfo target = args != null ? AccessTools.Method(type, method, args) : AccessTools.Method(type, method);
                if (target == null) { Log($"patch: {type.Name}.{method} not found"); return; }
                H.Patch(target,
                    prefix: prefix != null ? new HarmonyMethod(typeof(AutoTest), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(AutoTest), postfix) : null,
                    finalizer: finalizer != null ? new HarmonyMethod(typeof(AutoTest), finalizer) : null);
            }
            catch (Exception e)
            {
                Log($"patch {type.Name}.{method} failed: {e}");
            }
        }

        static void Cmd(string text)
        {
            Log("> " + text);
            try { Console.instance.TryRunCommand(text, false, true); }
            catch (Exception e) { Log("command threw: " + e); }
        }

        // ------------------------------------------------------------------------------------------ coroutine helpers

        /// <summary>Set by <see cref="WaitFor"/>: did the condition come true before the timeout?</summary>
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

        /// <summary>BCAutoTest's Flat (PhaseQ.Helpers.cs): runs nested IEnumerators on one Unity coroutine, catching an
        /// exception at any depth, so a throwing check ends its phase with a FAIL line instead of killing the run.</summary>
        static IEnumerator Flat(IEnumerator inner, string what)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(inner);
            while (stack.Count > 0)
            {
                if (finished) yield break;   // the watchdog is quitting: stop issuing commands
                object current = null;
                bool more;
                try
                {
                    more = stack.Peek().MoveNext();
                    if (more) current = stack.Peek().Current;
                }
                catch (Exception e)
                {
                    Result("FAIL", what + " threw", e.ToString());
                    yield break;
                }
                if (!more) { stack.Pop(); continue; }
                if (current is IEnumerator nested) { stack.Push(nested); continue; }
                yield return current;
            }
        }

        /// <summary>One phase: its own name on every result line, run in Flat, then the error lines the game logged during it.</summary>
        IEnumerator RunPhase(string name, string title, Func<IEnumerator> body)
        {
            phase = name;
            Log($"==== phase {name}: {title}");
            int mark = ErrorWatch.Mark();
            float t0 = Time.realtimeSinceStartup;
            IEnumerator e = null;
            try { e = body(); }
            catch (Exception ex) { Result("FAIL", "phase setup", ex.ToString()); }
            if (e != null) yield return StartCoroutine(Flat(e, "phase " + name));
            ReportErrors(mark, "log during phase " + name);
            Log($"==== phase {name} done in {Time.realtimeSinceStartup - t0:0.0} s");
        }

        static void ReportErrors(int mark, string label)
        {
            List<string> lines = ErrorWatch.Since(mark);
            List<string> runic = lines.Where(ErrorWatch.MentionsRunic).ToList();
            if (runic.Count > 0)
                Result("FAIL", label, $"{runic.Count} Runic error/exception line(s): " + string.Join(" || ", runic.Take(4).Select(Short)));
            else if (lines.Count > 0)
                Result("INFO", label, $"no Runic errors; {lines.Count} other error line(s): " + string.Join(" || ", lines.Take(3).Select(Short)));
            else
                Result("PASS", label, "no error or exception lines");
        }

        static string Short(string s) => s.Length > 400 ? s.Substring(0, 400) + "..." : s;

        // ------------------------------------------------------------------------------------------ main

        static bool inWorld;

        IEnumerator Main()
        {
            Log($"RunicAutoTest: results in {Out}; overall timeout {timeoutSeconds:0} s");
            yield return WaitFor(() => FejdStartup.instance != null, 300f);
            if (!waitOk)
            {
                Result("FAIL", "main menu", "FejdStartup never appeared within 300 s");
                yield return Quit();
                yield break;
            }
            StartCoroutine(Mute());
            yield return new WaitForSecondsRealtime(4f);

            string savePath = Utils.GetSaveDataPath(FileHelpers.FileSource.Local);
            if (saveRefusal == null && !Path.GetFullPath(savePath).StartsWith(Path.GetFullPath(saveDir), StringComparison.OrdinalIgnoreCase))
                saveRefusal = $"the save path is {savePath}, not the run's {saveDir}";
            if (saveRefusal != null)
            {
                phase = "safety";
                Result("FAIL", "saves in the run's own folder", saveRefusal + ": nothing run");
                yield return Quit("safety refusal");
                yield break;
            }
            Log($"saves go to {savePath} (fresh character and world for this run)");

            yield return RunPhase("A", "boot", PhaseA);
            if (!string.IsNullOrEmpty(MpTarget))
            {
                yield return MpClientMain();
                phase = "end";
                ReportErrors(0, "log over the whole run");
                yield return Quit();
                yield break;
            }
            yield return RunPhase("W", "into a single-player world", EnterWorld);

            var phases = new (string, string, Func<IEnumerator>)[]
            {
                ("B", "authority (admin grant, aett skills, client mirror)", PhaseB),
                ("C", "items, icons, spellbook, class sets", PhaseC),
                ("D", "casting every rune through the real pipeline", PhaseD),
                ("E", "inscription through RunicAuthority.RequestInscribe", PhaseE),
                ("F", "rune stone read through the client path", PhaseF),
                ("G", "Runic station + 7 extensions", PhaseG),
                ("I", "class armour: helmets, plates, materials, base repaint", PhaseI),
                ("J", "inscription combat: Runic Charge + bursts through real swings, arrows, blocks", PhaseJ),
                ("K", "UI layout: Inscribe panel beside/folded at 6 screen sizes, spell bar drag + save", PhaseK),
                ("L", "0.2.0: catalog, armor runes + charge, glow colour, book without inventory, chest-paid inscribe, look shots", PhaseL),
                ("M", "0.2.2: chest loot only in world-made chests, none in a chest a player built", PhaseM),
                ("N", "0.3.0: the Ninefall link (tiers, boss tablets, API version guard, the Ninefall Link switch)", PhaseN),
                ("T", "0.3.0 9L: every Runic word in ten languages, spellbook pictures", PhaseT),
                ("P", "0.3.1: runes on paired weapons (one skinned model for both hands)", PhaseP),
                ("H", "world save writes <world>.runic.json", PhaseH),
            };
            // RUNIC_AUTOTEST_ONLY=GI (phase letters) runs only those phases after A and W.
            string only = Environment.GetEnvironmentVariable("RUNIC_AUTOTEST_ONLY");
            foreach (var (name, title, body) in phases)
            {
                if (finished) yield break;
                if (!string.IsNullOrEmpty(only) && only.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    phase = name;
                    Result("SKIP", title, $"not selected (RUNIC_AUTOTEST_ONLY={only})");
                    continue;
                }
                if (!inWorld || Player.m_localPlayer == null)
                {
                    phase = name;
                    Result("SKIP", title, "not in a world (phase W failed)");
                    continue;
                }
                yield return RunPhase(name, title, body);
            }
            phase = "end";
            ReportErrors(0, "log over the whole run");
            yield return Quit();
        }

        static void WriteDone(string why)
        {
            try { File.WriteAllText(Path.Combine(Out, "done.txt"), Summary() + (why != null ? " - " + why : "") + "\n"); } catch { }
            Log("DONE " + Summary() + (why != null ? " - " + why : ""));
        }

        /// <summary>Results final, then leave cleanly: Logout (saves, back to the menu), Application.Quit, and Kill if the
        /// game is still up 30 s later.</summary>
        IEnumerator Quit(string why = null)
        {
            if (finished) yield break;
            finished = true;
            WriteDone(why);
            if (Game.instance != null && Player.m_localPlayer != null)
            {
                Log("logging out");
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
                    Result("FAIL", "overall timeout", $"still running after {timeoutSeconds:0} s (in phase {phase}); quitting");
                    if (mainRoutine != null) StopCoroutine(mainRoutine);
                    yield return Quit("overall timeout");
                    yield break;
                }
                yield return new WaitForSecondsRealtime(1f);
            }
        }

        IEnumerator Mute()
        {
            while (true)
            {
                AudioListener.volume = 0f;
                yield return new WaitForSecondsRealtime(0.5f);
            }
        }

        // ------------------------------------------------------------------------------------------ screenshots

        static MethodInfo captureMethod;

        /// <summary>A 1280 x 720 PNG (the window size) in &lt;out&gt;/img, HUD hidden. ScreenCapture through reflection:
        /// UnityEngine.ScreenCaptureModule is not in libs-Tools (DDPlaytest).</summary>
        static IEnumerator Shot(string name, Vector3? lookAt = null, bool keepHud = false)
        {
            Player p = Player.m_localPlayer;
            if (p != null && lookAt.HasValue) AimAt(lookAt.Value);
            bool hid = false;
            if (!keepHud && Hud.instance != null && !Hud.instance.m_userHidden) { Hud.instance.m_userHidden = true; hid = true; }
            yield return new WaitForSecondsRealtime(0.4f);
            string path = Path.Combine(Img, name + ".png");
            try
            {
                if (captureMethod == null)
                {
                    Type sc = Type.GetType("UnityEngine.ScreenCapture, UnityEngine.ScreenCaptureModule");
                    captureMethod = sc?.GetMethod("CaptureScreenshot", new[] { typeof(string) });
                }
                if (captureMethod == null) Log("screenshot: ScreenCapture not found");
                else captureMethod.Invoke(null, new object[] { path });
            }
            catch (Exception e) { Log("screenshot failed: " + e.Message); }
            yield return new WaitForSecondsRealtime(0.8f);
            if (hid && Hud.instance != null) Hud.instance.m_userHidden = false;
            Log("screenshot " + path + (File.Exists(path) ? "" : " (not written yet)"));
        }
    }

    /// <summary>Every error, fatal, and exception line any BepInEx log source (Unity's included) writes while the driver
    /// runs. Lines written before the driver loaded (Runic's own Awake) are read back from LogOutput.log in phase A.</summary>
    internal sealed class ErrorWatch : ILogListener
    {
        static readonly List<string> lines = new List<string>();
        static bool installed;

        internal static void Install()
        {
            if (installed) return;
            installed = true;
            BepInEx.Logging.Logger.Listeners.Add(new ErrorWatch());
        }

        internal static int Mark() { lock (lines) return lines.Count; }
        internal static List<string> Since(int mark) { lock (lines) return lines.Skip(mark).ToList(); }

        internal static bool IsBad(LogLevel level, string text)
        {
            if ((level & (LogLevel.Error | LogLevel.Fatal)) != 0) return true;
            return text.IndexOf("Exception", StringComparison.Ordinal) >= 0 || text.IndexOf("Feature Lost", StringComparison.Ordinal) >= 0;
        }

        internal static bool MentionsRunic(string line) =>
            line.IndexOf("Runic", StringComparison.OrdinalIgnoreCase) >= 0 && line.IndexOf("RunicAutoTest", StringComparison.Ordinal) < 0
            || line.IndexOf("Wub_Runic", StringComparison.Ordinal) >= 0;

        public void LogEvent(object sender, LogEventArgs e)
        {
            try
            {
                string text = e.Data?.ToString() ?? "";
                if (!IsBad(e.Level, text)) return;
                string src = e.Source?.SourceName ?? "?";
                if (src == "Runic AutoTest" && (e.Level & (LogLevel.Error | LogLevel.Fatal)) == 0) return;   // our own RESULT lines quote exceptions
                string line = $"[{e.Level}:{src}] {text}";
                lock (lines) lines.Add(line);
                if (AutoTest.Out != null)
                    File.AppendAllText(Path.Combine(AutoTest.Out, "errors.log"), line + "\n");
            }
            catch { }
        }

        public void Dispose() { }
    }
}
