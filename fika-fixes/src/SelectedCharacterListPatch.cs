using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace FikaFixes;

/// <summary>
/// Serves the character list (/client/game/profile/list - the full profile the client's own screen,
/// hideout, skills and MODIFIERS panels read) as the character actually being played. The second
/// character is a separate save, so without this the client's full character data would read the
/// account's own (regular) profile - the one without the season's perks - and the second character's
/// SeasonalPerks would never reach the Modifiers panel. (2.14.6's SelectedCharacterListPatch, restored.)
/// </summary>
[Injectable]
public class SelectedCharacterListPatch : AbstractPatch
{
    private static ISptLogger<SelectedCharacterListPatch>? _logger;

    public SelectedCharacterListPatch(ISptLogger<SelectedCharacterListPatch> logger)
        : base((string)null)
    {
        _logger = logger;
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(typeof(ProfileHelper), "GetCompleteProfile", (System.Type[])null, (System.Type[])null);
    }

    [PatchPostfix]
    private static void Postfix(MongoId sessionId, List<PmcData> __result)
    {
        try
        {
            if (__result != null)
            {
                ProfileRouting.ReplaceProfiles(sessionId, __result);
            }
        }
        catch (Exception ex)
        {
            _logger?.Warning("[FikaFixes] Selected-character routing: could not route the character list (" + ex.Message + ").", null);
        }
    }
}
