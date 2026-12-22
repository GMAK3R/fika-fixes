using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Request;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Seasons;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Dialog;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalSystems
{
	private readonly ISptLogger<SeasonalSystems> logger;

	private readonly SeasonTable seasonTable;

	private readonly ProfileHelper profileHelper;

	private readonly RewardHelper rewardHelper;

	private readonly MailSendService mailSendService;

	private readonly SaveServer saveServer;

	private readonly HttpResponseUtil httpResponseUtil;

	private static readonly MongoId KappaProtocolPerkId = new MongoId("69ce64fe6e199f4bbe0ab1a1");

	private static readonly MongoId StreetTaxPerkId = new MongoId("69c40cb782362c4aff041510");

	private const string KappaMailId = "69ce6921603956f0c003054c";

	private const string StreetTaxMailId = "69ce6b95603956f0c0030557";

	private const string KappaContainerTpl = "5c093ca986f7740a1867ab12";

	private const string RoublesTpl = "5449016a4bdc2d6f028b456f";

	private const long StreetTaxPeriodSeconds = 604800L;

	private const int StreetTaxRubles = 50000;

	private static readonly MongoId SystemDialogueId = new MongoId("59e7125688a45068a6249071");

	public static SeasonalSystems? Instance { get; private set; }

	public SeasonalSystems(ISptLogger<SeasonalSystems> logger, SeasonTable seasonTable, ProfileHelper profileHelper, RewardHelper rewardHelper, MailSendService mailSendService, SaveServer saveServer, HttpResponseUtil httpResponseUtil)
	{
		this.logger = logger;
		this.seasonTable = seasonTable;
		this.profileHelper = profileHelper;
		this.rewardHelper = rewardHelper;
		this.mailSendService = mailSendService;
		this.saveServer = saveServer;
		this.httpResponseUtil = httpResponseUtil;
		Instance = this;
	}

	public async ValueTask<ItemEventRouterResponse> ApplyPerks(MongoId sessionId, PmcData pmcData, BaseInteractionRequestData body, ItemEventRouterResponse output, CancellationToken cancellationToken)
	{
		//IL_0016: Unknown result type (might be due to invalid IL or missing references)
		//IL_0017: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			if (!SeasonalCharacterProfiles.IsActiveSession(sessionId))
			{
				if (SeasonalCharacterProfiles.HasPendingSeasonal(sessionId))
				{
					SeasonalCharacterProfiles.Instance?.RememberCreationPicks(sessionId, ExtractIdStrings(body), "perk save event");
					return output;
				}
				logger.Info("[FikaFixes] Seasonal perks: request ignored - this session is on the regular character, and the season's perks belong to the seasonal character.", (Exception)null);
				return httpResponseUtil.AppendErrorToOutput(output, "Seasonal perks can only be changed while playing the seasonal character", (BackendErrorCodes)0);
			}
			Dictionary<MongoId, SeasonalPerk> index = PerkIndex();
			List<MongoId> commons = seasonTable.Perks.Common.Select((SeasonalPerk perk) =>
			{
				//IL_0001: Unknown result type (might be due to invalid IL or missing references)
				return perk.Id;
			}).ToList();
			List<MongoId> kept = new List<MongoId>(commons);
			int unknown = 0;
			int conflicts = 0;
			foreach (string item in ExtractIdStrings(body))
			{
				if (item.Length != 24 || !item.All(char.IsAsciiHexDigit))
				{
					continue;
				}
				MongoId id;
				try
				{
					id = new MongoId(item);
				}
				catch
				{
					continue;
				}
				if (!index.TryGetValue(id, out SeasonalPerk value))
				{
					unknown++;
				}
				else if (!kept.Contains(id))
				{
					if ((value.MutuallyExclusiveSeasonalPerkIds?.Any(kept.Contains) ?? false) || kept.Any((MongoId keptId) =>
					{
						//IL_000b: Unknown result type (might be due to invalid IL or missing references)
						//IL_0022: Unknown result type (might be due to invalid IL or missing references)
						SeasonalPerk value2;
						return index.TryGetValue(keptId, out value2) && (value2.MutuallyExclusiveSeasonalPerkIds?.Contains(id) ?? false);
					}))
					{
						conflicts++;
					}
					else
					{
						kept.Add(id);
					}
				}
			}
			((BotBase)pmcData).SeasonalPerks = kept;
			EnsurePerkMails(sessionId, pmcData);
			await saveServer.SaveProfileAsync(sessionId, cancellationToken);
			List<MongoId> list = kept.Where((MongoId item) =>
			{
				//IL_0006: Unknown result type (might be due to invalid IL or missing references)
				return !commons.Contains(item);
			}).ToList();
			logger.Success($"[FikaFixes] Seasonal perks: the seasonal character now has {kept.Count} active modifier(s) - the season's {commons.Count} common one(s) plus {list.Count} picked one(s)" + ((list.Count > 0) ? (" (" + string.Join(", ", list) + ")") : string.Empty) + ".", (Exception)null);
			if (unknown > 0)
			{
				logger.Info($"[FikaFixes] Seasonal perks: {unknown} id(s) not in the season's perk list were ignored.", (Exception)null);
			}
			if (conflicts > 0)
			{
				logger.Info($"[FikaFixes] Seasonal perks: {conflicts} id(s) skipped (mutually exclusive with a picked perk).", (Exception)null);
			}
			return output;
		}
		catch (Exception ex)
		{
			logger.Error("[FikaFixes] Seasonal perks: could not be applied (" + ex.Message + ").", (Exception)null);
			return httpResponseUtil.AppendErrorToOutput(output, "Seasonal perks could not be saved", (BackendErrorCodes)0);
		}
	}

	private Dictionary<MongoId, SeasonalPerk> PerkIndex()
	{
		//IL_0028: Unknown result type (might be due to invalid IL or missing references)
		//IL_0070: Unknown result type (might be due to invalid IL or missing references)
		Dictionary<MongoId, SeasonalPerk> dictionary = new Dictionary<MongoId, SeasonalPerk>();
		foreach (SeasonalPerk item in seasonTable.Perks.Common)
		{
			dictionary[item.Id] = item;
		}
		foreach (SeasonalPerk item2 in seasonTable.Perks.Personal)
		{
			dictionary[item2.Id] = item2;
		}
		return dictionary;
	}

	public bool EnsurePerkMails(MongoId sessionId, PmcData? pmcData)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0010: Unknown result type (might be due to invalid IL or missing references)
		//IL_0050: Unknown result type (might be due to invalid IL or missing references)
		//IL_0071: Unknown result type (might be due to invalid IL or missing references)
		//IL_0082: Unknown result type (might be due to invalid IL or missing references)
		//IL_007b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0083: Unknown result type (might be due to invalid IL or missing references)
		//IL_0088: Unknown result type (might be due to invalid IL or missing references)
		//IL_0105: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00aa: Unknown result type (might be due to invalid IL or missing references)
		//IL_019c: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a1: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			if (!SeasonalCharacterProfiles.IsActiveSession(sessionId))
			{
				return false;
			}
			MongoId? val = SeasonalCharacterProfiles.ActiveSeasonalKey(sessionId);
			if (!val.HasValue)
			{
				return false;
			}
			List<MongoId> list = ((pmcData != null) ? ((BotBase)pmcData).SeasonalPerks : null);
			if (list == null || list.Count == 0)
			{
				return false;
			}
			SptProfile fullProfile = profileHelper.GetFullProfile(val.Value);
			if (((fullProfile != null) ? fullProfile.SptData : null) == null)
			{
				return false;
			}
			MongoId recipient = (SeasonalCharacterProfiles.IsActiveSession(sessionId) ? sessionId : val.Value);
			bool result = false;
			if (list.Contains(KappaProtocolPerkId) && !MailWasSent(fullProfile, "69ce6921603956f0c003054c"))
			{
				if (SendPerkMailEnsured(fullProfile, val.Value, recipient, "the Kappa Protocol mail", "Reward for the selected Kappa Protocol modifier.", new List<Item> { NewItem("5c093ca986f7740a1867ab12", 1) }))
				{
					FlagMailReceived(fullProfile, "69ce6921603956f0c003054c");
					result = true;
					logger.Success("[FikaFixes] Seasonal modifiers: the Kappa Protocol modifier is active - the Kappa secure container was mailed to the seasonal character and landed on its save.", (Exception)null);
				}
				else
				{
					logger.Warning("[FikaFixes] Seasonal modifiers: the Kappa Protocol mail did not land on the seasonal save - it will be tried again on the next load.", (Exception)null);
				}
			}
			if (list.Contains(StreetTaxPerkId))
			{
				long num = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
				List<ReceivedGift> receivedGifts = fullProfile.SptData.ReceivedGifts;
				long? num2;
				if (receivedGifts == null)
				{
					num2 = null;
				}
				else
				{
					ReceivedGift? val2 = receivedGifts.FirstOrDefault((ReceivedGift entry) => entry.GiftId == "69ce6b95603956f0c0030557");
					num2 = ((val2 != null) ? val2.TimestampLastAccepted : ((long?)null));
				}
				long? num3 = num2;
				if (!num3.HasValue || num - num3.Value >= 604800)
				{
					if (SendPerkMailEnsured(fullProfile, val.Value, recipient, "the Street Tax mail", "Protection money from the Scavs for the Street Tax modifier.", new List<Item> { NewItem("5449016a4bdc2d6f028b456f", 50000) }))
					{
						FlagMailReceived(fullProfile, "69ce6b95603956f0c0030557");
						result = true;
						logger.Success($"[FikaFixes] Seasonal modifiers: Street Tax paid {50000:n0} roubles to the " + "seasonal character and landed on its save (the next payment comes in a week).", (Exception)null);
					}
					else
					{
						logger.Warning("[FikaFixes] Seasonal modifiers: the Street Tax mail did not land on the seasonal save - it will be tried again on the next load.", (Exception)null);
					}
				}
			}
			return result;
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] Seasonal modifiers: the perk mails could not be handled (" + ex.Message + ").", (Exception)null);
			return false;
		}
	}

	private bool SendPerkMailEnsured(SptProfile seasonalProfile, MongoId seasonalKey, MongoId recipient, string label, string message, List<Item> items)
	{
		//IL_0008: Unknown result type (might be due to invalid IL or missing references)
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		//IL_008a: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d3: Unknown result type (might be due to invalid IL or missing references)
		int num = SystemDialogMessages(seasonalProfile);
		SendPerkMail(recipient, label, message, items);
		bool flag = SystemDialogMessages(seasonalProfile) > num;
		logger.Info($"[FikaFixes] Seasonal modifiers: {label} sent to '{recipient}' - " + (flag ? "it landed on the seasonal save's system dialogue." : "it did NOT reach the seasonal save, sending it straight there."), (Exception)null);
		if (flag)
		{
			return true;
		}
		SendPerkMail(seasonalKey, label, message, items);
		flag = SystemDialogMessages(seasonalProfile) > num;
		logger.Info($"[FikaFixes] Seasonal modifiers: {label} re-sent to the seasonal save ('{seasonalKey}') - " + (flag ? "it landed there now." : "it still did not land (the profile object is not the one being written)."), (Exception)null);
		return flag;
	}

	private static int SystemDialogMessages(SptProfile profile)
	{
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			if (profile.DialogueRecords == null)
			{
				return 0;
			}
			Dialogue value;
			return profile.DialogueRecords.TryGetValue(SystemDialogueId, out value) ? (value.Messages?.Count ?? 0) : 0;
		}
		catch
		{
			return 0;
		}
	}

	private static bool MailWasSent(SptProfile profile, string mailId)
	{
		Spt sptData = profile.SptData;
		return ((sptData == null) ? ((bool?)null) : sptData.ReceivedGifts?.Any((ReceivedGift entry) => entry.GiftId == mailId)) == true;
	}

	private static void FlagMailReceived(SptProfile profile, string mailId)
	{
		//IL_0063: Unknown result type (might be due to invalid IL or missing references)
		//IL_0068: Unknown result type (might be due to invalid IL or missing references)
		//IL_0074: Unknown result type (might be due to invalid IL or missing references)
		//IL_0080: Unknown result type (might be due to invalid IL or missing references)
		//IL_0091: Expected Obj, but got Unknown
		Spt sptData = profile.SptData;
		if (sptData != null)
		{
			Spt val = sptData;
			if (val.ReceivedGifts == null)
			{
				List<ReceivedGift> list = (val.ReceivedGifts = new List<ReceivedGift>());
			}
			long value = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
			ReceivedGift val2 = sptData.ReceivedGifts.FirstOrDefault((ReceivedGift gift) => gift.GiftId == mailId);
			if (val2 == null)
			{
				sptData.ReceivedGifts.Add(new ReceivedGift
				{
					GiftId = mailId,
					TimestampLastAccepted = value,
					Current = 1
				});
			}
			else
			{
				val2.Current = val2.Current.GetValueOrDefault() + 1;
				val2.TimestampLastAccepted = value;
			}
		}
	}

	public void LogModifierAudit()
	{
		//IL_0095: Unknown result type (might be due to invalid IL or missing references)
		//IL_009a: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			List<SeasonalPerk> common = seasonTable.Perks.Common;
			List<SeasonalPerk> personal = seasonTable.Perks.Personal;
			SortedSet<string> sortedSet = new SortedSet<string>(StringComparer.Ordinal);
			List<string> list = new List<string>();
			foreach (SeasonalPerk item in common.Concat(personal))
			{
				foreach (SeasonalPerkEffect item2 in item.Effects ?? new List<SeasonalPerkEffect>())
				{
					sortedSet.Add(item2.EffectId);
					if (item2.EffectId == "scheduled_mail")
					{
						list.Add(((object)item.Id/*cast due to constrained. prefix*/).ToString());
					}
				}
			}
			logger.Info($"[FikaFixes] Seasonal modifiers: the season ships {common.Count} common + {personal.Count} personal modifier(s) using {sortedSet.Count} different effect(s). The client applies them from " + "the character's perk list (speed, stamina, XP, skill, trader prices, pouch rules, ...).", (Exception)null);
			if (list.Count > 0)
			{
				logger.Info("[FikaFixes] Seasonal modifiers: the effects the client cannot apply are handled by this mod - scheduled mail for perk(s): " + string.Join(", ", list.Distinct()) + " (Kappa Protocol: Kappa container; Street Tax: weekly money).", (Exception)null);
			}
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] Seasonal modifiers: the modifier audit could not be written (" + ex.Message + ").", (Exception)null);
		}
	}

	private void SendPerkMail(MongoId seasonalProfileId, string label, string message, List<Item> items)
	{
		//IL_0006: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			mailSendService.SendSystemMessageToPlayer(seasonalProfileId, message, items, (long?)31536000L, (List<ProfileChangeEvent>)null);
		}
		catch (Exception ex)
		{
			logger.Warning($"[FikaFixes] Seasonal modifiers: {label} could not be sent ({ex.Message}).", (Exception)null);
		}
	}

	private static Item NewItem(string template, int stackObjectsCount)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Unknown result type (might be due to invalid IL or missing references)
		//IL_0010: Unknown result type (might be due to invalid IL or missing references)
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		//IL_001d: Expected Obj, but got Unknown
		//IL_0022: Unknown result type (might be due to invalid IL or missing references)
		//IL_0027: Unknown result type (might be due to invalid IL or missing references)
		//IL_0039: Expected Obj, but got Unknown
		Item val = new Item
		{
			Id = new MongoId(),
			Template = new MongoId(template)
		};
		if (stackObjectsCount > 1)
		{
			val.Upd = new Upd
			{
				StackObjectsCount = stackObjectsCount
			};
		}
		return val;
	}

	public async ValueTask<ItemEventRouterResponse> ObtainSeasonalReward(MongoId sessionId, PmcData pmcData, BaseInteractionRequestData body, ItemEventRouterResponse output, CancellationToken cancellationToken)
	{
		//IL_0016: Unknown result type (might be due to invalid IL or missing references)
		//IL_0017: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			SeasonActiveResponse active = seasonTable.Active;
			SPTarkov.Server.Core.Models.Eft.Seasons.Season? val = ((active != null) ? active.Season : null);
			List<SeasonalReward> list = ((val != null) ? val.SeasonalRewards : null);
			if (val == null || list == null || list.Count == 0)
			{
				return httpResponseUtil.AppendErrorToOutput(output, "There is no active season", (BackendErrorCodes)0);
			}
			List<string> wanted = ExtractIdStrings(body);
			SeasonalReward reward = list.FirstOrDefault((SeasonalReward entry) =>
			{
				//IL_0007: Unknown result type (might be due to invalid IL or missing references)
				//IL_000c: Unknown result type (might be due to invalid IL or missing references)
				return wanted.Contains(((object)entry.Id/*cast due to constrained. prefix*/).ToString(), StringComparer.OrdinalIgnoreCase);
			});
			if (reward == null)
			{
				logger.Warning("[FikaFixes] Seasonal reward: the request carried no reward id this season knows - body: " + Truncate(BodyJson(body), 400), (Exception)null);
				return httpResponseUtil.AppendErrorToOutput(output, "Unknown seasonal reward", (BackendErrorCodes)0);
			}
			MongoId id = val.Id;
			if (IsRewardObtained(pmcData, id, reward.Id))
			{
				logger.Info($"[FikaFixes] Seasonal reward: '{reward.Id}' was already obtained - nothing granted.", (Exception)null);
				return httpResponseUtil.AppendErrorToOutput(output, "This reward was already obtained", (BackendErrorCodes)0);
			}
			if (!ConditionsMet(pmcData, reward))
			{
				logger.Info($"[FikaFixes] Seasonal reward: '{reward.Id}' requirements are not met yet - nothing granted.", (Exception)null);
				return httpResponseUtil.AppendErrorToOutput(output, "The reward's requirements are not met yet", (BackendErrorCodes)0);
			}
			int grantedItems = 0;
			List<Reward> rewards = reward.Rewards;
			if (rewards != null && rewards.Count > 0)
			{
				SptProfile fullProfile = profileHelper.GetFullProfile(sessionId);
				List<Item> list2 = rewardHelper.ApplyRewards((IEnumerable<Reward>)rewards, "season", fullProfile, pmcData, reward.Id, (ItemEventRouterResponse)null);
				if (list2.Count > 0)
				{
					mailSendService.SendSystemMessageToPlayer(sessionId, "Seasonal reward", list2, (long?)172800L, (List<ProfileChangeEvent>)null);
					grantedItems = list2.Count;
				}
			}
			MarkRewardObtained(pmcData, id, reward.Id);
			await saveServer.SaveProfileAsync(sessionId, cancellationToken);
			logger.Success($"[FikaFixes] Seasonal reward: '{reward.Id}' obtained - {grantedItems} item stack(s) were mailed to the player.", (Exception)null);
			return output;
		}
		catch (Exception ex)
		{
			logger.Error("[FikaFixes] Seasonal reward: could not be granted (" + ex.Message + ").", (Exception)null);
			return httpResponseUtil.AppendErrorToOutput(output, "The seasonal reward could not be granted", (BackendErrorCodes)0);
		}
	}

	private static bool IsRewardObtained(PmcData pmcData, MongoId seasonId, MongoId rewardId)
	{
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_0008: Unknown result type (might be due to invalid IL or missing references)
		//IL_0024: Unknown result type (might be due to invalid IL or missing references)
		//IL_0030: Unknown result type (might be due to invalid IL or missing references)
		DictionaryOrList<MongoId, List<MongoId>> seasonalRewards = ((BotBase)pmcData).SeasonalRewards;
		if (seasonalRewards == null)
		{
			return false;
		}
		Dictionary<MongoId, List<MongoId>> dictionary = seasonalRewards.Dictionary;
		if (dictionary != null)
		{
			if (dictionary.TryGetValue(seasonId, out var value))
			{
				return value.Contains(rewardId);
			}
			return false;
		}
		return seasonalRewards.List?.Any((List<MongoId> inner) =>
		{
			//IL_0002: Unknown result type (might be due to invalid IL or missing references)
			return inner.Contains(rewardId);
		}) ?? false;
	}

	private static void MarkRewardObtained(PmcData pmcData, MongoId seasonId, MongoId rewardId)
	{
		//IL_0025: Unknown result type (might be due to invalid IL or missing references)
		//IL_003e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0036: Unknown result type (might be due to invalid IL or missing references)
		//IL_0047: Unknown result type (might be due to invalid IL or missing references)
		Dictionary<MongoId, List<MongoId>> dictionary = ((BotBase)pmcData).SeasonalRewards?.Dictionary;
		Dictionary<MongoId, List<MongoId>> dictionary2 = ((dictionary != null) ? new Dictionary<MongoId, List<MongoId>>(dictionary) : new Dictionary<MongoId, List<MongoId>>());
		if (!dictionary2.TryGetValue(seasonId, out var value))
		{
			value = (dictionary2[seasonId] = new List<MongoId>());
		}
		if (!value.Contains(rewardId))
		{
			value.Add(rewardId);
		}
		((BotBase)pmcData).SeasonalRewards = new DictionaryOrList<MongoId, List<MongoId>>(dictionary2, (List<List<MongoId>>)null);
	}

	private bool ConditionsMet(PmcData pmcData, SeasonalReward reward)
	{
		//IL_019f: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a6: Expected I4, but got Unknown
		//IL_0156: Unknown result type (might be due to invalid IL or missing references)
		//IL_0160: Expected I4, but got Unknown
		List<QuestCondition> conditions = reward.Conditions;
		if (conditions == null || conditions.Count <= 0)
		{
			return true;
		}
		foreach (QuestCondition item in conditions)
		{
			JsonElement jsonElement;
			try
			{
				jsonElement = JsonSerializer.SerializeToElement<QuestCondition>(item, JsonUtil.JsonSerializerOptionsNoIndent);
			}
			catch
			{
				continue;
			}
			if (!jsonElement.TryGetProperty("conditionType", out var value) || !string.Equals(value.GetString(), "Quest", StringComparison.OrdinalIgnoreCase) || !jsonElement.TryGetProperty("target", out var value2) || value2.ValueKind != JsonValueKind.String)
			{
				continue;
			}
			string target = value2.GetString();
			if (string.IsNullOrEmpty(target))
			{
				continue;
			}
			HashSet<int> hashSet = new HashSet<int>();
			if (jsonElement.TryGetProperty("status", out var value3) && value3.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement item2 in value3.EnumerateArray())
				{
					if (item2.ValueKind == JsonValueKind.Number && item2.TryGetInt32(out var value4))
					{
						hashSet.Add(value4);
					}
				}
			}
			QuestStatus val = ((BotBase)pmcData).Quests?.FirstOrDefault((QuestStatus entry) =>
			{
				//IL_0001: Unknown result type (might be due to invalid IL or missing references)
				//IL_0006: Unknown result type (might be due to invalid IL or missing references)
				return ((object)entry.QId/*cast due to constrained. prefix*/).ToString().Equals(target, StringComparison.OrdinalIgnoreCase);
			});
			if (val == null || (hashSet.Count > 0 && !hashSet.Contains((int)val.Status)))
			{
				logger.Info($"[FikaFixes] Seasonal reward condition: quest '{target}' status {((val == null) ? "not started" : ((int)val.Status).ToString())} is not in the required set.", (Exception)null);
				return false;
			}
		}
		return true;
	}

	private static List<string> ExtractIdStrings(BaseInteractionRequestData? body)
	{
		List<string> list = new List<string>();
		Dictionary<string, object> dictionary = ((body != null) ? body.ExtensionData : null);
		if (dictionary != null)
		{
			foreach (object value in dictionary.Values)
			{
				CollectStrings(value, list);
			}
		}
		return list;
	}

	internal static void CollectStrings(object? value, List<string> sink)
	{
		if (!(value is JsonElement element))
		{
			if (!(value is string item))
			{
				if (!(value is IEnumerable enumerable))
				{
					return;
				}
				{
					foreach (object item2 in enumerable)
					{
						CollectStrings(item2, sink);
					}
					return;
				}
			}
			sink.Add(item);
		}
		else
		{
			WalkJson(element, sink);
		}
	}

	private static void WalkJson(JsonElement element, List<string> sink)
	{
		switch (element.ValueKind)
		{
		case JsonValueKind.String:
		{
			string text = element.GetString();
			if (text != null)
			{
				sink.Add(text);
			}
			break;
		}
		case JsonValueKind.Array:
		{
			foreach (JsonElement item in element.EnumerateArray())
			{
				WalkJson(item, sink);
			}
			break;
		}
		case JsonValueKind.Object:
		{
			foreach (JsonProperty item2 in element.EnumerateObject())
			{
				WalkJson(item2.Value, sink);
			}
			break;
		}
		}
	}

	private static string BodyJson(BaseInteractionRequestData? body)
	{
		if (((body != null) ? body.ExtensionData : null) == null)
		{
			return "<empty>";
		}
		try
		{
			return JsonSerializer.Serialize(body.ExtensionData, JsonUtil.JsonSerializerOptionsNoIndent);
		}
		catch
		{
			return "<unreadable>";
		}
	}

	private static string Truncate(string text, int max)
	{
		if (text.Length > max)
		{
			return text.Substring(0, max) + "...";
		}
		return text;
	}

	static SeasonalSystems()
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_000a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0014: Unknown result type (might be due to invalid IL or missing references)
		//IL_0019: Unknown result type (might be due to invalid IL or missing references)
		//IL_0023: Unknown result type (might be due to invalid IL or missing references)
		//IL_0028: Unknown result type (might be due to invalid IL or missing references)
	}
}
