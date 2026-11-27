using BepInEx.Configuration;
using ServerSync;

namespace Wub_Runic
{
    /// <summary>
    /// Server-synced gameplay numbers and local client preferences.
    ///
    /// TIMING TRAP (libs-Tools/IMPLEMENTATIONS/Runic.md §3): ServerSync delivers the server's values during
    /// the connect handshake, long after ObjectDB.Awake has run against the main-menu DB. Never cache a
    /// <c>.Value</c> in a static readonly field or static constructor; read it at the point of use, and
    /// re-apply config-derived item values on every registration pass.
    /// </summary>
    internal static class RunicConfig
    {
        // ModRequired: a vanilla client must not join. One vanilla client opening a chest rewrites its ZDO
        // without the modded items it cannot load, deleting them for everyone (Runic.md §4).
        internal static readonly ConfigSync Sync = new ConfigSync(Plugin.Guid)
        {
            DisplayName = Plugin.Name,
            CurrentVersion = RunicBuild.Version,
            MinimumRequiredVersion = RunicBuild.SyncFloor,
            ModRequired = true
        };

        // 0 - Server Sync
        internal static ConfigEntry<bool> LockConfiguration;

        // 1 - Spells (synced)
        internal static ConfigEntry<float> CooldownMultiplier;

        // 2 - Inscriptions (synced)
        internal static ConfigEntry<int> ChargeHitsToBurst;

        // 3 - Client (personal; never synced)
        internal static ConfigEntry<bool> DebugLogging;

        // 4 - Authority (synced; read on the SERVER, which owns progression - DESIGN.md §7b)
        internal static ConfigEntry<float> CastVoidWindow;
        internal static ConfigEntry<float> InscribeStationRange;
        internal static ConfigEntry<float> ReportedXpPerMinute;
        internal static ConfigEntry<int> TabletLearnsPerMinute;

        /// <summary>The plugin's config file, for features binding their own entries.</summary>
        internal static ConfigFile File;

        internal static void Init(ConfigFile config)
        {
            File = config;
            LockConfiguration = Synced(config, "0 - Server Sync", "Lock Configuration", true,
                "When on, the server's values override every client's. Only the server can change it.");
            Sync.AddLockingConfigEntry(LockConfiguration);

            CooldownMultiplier = Synced(config, "1 - Spells", "Cooldown Multiplier", 1f,
                new ConfigDescription("Scales every spell cooldown. 0.5 = half as long.",
                    new AcceptableValueRange<float>(0.1f, 5f)));

            ChargeHitsToBurst = Synced(config, "2 - Inscriptions", "Charge Hits To Burst", 5,
                new ConfigDescription("Hits with an inscribed item needed to fill Runic Charge and fire the rune's burst.",
                    new AcceptableValueRange<int>(1, 50)));

            DebugLogging = config.Bind("3 - Client", "Debug Logging", false,
                "Extra log lines for troubleshooting. Local only.");

            CastVoidWindow = Synced(config, "4 - Authority", "Cast Void Window", 5f,
                new ConfigDescription("Seconds after the server approves a cast during which the caster may void it (the spell found " +
                                      "no target) and get the cooldown back. Cast XP is granted only once this window has passed.",
                    new AcceptableValueRange<float>(1f, 15f)));
            InscribeStationRange = Synced(config, "4 - Authority", "Inscribe Station Range", 6f,
                new ConfigDescription("Metres from the player to a Runic station for the server to approve an inscription.",
                    new AcceptableValueRange<float>(2f, 20f)));
            ReportedXpPerMinute = Synced(config, "4 - Authority", "Reported XP Per Minute", 6f,
                new ConfigDescription("Most aett skill XP per aett per minute the server accepts from client reports " +
                                      "(inscription bursts, spell hits). Casting and learning XP are granted by the server and not capped by this.",
                    new AcceptableValueRange<float>(0f, 100f)));
            TabletLearnsPerMinute = Synced(config, "4 - Authority", "Tablet Learns Per Minute", 6,
                new ConfigDescription("Most tablet-learn requests per player per minute the server accepts (each one is logged).",
                    new AcceptableValueRange<int>(1, 60)));
        }

        /// <summary>Feature helper: a server-synced entry in the plugin's config file.</summary>
        internal static ConfigEntry<T> Synced<T>(string section, string key, T value, string description)
            => Synced(File, section, key, value, description);

        /// <summary>Feature helper: a local (never synced) entry, for keybinds and visuals.</summary>
        internal static ConfigEntry<T> Local<T>(string section, string key, T value, string description)
            => File.Bind(section, key, value, description);

        internal static void LogDebug(string message)
        {
            if (DebugLogging != null && DebugLogging.Value)
                Plugin.Log.LogInfo(message);
        }

        internal static ConfigEntry<T> Synced<T>(ConfigFile config, string section, string key, T value, string description)
            => Synced(config, section, key, value, new ConfigDescription(description));

        internal static ConfigEntry<T> Synced<T>(ConfigFile config, string section, string key, T value, ConfigDescription description)
        {
            ConfigEntry<T> entry = config.Bind(section, key, value,
                new ConfigDescription(description.Description + " [Synced with server]",
                    description.AcceptableValues, description.Tags));
            Sync.AddConfigEntry(entry).SynchronizedConfig = true;
            return entry;
        }
    }
}
