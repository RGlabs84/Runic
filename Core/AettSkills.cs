using System;
using Wub_Runic.Core.Authority;

namespace Wub_Runic.Core
{
    /// <summary>
    /// The three aett skills' ids and read helpers. REGISTRATION (Skills.Awake SkillDef, IsSkillValid postfix,
    /// localization) belongs to the Casting feature, following WingsoftheValkyrie/FlyingSkill.cs; Casting calls
    /// <see cref="MarkRegistered"/> once its SkillDefs exist.
    ///
    /// SERVER AUTHORITY (DESIGN.md §7b): the server owns levels and XP. <see cref="Level"/>/<see cref="Factor"/> for
    /// the local player read the mirror the server pushes (also copied into the vanilla Skills entries for the skills
    /// dialog). XP is granted by the server: casts and learning automatically, minor client-observed XP through
    /// <see cref="RunicAuthority.ReportXp"/> (capped). Server-side reads: <see cref="RunicAuthority.ServerLevel"/>.
    /// </summary>
    public static class AettSkills
    {
        private static readonly Skills.SkillType[] Types = new Skills.SkillType[3];
        private static bool _computed;

        /// <summary>True once the aett SkillDefs are registered (Casting). Until then every raise is a no-op and every
        /// read returns 0: vanilla Skills.GetSkill on an unregistered type adds an entry with a null SkillDef, which
        /// makes Skills.Save throw and loses the character save.</summary>
        public static bool Registered { get; private set; }

        /// <summary>Casting calls this right after building its SkillDefs (in Init, before any Skills.Awake).</summary>
        public static void MarkRegistered() => Registered = true;

        /// <summary>Skill type for an aett: Math.Abs(stable hash of the skill key), as WotV does.
        /// Stable across sessions; never collides with vanilla's small enum values in practice.</summary>
        public static Skills.SkillType For(Aett aett)
        {
            if (!_computed)
            {
                for (int i = 0; i < 3; i++)
                    Types[i] = (Skills.SkillType)Math.Abs(("Runic_" + RunicIds.SkillKey[i]).GetStableHashCode());
                _computed = true;
            }
            return Types[(int)aett];
        }

        public static bool IsAettSkill(Skills.SkillType type)
        {
            return type == For(Aett.Freyr) || type == For(Aett.Heimdall) || type == For(Aett.Tyr);
        }

        /// <summary>The aett of an aett skill type (Freyr for anything else; check <see cref="IsAettSkill"/> first).</summary>
        public static Aett AettOf(Skills.SkillType type)
        {
            if (type == For(Aett.Heimdall)) return Aett.Heimdall;
            if (type == For(Aett.Tyr)) return Aett.Tyr;
            return Aett.Freyr;
        }

        /// <summary>0..1 skill factor (floor(level) / 100). The LOCAL player reads the server's mirror (falling back to the
        /// character file's copy until the first push). Other characters: 0 - their levels live on the server.</summary>
        public static float Factor(Character character, Aett aett)
        {
            if (!Registered || character == null) return 0f;
            if (character == Player.m_localPlayer)
            {
                if (RunicMirror.HasState) return Math.Max(0f, Math.Min(1f, (float)Math.Floor(RunicMirror.Level[(int)aett] + 0.001f) / 100f));
                return character.GetSkillFactor(For(aett));
            }
            return 0f;
        }

        /// <summary>Integer skill level 0..100 (used for the "skill gates the rune" rule).</summary>
        public static int Level(Character character, Aett aett)
        {
            return (int)(Factor(character, aett) * 100f + 0.001f);
        }

        /// <summary>Progress 0..1 toward the next level for the local player (vanilla's formula), for UI bars.</summary>
        public static float LevelProgress(Aett aett)
        {
            float level = RunicMirror.Level[(int)aett];
            if (level >= 100f) return 0f;
            float need = (float)Math.Pow(Math.Floor(level + 1f), 1.5) * 0.5f + 0.5f;
            return Math.Max(0f, Math.Min(1f, RunicMirror.Accum[(int)aett] / need));
        }

        /// <summary>LEGACY, now a request: the local player's amount is reported to the server as minor XP (capped per
        /// minute, see <see cref="RunicAuthority.ReportXp"/>). No-op for anyone else and before registration. Casting and
        /// learning XP are granted by the server - do not call this for them.</summary>
        public static void Raise(Character character, Aett aett, float amount)
        {
            if (!Registered || character == null || amount <= 0f || character != Player.m_localPlayer) return;
            RunicAuthority.ReportXp(aett, amount);
        }

        /// <summary>The aett skill level needed to slot a rune of this tier. Tier 1 = 0 (usable once learned);
        /// each tier after needs 10 more levels (T8 = 70). Tune in the balance pass.</summary>
        public static int RequiredLevel(int tier) => Math.Max(0, (tier - 1) * 10);

        public static bool CanUse(Player player, RuneDef rune)
        {
            return player != null && rune != null && Level(player, rune.Aett) >= RequiredLevel(rune.Tier);
        }

        /// <summary>Copies the mirrored levels into the local player's vanilla Skills entries (skills dialog, the
        /// character file). Writes the fields directly: no RaiseSkill, so no vanilla messages or side effects.</summary>
        internal static void ApplyMirrorToVanilla(Player player)
        {
            if (!Registered || player == null || !RunicMirror.HasState) return;
            Skills skills = player.GetSkills();
            if (skills == null) return;
            for (int i = 0; i < 3; i++)
            {
                Skills.SkillType type = For((Aett)i);
                if (skills.GetSkillDef(type) == null) continue;   // never create a null-def entry (see Registered)
                Skills.Skill skill = skills.GetSkill(type);
                if (skill == null) continue;
                skill.m_level = RunicMirror.Level[i];
                skill.m_accumulator = RunicMirror.Accum[i];
            }
        }
    }
}
