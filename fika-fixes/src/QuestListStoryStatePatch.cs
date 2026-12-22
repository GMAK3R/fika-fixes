using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Servers;

namespace FikaFixes;

/// <summary>
/// Runs every time the client is served its quest list - the moment the Tour is drawn - and keeps the
/// Tour's first step honest:
///
///   - a failed escape quest is set back to success (it has no fail conditions and is not restartable,
///     so a failed state would cross the Tour's first objective out for good; the client reports fail
///     states itself and does so on the account's own PvE character too),
///   - the first step is credited if it is not yet (see
///     <see cref="SeasonalCharacterProfiles.EnsureTourStepCounted"/>), so both the escape quest and the
///     Tour chapter's "Escape Ground Zero" objective read as done by the time the client draws them,
///   - the story state that was handed over is logged, once per change.
///
/// This is the hook the build where the Tour ran end-to-end used (2.6.12).
/// </summary>
[Injectable]
public class QuestListStoryStatePatch : AbstractPatch
{
	private static ProfileHelper? _profileHelper;

	private static SaveServer? _saveServer;

	private static ISptLogger<SeasonalCharacterProfiles>? _logger;

	private static readonly ConcurrentDictionary<MongoId, string> LastLogged = new ConcurrentDictionary<MongoId, string>();

	public QuestListStoryStatePatch(ProfileHelper profileHelper, SaveServer saveServer, ISptLogger<SeasonalCharacterProfiles> logger)
		: base((string)null)
	{
		_profileHelper = profileHelper;
		_saveServer = saveServer;
		_logger = logger;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(QuestCallbacks), "ListQuests", (Type[])null, (Type[])null);
	}

	[PatchPostfix]
	private static void Postfix(MongoId sessionID)
	{
		try
		{
			PmcData? pmc = _profileHelper?.GetPmcProfile(sessionID);
			if (pmc == null)
			{
				return;
			}

			var changed = false;

			QuestStatus? escape = pmc.Quests?.FirstOrDefault(quest => quest.QId == SeasonalCharacterProfiles.EscapeQuestId);
			if (escape != null && (int)escape.Status >= 5 && (int)escape.Status <= 8)
			{
				escape.Status = (QuestStatusEnum)4;
				changed = true;

				_logger?.Success("[FikaFixes] The Tour's escape quest was found failed and was set back to success " +
				                 "(it is not restartable - the escape has been played). Session " + sessionID +
				                 ". Story state: " + SeasonalCharacterProfiles.DescribeStoryState(pmc), (Exception)null);
			}

			// Credits the Tour's first step for a character whose tutorial has been played: the escape
			// quest reading success is that proof (it is what the story-completion hook goes by), so the
			// tutorial is marked done from it as well - which also stops the Tour being offered again.
			SptProfile? profile = _profileHelper?.GetFullProfile(sessionID);
			if (profile != null)
			{
				if (escape != null && (int)escape.Status == 4)
				{
					if (profile.SptData == null)
					{
						profile.SptData = new Spt();
					}

					if (profile.SptData.TutorialCompleted != true)
					{
						profile.SptData.TutorialCompleted = true;
						changed = true;
					}
				}

				if (SeasonalCharacterProfiles.Instance?.EnsureTourStepCounted(profile) == true)
				{
					changed = true;
				}
			}

			if (changed)
			{
				_saveServer?.SaveProfileAsync(sessionID, default(CancellationToken)).GetAwaiter().GetResult();
			}

			if (changed || SeasonalCharacterProfiles.IsActiveSession(sessionID))
			{
				string state = SeasonalCharacterProfiles.DescribeStoryState(pmc);
				if (!LastLogged.TryGetValue(sessionID, out string? previous) || !string.Equals(previous, state, StringComparison.Ordinal))
				{
					LastLogged[sessionID] = state;
					_logger?.Success("[FikaFixes] Seasonal: the quest list was served to the client - story state: " + state, (Exception)null);
				}
			}
		}
		catch
		{
		}
	}
}
