using System;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace FikaFixes;

/// <summary>
/// FikaFixes client plugin - the character-selection side of the password system plus the PvE /
/// seasonal character flow it is used with.
///
///  1. Character password prompt: asks for a character's password on the character-selection
///     screen (the server is what refuses a locked card; this asks once per game session and
///     reports whether it was accepted), and blocks interaction with everything underneath the
///     prompt while it is open.
///  2. Character cards: every card carries its own mode's character, a pick carries it too, and
///     the dead PvP slot the server drops does not misalign the picker.
///  3. PvE raid flow: raids start through the game's local PvE matching, and the Tour (tutorial)
///     guards + first story step are kept working - the pieces the seasonal character relies on.
///
/// Bump the version here, in FikaFixes.Client.csproj and in the server's
/// src/FikaFixesMetadata.cs for every release.
/// </summary>
[BepInPlugin(Guid, "Fika.Fixes", "3.0.14")]
[BepInProcess("EscapeFromTarkov.exe")]
[BepInDependency("com.fika.core", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BasePlugin
{
    public const string Guid = "com.harmonyzt.fikafixes";

    internal static ManualLogSource Logger;
    internal static bool Verbose;

    private Harmony _harmony;

    public override void Load()
    {
        Logger = Log;

        // Full managed stack traces make an unexpected NullReferenceException (e.g. in the
        // character-selection / create flow) traceable in LogOutput.log.
        try
        {
            UnityEngine.Application.SetStackTraceLogType(UnityEngine.LogType.Error, UnityEngine.StackTraceLogType.Full);
            UnityEngine.Application.SetStackTraceLogType(UnityEngine.LogType.Assert, UnityEngine.StackTraceLogType.Full);
            UnityEngine.Application.SetStackTraceLogType(UnityEngine.LogType.Exception, UnityEngine.StackTraceLogType.Full);
            UnityEngine.Application.SetStackTraceLogType(UnityEngine.LogType.Warning, UnityEngine.StackTraceLogType.Full);
        }
        catch
        {
        }

        var enabled = Config.Bind("General", "Enable Fika Fixes", true,
            "Master switch for every client patch in this plugin. Off = nothing is patched.");
        Verbose = Config.Bind("General", "Log Every Single Check", false,
            "Write a line for every internal check (verbose). Useful when diagnosing a patch; leave off normally.")
            .Value;

        if (!enabled.Value)
        {
            Log.LogInfo("Disabled via config - no patches applied.");
            return;
        }

        _harmony = new Harmony(Guid);

        // ---- raids: always start through the local (PvE) matching path -------------------------------
        var forcePveMatchmaking = Config.Bind("Interface", "Force Local PvE Matching", true,
            "Start every raid through the local (PvE) matching path. Some raid flows ask the game to match " +
            "online instead, and offline there is no backend for that: the client ends with 'The game " +
            "servers are too busy or unavailable right now' and the raid never starts. Applies immediately " +
            "(F12).");
        LocalMatchmakingFix.Install(_harmony, forcePveMatchmaking);

        // ---- the Tour (tutorial/story): the two guards its setup needs --------------------------------
        TourGuardsFix.Install(_harmony);

        // ---- picker: stays correct while the payload has no 'regular' slot ----------------------------
        var fixProfilePicker = Config.Bind("Interface", "Pick Profile By Id", true,
            "Keep the character picker correct while the server drops the stock 'regular' (PvP) slot from " +
            "the character-selection payload: every card is given its own mode's character and a pick is " +
            "corrected on its way out if it carries the wrong one. Live in F12; applies the next time the " +
            "screen is opened.");
        ProfilePickerCurrentFix.Install(_harmony, fixProfilePicker);

        // the cards themselves: each one carries its own mode's character, and a pick carries it too
        CharacterSelectionCardFix.Install(_harmony, fixProfilePicker);

        // ---- character passwords on the character selection screen -----------------------------------
        var characterPasswordPrompt = Config.Bind("Interface", "Character Password Prompt", true,
            "Ask for a character's password on the character selection screen when the server has one set " +
            "for it (config/profile_passwords.json on the server). The SERVER is what refuses a locked " +
            "card - this asks for the password (once per game session) and reports whether it was right. " +
            "Applies the next time the selection screen is opened.");
        ProfilePasswordGate.Install(_harmony, characterPasswordPrompt);

        // ---- the Tour's first story step is completed as the raid ends -------------------------------
        var storyStepAfterRaid = Config.Bind("Interface", "Story Step After Raid", true,
            "Complete the Tour's first story step ('Escape from the Ground Zero') when you come out of a " +
            "Ground Zero or Interchange raid - the game's own completion call, applied by the server like " +
            "the game's. Live in F12.");
        StoryStepAfterRaid.Install(_harmony, storyStepAfterRaid);
    }

    /// <summary>
    /// Applies a patch pair, taking the handler methods from <paramref name="handlerType"/>.
    /// Missing targets are logged and skipped so a game/mod update can never break loading.
    /// </summary>
    internal static void TryPatch(Harmony harmony, Type handlerType, MethodInfo target, string label,
        string prefix = null, string postfix = null)
    {
        if (target == null)
        {
            Logger.LogWarning($"Could not find '{label}' - patch skipped (game/mod API changed?).");
            return;
        }

        try
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            var prefixMethod = prefix == null ? null : new HarmonyMethod(handlerType.GetMethod(prefix, flags));
            var postfixMethod = postfix == null ? null : new HarmonyMethod(handlerType.GetMethod(postfix, flags));

            harmony.Patch(target, prefix: prefixMethod, postfix: postfixMethod);
            Logger.LogInfo($"Patched {label}");
        }
        catch (Exception ex)
        {
            Logger.LogError($"Failed to patch '{label}': {ex}");
        }
    }

    private static void LogVerbose(string message)
    {
        if (Verbose)
        {
            Logger.LogDebug(message);
        }
    }
}
