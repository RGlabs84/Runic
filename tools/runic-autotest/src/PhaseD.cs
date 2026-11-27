// Phase D: every rune through the REAL cast pipeline. Casting's key handler (CastInput.Poll, from a Player.Update postfix)
// calls CastPipeline.TryCast(player, slot); so does this phase, with the rune in loadout slot 1 and the crosshair on a
// test creature. TryCast does the local checks, aims, and asks the server (RunicAuthority.RequestCast); the reply runs
// CastPipeline.OnVerdict, which calls ISpell.Cast with the server's skill factor and voids the cooldown if it declined.
// Harmony hooks on OnVerdict and on every spell's Cast record the verdict, Cast's return value, an exception and the aim.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;
using Wub_Runic.Features.Casting;

namespace RunicAutoTest
{
    public partial class AutoTest
    {
        const string CreaturePrefab = "Greyling";
        static readonly string[] ShotRunes = { "Thurisaz", "Hagalaz", "Kenaz", "Algiz", "Mannaz", "Sowilo",
            // 0.2.0: every bind-rune, for the owner's look approval
            "BrambleBlight", "ChainLightning", "OasisBloom", "MendingLight", "GjallarCall", "FrostLance", "WardensAegis", "Sirocco",
            "StormSurge", "TyrsOath", "SunforgeBrand", "RallyingLight" };

        sealed class CastRecord
        {
            public string Rune;
            public CastVerdict Verdict;
            public bool VerdictDone;
            public Exception VerdictError;
            public float MirrorCdAtVerdict = -1f;
            public bool CastCalled;
            public bool? CastResult;
            public Exception CastError;
            public Character AimTarget;
            public Vector3 AimPoint;
            public float SkillFactor = -1f;
        }

        static CastRecord cur;
        static bool castPatched;

        // ---- hooks

        static void OnVerdictPrefix(RuneDef rune, CastVerdict verdict)
        {
            if (cur == null || rune == null || rune.Id != cur.Rune) return;
            cur.Verdict = verdict;
            cur.MirrorCdAtVerdict = SpellCooldowns.Get(rune.Id);   // the reply set the mirror before calling back
        }

        static Exception OnVerdictFinalizer(RuneDef rune, Exception __exception)
        {
            if (cur != null && rune != null && rune.Id == cur.Rune)
            {
                cur.VerdictDone = true;
                cur.VerdictError = __exception;
            }
            return __exception;
        }

        static Exception CastFinalizer(object __instance, object[] __args, bool __result, Exception __exception)
        {
            if (cur == null || !(__instance is ISpell spell) || spell.RuneId != cur.Rune) return __exception;
            cur.CastCalled = true;
            cur.CastError = __exception;
            cur.CastResult = __exception == null ? __result : (bool?)null;
            if (__args != null && __args.Length > 0 && __args[0] is SpellContext ctx)
            {
                cur.AimTarget = ctx.AimTarget;
                cur.AimPoint = ctx.AimPoint;
                cur.SkillFactor = ctx.SkillFactor;
            }
            return __exception;   // CastPipeline catches it and logs "spell X threw while casting"
        }

        /// <summary>The Cast that runs for this spell object: the most derived declared Cast(SpellContext), else the
        /// interface map's target (explicit implementations).</summary>
        static MethodInfo CastImpl(ISpell spell)
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            for (Type k = spell.GetType(); k != null && k != typeof(object); k = k.BaseType)
            {
                MethodInfo m = k.GetMethod("Cast", all, null, new[] { typeof(SpellContext) }, null);
                if (m != null && !m.IsAbstract) return m;
            }
            InterfaceMapping map = spell.GetType().GetInterfaceMap(typeof(ISpell));
            for (int i = 0; i < map.InterfaceMethods.Length; i++)
                if (map.InterfaceMethods[i].Name == "Cast" && !map.TargetMethods[i].IsAbstract) return map.TargetMethods[i];
            return null;
        }

        static void InstallCastPatches()
        {
            if (castPatched) return;
            castPatched = true;
            Patch(typeof(CastPipeline), "OnVerdict", null, prefix: nameof(OnVerdictPrefix), finalizer: nameof(OnVerdictFinalizer));
            var done = new HashSet<MethodInfo>();
            var failed = new List<string>();
            foreach (ISpell spell in SpellRegistry.All)
            {
                MethodInfo m = CastImpl(spell);
                if (m == null) { failed.Add(spell.RuneId + ": no Cast body"); continue; }
                if (!done.Add(m)) continue;
                try { H.Patch(m, finalizer: new HarmonyMethod(typeof(AutoTest), nameof(CastFinalizer))); }
                catch (Exception e) { failed.Add(spell.RuneId + ": " + e.Message); }
            }
            Result(failed.Count == 0 ? "PASS" : "FAIL", "hook ISpell.Cast", $"{done.Count} Cast bodies hooked for {SpellRegistry.All.Count()} spells" +
                (failed.Count > 0 ? "; " + string.Join("; ", failed) : ""));
        }

        static float ServerCooldown(string runeId)
        {
            RunicRecord rec = HostRecord;
            if (rec == null || !rec.CooldownEnd.TryGetValue(runeId, out double end)) return 0f;
            return Mathf.Max(0f, (float)(end - RunicServer.Now));
        }

        // ---- the phase

        static int dApproved, dFired, dDeclined, dRefused, dErrors;

        IEnumerator PhaseD()
        {
            Player p = Player.m_localPlayer;
            ItemDrop.ItemData book = ItemRunes.EquippedSpellbook(p);
            if (book == null)
            {
                book = p.GetInventory().GetAllItems().FirstOrDefault(ItemRunes.IsSpellbook) ?? Give(RunicIds.Spellbook, 1);
                if (book != null) p.EquipItem(book);
                yield return Sec(1.5f);
                book = ItemRunes.EquippedSpellbook(p);
            }
            if (book == null)
            {
                Result("FAIL", "spellbook", "no spellbook in the trinket slot: every cast would be refused (no_book)");
                yield break;
            }
            if (ZNetScene.instance.GetPrefab(CreaturePrefab) == null) Result("WARN", "test creature", CreaturePrefab + " not in ZNetScene: casting at empty ground");
            InstallCastPatches();

            dApproved = dFired = dDeclined = dRefused = dErrors = 0;
            foreach (RuneDef rune in RuneCatalog.All)
            {
                if (finished) yield break;
                // Its own Flat: one rune throwing is one FAIL line, the next rune still runs.
                yield return Flat(CastOne(p, book, rune), "cast " + rune.Id);
                cur = null;
            }
            ResetPlayer();
            Result("INFO", "casting summary", $"approved {dApproved}/{RuneCatalog.All.Length}, Cast returned true {dFired}, declined (cooldown voided) {dDeclined}, refused {dRefused}, exceptions {dErrors}");
        }

        IEnumerator CastOne(Player p, ItemDrop.ItemData book, RuneDef rune)
        {
            string label = $"{rune.Id} (T{rune.Tier} {rune.Aett}, {rune.Cooldown})";
            Cmd("runic_resetcd me");
            yield return WaitFor(() => SpellCooldowns.IsReady(rune.Id) && !CastPipeline.RequestInFlight && ServerCooldown(rune.Id) <= 0f, 5f);
            if (!waitOk) Result("WARN", label + ": resetcd", $"mirror {SpellCooldowns.Get(rune.Id):0.0} s, server {ServerCooldown(rune.Id):0.0} s, in flight {CastPipeline.RequestInFlight}");
            ResetPlayer();
            ItemRunes.SetLoadoutSlot(book, 0, rune.Id);
            if (ItemRunes.GetLoadout(book)[0] != rune.Id) { Result("FAIL", label, "could not put the rune in loadout slot 1"); yield break; }

            GameObject creature = Spawn(CreaturePrefab, OnGround(Origin + Fwd * 5f) + Vector3.up * 0.1f, Quaternion.LookRotation(-Fwd));
            Character target = creature != null ? creature.GetComponent<Character>() : null;
            yield return Sec(1f);
            Vector3 AimPoint() => target != null ? target.GetCenterPoint() : Origin + Fwd * 5f + Vector3.up;
            yield return AimSettled(AimPoint);

            // 0.2.0: Mending Light heals the most wounded ally (or the caster) and declines when nobody is hurt; wound the
            // tester so the cast fires and its picture can be taken (god mode keeps it alive).
            if (rune.Id == "MendingLight") p.SetHealth(p.GetMaxHealth() * 0.4f);

            cur = new CastRecord { Rune = rune.Id };
            int msgMark = MessageMark();
            float t0 = Time.realtimeSinceStartup;
            bool sent = CastPipeline.TryCast(p, 0);   // what Alt+1 does (CastInput.Poll)
            if (!sent)
            {
                dRefused++;
                Result("FAIL", label, "TryCast did not send a request (local check): " + string.Join(" / ", MessagesSince(msgMark)));
                Remove(creature);
                yield break;
            }
            yield return WaitFor(() => cur.VerdictDone, 9f);
            float rtt = Time.realtimeSinceStartup - t0;
            if (!waitOk)
            {
                dErrors++;
                Result("FAIL", label, $"no verdict callback within 9 s (Core's own timeout is 6 s); messages: {string.Join(" / ", MessagesSince(msgMark))}");
                Remove(creature);
                yield break;
            }
            CastVerdict v = cur.Verdict;
            float serverCd = ServerCooldown(rune.Id);
            bool hitCreature = target != null && cur.AimTarget == target;

            if (v == null || !v.Approved)
            {
                dRefused++;
                Result("FAIL", label, $"REFUSED by the server: reason '{v?.Reason}', level {v?.Level}, cooldown {v?.Cooldown:0.0}; messages: {string.Join(" / ", MessagesSince(msgMark))}");
                Remove(creature);
                yield break;
            }
            dApproved++;

            // Representative pictures while the effect is up.
            if (ShotRunes.Contains(rune.Id) && cur.CastResult == true)
            {
                yield return Sec(rune.Id == "Hagalaz" || rune.Id == "Sowilo" ? 1.0f : 0.4f);
                yield return Shot("D-" + rune.Id, null);
            }

            string othala = "";
            if (rune.Id == "Othala" && cur.CastResult == true)
            {
                // The recall channel would teleport the tester to its spawn point: step 3 m away (Max Move 2 m) to cancel
                // it, which also drives the cancel-refund path (RunicAuthority.RequestCancelRefund).
                float before = ServerCooldown(rune.Id);
                yield return Sec(1f);
                Vector3 to = p.transform.position + Right * 3f;
                p.transform.position = to;
                if (p.m_body != null) { p.m_body.position = to; p.m_body.velocity = Vector3.zero; }
                yield return Sec(2.5f);
                othala = $"; channel cancelled by a 3 m step: server cooldown {before:0} s -> {ServerCooldown(rune.Id):0} s (cancel refund), teleporting {p.IsTeleporting()}";
            }

            yield return Sec(1.5f);   // the void (if Cast declined) reaches the server and comes back
            float serverCdLater = ServerCooldown(rune.Id);
            string detail = $"approved (skill factor {v.SkillFactor:0.00}, level {v.Level}), cooldown started {v.Cooldown:0.#} s " +
                            $"(mirror {cur.MirrorCdAtVerdict:0.#} s, server {serverCd:0.#} s, {serverCdLater:0.#} s 1.5 s later), round trip {rtt:0.00} s; " +
                            $"Cast called {cur.CastCalled}, returned {(cur.CastResult.HasValue ? cur.CastResult.Value.ToString() : "-")}" +
                            $"{(cur.CastError != null ? ", THREW " + cur.CastError.GetType().Name + ": " + cur.CastError.Message : "")}; " +
                            $"aim {(hitCreature ? "on the " + CreaturePrefab : cur.AimTarget != null ? "on " + cur.AimTarget.name : "no character")} at {V(cur.AimPoint)}" +
                            $"{(target != null ? $", creature {(target == null || target.IsDead() ? "dead" : $"HP {target.GetHealth():0}/{target.GetMaxHealth():0}")}" : "")}" + othala;
            var msgs = MessagesSince(msgMark);
            if (msgs.Count > 0) detail += "; messages: " + string.Join(" / ", msgs.Take(3));

            if (cur.CastError != null || cur.VerdictError != null)
            {
                dErrors++;
                Result("FAIL", label, detail + (cur.VerdictError != null ? "; OnVerdict threw " + cur.VerdictError.Message : ""));
            }
            else if (!cur.CastCalled)
                Result("FAIL", label, "approved but ISpell.Cast never ran (CastPipeline refused after the verdict: CanCastNow?); " + detail);
            else if (cur.CastResult == true)
            {
                dFired++;
                bool cdOk = v.Cooldown > 0f && cur.MirrorCdAtVerdict > 0f && serverCd > 0f;
                Check(cdOk, label, (cdOk ? "" : "NO COOLDOWN: ") + detail);
            }
            else
            {
                dDeclined++;
                bool voided = serverCdLater <= 0.05f;
                Result("WARN", label, $"Cast returned false (spell declined{(voided ? ", cooldown voided" : ", cooldown NOT voided")}); " + detail);
            }

            Remove(creature);
            yield return Sec(0.5f);
        }
    }
}
