using System;
using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Launcher;

namespace FikaFixes;

/// <summary>
/// While the seasonal character's modifier pick is running the game re-runs the create flow, so it asks
/// whether the nickname is free - the character already exists, so its own nickname must pass (see
/// <see cref="TraitSetup"/>). Every other nickname check is left to the game.
/// </summary>
[Injectable]
public class TraitSetupNicknamePatch : AbstractPatch
{
    private static ISptLogger<TraitSetupNicknamePatch>? _logger;

    public TraitSetupNicknamePatch(ISptLogger<TraitSetupNicknamePatch> logger)
        : base(null)
    {
        _logger = logger;
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(typeof(ProfileController), "ValidateNickname");
    }

    [PatchPrefix]
    private static bool Prefix(ValidateNicknameRequestData request, MongoId sessionId, ref NicknameValidationResult __result)
    {
        try
        {
            return TraitSetup.NicknameAllowed(sessionId, request, ref __result);
        }
        catch (Exception ex)
        {
            _logger?.Warning("[FikaFixes] Seasonal modifiers: nickname check failed (" + ex.Message + ").", null);
            return true;
        }
    }
}
