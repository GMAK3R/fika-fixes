using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Servers;

namespace FikaFixes;

/// <summary>
/// The moment the Tour's escape quest is completed for real - the one event the tutorial reliably
/// raises (the tutorial raid's own end never reaches the raid-end handling on this setup, Fika
/// overrides the local raid end):
///
///   - the Tour's first step is credited (see
///     <see cref="SeasonalCharacterProfiles.EnsureTourStepCounted"/>): the escape quest reads success,
///     its escape condition and counter are in place, and the Tour chapter carries its
///     "Escape Ground Zero" objective condition - which is what the story screen ticks on,
///   - the character's tutorial is marked done, so the Tour is not offered again,
///   - and the two traders whose dialogue the Tour's next steps need (Therapist and Ragman) get that
///     dialogue unlocked - the game's own unlock, applied as the quest completes (the 2.6.12 hook).
/// </summary>
[Injectable]
public class StoryQuestDialogueUnlockPatch : AbstractPatch
{
	private static readonly MongoId StoryQuestId = new MongoId("6895bbb0e7dac53c7c08797b");

	private static readonly MongoId[] DialogueTraders =
	{
		new MongoId("54cb57776803fa99248b456e"),
		new MongoId("5ac3b934156ae10c4430e83c")
	};

	private static ProfileHelper? _profileHelper;

	private static SaveServer? _saveServer;

	private static ISptLogger<SeasonalCharacterProfiles>? _logger;

	public StoryQuestDialogueUnlockPatch(ProfileHelper profileHelper, SaveServer saveServer, ISptLogger<SeasonalCharacterProfiles> logger)
		: base((string)null)
	{
		_profileHelper = profileHelper;
		_saveServer = saveServer;
		_logger = logger;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(QuestController), "CompleteStoryQuest", (Type[])null, (Type[])null);
	}

	[PatchPostfix]
	private static void Postfix(MongoId sessionId, CompleteStoryQuestRequest request)
	{
		try
		{
			MongoId? questId = ((request == null) ? ((MongoId?)null) : new MongoId?(request.QuestId));
			if (!questId.HasValue || questId.GetValueOrDefault() != StoryQuestId)
			{
				return;
			}

			PmcData? pmc = _profileHelper?.GetPmcProfile(sessionId);
			if (pmc == null)
			{
				return;
			}

			var changed = false;

			// The escape quest has been played, so the Tour's tutorial is done on this character and its
			// first step counts - the escape quest's condition, its counter and the Tour chapter's own
			// objective condition (the story screen ticks on that one). This is the only reliable place:
			// the tutorial raid's own end never reaches the raid-end handling on this setup.
			SptProfile? profile = _profileHelper?.GetFullProfile(sessionId);
			if (profile != null)
			{
				if (profile.SptData == null)
				{
					profile.SptData = new Spt();
				}

				profile.SptData.TutorialCompleted = true;
				changed = true;

				if (SeasonalCharacterProfiles.Instance?.EnsureTourStepCounted(profile) == true)
				{
					_logger?.Success("[FikaFixes] The Tour's first step was credited as its escape quest completed " +
					                 "(the escape quest reads success, its condition and counter are set and the Tour " +
					                 "chapter carries its objective condition). Story state: " +
					                 SeasonalCharacterProfiles.DescribeStoryState(pmc), (Exception)null);
				}
			}

			if (pmc.TradersInfo != null)
			{
				var unlocked = false;
				foreach (MongoId traderId in DialogueTraders)
				{
					if (pmc.TradersInfo.TryGetValue(traderId, out TraderInfo? trader) && trader != null && trader.DialogueAvailable != true)
					{
						trader.DialogueAvailable = true;
						unlocked = true;
					}
				}

				if (unlocked)
				{
					changed = true;
					_logger?.Success("[FikaFixes] The story step's dialogue unlock was applied to the Therapist and Ragman " +
					                 "(their dialogue is what the Tour's next steps need). Story state: " +
					                 SeasonalCharacterProfiles.DescribeStoryState(pmc), (Exception)null);
				}
			}

			if (changed)
			{
				_saveServer?.SaveProfileAsync(sessionId, default(CancellationToken)).GetAwaiter().GetResult();
			}
		}
		catch
		{
		}
	}
}
