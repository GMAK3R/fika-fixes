using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Utils;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class TutorialProfileRoutingPatch : AbstractPatch
{
	private static ProfileController? _controller;

	private static HttpResponseUtil? _http;

	private static ISptLogger<TutorialProfileRoutingPatch>? _logger;

	public TutorialProfileRoutingPatch(ProfileController controller, HttpResponseUtil http, ISptLogger<TutorialProfileRoutingPatch> logger)
		: base((string)null)
	{
		_controller = controller;
		_http = http;
		_logger = logger;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(ProfileCallbacks), "GetTutorGameProfile", (Type[])null, (Type[])null);
	}

	[PatchPrefix]
	private static bool Prefix(string url, EmptyRequestData _, MongoId sessionID, ref ValueTask<string> __result)
	{
		//IL_0001: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			string body = ProfileRouting.TutorialProfileBody(sessionID, _controller, _http);
			if (string.IsNullOrEmpty(body))
			{
				_logger?.Warning("[FikaFixes] Tutorial routing: the second character has no tutorial kit to serve - SPT answers the tutorial profile instead.", (Exception)null);
				return true;
			}
			__result = new ValueTask<string>(body);
			return false;
		}
		catch (Exception ex)
		{
			_logger?.Warning("[FikaFixes] Tutorial routing: could not serve the tutorial kit (" + ex.Message + ").", (Exception)null);
			return true;
		}
	}
}
