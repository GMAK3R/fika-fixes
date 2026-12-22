using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalQuestGatePatch : AbstractPatch
{
	private static ISptLogger<SeasonalQuestAddPatch>? _logger;

	private static bool _logged;

	public SeasonalQuestGatePatch(ISptLogger<SeasonalQuestAddPatch> logger)
		: base((string)null)
	{
		_logger = logger;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(QuestController), "GetClientQuests", (Type[])null, (Type[])null);
	}

	[PatchPostfix]
	private static void Postfix(MongoId sessionId, ref List<Quest> __result)
	{
		//IL_000d: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			if (__result != null && __result.Count != 0 && !SeasonalCharacterProfiles.IsActiveSession(sessionId))
			{
				int num = __result.RemoveAll((Quest quest) =>
				{
					//IL_0006: Unknown result type (might be due to invalid IL or missing references)
					return SeasonalQuestAddPatch.QuestIds.Contains(quest.Id);
				});
				if (num > 0 && !_logged)
				{
					_logged = true;
					_logger?.Success("[FikaFixes] Seasonal quests: " + num + " task(s) kept off this character (they belong to the seasonal character).", (Exception)null);
				}
			}
		}
		catch
		{
		}
	}
}
