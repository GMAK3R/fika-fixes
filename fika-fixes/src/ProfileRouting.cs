using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;


namespace FikaFixes;

internal static class ProfileRouting
{
	private const string EscapeId = "6895bbb0e7dac53c7c08797b";

	private const string EscapeCondition = "6895bc04162304804bdc056e";

	private const string TourId = "68cbd33676fe74b1e80bfd91";

	private const string TourEscapeCondition = "68cbeac5899cedfea6c6ef1b";

	private static ICloner Cloner;

	internal static void Install(ICloner cloner)
	{
		Cloner = cloner;
	}

	internal static SptProfile SelectedProfile(MongoId sessionId)
	{
		//IL_0016: Unknown result type (might be due to invalid IL or missing references)
		//IL_0021: Unknown result type (might be due to invalid IL or missing references)
		//IL_0022: Unknown result type (might be due to invalid IL or missing references)
		SeasonalCharacterProfiles seasonalCharacterProfiles = SeasonalCharacterProfiles.Instance ?? throw new InvalidOperationException("Selected character routing is unavailable.");
		return seasonalCharacterProfiles.ProfileForSlotUid(sessionId) ?? seasonalCharacterProfiles.RawProfile(SelectedKey(sessionId)) ?? throw new InvalidOperationException("Selected character save is unavailable.");
	}

	internal static MongoId SelectedKey(MongoId sessionId)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_000a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0008: Unknown result type (might be due to invalid IL or missing references)
		//IL_0027: Unknown result type (might be due to invalid IL or missing references)
		if (!SeasonalCharacterProfiles.IsActiveSession(sessionId))
		{
			return sessionId;
		}
		return SeasonalCharacterProfiles.ActiveSeasonalKey(sessionId) ?? throw new InvalidOperationException("The seasonal character key is unavailable.");
	}

	internal static bool ShouldLaunchTutorial(SptProfile selected, bool skip)
	{
		if (skip)
		{
			return false;
		}
		var profileInfo = selected.ProfileInfo;
		if (profileInfo != null && profileInfo.IsWiped == true)
		{
			return false;
		}
		Characters characterData = selected.CharacterData;
		if (((characterData != (Characters)null) ? characterData.PmcData : null) != (PmcData)null && selected.SptData != (Spt)null)
		{
			return selected.SptData.TutorialCompleted != true;
		}
		return false;
	}

	internal static string TutorialCheckBody(MongoId sessionId, TutorGameCheckRequest info, HttpResponseUtil http)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_001e: Unknown result type (might be due to invalid IL or missing references)
		//IL_005a: Unknown result type (might be due to invalid IL or missing references)
		//IL_005f: Unknown result type (might be due to invalid IL or missing references)
		//IL_006e: Expected Obj, but got Unknown
		//IL_0026: Unknown result type (might be due to invalid IL or missing references)
		bool launchTutorGame = ShouldLaunchTutorial(SelectedProfile(sessionId), info != (TutorGameCheckRequest)null && info.SkipTutorial);
		return http.GetBody<TutorGameCheckResponse>(new TutorGameCheckResponse
		{
			LaunchTutorGame = launchTutorGame
		}, (BackendErrorCodes)0, (string)null, true);
	}

	internal static string? TutorialProfileBody(MongoId sessionId, ProfileController controller, HttpResponseUtil http)
	{
		//IL_0006: Unknown result type (might be due to invalid IL or missing references)
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_0023: Unknown result type (might be due to invalid IL or missing references)
		//IL_0028: Unknown result type (might be due to invalid IL or missing references)
		//IL_0037: Expected Obj, but got Unknown
		PmcData val = Cloner.Clone<PmcData>(controller.GetTutorGameProfile(SelectedKey(sessionId)));
		if (val == (PmcData)null)
		{
			return null;
		}
		try
		{
			// The Tour's character must carry the same id the session's own profile does - that is what
			// SPT's own GetTutorGameProfile returns (it keeps the profile's id and only swaps in the
			// tutorial kit) and what the old build (2.14.6, the build the Tour ran on) handed it, which
			// is ReportedUid - the id the character list serves the selected character under.
			//
			// Rewriting it to the seasonal slot id here instead (2.81/2.82) gave the client a tutorial
			// character under an id its session never had: the Tour's local matching then died in
			// TarkovApplication.LoadMapAndData ("NullReferenceException ... Local game matching
			// failed") right after the client had asked for this profile.
			string? reportedUid = SeasonalCharacterProfiles.ReportedUid(sessionId);
			if (!string.IsNullOrEmpty(reportedUid))
			{
				((BotBase)val).Id = new MongoId(reportedUid);
			}
		}
		catch
		{
		}
		return http.GetBody<TutorGameProfileResponse>(new TutorGameProfileResponse
		{
			Profile = val
		}, (BackendErrorCodes)0, (string)null, true);
	}

	internal static void RouteTutorialEnd(ref MongoId sessionId, EndLocalRaidRequestData request)
	{
		//IL_000a: Unknown result type (might be due to invalid IL or missing references)
		//IL_000f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0014: Unknown result type (might be due to invalid IL or missing references)
		if (IsTutorial(request))
		{
			sessionId = SelectedKey(sessionId);
		}
	}

	internal static bool IsTutorial(EndLocalRaidRequestData? request)
	{
		object obj;
		if (request == (EndLocalRaidRequestData)null)
		{
			obj = null;
		}
		else
		{
			string serverId = request.ServerId;
			obj = ((serverId != null) ? serverId.Split('.')[0].Trim() : null);
		}
		string a = (string)obj;
		return string.Equals(a, "sandbox_start", StringComparison.OrdinalIgnoreCase);
	}

	internal static void ReplaceProfiles(MongoId sessionId, List<PmcData> result)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0025: Unknown result type (might be due to invalid IL or missing references)
		//IL_0026: Unknown result type (might be due to invalid IL or missing references)
		//IL_003f: Unknown result type (might be due to invalid IL or missing references)
		if (SeasonalCharacterProfiles.HasPendingSeasonal(sessionId) || TraitSetup.IsPending(sessionId))
		{
			result.Clear();
			return;
		}
		SeasonalCharacterProfiles seasonalCharacterProfiles = SeasonalCharacterProfiles.Instance ?? throw new InvalidOperationException("Seasonal profile routing is unavailable.");
		ReplaceWithSelected(seasonalCharacterProfiles.RawProfile(SelectedKey(sessionId)) ?? throw new InvalidOperationException("The selected character save is unavailable."), SeasonalCharacterProfiles.ReportedUid(sessionId), result);
	}

	internal static void ReplaceWithSelected(SptProfile selected, string? reportedUid, List<PmcData> result)
	{
		//IL_009a: Unknown result type (might be due to invalid IL or missing references)
		var profileInfo = selected.ProfileInfo;
		if (profileInfo == null || profileInfo.IsWiped != true)
		{
			Characters characterData = selected.CharacterData;
			if (((characterData != (Characters)null) ? characterData.PmcData : null) != (PmcData)null)
			{
				SptProfile val = Cloner.Clone<SptProfile>(selected) ?? throw new InvalidOperationException("Cannot clone the selected character.");
				Characters characterData2 = val.CharacterData;
				PmcData val2 = ((characterData2 != (Characters)null) ? characterData2.PmcData : null) ?? throw new InvalidOperationException("Selected PMC is missing.");
				if (!string.IsNullOrEmpty(reportedUid))
				{
					((BotBase)val2).Id = new MongoId(reportedUid);
				}
				if (((BotBase)val2).TradersInfo != null)
				{
					foreach (TraderInfo value in ((BotBase)val2).TradersInfo.Values)
					{
						value.LoyaltyLevel = null;
					}
				}
				Characters characterData3 = val.CharacterData;
				PmcData val3 = ((characterData3 != (Characters)null) ? characterData3.ScavData : null);
				if (val3 != (PmcData)null && ((BotBase)val3).Hideout == (Hideout)null && result.Count > 1)
				{
					((BotBase)val3).Hideout = Cloner.Clone<Hideout>(((BotBase)result[1]).Hideout);
				}
				result.Clear();
				result.Add(val2);
				if (val3 != (PmcData)null)
				{
					result.Add(val3);
				}
				return;
			}
		}
		result.Clear();
	}

	internal static void SaveTutorialProgress(MongoId sessionId, EndLocalRaidRequestData request, SaveServer saveServer)
	{
		//IL_0044: Unknown result type (might be due to invalid IL or missing references)
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_004a: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0074: Unknown result type (might be due to invalid IL or missing references)
		if (IsTutorial(request))
		{
			EndRaidResult results = request.Results;
			if (((results != (EndRaidResult)null) ? results.Profile : null) != (PmcData)null && saveServer != null)
			{
				SeasonalCharacterProfiles seasonalCharacterProfiles = SeasonalCharacterProfiles.Instance ?? throw new InvalidOperationException("Tutorial character routing is unavailable.");
				MongoId val = SelectedKey(sessionId);
				SptProfile selected = seasonalCharacterProfiles.RawProfile(val) ?? throw new InvalidOperationException("Tutorial character save is unavailable.");
				MergeTutorial(selected, request.Results.Profile);
				saveServer.SaveProfileAsync(val, default(CancellationToken)).GetAwaiter().GetResult();
			}
		}
	}

	internal static void MergeTutorial(SptProfile selected, PmcData raid)
	{
		//IL_007c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0108: Unknown result type (might be due to invalid IL or missing references)
		//IL_010e: Invalid comparison between Unknown and I4
		//IL_0117: Unknown result type (might be due to invalid IL or missing references)
		//IL_011e: Expected I4, but got Unknown
		//IL_01e3: Unknown result type (might be due to invalid IL or missing references)
		//IL_012a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0131: Invalid comparison between Unknown and I4
		//IL_0262: Unknown result type (might be due to invalid IL or missing references)
		//IL_0141: Unknown result type (might be due to invalid IL or missing references)
		//IL_02ce: Unknown result type (might be due to invalid IL or missing references)
		//IL_02d5: Expected I4, but got Unknown
		//IL_02f3: Unknown result type (might be due to invalid IL or missing references)
		//IL_02f9: Invalid comparison between Unknown and I4
		//IL_03d9: Unknown result type (might be due to invalid IL or missing references)
		//IL_03e0: Expected Obj, but got Unknown
		//IL_0393: Unknown result type (might be due to invalid IL or missing references)
		Characters characterData = selected.CharacterData;
		PmcData val = ((characterData != (Characters)null) ? characterData.PmcData : null) ?? throw new InvalidOperationException("Tutorial PMC is missing.");
		PmcData val2 = val;
		if (((BotBase)val2).Quests == null)
		{
			List<QuestStatus> list = (((BotBase)val2).Quests = new List<QuestStatus>());
			List<QuestStatus> list3 = list;
		}
		foreach (QuestStatus incoming in ((BotBase)raid).Quests ?? new List<QuestStatus>())
		{
			if ((int)incoming.Status == 0)
			{
				continue;
			}
			QuestStatus val3 = ((BotBase)val).Quests.FirstOrDefault((QuestStatus quest) =>
			{
				//IL_0001: Unknown result type (might be due to invalid IL or missing references)
				//IL_000c: Unknown result type (might be due to invalid IL or missing references)
				return quest.QId == incoming.QId;
			});
			if (val3 == (QuestStatus)null)
			{
				((BotBase)val).Quests.Add(Cloner.Clone<QuestStatus>(incoming));
				continue;
			}
			val3.CompletedConditions = (val3.CompletedConditions ?? new List<string>()).Concat(incoming.CompletedConditions ?? new List<string>()).Distinct().ToList();
			if ((int)val3.Status != 4)
			{
				int num = (int)incoming.Status;
				if (num >= 1 && num <= 4 && ((int)val3.Status < num || num == 4))
				{
					val3.Status = incoming.Status;
				}
			}
			if (val3.StatusTimers == null && incoming.StatusTimers != null)
			{
				val3.StatusTimers = Cloner.Clone<Dictionary<QuestStatusEnum, double>>(incoming.StatusTimers);
			}
		}
		val2 = val;
		if (((BotBase)val2).TaskConditionCounters == null)
		{
			Dictionary<MongoId, TaskConditionCounter> dictionary = (((BotBase)val2).TaskConditionCounters = new Dictionary<MongoId, TaskConditionCounter>());
			Dictionary<MongoId, TaskConditionCounter> dictionary3 = dictionary;
		}
		foreach (KeyValuePair<MongoId, TaskConditionCounter> item in ((BotBase)raid).TaskConditionCounters ?? new Dictionary<MongoId, TaskConditionCounter>())
		{
			if (((BotBase)val).TaskConditionCounters.TryGetValue(item.Key, out var value))
			{
				TaskConditionCounter value2 = item.Value;
				if (!(((value2 != (TaskConditionCounter)null) ? value2.Value : ((int?)null)) > ((value != (TaskConditionCounter)null) ? value.Value : ((int?)null))))
				{
					continue;
				}
			}
			((BotBase)val).TaskConditionCounters[item.Key] = Cloner.Clone<TaskConditionCounter>(item.Value);
		}
		// The merge above clones the base/raid template's quest counters in - some carry a null Value, which
		// the base game's IncrementSoldToTraderCounters reads via .Value and throws on ("Nullable object must
		// have a value"), breaking selling. Give every counter a real value so the sell path never hits a null.
		foreach (TaskConditionCounter counter in ((BotBase)val).TaskConditionCounters.Values)
		{
			if (counter != (TaskConditionCounter)null && counter.Value == null)
			{
				counter.Value = 0;
			}
		}
		QuestStatus val4 = ((BotBase)val).Quests.FirstOrDefault((QuestStatus quest) =>
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_000b: Unknown result type (might be due to invalid IL or missing references)
			return quest.QId == new MongoId("6895bbb0e7dac53c7c08797b");
		});
		if (val4 != (QuestStatus)null)
		{
			int num2 = (int)val4.Status;
			if (num2 >= 5 && num2 <= 8)
			{
				val4.Status = (QuestStatusEnum)4;
			}
		}
		if (val4 != (QuestStatus)null && (int)val4.Status == 4)
		{
			val4.CompletedConditions = (val4.CompletedConditions ?? new List<string>()).Append("6895bc04162304804bdc056e").Distinct().ToList();
			QuestStatus val5 = ((BotBase)val).Quests.FirstOrDefault((QuestStatus quest) =>
			{
				//IL_0001: Unknown result type (might be due to invalid IL or missing references)
				//IL_000b: Unknown result type (might be due to invalid IL or missing references)
				return quest.QId == new MongoId("68cbd33676fe74b1e80bfd91");
			});
			if (val5 != (QuestStatus)null)
			{
				val5.CompletedConditions = (val5.CompletedConditions ?? new List<string>()).Append("68cbeac5899cedfea6c6ef1b").Distinct().ToList();
			}
			TaskConditionCounter valueOrDefault = ((BotBase)val).TaskConditionCounters.GetValueOrDefault(new MongoId("6895bc04162304804bdc056e"));
			if (valueOrDefault != (TaskConditionCounter)null)
			{
				valueOrDefault.Value = Math.Max(valueOrDefault.Value.GetValueOrDefault(), 1);
			}
		}
		if (selected.SptData == (Spt)null)
		{
			Spt val6 = (selected.SptData = new Spt());
		}
		selected.SptData.TutorialCompleted = true;

		// The Tour's first step is credited here as the tutorial ends - the escape quest has to read
		// "success" (and its escape counter has to exist) for the Tour chapter's "Escape Ground Zero"
		// objective to tick. The credit is idempotent, so a save that already has it is left alone.
		SeasonalCharacterProfiles.Instance?.EnsureTourStepCounted(selected);
	}
}
