using System;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.UI.Matchmaker;
using HarmonyLib;

namespace FikaFixes;

/// <summary>
/// The Tour (tutorial / story raid) guards - the two values the Tour's own setup reads and finds
/// null offline. Both are filled with the profile the game itself uses when the value is missing;
/// nothing else is changed, so a normal character is unaffected.
///
///  1. The Tour's matchmaker. Starting the Tour goes through <b>TarkovApplication.StartTutorial</b>,
///     which builds the raid's <b>MatchmakerOperation</b>, whose constructor calls
///     <c>MatchmakerPlayersController.CreateRaidPlayerInfo(mainProfile, profileOfPet)</c>. The pet
///     profile (`IProfileSession.ProfileOfPet`) is null offline - there is no pet - and that call
///     throws a NullReferenceException on it. The client then stops right there: it has already
///     asked for the tutorial check and the tutorial's profile, and the raid never starts.
///     Measured (client log, Logs/log_*): "NullReferenceException: Object reference not set to an
///     instance of an object." from MatchmakerPlayersController.CreateRaidPlayerInfo, called by
///     MatchmakerOperation..ctor <- TarkovApplication.get_MatchmakerOperation <-
///     TarkovApplication.StartTutorial <- ClientBackendSession.GetTutorialProfile.
///
///  2. The results screen after the Tour's raid. <c>SessionResultShowOperation.Execute</c> is handed
///     null profiles and throws, which is the black screen the Tour used to end on.
///
/// This is the port of the guard the older client (2.14.6, the build the Tour worked on) carried.
/// </summary>
internal static class TourGuardsFix
{
    private static bool _matchmakerLogged;
    private static bool _resultsLogged;

    public static void Install(Harmony harmony)
    {
        // 1. the Tour's matchmaker: the missing pet profile is what stops the Tour from starting.
        Plugin.TryPatch(harmony, typeof(TourGuardsFix),
            AccessTools.Method(typeof(MatchmakerPlayersController), "CreateRaidPlayerInfo"),
            "MatchmakerPlayersController.CreateRaidPlayerInfo (Tour guard)",
            prefix: nameof(MatchmakerPrefix));

        // 2. the Tour's results screen: it is handed null profiles and black-screens without this.
        MethodInfo execute = AccessTools.GetDeclaredMethods(typeof(SessionResultShowOperation))
            .FirstOrDefault(m => m.Name == "Execute"
                                 && m.GetParameters().Length >= 4
                                 && m.GetParameters()[2].ParameterType == typeof(Profile)
                                 && m.GetParameters()[3].ParameterType == typeof(Profile));
        if (execute == null)
        {
            Plugin.Logger?.LogWarning("Tour guard: SessionResultShowOperation.Execute was not found - the " +
                                      "results-screen guard is skipped.");
            return;
        }

        Plugin.TryPatch(harmony, typeof(TourGuardsFix), execute,
            "SessionResultShowOperation.Execute (Tour guard)",
            prefix: nameof(ResultsPrefix));
    }

    private static void MatchmakerPrefix(ref Profile mainProfile, ref Profile profileOfPet)
    {
        try
        {
            if (profileOfPet != null || mainProfile == null)
            {
                return;
            }

            profileOfPet = mainProfile;

            if (!_matchmakerLogged)
            {
                _matchmakerLogged = true;
                Plugin.Logger?.LogInfo("Tour guard: the pet profile is missing offline - the main profile was " +
                                       "passed to the Tour's matchmaker instead (its setup runs through cleanly).");
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger?.LogWarning($"Tour guard (matchmaker) failed ({ex.Message}).");
        }
    }

    private static void ResultsPrefix(IEftSession __0, ref Profile __2, ref Profile __3)
    {
        try
        {
            Profile sessionProfile = (__0 as IProfileSession)?.Profile;
            if (sessionProfile == null)
            {
                return;
            }

            bool filled = false;
            if (__2 == null)
            {
                __2 = sessionProfile;
                filled = true;
            }

            if (__3 == null)
            {
                __3 = sessionProfile;
                filled = true;
            }

            if (filled && !_resultsLogged)
            {
                _resultsLogged = true;
                Plugin.Logger?.LogInfo("Tour guard: the results screen was given a null profile - the session's " +
                                       "own profile was passed instead (it would otherwise throw and leave a " +
                                       "black screen).");
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger?.LogWarning($"Tour guard (results screen) failed ({ex.Message}).");
        }
    }
}
