using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Quests;

namespace FikaFixes;

/// <summary>
/// The Tour's escape quest ("Escape from the Ground Zero", 6895bbb0e7dac53c7c08797b) carries no fail
/// conditions of its own and is not restartable, so a failed state would cross the Tour's first
/// objective out for good - yet the client evaluates fail states itself and reports them
/// (/client/quest/fail), which is what marked it failed after a restart; it does the same on the
/// account's own PvE character.
///
/// This refuses that report for this quest, whatever character is being played (the escape has been
/// played either way) and answers the request as if the quest simply could not fail - the behaviour the
/// build where the Tour ran end-to-end had (2.6.12).
/// </summary>
[Injectable]
public class EscapeQuestFailGuardPatch : AbstractPatch
{
	private static ISptLogger<SeasonalCharacterProfiles>? _logger;

	private static ProfileHelper? _profileHelper;

	public EscapeQuestFailGuardPatch(ISptLogger<SeasonalCharacterProfiles> logger, ProfileHelper profileHelper)
		: base((string)null)
	{
		_logger = logger;
		_profileHelper = profileHelper;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(QuestController), "FailStoryQuest", (Type[])null, (Type[])null);
	}

	[PatchPrefix]
	private static bool Prefix(MongoId sessionId, FailStoryQuestRequest request, ref FailStoryQuestResponse __result)
	{
		try
		{
			MongoId? questId = ((request == null) ? ((MongoId?)null) : new MongoId?(request.QuestId));
			if (!questId.HasValue || questId.GetValueOrDefault() != SeasonalCharacterProfiles.EscapeQuestId)
			{
				return true;
			}

			_logger?.Warning("[FikaFixes] The client reported the Tour's escape quest as failed - the report was " +
			                 "refused (it has no fail conditions and is not restartable; the escape has been played). " +
			                 "Session " + sessionId + ". Story state: " +
			                 SeasonalCharacterProfiles.DescribeStoryState(_profileHelper?.GetPmcProfile(sessionId)), (Exception)null);

			__result = new FailStoryQuestResponse
			{
				Quests = new List<Quest>(),
				QuestsStatus = new List<QuestStatus>()
			};

			return false;
		}
		catch
		{
			return true;
		}
	}
}
