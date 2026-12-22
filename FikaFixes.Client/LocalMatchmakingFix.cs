using System;
using BepInEx.Configuration;
using EFT;
using HarmonyLib;
using Il2CppSystem.Threading.Tasks;

namespace FikaFixes;

/// <summary>
/// Start every raid through the local (PvE) matching path.
///
/// Some raid flows ask the game to match ONLINE instead - starting a raid on the character from
/// Fika's "Host a raid" screen, for one - and offline there is no backend for that: the client ends with
/// "The game servers are too busy or unavailable right now" and the raid never starts. On top of that, a
/// raid that goes through the online path does not run the game's own local raid setup, so what the local
/// path places - the story items the Tour expects, the tapes among them - is missing in it.
///
/// With this on, <c>TarkovApplication.NetworkGameMatching</c> is redirected to the game's own local
/// matching (<c>TarkovApplication.LocalGameMatching</c>) with the raid marked as a local, offline PvE raid
/// (<c>RaidMode = ERaidMode.Local</c>, <c>IsPveOffline = true</c>) - the path the PvE slate and Fika's own
/// client-join flow use. Applies immediately in F12.
/// </summary>
internal static class LocalMatchmakingFix
{
    private static ConfigEntry<bool> _enabled;
    private static bool _logged;

    public static void Install(Harmony harmony, ConfigEntry<bool> enabled)
    {
        _enabled = enabled;

        Plugin.TryPatch(harmony, typeof(LocalMatchmakingFix),
            AccessTools.Method(typeof(TarkovApplication), "NetworkGameMatching"),
            "TarkovApplication.NetworkGameMatching (local PvE matching)",
            prefix: nameof(Prefix));
    }

    /// <summary>Sends the raid through the local matching path instead of the online one.</summary>
    private static bool Prefix(TarkovApplication __instance, ref Task __result)
    {
        if (_enabled?.Value != true || __instance == null)
        {
            return true;
        }

        try
        {
            var raidSettings = __instance._raidSettings;
            if (raidSettings == null)
            {
                return true;
            }

            // The Tour (tutorial) start must keep the game's own matching path - forcing it through the
            // local redirect is what made the client wait forever on the tutorial (it asked for the
            // tutorial profile and then never started the raid).
            try
            {
                string locationId = raidSettings.SelectedLocation?.Id ?? string.Empty;
                if (locationId.IndexOf("sandbox_start", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    // Mark the Tour as a local, offline PvE raid (the same flags the redirect sets) but let the
                    // game run its own matching for it - the tutorial needs both the PvE flags and the
                    // vanilla matching path.
                    raidSettings.RaidMode = ERaidMode.Local;
                    raidSettings.IsPveOffline = true;
                    Plugin.Logger?.LogInfo("Local PvE matching: the Tour (" + locationId + ") is marked as a local " +
                                           "offline PvE raid; the game's own matching path is kept for it.");
                    return true;
                }
            }
            catch
            {
            }

            raidSettings.RaidMode = ERaidMode.Local;
            raidSettings.IsPveOffline = true;
            __result = __instance.LocalGameMatching(raidSettings.TimeAndWeatherSettings, false);

            if (!_logged)
            {
                _logged = true;
                Plugin.Logger?.LogInfo("Local PvE matching: the online matching path was redirected to the local " +
                                       "(PvE) one - raids are set up locally again (story items included).");
            }
            else if (Plugin.Verbose)
            {
                Plugin.Logger?.LogDebug("Local PvE matching: redirected online matching to the local path.");
            }

            return false;
        }
        catch (Exception ex)
        {
            Plugin.Logger?.LogWarning("Local PvE matching: could not redirect the online matching (" + ex.Message +
                                      ") - using the game's own flow.");
            return true;
        }
    }
}
