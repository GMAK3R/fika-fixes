using System;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using EFT;
using HarmonyLib;

namespace FikaFixes;

/// <summary>
/// Completes the Tour's first story step ("Escape from the Ground Zero") when the raid that carries
/// it ends - the way the build where the Tour ran end-to-end did it (2.14.6).
///
/// The step is carried by an instant story quest (<c>6895bbb0e7dac53c7c08797b</c>). The client
/// completes those itself once it fetches its quests again and sees the condition met, and this
/// build's client only does that at login and when the tasks screen is opened - not when a raid
/// ends - so the step lingered. Worse, the completion the client sends while playing
/// (<c>FinishQuestInventoryCommand</c> through the inventory queue) is acknowledged by the server
/// with no quest change at all, so it never lands either.
///
/// This hooks the client's own results screen (<c>SessionResultShowOperation.Execute</c>) and, when
/// the raid was on one of the maps that quest counts - Ground Zero (any version) or Interchange - asks
/// the game's own session to complete it: <c>IQuestSession.SendQuestComplete</c>, the exact call the
/// game makes for its own completions, which the server applies like any other. Nothing is done
/// behind the game's back.
/// </summary>
internal static class StoryStepAfterRaid
{
    private const string GroundZeroQuestId = "6895bbb0e7dac53c7c08797b";

    private static readonly string[] EscapeLocations = { "sandbox", "sandbox_high", "sandbox_start", "interchange" };

    private static ConfigEntry<bool> _enabled;
    private static bool _logged;

    public static void Install(Harmony harmony, ConfigEntry<bool> enabled)
    {
        _enabled = enabled;

        MethodInfo execute = AccessTools.GetDeclaredMethods(typeof(SessionResultShowOperation))
            .FirstOrDefault(m => m.Name == "Execute"
                                 && m.GetParameters().Length >= 8
                                 && m.GetParameters()[2].ParameterType == typeof(Profile)
                                 && m.GetParameters()[3].ParameterType == typeof(Profile));
        if (execute == null)
        {
            Plugin.Logger?.LogWarning("Story step after raid: SessionResultShowOperation.Execute was not found - " +
                                      "the step is skipped.");
            return;
        }

        Plugin.TryPatch(harmony, typeof(StoryStepAfterRaid), execute,
            "SessionResultShowOperation.Execute (story step after the raid)",
            prefix: nameof(Prefix));
    }

    private static void Prefix(IEftSession __0, RaidSettings raidSettings)
    {
        if (_enabled?.Value != true || __0 == null)
        {
            return;
        }

        try
        {
            string locationId = raidSettings?.LocationId?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(locationId) || !EscapeLocations.Contains(locationId))
            {
                return;
            }

            // The game's own completion call - the server applies it exactly like the game's.
            ((IQuestSession)__0).SendQuestComplete(GroundZeroQuestId);

            if (!_logged)
            {
                _logged = true;
                Plugin.Logger?.LogInfo("Story step after raid: coming out of '" + locationId + "' - the game was " +
                                       "asked to complete the 'Escape from the Ground Zero' story quest " +
                                       "(6895bbb0e7dac53c7c08797b), the same call it makes for its own completions.");
            }
            else if (Plugin.Verbose)
            {
                Plugin.Logger?.LogDebug("Story step after raid: asked for the Ground Zero step after '" +
                                        locationId + "'.");
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger?.LogWarning($"Story step after raid failed ({ex.Message}).");
        }
    }
}
