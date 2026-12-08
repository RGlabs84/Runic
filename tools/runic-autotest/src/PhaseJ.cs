// Phase J: inscription combat. Runic Charge and the inscription bursts (DESIGN.md §3, README "rune-cut weapons";
// Features/Inscriptions/RunicCharge.cs) driven through the game's own paths:
//  - melee: the attack BUTTON (Player.SetControls attack=true, the value PlayerController feeds every FixedUpdate), so
//    vanilla's PlayerAttackInput -> Humanoid.StartAttack -> the animation event -> Attack.DoMeleeAttack -> Character.Damage
//    runs, which is the exact frame RunicCharge's DoMeleeAttack/Character.Damage hooks listen to;
//  - bow: the attack button HELD (attackHold) until the draw is full, then released (UpdateAttackBowDraw's release branch
//    calls StartAttack), so a real arrow flies and Projectile.OnHit -> Character.Damage counts;
//  - shield: the block button held (blockHold, so vanilla's UpdateBlock sets m_blocking and m_blockTimer), then an enemy
//    hit (HitData from the dummy) through Character.Damage -> RPC_Damage -> Humanoid.BlockAttack, which is what an enemy's
//    Attack.DoMeleeAttack sends; plus one real enemy swing (the dummy's own Humanoid.StartAttack).
// Nothing here calls RunicCharge.AddCharge, Burst, or any ISpell.Burst. The driver only OBSERVES with Harmony prefixes /
// postfixes (hits sent, HP before/after RPC_Damage, Burst entries, RunicRpc broadcasts, local delivery, XP reports, block
// results) and resets the charge ZDO int to 0 between sub-tests (test setup, never mid-count).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using UnityEngine;
using Wub_Runic;
using Wub_Runic.Core;
using Wub_Runic.Core.Authority;
using Wub_Runic.Core.Spells;
using Wub_Runic.Core.Vfx;
using Wub_Runic.Features.AettFreyr;
using Wub_Runic.Features.AettHeimdall;
using Wub_Runic.Features.AettTyr;
using Wub_Runic.Features.Inscriptions;

namespace RunicAutoTest
{
    public partial class AutoTest
    {
        const string JDummyPrefab = "Greydwarf";   // a Humanoid monster (ForestMonsters): BaseAI.IsEnemy(player, it) is true
        const float JDummyHp = 100000f;
        const float JMeleeDistance = 1.5f, JBowDistance = 6f;

        // ------------------------------------------------------------------------------------------ observation

        sealed class JHit { public Character Target; public Skills.SkillType Skill; public float Sent; public bool Aett; }
        sealed class JRpc { public Skills.SkillType Skill; public float Before, After; }
        sealed class JBurst { public string Rune, Item; public float Power, SkillFactor; public bool FromBlock; public Character Target; }
        sealed class JCast { public string Name, Rune; public int Kind = -1; }

        static readonly List<JHit> jHits = new List<JHit>();
        static readonly List<JRpc> jRpc = new List<JRpc>();
        static readonly List<JBurst> jBursts = new List<JBurst>();
        static readonly List<JCast> jCasts = new List<JCast>();
        static readonly List<string> jDelivered = new List<string>();
        static readonly List<KeyValuePair<Aett, float>> jXp = new List<KeyValuePair<Aett, float>>();
        static readonly List<bool> jBlocks = new List<bool>();
        static readonly List<string> jLogLines = new List<string>();
        static readonly List<string> jWarnings = new List<string>();

        static bool jWatch, jPatched;
        static int jPress;                    // attack presses still to feed through SetControls
        static bool jHoldAttack, jHoldBlock;  // buttons held
        static Character jTarget;
        static Vector3 jSpot, jDir;

        static void JDamagePre(Character __instance, HitData hit)
        {
            if (!jWatch || hit == null) return;
            try
            {
                Player p = Player.m_localPlayer;
                if (p == null || hit.GetAttacker() != p) return;
                jHits.Add(new JHit { Target = __instance, Skill = hit.m_skill, Sent = hit.GetTotalDamage(), Aett = AettSkills.IsAettSkill(hit.m_skill) });
            }
            catch { }
        }

        static void JRpcPre(Character __instance, out float __state)
        {
            __state = 0f;
            try { if (jWatch && __instance != null && __instance == jTarget) __state = __instance.GetHealth(); } catch { }
        }

        static void JRpcPost(Character __instance, HitData hit, float __state)
        {
            if (!jWatch || hit == null || __instance == null || __instance != jTarget) return;
            try { jRpc.Add(new JRpc { Skill = hit.m_skill, Before = __state, After = __instance.GetHealth() }); } catch { }
        }

        static void JBurstPre(object[] __args)
        {
            if (!jWatch || __args == null || __args.Length == 0 || !(__args[0] is BurstContext ctx)) return;
            jBursts.Add(new JBurst { Rune = ctx.Rune?.Id, Item = ctx.Item?.m_shared?.m_name, Power = ctx.ItemPower, SkillFactor = ctx.SkillFactor, FromBlock = ctx.FromBlock, Target = ctx.Target });
        }

        static void JBroadcastPre(string name, ZPackage pkg)
        {
            if (!jWatch || name == null) return;
            var c = new JCast { Name = name };
            if (name == "Runic_RuneFx" && pkg != null)
            {
                try
                {
                    var copy = new ZPackage(pkg.GetArray());
                    c.Kind = copy.ReadInt();
                    copy.ReadVector3();
                    c.Rune = copy.ReadString();
                }
                catch { }
            }
            jCasts.Add(c);
        }

        static void JDeliveredPre(ZPackage pkg)
        {
            if (!jWatch || pkg == null) return;
            try
            {
                var copy = new ZPackage(pkg.GetArray());
                int kind = copy.ReadInt();
                copy.ReadVector3();
                jDelivered.Add(kind + ":" + copy.ReadString());
            }
            catch { }
        }

        static void JXpPre(Aett aett, float amount)
        {
            if (jWatch) jXp.Add(new KeyValuePair<Aett, float>(aett, amount));
        }

        static readonly List<string> jProjectiles = new List<string>();

        static void JProjectilePre(Projectile __instance, Collider collider, Vector3 hitPoint, bool water)
        {
            if (!jWatch || __instance == null || __instance.m_owner != Player.m_localPlayer) return;
            try
            {
                string what = water ? "water" : collider == null ? "nothing" : $"{collider.name} (layer {LayerMask.LayerToName(collider.gameObject.layer)}, root {collider.transform.root.name})";
                jProjectiles.Add($"{what} at {V(hitPoint)}, {(jTarget != null ? Vector3.Distance(hitPoint, jTarget.GetCenterPoint()).ToString("0.0") : "?")} m from the dummy");
            }
            catch { }
        }

        static void JBlockPost(Humanoid __instance, bool __result)
        {
            if (jWatch && __instance != null && __instance == Player.m_localPlayer) jBlocks.Add(__result);
        }

        /// <summary>The buttons: what PlayerController would pass if the attack / block keys were pressed or held.</summary>
        static void JControlsPre(Player __instance, ref bool attack, ref bool attackHold, ref bool blockHold)
        {
            if (__instance == null || __instance != Player.m_localPlayer) return;
            if (jPress > 0) { attack = true; jPress--; }
            if (jHoldAttack) attackHold = true;
            if (jHoldBlock) blockHold = true;
        }

        sealed class JLog : ILogListener
        {
            public void LogEvent(object sender, LogEventArgs e)
            {
                try
                {
                    if (!jWatch || e.Source?.SourceName == "Runic AutoTest") return;
                    string t = e.Data?.ToString() ?? "";
                    if (t.IndexOf(" burst from '", StringComparison.Ordinal) >= 0) { lock (jLogLines) jLogLines.Add(t); }
                    else if ((e.Level & LogLevel.Warning) != 0 && t.IndexOf("Runic", StringComparison.Ordinal) >= 0) { lock (jWarnings) jWarnings.Add(t); }
                }
                catch { }
            }

            public void Dispose() { }
        }

        static void JInstall()
        {
            if (jPatched) return;
            jPatched = true;
            Patch(typeof(Character), nameof(Character.Damage), new[] { typeof(HitData) }, prefix: nameof(JDamagePre));
            Patch(typeof(Character), "RPC_Damage", new[] { typeof(long), typeof(HitData) }, prefix: nameof(JRpcPre), postfix: nameof(JRpcPost));
            Patch(typeof(RunicRpc), nameof(RunicRpc.Broadcast), new[] { typeof(string), typeof(ZPackage) }, prefix: nameof(JBroadcastPre));
            Patch(typeof(RuneFx), "OnBroadcast", new[] { typeof(ZPackage) }, prefix: nameof(JDeliveredPre));
            Patch(typeof(RunicAuthority), nameof(RunicAuthority.ReportXp), new[] { typeof(Aett), typeof(float) }, prefix: nameof(JXpPre));
            Patch(typeof(Humanoid), "BlockAttack", new[] { typeof(HitData), typeof(Character) }, postfix: nameof(JBlockPost));
            Patch(typeof(Projectile), nameof(Projectile.OnHit), new[] { typeof(Collider), typeof(Vector3), typeof(bool), typeof(Vector3) }, prefix: nameof(JProjectilePre));
            Patch(typeof(Player), nameof(Player.SetControls),
                new[] { typeof(Vector3), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) },
                prefix: nameof(JControlsPre));
            foreach (string id in new[] { "Thurisaz", "Tiwaz", "Isa" })
            {
                ISpell s = SpellRegistry.Get(id);
                if (s != null) Patch(s.GetType(), "Burst", new[] { typeof(BurstContext) }, prefix: nameof(JBurstPre));
                else Log($"phase J: no spell registered for {id}");
            }
            BepInEx.Logging.Logger.Listeners.Add(new JLog());
        }

        // ------------------------------------------------------------------------------------------ helpers

        static int JCharge() => PlayerZdo != null ? PlayerZdo.GetInt(InscriptionSync.ChargeHash) : -1;

        /// <summary>Test setup between sub-tests only: the charge is one player ZDO int (DESIGN §7), shared by every item.</summary>
        static void JResetCharge() => PlayerZdo?.Set(InscriptionSync.ChargeHash, 0);

        static void JMove(Character c, Vector3 at, Quaternion rot)
        {
            c.transform.position = at;
            c.transform.rotation = rot;
            if (c.m_body != null) { c.m_body.position = at; c.m_body.rotation = rot; c.m_body.linearVelocity = Vector3.zero; }
        }

        static void JStand()
        {
            Player p = Player.m_localPlayer;
            JMove(p, OnGround(jSpot) + Vector3.up * 0.05f, Quaternion.LookRotation(jDir));
            Face(jDir);
        }

        static void JPlaceDummy(float distance)
        {
            if (jTarget == null) return;
            JMove(jTarget, OnGround(jSpot + jDir * distance) + Vector3.up * 0.05f, Quaternion.LookRotation(-jDir));
        }

        static ItemDrop.ItemData JFind(string prefab, string runeId) =>
            Player.m_localPlayer.GetInventory().GetAllItems().FirstOrDefault(i => i.m_dropPrefab != null && i.m_dropPrefab.name == prefab && ItemRunes.GetInscription(i)?.Id == runeId);

        /// <summary>The item's power as DESIGN §3 / ClassBonuses define it, computed here independently of RunicCharge.ItemPower:
        /// total base damage (weapons, bows) or base block power (shields, x1.4 Paladin), x1.25 SpellSword.</summary>
        static float JExpectedPower(ItemDrop.ItemData item, RunicClass worn)
        {
            bool shield = item.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield;
            float power = shield ? item.GetBaseBlockPower() * (worn == RunicClass.Paladin ? 1.4f : 1f) : item.GetDamage().GetTotalDamage();
            return power * (worn == RunicClass.SpellSword ? 1.25f : 1f);
        }

        static float JThurisazShare()
        {
            try { return ((ThurisazSpell)SpellRegistry.Get("Thurisaz"))._burstShare.Value; } catch { return 0.25f; }
        }

        static bool jOk;
        static bool jLanded;

        IEnumerator JInscribe(ItemDrop.ItemData item, string runeId)
        {
            jOk = false;
            Player p = Player.m_localPlayer;
            RuneDef rune = RuneCatalog.Get(runeId);
            string label = $"inscribe {item?.m_dropPrefab?.name ?? "?"} with {runeId}";
            if (item == null || rune == null) { Result("FAIL", label, item == null ? "the item could not be given" : "no such rune"); yield break; }
            if (!PlayerRunes.IsLearned(p, runeId)) { Result("FAIL", label, runeId + " is not learned (mirror)"); yield break; }
            ResetPlayer();
            CraftingStation cs = EnsureStation();
            if (cs == null) { Result("FAIL", label, "no Runic station"); yield break; }
            foreach (var line in InscriptionCost.Cost(p, rune))
                if (line.Need > 0 && !line.Missing && line.Have < line.Need) Give(line.Prefab, line.Need - line.Have);
            float useDistance = cs.m_useDistance;
            bool noCost = p.m_noPlacementCost;
            cs.m_useDistance = 10f;           // the same test-only bypasses as phase E (README "Test-only shortcuts")
            p.m_noPlacementCost = true;
            cs.Interact(p, false, false);
            yield return Sec(0.5f);
            if (p.GetCurrentCraftingStation() != cs)
            {
                p.SetCraftingStation(cs);
                InventoryGui.instance.Show(null, 3);
                yield return Sec(0.5f);
            }
            bool done = false, ok = false;
            string msg = null;
            bool sent = InscriptionCost.RequestInscribe(p, item, rune, (o, m) => { done = true; ok = o; msg = m; }, out string why);
            if (sent) yield return WaitFor(() => done, 10f);
            InventoryGui.instance.Hide();
            cs.m_useDistance = useDistance;
            p.m_noPlacementCost = noCost;
            jOk = sent && done && ok && ItemRunes.GetInscription(item)?.Id == runeId;
            Check(jOk, label, sent ? $"server verdict {(done ? (ok ? "approved" : "refused") : "none in 10 s")}: {Localize(msg)}; ItemRunes.GetInscription = {ItemRunes.GetInscription(item)?.Id ?? "none"}"
                                   : "not sent: " + Localize(why) +
                                     $" [station level {cs.GetLevel()}, extensions {cs.m_attachedExtensions?.Count ?? -1}, current {(p.GetCurrentCraftingStation() == cs ? "this" : p.GetCurrentCraftingStation() == null ? "none" : "another")}, {Vector3.Distance(p.transform.position, cs.transform.position):0.0} m]");
            yield return Sec(0.3f);
        }

        /// <summary>One melee swing through the attack button; retries (up to 4) only when a swing does not reach the dummy.</summary>
        IEnumerator JSwing(Skills.SkillType skill, string burstShot)
        {
            Player p = Player.m_localPlayer;
            jLanded = false;
            for (int attempt = 0; attempt < 4 && !jLanded; attempt++)
            {
                yield return WaitFor(() => !p.InAttack(), 4f);
                yield return Sec(0.2f);
                JStand();
                JPlaceDummy(attempt < 2 ? JMeleeDistance : 1.2f);
                p.AddStamina(p.GetMaxStamina());
                yield return null;
                Face(jDir);
                int mark = jHits.Count, bmark = jBursts.Count;
                jPress = 1;
                yield return WaitFor(() => jHits.Skip(mark).Any(h => h.Target == jTarget && h.Skill == skill), 3f);
                jPress = 0;
                if (waitOk)
                {
                    jLanded = true;
                    if (burstShot != null && jBursts.Count > bmark) yield return Shot(burstShot, jTarget.GetCenterPoint());
                }
                else Log($"phase J: swing {attempt + 1} did not hit the dummy (in attack {p.InAttack()}, dummy {Vector3.Distance(p.transform.position, jTarget.transform.position):0.00} m away)");
            }
            yield return WaitFor(() => !p.InAttack(), 4f);
            yield return Sec(0.25f);
        }

        /// <summary>One arrow: hold the attack button until the bow is fully drawn, aiming at the dummy, then let go.</summary>
        IEnumerator JShoot(string burstShot)
        {
            Player p = Player.m_localPlayer;
            jLanded = false;
            for (int attempt = 0; attempt < 4 && !jLanded; attempt++)
            {
                yield return WaitFor(() => !p.InAttack(), 4f);
                yield return Sec(0.3f);
                JStand();
                JPlaceDummy(JBowDistance);
                p.AddStamina(p.GetMaxStamina());
                yield return null;
                int mark = jHits.Count, bmark = jBursts.Count, pmark = jProjectiles.Count;
                jHoldAttack = true;
                float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < 4f && !(Time.realtimeSinceStartup - t0 > 0.3f && p.GetAttackDrawPercentage() >= 1f))
                {
                    JAimBow();
                    yield return null;
                }
                float draw = p.GetAttackDrawPercentage();
                JAimBow();
                jHoldAttack = false;
                yield return WaitFor(() => jHits.Skip(mark).Any(h => h.Target == jTarget && h.Skill == Skills.SkillType.Bows), 3f);
                if (waitOk)
                {
                    jLanded = true;
                    if (burstShot != null && jBursts.Count > bmark) yield return Shot(burstShot, jTarget.GetCenterPoint());
                }
                else Log($"phase J: arrow {attempt + 1} did not hit the dummy (draw {draw:0.00}, in attack {p.InAttack()}, ammo {p.GetAmmoItem()?.m_shared?.m_name ?? "none"}); " +
                         $"projectile hits: {string.Join(" / ", jProjectiles.Skip(pmark).DefaultIfEmpty("none"))}");
            }
            yield return WaitFor(() => !p.InAttack(), 4f);
            yield return Sec(0.25f);
        }

        /// <summary>A combat spot 5-7 m from the origin whose 8 m line of fire is clear of solids and roughly level, away from
        /// the station (phase W may have to test at the spawn, among the sacrificial stones).</summary>
        static void JFindSpot()
        {
            int solid = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "vehicle");
            Vector3 station = Origin + Fwd * 4f;
            // Scenery the camera could end up inside: the sacrificial stones' upper parts have no collider the casts see.
            var scenery = UnityEngine.Object.FindObjectsOfType<MeshRenderer>()
                .Where(m => m.enabled && m.bounds.size.magnitude < 30f && m.GetComponentInParent<Heightmap>() == null && m.GetComponentInParent<Character>() == null)
                .Select(m => m.bounds).ToList();
            foreach (float r in new[] { 14f, 18f, 24f, 10f, 7f, 5f })
                for (int k = 0; k < 16; k++)
                {
                    Vector3 d = Quaternion.AngleAxis(180f + k * 22.5f, Vector3.up) * Fwd;   // start behind, away from the station
                    Vector3 spot = OnGround(Origin + d * r);
                    if (Vector3.Distance(spot, station) < 5f || Vector3.Distance(spot + d * 6f, station) < 5f) continue;
                    float h0 = spot.y;
                    bool level = new[] { 1.5f, 3f, 4.5f, 6f, 7.5f }.All(t => Mathf.Abs(Ground(spot + d * t) - h0) < 1.0f);
                    bool clear = Physics.OverlapSphere(spot + Vector3.up * 1f, 0.8f, solid, QueryTriggerInteraction.Ignore).Length == 0
                                 && !Physics.SphereCast(spot + Vector3.up * 1f, 0.6f, d, out _, 8.5f, solid, QueryTriggerInteraction.Ignore)
                                 && !Physics.SphereCast(spot + Vector3.up * 1.6f, 0.4f, d, out _, 8.5f, solid, QueryTriggerInteraction.Ignore)
                                 && !Physics.SphereCast(spot + Vector3.up * 1.8f, 0.6f, -d, out _, 5f, solid, QueryTriggerInteraction.Ignore);   // the camera's side
                    var cam = new Bounds(spot - d * 3.5f + Vector3.up * 2.2f, new Vector3(3f, 3f, 3f));
                    var line = new Bounds(spot + d * 4f + Vector3.up * 1.5f, new Vector3(2f, 2.5f, 2f));
                    clear = clear && !scenery.Any(bb => bb.Intersects(cam) || bb.Intersects(line));
                    if (level && clear)
                    {
                        jSpot = spot;
                        jDir = d;
                        Result("INFO", "combat spot", $"{V(spot)}, {r} m from the origin, facing {V(d)}; line of fire clear and level for 8 m, no scenery where the camera sits");
                        return;
                    }
                }
            jDir = -Right;
            jSpot = OnGround(Origin - Right * 5f);
            Result("WARN", "combat spot", $"no clear level 8 m line within 24 m of the origin; using {V(jSpot)} (arrows may hit scenery)");
        }

        static void JAimBow()
        {
            Player p = Player.m_localPlayer;
            if (jTarget != null) Face(jTarget.GetCenterPoint() - (p.transform.position + Vector3.up * 1.5f));
        }

        static bool? jBlockResult;
        static string jBlockNote;

        /// <summary>One enemy hit on the blocking player. mode: block, parry, stamina (guard broken: no stamina), stagger
        /// (guard broken: the blocked remainder staggers).</summary>
        IEnumerator JBlock(string mode)
        {
            Player p = Player.m_localPlayer;
            jBlockResult = null;
            yield return WaitFor(() => !p.IsStaggering() && !p.InAttack(), 6f);
            if (p.GetStaggerPercentage() > 0.3f) yield return WaitFor(() => p.GetStaggerPercentage() < 0.3f, 6f);
            JStand();
            JPlaceDummy(JMeleeDistance);
            p.AddStamina(p.GetMaxStamina());
            if (mode == "parry")
            {
                jHoldBlock = false;
                yield return Sec(0.4f);
                jHoldBlock = true;
                yield return WaitFor(() => p.IsBlocking() && p.m_blockTimer >= 0f && p.m_blockTimer < 0.1f, 2f);
            }
            else
            {
                jHoldBlock = true;
                yield return WaitFor(() => p.IsBlocking() && p.m_blockTimer > 0.3f, 3f);
            }
            bool ready = waitOk;
            float timer = p.m_blockTimer;
            if (mode == "stamina") p.m_stamina = 0f;
            var hit = new HitData();
            hit.m_damage.m_slash = mode == "stagger" ? 400f : 10f;
            hit.m_point = p.GetCenterPoint();
            Vector3 d = p.transform.position - jTarget.transform.position;
            d.y = 0f;
            hit.m_dir = d.normalized;
            hit.m_blockable = true;
            hit.m_dodgeable = true;
            hit.m_pushForce = 0f;
            hit.m_hitType = HitData.HitType.EnemyHit;
            hit.SetAttacker(jTarget);
            int bm = jBlocks.Count;
            bool haveStamina = p.HaveStamina();
            p.Damage(hit);
            // Character.AddStaggerDamage leaves the meter AT the threshold when it staggers; IsStaggering reads the animator, a frame or more later.
            float meter = p.GetStaggerPercentage();
            jBlockResult = jBlocks.Count > bm ? jBlocks[bm] : (bool?)null;
            bool staggered = meter >= 0.999f;
            if (mode == "stagger")
            {
                yield return WaitFor(() => p.IsStaggering(), 0.6f);
                staggered = staggered && waitOk;
            }
            jBlockNote = $"blocking {ready} (timer {timer:0.00} s), stamina {(haveStamina ? "yes" : "EMPTY")}, BlockAttack returned {(jBlockResult.HasValue ? jBlockResult.Value.ToString() : "NOT CALLED")}, " +
                         $"stagger meter {meter:0.00} after the hit, staggered {staggered}";
            if (mode == "stamina") p.AddStamina(p.GetMaxStamina());
            if (mode == "stagger") p.Heal(p.GetMaxHealth(), false);
            yield return Sec(0.3f);
        }

        // Per-burst capture marks, set just before the hit that should burst.
        static int mBurst, mHit, mRpc, mCast, mDeliv, mXp, mLog;
        static void JMark() { mBurst = jBursts.Count; mHit = jHits.Count; mRpc = jRpc.Count; mCast = jCasts.Count; mDeliv = jDelivered.Count; mXp = jXp.Count; lock (jLogLines) mLog = jLogLines.Count; }

        static float jLastSent;   // the last checked burst's lightning, as sent (Thurisaz)
        static float jLastPower;  // the last checked burst's BurstContext.ItemPower

        /// <summary>What a burst must do beyond resetting the charge: the burst ran once for this rune and item, its power
        /// matches DESIGN, the rune effect was broadcast through RunicRpc and delivered here, the aett XP was reported, the
        /// debug log line was written, and the rune's own effect landed on the dummy.</summary>
        IEnumerator JBurstEffects(string tag, string runeId, ItemDrop.ItemData item, RunicClass worn, bool fromBlock)
        {
            Player p = Player.m_localPlayer;
            RuneDef rune = RuneCatalog.Get(runeId);
            yield return WaitFor(() => jDelivered.Skip(mDeliv).Any(s => s.EndsWith(":" + runeId)), 2f);   // the local queue pumps next frame

            var bursts = jBursts.Skip(mBurst).Where(b => b.Rune == runeId).ToList();
            JBurst b0 = bursts.FirstOrDefault();
            float expPower = JExpectedPower(item, worn);
            float factor = AettSkills.Factor(p, rune.Aett);
            bool ctxOk = bursts.Count == 1 && b0.Target == jTarget && b0.FromBlock == fromBlock && Mathf.Abs(b0.Power - expPower) <= 0.01f * Mathf.Max(1f, expPower)
                         && Mathf.Abs(b0.SkillFactor - factor) < 0.001f;
            Check(ctxOk, $"{tag}: burst context",
                b0 == null ? $"no {runeId}.Burst call" :
                $"{bursts.Count} {runeId}.Burst call(s), item '{Localize(b0.Item)}', ItemPower {b0.Power:0.##} (expected {expPower:0.##}, class {worn}), skill factor {b0.SkillFactor:0.##} (mirror {factor:0.##}), " +
                $"from block {b0.FromBlock}, target {(b0.Target == jTarget ? "the dummy" : b0.Target != null ? b0.Target.name : "none")}");
            jLastPower = b0?.Power ?? 0f;

            var casts = jCasts.Skip(mCast).ToList();
            bool fx = casts.Any(c => c.Name == "Runic_RuneFx" && c.Kind == (int)RuneFxKind.Burst && c.Rune == runeId);
            bool delivered = jDelivered.Skip(mDeliv).Any(s => s == (int)RuneFxKind.Burst + ":" + runeId);
            Check(fx && delivered, $"{tag}: burst effect broadcast",
                $"RunicRpc.Broadcast Runic_RuneFx Burst {runeId}: {fx}; delivered back through the broadcast handler (what every peer runs): {delivered}; " +
                $"all broadcasts: {string.Join(", ", casts.Select(c => c.Name + (c.Rune != null ? "/" + c.Kind + "/" + c.Rune : "")).DefaultIfEmpty("none"))}");

            float xpWant = InscriptionsFeature.BurstSkillXp.Value;
            var xps = jXp.Skip(mXp).ToList();
            Check(xps.Count(x => x.Key == rune.Aett && Mathf.Abs(x.Value - xpWant) < 1e-4f) == 1, $"{tag}: burst XP report",
                $"RunicAuthority.ReportXp calls: {string.Join(", ", xps.Select(x => $"{x.Key} {x.Value:0.###}").DefaultIfEmpty("none"))} (expected one {rune.Aett} {xpWant:0.###}; the server batches and caps it)");

            List<string> logs;
            lock (jLogLines) logs = jLogLines.Skip(mLog).ToList();
            Check(logs.Any(l => l.Contains(runeId + " burst from")), $"{tag}: burst log line", logs.Count > 0 ? Short(logs[0]) : "no 'burst from' line (Debug Logging is on for this phase)");

            if (runeId == "Thurisaz")
            {
                float share = JThurisazShare();
                float want = expPower * share * (1f + Mathf.Clamp01(factor));
                var sent = jHits.Skip(mHit).Where(h => h.Aett && h.Skill == AettSkills.For(Aett.Freyr) && h.Target == jTarget).ToList();
                // Vanilla serializes HitData.m_skill as a short (HitData.Serialize), so RPC_Damage sees the aett skill truncated.
                var wire = (Skills.SkillType)(short)AettSkills.For(Aett.Freyr);
                var landed = jRpc.Skip(mRpc).Where(r => r.Skill == wire).ToList();
                float s = sent.Sum(h => h.Sent), drop = landed.Sum(r => r.Before - r.After);
                jLastSent = s;
                Check(sent.Count == 1 && Mathf.Abs(s - want) <= 0.01f * Mathf.Max(1f, want) && landed.Count == 1 && drop > 0f, $"{tag}: lightning hit on the target",
                    $"{sent.Count} burst hit(s) sent, {s:0.##} lightning (expected ItemPower {expPower:0.##} x share {share} x (1 + skill {factor:0.##}) = {want:0.##}); " +
                    $"dummy HP {(landed.Count > 0 ? $"{landed[0].Before:0.#} -> {landed[0].After:0.#} (-{drop:0.##})" : "no RPC_Damage seen")}");
            }
            else if (runeId == "Tiwaz" || runeId == "Isa")
            {
                string se = runeId == "Tiwaz" ? Tiwaz.BurstMarkName : IsaSpell.SlowName;
                int hash = SpellEffects.Hash(se);
                yield return WaitFor(() => jTarget != null && jTarget.GetSEMan().HaveStatusEffect(hash), 2f);
                StatusEffect st = jTarget != null ? jTarget.GetSEMan().GetStatusEffect(hash) : null;
                bool noDamage = !jHits.Skip(mHit).Any(h => h.Aett && h.Target == jTarget);
                Check(waitOk && st != null && noDamage, $"{tag}: {se} on the target",
                    st == null ? $"{se} not on the dummy within 2 s; its effects: {string.Join(", ", jTarget.GetSEMan().GetStatusEffects().Select(x => x.name).DefaultIfEmpty("none"))}"
                               : $"{se} on the dummy: ttl {st.m_ttl:0.#} s, remaining {st.GetRemaningTime():0.#} s; no damage hit from the burst {noDamage}");
            }
        }

        /// <summary>needed+1 hits with one weapon: the charge after each (1..needed-1), the burst on hit 'needed' with the
        /// charge back at 0, and hit needed+1 at 1 again.</summary>
        IEnumerator JMeleeCycle(string tag, ItemDrop.ItemData weapon, string runeId, int needed, RunicClass worn, string burstShot, int hudShotAt, bool bow)
        {
            JResetCharge();
            yield return Sec(0.2f);
            var seq = new List<string>();
            int expect = 0;
            for (int n = 1; n <= needed + 1; n++)
            {
                int bm = jBursts.Count;
                bool burstExpected = expect + 1 >= needed;
                if (burstExpected) JMark();
                if (bow) yield return JShoot(burstExpected ? burstShot : null);
                else yield return JSwing(weapon.m_shared.m_skillType, burstExpected ? burstShot : null);
                if (!jLanded) { Result("FAIL", $"{tag}: hit {n}", (bow ? "4 arrows" : "4 swings") + ", none hit the dummy"); yield break; }
                expect = burstExpected ? 0 : expect + 1;
                int charge = JCharge();
                int bursts = jBursts.Skip(bm).Count(b => b.Rune == runeId);
                seq.Add($"{n}:{charge}{(bursts > 0 ? "*" : "")}");
                Check(charge == expect && bursts == (burstExpected ? 1 : 0), $"{tag}: hit {n}{(burstExpected ? " fires the burst" : "")}",
                    $"charge {charge} (expected {expect}), {runeId} bursts {bursts} (expected {(burstExpected ? 1 : 0)}); {needed} hits needed");
                if (burstExpected) yield return JBurstEffects(tag, runeId, weapon, worn, false);
                if (n == hudShotAt) { Face(jDir); yield return Shot("J-hud-charge-" + charge + "of" + needed, null, keepHud: true); }
            }
            Result("INFO", $"{tag}: charge per hit", string.Join(" ", seq) + "  (hit:charge, * = burst)");
        }

        // ------------------------------------------------------------------------------------------ the phase

        IEnumerator PhaseJ()
        {
            Player p = Player.m_localPlayer;
            JInstall();
            bool debugWas = RunicConfig.DebugLogging.Value;
            RunicConfig.DebugLogging.Value = true;   // RunicCharge writes its "<rune> burst from '<item>'" line through LogDebug
            jWatch = true;
            var given = new List<ItemDrop.ItemData>();
            ResetPlayer();
            if (p.m_rightItem != null) p.UnequipItem(p.m_rightItem, false);
            if (p.m_leftItem != null) p.UnequipItem(p.m_leftItem, false);
            Check(ClassBonuses.Worn(p) == RunicClass.None, "no class set worn at the start", $"Worn = {ClassBonuses.Worn(p)}");
            int baseHits = RunicConfig.ChargeHitsToBurst.Value;
            int parryHits = Mathf.Max(1, InscriptionsFeature.ParryChargeHits.Value);
            var crossbow = ObjectDB.instance.GetItemPrefab("CrossbowArbalest")?.GetComponent<ItemDrop>()?.m_itemData?.m_shared;
            Result("INFO", "config", $"Charge Hits To Burst {baseHits} (DESIGN: 5), Charge Per Parry {parryHits}, Burst Skill XP {InscriptionsFeature.BurstSkillXp.Value}; " +
                                     $"Thurisaz burst share {JThurisazShare()}; skill factors Freyr {AettSkills.Factor(p, Aett.Freyr):0.##} Heimdall {AettSkills.Factor(p, Aett.Heimdall):0.##} Tyr {AettSkills.Factor(p, Aett.Tyr):0.##}; " +
                                     $"CrossbowArbalest item type {crossbow?.m_itemType} (bolts count only for ItemType.Bow)");

            // ---- the items: phase E's Thurisaz sword, plus a Tiwaz mace, a Thurisaz shield and an Isa bow, inscribed through
            //      the real request (RunicAuthority.RequestInscribe on the server).
            ItemDrop.ItemData sword = JFind("SwordIron", "Thurisaz");
            if (sword == null)
            {
                sword = Give("SwordIron", 1);
                given.Add(sword);
                yield return JInscribe(sword, "Thurisaz");
            }
            else Result("INFO", "sword", "phase E's Thurisaz SwordIron, from the inventory");
            ItemDrop.ItemData mace = Give("MaceIron", 1); given.Add(mace);
            yield return JInscribe(mace, "Tiwaz");
            bool maceOk = jOk;
            ItemDrop.ItemData shield = Give("ShieldBanded", 1); given.Add(shield);
            yield return JInscribe(shield, "Thurisaz");
            bool shieldOk = jOk;
            ItemDrop.ItemData bow = Give("BowFineWood", 1); given.Add(bow);
            yield return JInscribe(bow, "Isa");
            bool bowOk = jOk;
            given.Add(Give("ArrowWood", 40));

            // ---- the combat spot: 5 m to the left of the origin, facing away from the station; nothing else alive nearby.
            JFindSpot();
            int removed = 0;
            foreach (Character c in Character.GetAllCharacters().ToList())
                if (!(c is Player) && Vector3.Distance(c.transform.position, jSpot) < 15f) { Remove(c.gameObject); removed++; }
            JStand();
            yield return Sec(0.5f);
            GameObject go = Spawn(JDummyPrefab, OnGround(jSpot + jDir * JMeleeDistance) + Vector3.up * 0.1f, Quaternion.LookRotation(-jDir));
            jTarget = go != null ? go.GetComponent<Character>() : null;
            if (jTarget == null) { Result("FAIL", "spawn the dummy", JDummyPrefab + " could not be spawned"); yield return JCleanup(given, debugWas); yield break; }
            foreach (BaseAI ai in go.GetComponents<BaseAI>()) ai.enabled = false;   // out of BaseAI.Instances: it never moves or attacks on its own
            yield return Sec(1f);
            jTarget.SetMaxHealth(JDummyHp);
            jTarget.SetHealth(JDummyHp);
            yield return Sec(0.3f);
            Check(jTarget.GetMaxHealth() >= JDummyHp * 0.99f && BaseAI.IsEnemy(p, jTarget) && !jTarget.IsTamed(), "dummy target",
                $"{JDummyPrefab}, AI off, HP {jTarget.GetHealth():0}/{jTarget.GetMaxHealth():0}, BaseAI.IsEnemy(player, dummy) {BaseAI.IsEnemy(p, jTarget)}, tamed {jTarget.IsTamed()}; " +
                $"{removed} other creature(s) removed within 15 m; inventory {p.GetInventory().GetTotalWeight():0}/{p.GetMaxCarryWeight():0} kg");

            // ---- 1. Thurisaz sword: charge 1..4, burst on 5, back to 0, 6 -> 1.
            p.EquipItem(sword, false);
            yield return Sec(0.8f);
            yield return JMeleeCycle("sword Thurisaz", sword, "Thurisaz", baseHits, RunicClass.None, "J-burst-Thurisaz-sword", 3, false);
            float swordSent = jLastSent, swordPower = jLastPower;

            // ---- 2. Tiwaz mace: a status burst (Tyr's aett).
            if (maceOk)
            {
                p.EquipItem(mace, false);
                yield return Sec(0.8f);
                yield return JMeleeCycle("mace Tiwaz", mace, "Tiwaz", baseHits, RunicClass.None, "J-burst-Tiwaz-mace", 0, false);
            }
            else Result("SKIP", "mace Tiwaz", "NOT ASSESSED: the mace was not inscribed");

            // ---- 3. SpellSword set: one hit fewer (4), bursts x1.25.
            p.EquipItem(sword, false);
            var ss = ArmorSlots.Select(s => Give(RunicIds.Armor(RunicClass.SpellSword, 1, s), 1)).ToList();
            if (ss.Any(x => x == null)) Result("FAIL", "SpellSword set", "could not give all three pieces");
            else
            {
                foreach (var x in ss) p.EquipItem(x, false);
                yield return Sec(0.8f);
                int needed = RunicCharge.HitsNeeded(p);
                Check(ClassBonuses.Worn(p) == RunicClass.SpellSword && needed == baseHits - 1, "SpellSword set: hits needed",
                    $"Worn {ClassBonuses.Worn(p)}, RunicCharge.HitsNeeded {needed} (expected {baseHits - 1}), player ZDO packed needed {InscriptionSync.Needed(PlayerZdo.GetInt(InscriptionSync.Inscribed2Hash))}");
                yield return JMeleeCycle("SpellSword sword Thurisaz", sword, "Thurisaz", baseHits - 1, RunicClass.SpellSword, "J-burst-Thurisaz-spellsword", 0, false);
                float ratio = swordSent > 0f ? jLastSent / swordSent : 0f;
                Check(Mathf.Abs(ratio - 1.25f) < 0.01f && Mathf.Abs(jLastPower / Mathf.Max(0.001f, swordPower) - 1.25f) < 0.01f, "SpellSword set: burst x1.25",
                    $"lightning {jLastSent:0.##} with the set vs {swordSent:0.##} without = x{ratio:0.###}; ItemPower {jLastPower:0.##} vs {swordPower:0.##}");
                foreach (var x in ss) { p.UnequipItem(x, false); p.GetInventory().RemoveItem(x); }
                yield return Sec(0.8f);
                Check(ClassBonuses.Worn(p) == RunicClass.None && RunicCharge.HitsNeeded(p) == baseHits, "SpellSword set removed", $"Worn {ClassBonuses.Worn(p)}, hits needed {RunicCharge.HitsNeeded(p)}");
            }

            // ---- 4. Thurisaz shield: blocks and parries charge it; guard breaks do not.
            if (shieldOk)
            {
                p.EquipItem(sword, false);
                p.EquipItem(shield, false);
                yield return Sec(0.8f);
                Result("INFO", "shield", $"ShieldBanded: base block power {shield.GetBaseBlockPower():0.#}, parry bonus x{shield.m_shared.m_timedBlockBonus} " +
                                         $"(a parry needs > 1), current blocker {(p.GetCurrentBlocker() == shield ? "the shield" : p.GetCurrentBlocker()?.m_shared?.m_name ?? "none")}");
                JResetCharge();
                var steps = new (string mode, int add, string what)[]
                {
                    ("block", 1, "block 1"), ("block", 1, "block 2"),
                    ("stamina", 0, "guard broken (no stamina) does not count"), ("stagger", 0, "guard broken (staggered) does not count"),
                    ("parry", parryHits, "parry"), ("block", 1, "block"), ("block", 1, "block"),
                };
                var seq = new List<string>();
                int expect = 0;
                float shieldSent = 0f, shieldPower = 0f;
                foreach (var (mode, add, what) in steps)
                {
                    bool burstExpected = add > 0 && expect + add >= baseHits;
                    int bm = jBursts.Count;
                    if (burstExpected) JMark();
                    yield return JBlock(mode);
                    if (burstExpected) yield return Shot("J-burst-Thurisaz-shield", jTarget.GetCenterPoint());
                    expect = burstExpected ? 0 : expect + add;
                    int charge = JCharge();
                    int bursts = jBursts.Skip(bm).Count(b => b.Rune == "Thurisaz");
                    seq.Add($"{mode}:{charge}{(bursts > 0 ? "*" : "")}");
                    bool modeOk = jBlockResult == true
                                  && (mode != "stamina" || jBlockNote.Contains("stamina EMPTY"))
                                  && (mode != "stagger" || jBlockNote.Contains("staggered True"))
                                  && (mode != "parry" || shield.m_shared.m_timedBlockBonus > 1f);
                    Check(modeOk && charge == expect && bursts == (burstExpected ? 1 : 0), $"shield Thurisaz: {what}{(burstExpected ? " fires the burst" : "")}",
                        $"charge {charge} (expected {expect}), bursts {bursts} (expected {(burstExpected ? 1 : 0)}); {jBlockNote}");
                    if (burstExpected)
                    {
                        yield return JBurstEffects("shield Thurisaz", "Thurisaz", shield, RunicClass.None, true);
                        shieldSent = jLastSent;
                        shieldPower = jLastPower;
                    }
                }
                jHoldBlock = false;
                Result("INFO", "shield Thurisaz: charge per block", string.Join(" ", seq) + "  (mode:charge, * = burst)");

                // Paladin set: shield bursts x1.4.
                var pal = ArmorSlots.Select(s => Give(RunicIds.Armor(RunicClass.Paladin, 1, s), 1)).ToList();
                if (pal.Any(x => x == null)) Result("FAIL", "Paladin set", "could not give all three pieces");
                else
                {
                    foreach (var x in pal) p.EquipItem(x, false);
                    yield return Sec(0.8f);
                    Check(ClassBonuses.Worn(p) == RunicClass.Paladin && RunicCharge.HitsNeeded(p) == baseHits, "Paladin set worn", $"Worn {ClassBonuses.Worn(p)}, hits needed {RunicCharge.HitsNeeded(p)}");
                    JResetCharge();
                    var pseq = new List<string>();
                    bool allOk = true;
                    for (int n = 1; n <= baseHits; n++)
                    {
                        bool last = n == baseHits;
                        int bm = jBursts.Count;
                        if (last) JMark();
                        yield return JBlock("block");
                        int charge = JCharge();
                        int bursts = jBursts.Skip(bm).Count(b => b.Rune == "Thurisaz");
                        pseq.Add($"{n}:{charge}{(bursts > 0 ? "*" : "")}");
                        allOk &= charge == (last ? 0 : n) && bursts == (last ? 1 : 0) && jBlockResult == true;
                        if (last) yield return JBurstEffects("Paladin shield Thurisaz", "Thurisaz", shield, RunicClass.Paladin, true);
                    }
                    jHoldBlock = false;
                    Check(allOk, "Paladin shield Thurisaz: 5 blocks, burst on 5", string.Join(" ", pseq));
                    float ratio = shieldSent > 0f ? jLastSent / shieldSent : 0f;
                    Check(Mathf.Abs(ratio - 1.4f) < 0.01f && Mathf.Abs(jLastPower / Mathf.Max(0.001f, shieldPower) - 1.4f) < 0.01f, "Paladin set: shield burst x1.4",
                        $"lightning {jLastSent:0.##} with the set vs {shieldSent:0.##} without = x{ratio:0.###}; ItemPower {jLastPower:0.##} vs {shieldPower:0.##}");
                    foreach (var x in pal) { p.UnequipItem(x, false); p.GetInventory().RemoveItem(x); }
                    yield return Sec(0.8f);
                }

                // One real enemy swing: the dummy's own Humanoid.StartAttack at the blocking player.
                JResetCharge();
                bool swung = false;
                for (int attempt = 0; attempt < 3 && !swung; attempt++)
                {
                    yield return WaitFor(() => !p.IsStaggering() && jTarget is Humanoid h && !h.InAttack(), 5f);
                    JStand();
                    JPlaceDummy(1.3f);
                    jHoldBlock = true;
                    yield return WaitFor(() => p.IsBlocking() && p.m_blockTimer > 0.3f, 3f);
                    int bm = jBlocks.Count;
                    var hum = jTarget as Humanoid;
                    if (hum != null)
                    {
                        hum.SetLookDir(-jDir);
                        // MonsterAI (switched off) equips its attack in SelectBestAttack; do the same with its own first weapon.
                        if (hum.GetCurrentWeapon() == null)
                        {
                            var w = hum.GetInventory().GetAllItems().FirstOrDefault(i => i.IsWeapon() && i.m_shared.m_aiAttackRange <= 3f)
                                    ?? hum.GetInventory().GetAllItems().FirstOrDefault(i => i.IsWeapon());
                            if (w != null) hum.EquipItem(w, false);
                        }
                    }
                    string why = hum == null ? "not a Humanoid" :
                        $"weapon {hum.GetCurrentWeapon()?.m_shared?.m_name ?? "none"}, in attack {hum.InAttack()}, dodge {hum.InDodge()}, can move {hum.CanMove()}, knocked back {hum.IsKnockedBack()}, " +
                        $"staggering {hum.IsStaggering()}, minor action {hum.InMinorAction()}";
                    bool started = hum != null && hum.StartAttack(p, false);
                    if (!started) Log("phase J: dummy StartAttack refused: " + why);
                    yield return WaitFor(() => jBlocks.Count > bm, 3f);
                    swung = waitOk;
                    if (!swung) Log($"phase J: the dummy's swing {attempt + 1} did not reach the shield (StartAttack {started})");
                }
                jHoldBlock = false;
                if (swung) Check(JCharge() == 1, "shield Thurisaz: a real enemy swing blocked counts", $"charge {JCharge()} (expected 1) after the {JDummyPrefab}'s own attack was blocked");
                else Result("WARN", "shield Thurisaz: a real enemy swing blocked counts", $"NOT ASSESSED: the {JDummyPrefab}'s own attack never reached the shield in 3 tries");
                p.UnequipItem(shield, false);
            }
            else Result("SKIP", "shield Thurisaz", "NOT ASSESSED: the shield was not inscribed");

            // ---- 5. Isa bow: arrows count (Heimdall's aett, a status burst).
            if (bowOk)
            {
                p.EquipItem(bow, false);
                yield return Sec(0.8f);
                yield return JMeleeCycle("bow Isa", bow, "Isa", baseHits, RunicClass.None, "J-burst-Isa-bow", 0, true);
            }
            else Result("SKIP", "bow Isa", "NOT ASSESSED: the bow was not inscribed");

            List<string> warns;
            lock (jWarnings) warns = jWarnings.ToList();
            Check(warns.Count == 0, "no Runic warnings during combat", warns.Count == 0 ? "none" : $"{warns.Count}: " + string.Join(" || ", warns.Take(3).Select(Short)));
            Result("INFO", "authority", "bursts run on the owner's client (RunicCharge); the server relays the rune effect (RunicRpc relay filter) and batches/caps the burst XP; nothing else is server-approved by design (DESIGN §7b)");
            yield return JCleanup(given, debugWas);
        }

        IEnumerator JCleanup(List<ItemDrop.ItemData> given, bool debugWas)
        {
            Player p = Player.m_localPlayer;
            jPress = 0;
            jHoldAttack = jHoldBlock = false;
            jWatch = false;
            RunicConfig.DebugLogging.Value = debugWas;
            if (p != null)
            {
                foreach (var it in given.Where(x => x != null))
                {
                    if (p.IsItemEquiped(it)) p.UnequipItem(it, false);
                    p.GetInventory().RemoveItem(it);
                }
                if (p.m_rightItem != null) p.UnequipItem(p.m_rightItem, false);
            }
            if (jTarget != null) Remove(jTarget.gameObject);
            jTarget = null;
            yield return Sec(0.5f);
            ResetPlayer();
        }
    }
}
