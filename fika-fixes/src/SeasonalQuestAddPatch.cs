using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalQuestAddPatch : AbstractPatch
{
	private const string Peacekeeper = "5935c25fb3acc3127c3d8cd9";

	private const string Ragman = "5ac3b934156ae10c4430e83c";

	private const string WifiCameraA1 = "6a5f857dd29aef042a02380e";

	private const string WifiCameraA2 = "6a5f85c12f90b1312600ada4";

	private const string WifiCameraA3 = "6a5f86176f882e6f720651c9";

	private const string WifiCameraB1 = "6a5f85ae7270df443807f9fb";

	private const string WifiCameraB2 = "6a5f85d4add9519187071c13";

	private const string WifiCameraB3 = "6a5f862a7d87cb689d010883";

	private const string KordSsd = "6a5f9c49b8281c31a1062aea";

	private const string KordData = "6a6692d4beccfa243d0bb575";

	private const string DogtagBear = "59f32bb586f774757e1e8442";

	private const string DogtagUsec = "59f32c3b86f77472a31742f0";

	private const string BdDogtag = "6a461aed7391ab085a093760";

	internal static readonly HashSet<MongoId> QuestIds = new HashSet<MongoId>
	{
		new MongoId("6a4f5c207368e70cae00e6ec"),
		new MongoId("6a4f5fda45f72a73f3089a8a"),
		new MongoId("6a4f7a63e41198323708563b"),
		new MongoId("6a4f602f02d214b87f065c40"),
		new MongoId("6a4f82e11b7350af050b2e1c")
	};

	private static readonly string[] QuestTemplates = new string[5]
	{
		Quest("6a4f5c207368e70cae00e6ec", "5935c25fb3acc3127c3d8cd9", 1, "Reverse Gear", "Recover the off-grid Wi-Fi cameras scattered around the raid and hand them to Peacekeeper.", "Hand over the recovered off-grid Wi-Fi cameras", new string[6] { "6a5f857dd29aef042a02380e", "6a5f85c12f90b1312600ada4", "6a5f86176f882e6f720651c9", "6a5f85ae7270df443807f9fb", "6a5f85d4add9519187071c13", "6a5f862a7d87cb689d010883" }, 6),
		Quest("6a4f5fda45f72a73f3089a8a", "5935c25fb3acc3127c3d8cd9", 2, "Forbidden Knowledge", "Hand the KORD SSD drive to Peacekeeper.", "Hand over the KORD SSD drive", new string[1] { "6a5f9c49b8281c31a1062aea" }, 3),
		Quest("6a4f7a63e41198323708563b", "5935c25fb3acc3127c3d8cd9", 4, "Sheep in Wolf's Clothing", "Hand the Black Division dogtag to Peacekeeper.", "Hand over the Black Division dogtag", new string[1] { "6a461aed7391ab085a093760" }, 5),
		Quest("6a4f602f02d214b87f065c40", "5ac3b934156ae10c4430e83c", 3, "Digital Puzzle", "Hand the decrypted laptop data to Ragman.", "Hand over the decrypted laptop data", new string[1] { "6a6692d4beccfa243d0bb575" }, 1),
		Quest("6a4f82e11b7350af050b2e1c", "5935c25fb3acc3127c3d8cd9", 4, "Historical Prospects", "Hand the BEAR and USEC dogtags to Peacekeeper.", "Hand over the BEAR and USEC dogtags", new string[2] { "59f32bb586f774757e1e8442", "59f32c3b86f77472a31742f0" }, 9)
	};

	private static ISptLogger<SeasonalQuestAddPatch>? _logger;

	private static JsonUtil? _jsonUtil;

	private static TemplateTable? _templateTable;

	private static LocaleTable? _localeTable;

	private static bool _done;

	public SeasonalQuestAddPatch(ISptLogger<SeasonalQuestAddPatch> logger, JsonUtil jsonUtil, TemplateTable templateTable, LocaleTable localeTable)
		: base((string)null)
	{
		_logger = logger;
		_jsonUtil = jsonUtil;
		_templateTable = templateTable;
		_localeTable = localeTable;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(QuestHelper), "GetQuestsFromDb", (Type[])null, (Type[])null);
	}

	[PatchPostfix]
	private static void Postfix(ref List<Quest> __result)
	{
		//IL_00d3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b2: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			if (_done || _jsonUtil == null || __result == null)
			{
				return;
			}
			_done = true;
			HashSet<MongoId> hashSet = __result.Select((Quest quest) =>
			{
				//IL_0001: Unknown result type (might be due to invalid IL or missing references)
				return quest.Id;
			}).ToHashSet();
			int num = 0;
			string[] questTemplates = QuestTemplates;
			foreach (string text in questTemplates)
			{
				Quest val = null;
				try
				{
					val = _jsonUtil.Deserialize<Quest>(text);
				}
				catch (Exception ex)
				{
					_logger?.Warning("[FikaFixes] Seasonal quest: could not parse a quest template (" + ex.Message + ").", (Exception)null);
				}
				if (val != null)
				{
					if (_templateTable != null && _templateTable.Quests.TryAdd(val.Id, val))
					{
						AddQuestLocales(val.Localization);
						num++;
					}
					if (hashSet.Add(val.Id))
					{
						__result.Add(val);
					}
				}
			}
			if (num > 0)
			{
				_logger?.Success("[FikaFixes] Added " + num + " seasonal quest(s) to the quest table (Reverse Gear, Forbidden Knowledge, Sheep in Wolf's Clothing, Digital Puzzle, Historical Prospects) - the reward gates on the season page can now be completed. They are offered to the seasonal character only.", (Exception)null);
			}
		}
		catch (Exception ex2)
		{
			_logger?.Warning("[FikaFixes] Seasonal quests: injection failed (" + ex2.Message + ").", (Exception)null);
		}
	}

	private static void AddQuestLocales(Dictionary<string, Dictionary<string, string>>? localization)
	{
		if (_localeTable == null || localization == null)
		{
			return;
		}
		foreach (KeyValuePair<string, Dictionary<string, string>> item in localization)
		{
			string key;
			Dictionary<string, string> entries;
			(key, entries) = item;
			if (entries == null || entries.Count == 0 || !_localeTable.Global.TryGetValue(key, out var value))
			{
				continue;
			}
			value.AddTransformer((Func<GlobalLocaleDictionary, GlobalLocaleDictionary>)((GlobalLocaleDictionary? localeData) =>
			{
				if (localeData == null)
				{
					return localeData;
				}
				foreach (var (key2, value2) in entries)
				{
					((Dictionary<string, string>)(object)localeData).TryAdd(key2, value2);
				}
				return localeData;
			}));
		}
	}

	private static string Quest(string id, string trader, int loyalty, string name, string description, string objective, string[] targets, int count)
	{
		string value = string.Join(",", targets.Select((string target) => "\"" + target + "\""));
		string value2 = id.Substring(0, 22) + "aa";
		string value3 = id.Substring(0, 22) + "ab";
		string value4 = id.Substring(0, 22) + "ac";
		string value5 = id + "_r";
		return $"{{\r\n \"_id\": \"{id}\",\r\n \"canShowNotificationsInGame\": true,\r\n \"conditions\": {{\r\n   \"AvailableForFinish\": [\r\n     {{\r\n       \"id\": \"{value2}\",\r\n       \"index\": 0,\r\n       \"dynamicLocale\": false,\r\n       \"globalQuestCounterId\": \"\",\r\n       \"visibilityConditions\": [],\r\n       \"parentId\": \"\",\r\n       \"target\": [{value}],\r\n       \"value\": {count},\r\n       \"onlyFoundInRaid\": false,\r\n       \"dogtagLevel\": 0,\r\n       \"maxDurability\": 100,\r\n       \"minDurability\": 0,\r\n       \"isEncoded\": false,\r\n       \"conditionType\": \"HandoverItem\",\r\n       \"props\": {{ \"index\": 0, \"dynamicLocale\": false, \"visibilityConditions\": [], \"globalQuestCounterId\": \"\", \"parentId\": \"\" }},\r\n       \"includeEquipment\": true\r\n     }}\r\n   ],\r\n   \"AvailableForStart\": [\r\n     {{\r\n       \"id\": \"{value3}\",\r\n       \"index\": 0,\r\n       \"compareMethod\": \">=\",\r\n       \"dynamicLocale\": false,\r\n       \"globalQuestCounterId\": \"\",\r\n       \"visibilityConditions\": [],\r\n       \"parentId\": \"\",\r\n       \"target\": \"\",\r\n       \"value\": 1,\r\n       \"type\": \"Level\",\r\n       \"conditionType\": \"Level\",\r\n       \"props\": {{ \"index\": 0, \"dynamicLocale\": false, \"visibilityConditions\": [], \"globalQuestCounterId\": \"\", \"parentId\": \"\" }},\r\n       \"showCounter\": false\r\n     }},\r\n     {{\r\n       \"id\": \"{value4}\",\r\n       \"index\": 1,\r\n       \"compareMethod\": \">=\",\r\n       \"dynamicLocale\": false,\r\n       \"globalQuestCounterId\": \"\",\r\n       \"visibilityConditions\": [],\r\n       \"parentId\": \"\",\r\n       \"target\": \"{trader}\",\r\n       \"value\": {loyalty},\r\n       \"conditionType\": \"TraderLoyalty\",\r\n       \"props\": {{ \"index\": 1, \"dynamicLocale\": false, \"visibilityConditions\": [], \"globalQuestCounterId\": \"\", \"parentId\": \"\" }}\r\n     }}\r\n   ],\r\n   \"Fail\": [],\r\n   \"AutoStart\": []\r\n }},\r\n \"description\": \"{id} description\",\r\n \"failMessageText\": \"{id} failMessageText\",\r\n \"name\": \"{id} name\",\r\n \"note\": \"{id} note\",\r\n \"traderId\": \"{trader}\",\r\n \"location\": \"any\",\r\n \"image\": \"/files/quest/icon/{value5}.jpg\",\r\n \"type\": \"PickUp\",\r\n \"isStoryQuest\": false,\r\n \"isKey\": false,\r\n \"restartable\": false,\r\n \"instantComplete\": false,\r\n \"secretQuest\": false,\r\n \"startedMessageText\": \"{id} startedMessageText\",\r\n \"successMessageText\": \"{id} successMessageText\",\r\n \"acceptPlayerMessage\": \"{id} acceptPlayerMessage\",\r\n \"acceptanceAndFinishingSource\": \"eft\",\r\n \"declinePlayerMessage\": \"{id} declinePlayerMessage\",\r\n \"completePlayerMessage\": \"{id} completePlayerMessage\",\r\n \"rewards\": {{ \"Started\": [], \"Success\": [], \"Fail\": [] }},\r\n \"status\": 0,\r\n \"changeQuestMessageText\": \"{id} changeQuestMessageText\",\r\n \"side\": \"Pmc\",\r\n \"progressSource\": \"eft\",\r\n \"rankingModes\": [],\r\n \"gameModes\": [],\r\n \"arenaLocations\": [],\r\n \"icon\": \"\",\r\n \"inBufferZoneOnly\": false,\r\n \"localization\": {{\r\n   \"en\": {{\r\n     \"{id} name\": \"{name}\",\r\n     \"{id} description\": \"{description}\",\r\n     \"{value2}\": \"{objective}\",\r\n     \"{id} failMessageText\": \"\",\r\n     \"{id} successMessageText\": \"Reward unlocked.\",\r\n     \"{id} whileAvailableMessageText\": \"\",\r\n     \"{id} acceptPlayerMessage\": \"\",\r\n     \"{id} declinePlayerMessage\": \"\",\r\n     \"{id} completePlayerMessage\": \"\"\r\n   }}\r\n }},\r\n \"notDisplayedQuest\": false,\r\n \"notes\": {{ \"Started\": null, \"Success\": null, \"Fail\": null }},\r\n \"rewardsInfo\": [],\r\n \"tierAccessory\": 4\r\n}}";
	}

	static SeasonalQuestAddPatch()
	{
		//IL_000b: Unknown result type (might be due to invalid IL or missing references)
		//IL_001c: Unknown result type (might be due to invalid IL or missing references)
		//IL_002d: Unknown result type (might be due to invalid IL or missing references)
		//IL_003e: Unknown result type (might be due to invalid IL or missing references)
		//IL_004f: Unknown result type (might be due to invalid IL or missing references)
	}
}
