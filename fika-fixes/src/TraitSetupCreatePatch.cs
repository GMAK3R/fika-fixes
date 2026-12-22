using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;

namespace FikaFixes;

/// <summary>
/// Takes over the character-create request while the seasonal character's modifier pick is running (see
/// <see cref="TraitSetup"/>): the picked modifiers are written onto the character and the game is answered
/// as if the profile had been created. Every other create request is left to the game.
/// </summary>
[Injectable]
public class TraitSetupCreatePatch : AbstractPatch
{
    private static HttpResponseUtil? _http;
    private static SaveServer? _saveServer;
    private static ISptLogger<TraitSetupCreatePatch>? _logger;

    public TraitSetupCreatePatch(HttpResponseUtil http, SaveServer saveServer, ISptLogger<TraitSetupCreatePatch> logger)
        : base(null)
    {
        _http = http;
        _saveServer = saveServer;
        _logger = logger;
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(typeof(ProfileCallbacks), "CreateProfile");
    }

    [PatchPrefix]
    private static bool Prefix(string url, ProfileCreateRequestData info, MongoId sessionID, ref ValueTask<string> __result)
    {
        try
        {
            if (!TraitSetup.PendingCreate(sessionID))
            {
                return true;
            }

            var (body, applied, picked) = TraitSetup.CompleteCreateBody(sessionID, info, _http, _saveServer);
            __result = new ValueTask<string>(body);
            _logger?.Success($"[FikaFixes] Seasonal modifiers: the second character's modifier pick was applied - " +
                             $"it now carries {applied} modifier(s), {picked} of them picked.");
            return false;
        }
        catch (Exception ex)
        {
            _logger?.Warning("[FikaFixes] Seasonal modifiers: could not finish the modifier pick (" + ex.Message + ").", null);
            return true;
        }
    }
}
