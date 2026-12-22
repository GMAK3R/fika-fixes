using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.InRaid;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalTutorialQuestPatch : AbstractPatch
{
	private const string TutorialLocation = "sandbox_start";

	private static ProfileHelper? _profileHelper;

	private static SaveServer? _saveServer;

	private static ISptLogger<SeasonalCharacterProfiles>? _logger;

	public SeasonalTutorialQuestPatch(ProfileHelper profileHelper, SaveServer saveServer, ISptLogger<SeasonalCharacterProfiles> logger)
		: base((string)null)
	{
		_profileHelper = profileHelper;
		_saveServer = saveServer;
		_logger = logger;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(LocationLifecycleService), "EndLocalRaidAsync", (Type[])null, (Type[])null);
	}

	[PatchPrefix]
	private static void Prefix(MongoId sessionId, EndLocalRaidRequestData request)
	{
		//IL_000e: Unknown result type (might be due to invalid IL or missing references)
		//IL_000f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0029: Unknown result type (might be due to invalid IL or missing references)
		//IL_0069: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			EndLocalRaidRequestData val = request;
			if (((val != null) ? val.ServerId : null) == null || !SeasonalCharacterProfiles.IsActiveSession(sessionId))
			{
				return;
			}
			string a = request.ServerId.Split('.')[0].Trim().ToLowerInvariant();
			if (!string.Equals(a, "sandbox_start", StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			MongoId? seasonalKey = SeasonalCharacterProfiles.ActiveSeasonalKey(sessionId);
			Task.Run(async () =>
			{
				_ = 1;
				try
				{
					await Task.Delay(5000).ConfigureAwait(continueOnCapturedContext: false);
					object obj2;
					if (seasonalKey.HasValue)
					{
						ProfileHelper? profileHelper = _profileHelper;
						obj2 = ((profileHelper != null) ? profileHelper.GetFullProfile(seasonalKey.Value) : null);
					}
					else
					{
						obj2 = null;
					}
					SptProfile val2 = (SptProfile)obj2;
					object obj3;
					if (val2 == null)
					{
						obj3 = null;
					}
					else
					{
						Characters characterData = val2.CharacterData;
						obj3 = ((characterData != null) ? characterData.PmcData : null);
					}
					PmcData pmc = (PmcData)obj3;
					if (pmc == null)
					{
						_logger?.Warning("[FikaFixes] Seasonal: the tutorial raid's quest progress could not be applied - the seasonal save could not be resolved any more.", (Exception)null);
					}
					else
					{
						EndRaidResult results = request.Results;
						PmcData val3 = ((results != null) ? results.Profile : null);
						if (val3 != null)
						{
							bool flag = false;
							if (((BotBase)val3).TaskConditionCounters != null)
							{
								((BotBase)pmc).TaskConditionCounters = ((BotBase)val3).TaskConditionCounters;
								flag = true;
							}
							List<QuestStatus> quests = ((BotBase)val3).Quests;
							if (quests != null && quests.Count > 0)
							{
								((BotBase)pmc).Quests = quests.Where((QuestStatus quest) =>
								{
									//IL_0001: Unknown result type (might be due to invalid IL or missing references)
									//IL_0007: Invalid comparison between Unknown and I4
									return (int)quest.Status > 0;
								}).ToList();
								flag = true;
								SeasonalCharacterProfiles.Instance?.RepairEscapeQuestState(pmc);
							}
							if (flag)
							{
								if (SeasonalCharacterProfiles.IsActiveSession(sessionId))
								{
									await _saveServer.SaveProfileAsync(sessionId, default(CancellationToken));
								}
								_logger?.Success("[FikaFixes] Seasonal: the tutorial raid's quest progress was applied to the seasonal save (the tutorial end normally drops it) - the Tour's Ground Zero objective counts. Story state: " + SeasonalCharacterProfiles.DescribeStoryState(pmc), (Exception)null);
							}
						}
					}
				}
				catch (Exception ex)
				{
					_logger?.Warning("[FikaFixes] Seasonal: the story progress after the raid could not be applied (" + ex.Message + ").", (Exception)null);
				}
			});
		}
		catch
		{
		}
	}
}
