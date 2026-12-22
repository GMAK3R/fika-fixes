using System;
using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.InRaid;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class TutorialEndRoutingPatch : AbstractPatch
{
	private static SaveServer? _saveServer;

	private static ISptLogger<TutorialEndRoutingPatch>? _logger;

	public TutorialEndRoutingPatch(SaveServer saveServer, ISptLogger<TutorialEndRoutingPatch> logger)
		: base((string)null)
	{
		_saveServer = saveServer;
		_logger = logger;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(LocationLifecycleService), "EndLocalRaidAsync", (Type[])null, (Type[])null);
	}

	[PatchPrefix]
	private static void Prefix(ref MongoId sessionId, EndLocalRaidRequestData request)
	{
		try
		{
			ProfileRouting.RouteTutorialEnd(ref sessionId, request);
		}
		catch (Exception ex)
		{
			_logger?.Warning("[FikaFixes] Tutorial routing: could not route the raid end (" + ex.Message + ").", (Exception)null);
		}
	}

	[PatchPostfix]
	private static void Postfix(MongoId sessionId, EndLocalRaidRequestData request)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			ProfileRouting.SaveTutorialProgress(sessionId, request, _saveServer);
		}
		catch (Exception ex)
		{
			_logger?.Warning("[FikaFixes] Tutorial routing: could not keep the tutorial progress (" + ex.Message + ").", (Exception)null);
		}
	}
}
