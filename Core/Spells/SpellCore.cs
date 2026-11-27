using System;
using BepInEx.Configuration;

namespace Wub_Runic.Core.Spells
{
    /// <summary>
    /// Entry point of the shared spell kit (FEATURES.md "Spell kit"). Every aett feature calls <see cref="Init"/> from
    /// its own Init; the call is idempotent, so three callers are fine.
    ///
    /// It does three things, once:
    ///  - binds the kit's synced config (the receiver-side clamps for status effects carried by the by-hash RPC,
    ///    <see cref="ScaledStats"/>, <see cref="SpellStatus"/>). Bound at Init so ServerSync knows the entries before
    ///    the connect handshake;
    ///  - adds the kit's $tokens (tooltip lines);
    ///  - registers the tinted-effect broadcast with Core RunicRpc (<see cref="SpellFxNet"/>), which must happen in
    ///    Init, before any connection exists, on every machine (the server relays it).
    /// </summary>
    public static class SpellCore
    {
        public const string ConfigSection = "1 - Spells";

        private static bool _initialised;

        /// <summary>Default ceiling, in seconds, for a duration carried in itemLevel (tenths of a second).
        /// Copied from Tyr's clamp: TyrKit.Apply clamped tenths to 1..36000 (Features/AettTyr/TyrKit.cs:93).</summary>
        public const float DefaultMaxDuration = 3600f;

        /// <summary>Default ceiling for a magnitude carried in skillLevel. Copied from Tyr's clamp:
        /// SE_TyrStats.SetLevel clamped skillLevel to 0..5 (Features/AettTyr/TyrEffects.cs:69).</summary>
        public const float DefaultMaxMagnitude = 5f;

        internal static ConfigEntry<float> MaxStatusDuration;
        internal static ConfigEntry<float> MaxStatusMagnitude;

        /// <summary>Seconds: the longest duration any peer may put on a Runic status effect through the RPC, unless the
        /// effect sets its own <see cref="ScaledStats.MaxDuration"/>. Read at point of use (ServerSync timing trap).</summary>
        public static float MaxDuration => MaxStatusDuration != null ? MaxStatusDuration.Value : DefaultMaxDuration;

        /// <summary>The largest magnitude any peer may put on a Runic status effect through the RPC, unless the effect
        /// sets its own <see cref="ScaledStats.MaxMagnitude"/>.</summary>
        public static float MaxMagnitude => MaxStatusMagnitude != null ? MaxStatusMagnitude.Value : DefaultMaxMagnitude;

        public static void Init()
        {
            if (_initialised) return;
            _initialised = true;

            try
            {
                if (RunicConfig.File != null)
                {
                    MaxStatusDuration = RunicConfig.Synced(RunicConfig.File, ConfigSection, "Max Status Duration", DefaultMaxDuration,
                        new ConfigDescription("Longest duration, in seconds, a spell status effect may be given when another player " +
                                              "applies it to you or your creatures. Values off the network are clamped to this on the " +
                                              "receiving machine, so a modified client cannot apply an endless root or mark.",
                            new AcceptableValueRange<float>(1f, 3600f)));
                    MaxStatusMagnitude = RunicConfig.Synced(RunicConfig.File, ConfigSection, "Max Status Magnitude", DefaultMaxMagnitude,
                        new ConfigDescription("Largest strength multiplier a spell status effect may carry over the network (1 = the " +
                                              "effect's base numbers). Clamped on the receiving machine. Effects whose strength is an " +
                                              "amount (a heal in HP) set their own cap.",
                            new AcceptableValueRange<float>(0.1f, 100f)));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: spell kit config could not be bound; built-in limits are used. Reason: " + ex);
            }

            RunicWords.Add(ScaledStats.TokenTaken, "Damage taken");
            RunicWords.Add(ScaledStats.TokenReduction, "Damage reduction");
            RunicWords.Add(ScaledStats.TokenDealt, "Damage dealt");

            try
            {
                SpellFxNet.EnsureRegistered();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Runic: Feature Lost - spell effect broadcast. Tinted spell effects will only show for the caster. Reason: " + ex);
            }
        }
    }
}
