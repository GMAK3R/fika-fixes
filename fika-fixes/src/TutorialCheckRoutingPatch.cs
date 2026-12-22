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
using SPTarkov.Server.Core.Utils;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class TutorialCheckRoutingPatch : AbstractPatch
{
	private static HttpResponseUtil? _http;

	private static ISptLogger<TutorialCheckRoutingPatch>? _logger;

	public TutorialCheckRoutingPatch(HttpResponseUtil http, ISptLogger<TutorialCheckRoutingPatch> logger)
		: base((string)null)
	{
		_http = http;
		_logger = logger;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(ProfileCallbacks), "GetTutorGameCheck", (Type[])null, (Type[])null);
	}

	[PatchPrefix]
	private static bool Prefix(string url, TutorGameCheckRequest info, MongoId sessionID, ref ValueTask<string> __result)
	{
		// IL_0001: Unknown result type (might be due to invalid IL or missing references)
		// Only route the tutorial check for the mod's own (second/seasonal) character - a normal
		// character gets SPT's own answer, so it no longer aborts after select.
		if (!SeasonalCharacterProfiles.IsActiveSession(sessionID))
		{
			return true;
		}
		try
		{
			__result = new ValueTask<string>(ProfileRouting.TutorialCheckBody(sessionID, info, _http));
			return false;
		}
		catch (Exception ex)
		{
			_logger?.Warning("[FikaFixes] Tutorial routing: could not answer the tutorial check (" + ex.Message + ").", (Exception)null);
			return true;
		}
	}
}
