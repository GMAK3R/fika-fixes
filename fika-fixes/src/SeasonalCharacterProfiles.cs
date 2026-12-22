using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Game;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Seasons;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Dialog;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;


namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalCharacterProfiles
{
	private readonly ISptLogger<SeasonalCharacterProfiles> logger;

	private readonly SaveServer saveServer;

	private readonly JsonUtil jsonUtil;

	private readonly ProfileMigrationService profileMigrationService;

	private readonly IEnumerable<SaveLoadRouter> saveLoadRouters;

	private readonly CreateProfileService createProfileService;

	private readonly ItemHelper itemHelper;

	private readonly SeasonTable seasonTable;

	private readonly ProfileHelper profileHelper;

	private readonly TraderHelper traderHelper;

	private readonly MailSendService? mailSendService;

	private const string SeasonalFolder = "user/profiles/pve-season";

	private const string WipeMarkerName = "wipe.txt";

	private const bool NeverWipe = true;

	internal const string SecondCardMode = "pvp-season";

	private static readonly ConcurrentDictionary<MongoId, MongoId> SeasonalKeyBySession;

	private static readonly ConcurrentDictionary<MongoId, string> LastAskedModeBySession;

	private static readonly ConcurrentDictionary<MongoId, MongoId> SessionBySeasonalKey;

	private static readonly ConcurrentDictionary<MongoId, MongoId> SessionBySlotUid;

	private static readonly ConcurrentDictionary<MongoId, byte> ActiveSessions;

	private static readonly ConcurrentDictionary<string, byte> SelectionLogged;

	private static readonly ConcurrentDictionary<MongoId, byte> UnavailableLogged;
	private static readonly ConcurrentDictionary<MongoId, string> CardStateLogged;

	private static readonly ConcurrentDictionary<MongoId, byte> StatusReported;

	private static readonly ConcurrentDictionary<MongoId, byte> PickOfferedLogged;

	private static readonly ConcurrentDictionary<MongoId, byte> PendingSeasonal;

	private static readonly ConcurrentDictionary<MongoId, string> ClientUidBySession;

	private static readonly ConcurrentDictionary<MongoId, List<MongoId>> CreationPicksBySession;

	private static readonly ConcurrentDictionary<MongoId, byte> CommonModifiersLogged;

	private static readonly ConcurrentDictionary<MongoId, byte> PveSwitchChecks;

	private static readonly ConcurrentDictionary<MongoId, DateTimeOffset> LastAskedModeAtBySession;

	[ThreadStatic]
	private static int _rawLookupDepth;

	private static readonly FieldInfo? ProfilesField;

	private bool _creationFailed;

	internal static readonly MongoId EscapeQuestId;

	internal static readonly MongoId TourQuestId;

	private static readonly MongoId EscapeCounterId;

	public static SeasonalCharacterProfiles? Instance { get; private set; }

	internal static bool RawLookupActive => _rawLookupDepth > 0;

	internal static void PushRawLookup()
	{
		_rawLookupDepth++;
	}

	internal static void PopRawLookup()
	{
		if (_rawLookupDepth > 0)
		{
			_rawLookupDepth--;
		}
	}

	public SeasonalCharacterProfiles(ISptLogger<SeasonalCharacterProfiles> logger, SaveServer saveServer, JsonUtil jsonUtil, ProfileMigrationService profileMigrationService, IEnumerable<SaveLoadRouter> saveLoadRouters, CreateProfileService createProfileService, ItemHelper itemHelper, SeasonTable seasonTable, ProfileHelper profileHelper, TraderHelper traderHelper, MailSendService mailSendService)
	{
		this.logger = logger;
		this.saveServer = saveServer;
		this.jsonUtil = jsonUtil;
		this.profileMigrationService = profileMigrationService;
		this.saveLoadRouters = saveLoadRouters;
		this.createProfileService = createProfileService;
		this.itemHelper = itemHelper;
		this.seasonTable = seasonTable;
		this.profileHelper = profileHelper;
		this.traderHelper = traderHelper;
		this.mailSendService = mailSendService;
		Instance = this;
	}

	public static bool IsActiveSession(MongoId sessionId)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		return ActiveSessions.ContainsKey(sessionId);
	}

	public static MongoId? ActiveSeasonalKey(MongoId sessionId)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_000f: Unknown result type (might be due to invalid IL or missing references)
		if (SeasonalKeyBySession.TryGetValue(sessionId, out var value))
		{
			return value;
		}
		return null;
	}

	public static bool IsSeasonalKey(MongoId key)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		return SessionBySeasonalKey.ContainsKey(key);
	}

	public static bool IsRealProfile(string? key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return false;
		}
		try
		{
			return File.Exists(System.IO.Path.Combine("user", "profiles", key + ".json"));
		}
		catch
		{
			return true;
		}
	}

	public static bool IsSeasonalKey(string? key)
	{
		//IL_0011: Unknown result type (might be due to invalid IL or missing references)
		if (string.IsNullOrEmpty(key))
		{
			return false;
		}
		try
		{
			return SessionBySeasonalKey.ContainsKey(new MongoId(key));
		}
		catch
		{
			return false;
		}
	}

	public static string? RedirectProfilePath(string? filePath)
	{
		//IL_0068: Unknown result type (might be due to invalid IL or missing references)
		//IL_007d: Unknown result type (might be due to invalid IL or missing references)
		if (string.IsNullOrEmpty(filePath))
		{
			return null;
		}
		string text = filePath.Replace('\\', '/');
		if (!text.StartsWith("user/profiles/", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		string text2 = text.Substring("user/profiles/".Length);
		if (text2.Contains('/') || !text2.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		string text3 = text2;
		string text4 = text3.Substring(0, text3.Length - 5);
		if (!SessionBySeasonalKey.TryGetValue(new MongoId(text4), out var value))
		{
			return null;
		}
		return System.IO.Path.Combine("user/profiles/pve-season", ((object)value).ToString() + ".json");
	}

	public SptProfile? RawProfile(MongoId key)
	{
		//IL_0021: Unknown result type (might be due to invalid IL or missing references)
		if (ProfilesField?.GetValue(saveServer) is ConcurrentDictionary<MongoId, SptProfile> concurrentDictionary && concurrentDictionary.TryGetValue(key, out var value))
		{
			return value;
		}
		return null;
	}

	internal static MongoId SeasonalSlotUid(MongoId sessionId)
	{
		//IL_003a: Unknown result type (might be due to invalid IL or missing references)
		byte[] array = MD5.HashData(Encoding.UTF8.GetBytes("fikafixes-seasonal:" + ((object)sessionId/*cast due to constrained. prefix*/).ToString()));
		return new MongoId(Convert.ToHexStringLower(array.AsSpan(0, 12)));
	}

	public static string? ReportedUid(MongoId sessionId)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		if (!IsActiveSession(sessionId))
		{
			return null;
		}
		return ((object)sessionId/*cast due to constrained. prefix*/).ToString();
	}

	public static bool SeasonalSaveExists(MongoId sessionId)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			return File.Exists(System.IO.Path.Combine("user/profiles/pve-season", ((object)sessionId).ToString() + ".json"));
		}
		catch
		{
			return false;
		}
	}

	/// <summary>
	/// A pve-season save that carries exactly the PvE character's level, XP and quest list is a COPY of
	/// the PvE character (older builds seeded the second save that way). It looks and plays identical to
	/// the PvE character, so the profile swap appears to land on the same character. Such saves are moved
	/// aside into pve-season/copy-backup at startup, and a genuine second character is created on demand.
	/// </summary>
	internal void RemoveCopiedSeasonalSaves()
	{
		try
		{
			string directory = System.IO.Path.Combine("user", "profiles", "pve-season");
			if (!Directory.Exists(directory))
			{
				return;
			}

			foreach (string seasonalFile in Directory.GetFiles(directory, "*.json"))
			{
				try
				{
					string name = System.IO.Path.GetFileNameWithoutExtension(seasonalFile);
					string mainFile = System.IO.Path.Combine("user", "profiles", name + ".json");
					if (!File.Exists(mainFile) || !IsCopyOfProfile(seasonalFile, mainFile))
					{
						continue;
					}

					string backupDirectory = System.IO.Path.Combine(directory, "copy-backup");
					Directory.CreateDirectory(backupDirectory);
					string backup = System.IO.Path.Combine(backupDirectory, System.IO.Path.GetFileName(seasonalFile));
					File.Move(seasonalFile, backup, true);
					logger.Success(
						"[FikaFixes] Second character: the saved second character for '" + name + "' was a copy of the " +
						"PvE character (same level, XP and quests) - it was moved to 'pve-season/copy-backup' so a " +
						"fresh second character is created.", (Exception)null);
				}
				catch (Exception ex)
				{
					logger.Warning("[FikaFixes] Second character: could not check a seasonal save for being a copy (" +
					               ex.Message + ").", (Exception)null);
				}
			}
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] Second character: could not scan the seasonal saves for copies (" + ex.Message + ").",
				(Exception)null);
		}
	}

	private static bool IsCopyOfProfile(string seasonalPath, string mainPath)
	{
		try
		{
			using JsonDocument seasonal = JsonDocument.Parse(File.ReadAllText(seasonalPath));
			using JsonDocument main = JsonDocument.Parse(File.ReadAllText(mainPath));
			if (!TryReadProgress(seasonal.RootElement, out double seasonalXp, out int seasonalLevel, out int seasonalQuests) ||
			    !TryReadProgress(main.RootElement, out double mainXp, out int mainLevel, out int mainQuests))
			{
				return false;
			}

			return seasonalQuests > 0
			       && seasonalQuests == mainQuests
			       && seasonalLevel == mainLevel
			       && Math.Abs(seasonalXp - mainXp) < 0.5;
		}
		catch
		{
			return false;
		}
	}

	private static bool TryReadProgress(JsonElement root, out double experience, out int level, out int quests)
	{
		experience = 0;
		level = 0;
		quests = 0;
		if (!root.TryGetProperty("characters", out JsonElement characters) ||
		    !characters.TryGetProperty("pmc", out JsonElement pmc))
		{
			return false;
		}

		if (pmc.TryGetProperty("Info", out JsonElement info))
		{
			if (info.TryGetProperty("Experience", out JsonElement xp))
			{
				xp.TryGetDouble(out experience);
			}
			if (info.TryGetProperty("Level", out JsonElement lvl))
			{
				lvl.TryGetInt32(out level);
			}
		}

		if (pmc.TryGetProperty("Quests", out JsonElement questList) && questList.ValueKind == JsonValueKind.Array)
		{
			quests = questList.GetArrayLength();
		}

		return true;
	}

	public void OnProfileSelected(MongoId sessionId, string? uid)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0001: Unknown result type (might be due to invalid IL or missing references)
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		//IL_007d: Unknown result type (might be due to invalid IL or missing references)
		//IL_006a: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00de: Unknown result type (might be due to invalid IL or missing references)
		//IL_019d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0150: Unknown result type (might be due to invalid IL or missing references)
		//IL_0125: Unknown result type (might be due to invalid IL or missing references)
		//IL_0211: Unknown result type (might be due to invalid IL or missing references)
		//IL_01aa: Unknown result type (might be due to invalid IL or missing references)
		//IL_015d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0132: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f1: Unknown result type (might be due to invalid IL or missing references)
		//IL_01b3: Unknown result type (might be due to invalid IL or missing references)
		//IL_016a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0102: Unknown result type (might be due to invalid IL or missing references)
		//IL_010e: Unknown result type (might be due to invalid IL or missing references)
		//IL_011a: Unknown result type (might be due to invalid IL or missing references)
		//IL_028b: Unknown result type (might be due to invalid IL or missing references)
		//IL_01eb: Unknown result type (might be due to invalid IL or missing references)
		//IL_0184: Unknown result type (might be due to invalid IL or missing references)
		//IL_01fc: Unknown result type (might be due to invalid IL or missing references)
		//IL_0208: Unknown result type (might be due to invalid IL or missing references)
		string text = ((object)SeasonalSlotUid(sessionId)).ToString();
		SptProfile val = RawProfile(sessionId);
		object obj;
		if (val == (SptProfile)null)
		{
			obj = null;
		}
		else
		{
			Characters characterData = val.CharacterData;
			if (characterData == (Characters)null)
			{
				obj = null;
			}
			else
			{
				PmcData pmcData = characterData.PmcData;
				if (pmcData == (PmcData)null)
				{
					obj = null;
				}
				else
				{
					MongoId? id = ((BotBase)pmcData).Id;
					obj = (id.HasValue ? ((object)id.GetValueOrDefault()).ToString() : null);
				}
			}
		}
		if (obj == null)
		{
			obj = ((object)sessionId).ToString();
		}
		string text2 = (string)obj;
		bool flag = !string.IsNullOrEmpty(uid) && string.Equals(uid, text, StringComparison.OrdinalIgnoreCase);
		bool flag2 = !string.IsNullOrEmpty(uid) && (string.Equals(uid, text2, StringComparison.OrdinalIgnoreCase) || string.Equals(uid, ((object)sessionId).ToString(), StringComparison.OrdinalIgnoreCase));
		byte value;
		if (flag)
		{
			SptProfile val2 = RawProfile(sessionId);
			if (SeasonalSaveExists(sessionId) && val2 != (SptProfile)null && EnsureSeasonal(sessionId, val2) != (SptProfile)null)
			{
				Activate(sessionId, text);
				ClientUidBySession[sessionId] = text;
				PendingSeasonal.TryRemove(sessionId, out value);
			}
			else if (!SeasonalSaveExists(sessionId))
			{
				PendingSeasonal[sessionId] = 0;
				logger.Success("[FikaFixes] Second character: the second card was picked and there is no second character yet - the create flow runs (character creation), and the second character's save is written from what the player picks.", (Exception)null);
			}
		}
		else if (flag2 && IsActiveSession(sessionId) && !PendingSeasonal.ContainsKey(sessionId))
		{
			if (LastAskedModeBySession.TryGetValue(sessionId, out string value2) && string.Equals(value2, "pve", StringComparison.OrdinalIgnoreCase))
			{
				Deactivate(sessionId);
			}
			else
			{
				SchedulePveSwitchCheck(sessionId);
			}
		}
		if (!IsActiveSession(sessionId) && PendingSeasonal.ContainsKey(sessionId))
		{
			SptProfile val3 = RawProfile(sessionId);
			// A freshly-created base profile still reports IsWiped=true, so the old guard here skipped
			// EnsureSeasonal and no pve-season profile was ever generated for a brand-new account after the
			// season-card create flow. PendingSeasonal already means we are intentionally creating the
			// seasonal character - so attempt to generate it whenever the base profile now exists.
			if (val3 != (SptProfile)null && EnsureSeasonal(sessionId, val3) != (SptProfile)null)
			{
				Activate(sessionId, uid);
				PendingSeasonal.TryRemove(sessionId, out value);
			}
		}
		bool flag3 = IsActiveSession(sessionId);
		logger.Info($"[FikaFixes] Second character: profile/select uid '{uid ?? "<none>"}' - {(flag3 ? "the second character is active" : "the regular character is active")} (second character id '{text}', reports as '{ReportedUid(sessionId) ?? text2}').", (Exception)null);
	}

	/// <summary>
	/// Called right after a create request when this session is waiting on its seasonal character
	/// (PendingSeasonal). The normal /create makes the base (pve) profile - the server then generates the
	/// pve-season character from that freshly-created base here, immediately, instead of waiting for a
	/// client re-select that never arrives on a fresh account. Result: the pve-season character exists
	/// and is active, and the pve (base) character is also generated by the server's own create.
	/// </summary>
	public void CompleteSeasonalAfterCreate(MongoId sessionId, SptProfile? createdMain)
	{
		if (!PendingSeasonal.ContainsKey(sessionId))
		{
			return;
		}
		if (createdMain == (SptProfile)null)
		{
			PendingSeasonal.TryRemove(sessionId, out _);
			return;
		}
		try
		{
			_creationFailed = false;
			if (EnsureSeasonal(sessionId, createdMain) != (SptProfile)null)
			{
				Activate(sessionId, ((object)SeasonalSlotUid(sessionId)).ToString());
				PendingSeasonal.TryRemove(sessionId, out _);
				logger.Success("[FikaFixes] Second character: the pve-season character was generated straight from the create and is being played now.", (Exception)null);
			}
		}
		catch (Exception ex)
		{
			LogPatchProblem("seasonal create completion", ex);
		}
	}

	public void LogSelectionServed(string? regularUid, string? seasonalUid)
	{
		if (SelectionLogged.TryAdd(regularUid + "|" + seasonalUid, 0))
		{
			logger.Info($"[FikaFixes] Second character: selection screen served - regular character '{regularUid}', second character '{seasonalUid}' (both 'available').", (Exception)null);
		}
	}

	public void LogNoCharacterYet(MongoId sessionId)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		if (UnavailableLogged.TryAdd(sessionId, 0))
		{
			logger.Info("[FikaFixes] Second character: this account has no character yet - the PvE and second cards both offer the create flow; the second character is made once the account's character exists.", (Exception)null);
		}
	}

	public bool IsOnSeasonal(MongoId sessionId)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		return IsActiveSession(sessionId);
	}

	public bool IsOnPve(MongoId sessionId)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		if (LastAskedModeBySession.TryGetValue(sessionId, out string value))
		{
			return string.Equals(value, "pve", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	/// <summary>
	/// True when the account's own (PvE) character was picked from a character-selection screen in the
	/// last few seconds - the client announces a real card pick with a 'pve' mode request around its
	/// select. A bare select with no such request (the client re-selects the account's own id by itself
	/// after every raid, with no mode request of its own) is NOT a pick, so it must never be gated by a
	/// password card lock.
	/// </summary>
	public bool WasPvePickRecently(MongoId sessionId)
	{
		if (!LastAskedModeBySession.TryGetValue(sessionId, out string mode)
			|| !string.Equals(mode, "pve", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		return LastAskedModeAtBySession.TryGetValue(sessionId, out DateTimeOffset askedAt)
			&& DateTimeOffset.UtcNow - askedAt <= TimeSpan.FromSeconds(10.0);
	}

	/// <summary>
	/// True when the second (seasonal) character was picked from a character-selection screen in the
	/// last few seconds - the client announces that pick with a 'pvp-season' mode request around its
	/// select. Mirrors WasPvePickRecently so the password gate can tell a genuine seasonal pick (gated)
	/// from a bare select with no such request (the client re-selecting what it already plays, never
	/// gated).
	/// </summary>
	public bool WasSeasonalPickRecently(MongoId sessionId)
	{
		if (!LastAskedModeBySession.TryGetValue(sessionId, out string mode)
			|| !string.Equals(mode, "pvp-season", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		return LastAskedModeAtBySession.TryGetValue(sessionId, out DateTimeOffset askedAt)
			&& DateTimeOffset.UtcNow - askedAt <= TimeSpan.FromSeconds(10.0);
	}

	public void LogSeasonalPickOffered(MongoId sessionId)
	{
		if (PickOfferedLogged.TryAdd(sessionId, 0))
		{
			logger.Success("[FikaFixes] Seasonal modifiers: the second character still has to pick its modifiers - its card is offered as 'empty', so the create flow (the season's trait screen) runs when it is picked.", (Exception)null);
		}
	}

	public void LogCardLock(MongoId sessionId, bool seasonalCardLocked)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		if (UnavailableLogged.TryAdd(sessionId, 0))
		{
			logger.Info("[FikaFixes] Second character: selection screen - " + (seasonalCardLocked ? "the second character is the one being played, so its own card is locked and the PvE card is offered (the swap menu moves between them)" : "the PvE character is the one being played, so its own card is locked and the second card is offered (the swap menu moves between them)"), (Exception)null);
		}
	}

	public void LogCardLockProblem(string reason)
	{
		logger.Warning("[FikaFixes] Second character: could not set the card locks (" + reason + ").", (Exception)null);
	}

	/// <summary>
	/// Records the selection screen's final card state. These are expected states (the card being played
	/// is locked, the other one is offered, a fresh account has no second character yet) - logging them
	/// as warnings made a healthy screen look broken. Logged once per state change, at info level.
	/// </summary>
	public void LogCardState(MongoId sessionId, string state)
	{
		if (CardStateLogged.TryGetValue(sessionId, out string? previous) &&
		    string.Equals(previous, state, StringComparison.Ordinal))
		{
			return;
		}

		CardStateLogged[sessionId] = state;
		logger.Info("[FikaFixes] Second character: selection screen - " + state + ".", (Exception)null);
	}

	public void LogSeasonalNeedsCreation(MongoId sessionId)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		if (UnavailableLogged.TryAdd(sessionId, 0))
		{
			logger.Success("[FikaFixes] Second character: this account has a character but no second one - the second card offers creation, so the game runs the create flow (character creation) when it is picked.", (Exception)null);
		}
	}

	public void LogSeasonalUnavailable(MongoId sessionId)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		if (UnavailableLogged.TryAdd(sessionId, 0))
		{
			logger.Warning("[FikaFixes] Second character: the second card was left as the server sent it - the second character could not be loaded or created (see the lines above).", (Exception)null);
		}
	}

	internal void LogPatchProblem(string patch, Exception ex)
	{
		logger.Warning($"[FikaFixes] Second character: {patch} hit an unexpected error ({ex.Message}).", (Exception)null);
	}

	internal void LogStatusReported(MongoId sessionId, string uid)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		if (StatusReported.TryAdd(sessionId, 0))
		{
			logger.Info("[FikaFixes] Second character: profile/status reports the second character as '" + uid + "'.", (Exception)null);
		}
	}

	public void OnGameModeAsked(MongoId sessionId, string? askedMode, GameModeResponse response)
	{
		//IL_004b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0008: Unknown result type (might be due to invalid IL or missing references)
		//IL_0022: Unknown result type (might be due to invalid IL or missing references)
		//IL_002d: Unknown result type (might be due to invalid IL or missing references)
		//IL_003b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0065: Unknown result type (might be due to invalid IL or missing references)
		//IL_006e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0091: Unknown result type (might be due to invalid IL or missing references)
		//IL_007a: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ee: Unknown result type (might be due to invalid IL or missing references)
		//IL_0115: Unknown result type (might be due to invalid IL or missing references)
		//IL_00fb: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ca: Unknown result type (might be due to invalid IL or missing references)
		//IL_0125: Unknown result type (might be due to invalid IL or missing references)
		//IL_0126: Unknown result type (might be due to invalid IL or missing references)
		//IL_0127: Unknown result type (might be due to invalid IL or missing references)
		byte value;
		if (string.IsNullOrEmpty(askedMode))
		{
			if (IsActiveSession(sessionId))
			{
				logger.Info("[FikaFixes] Second character: a new session started - the active slot was reset to the account's own character.", (Exception)null);
			}
			Deactivate(sessionId);
			PendingSeasonal.TryRemove(sessionId, out value);
			LastAskedModeBySession.TryRemove(sessionId, out string _);
		}
		else
		{
			LastAskedModeBySession[sessionId] = askedMode;
			LastAskedModeAtBySession[sessionId] = DateTimeOffset.UtcNow;
		}
		if (string.Equals(askedMode, "pve", StringComparison.OrdinalIgnoreCase))
		{
			TraitSetup.OnMode(sessionId, askedMode);
			PendingSeasonal.TryRemove(sessionId, out value);
			if (IsActiveSession(sessionId))
			{
				Deactivate(sessionId);
			}
		}
		else
		{
			if (!string.Equals(askedMode, "pvp-season", StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			SptProfile val = RawProfile(sessionId);
			if (val != (SptProfile)null)
			{
				var profileInfo = val.ProfileInfo;
				if (profileInfo != null && profileInfo.IsWiped == true)
				{
					PendingSeasonal[sessionId] = 0;
					response.GameMode = "pvp-season";
					logger.Success("[FikaFixes] Second character: the second card was picked on an account with no character yet - answering the game's mode and waiting for the create flow to finish.", (Exception)null);
				}
				else if (!SeasonalSaveExists(sessionId))
				{
					PendingSeasonal[sessionId] = 0;
					logger.Success("[FikaFixes] Second character: the second card was asked for and there is no second character yet - the create flow runs (character creation), and the save is written from what the player picks.", (Exception)null);
				}
				else if (EnsureSeasonal(sessionId, val) != (SptProfile)null)
				{
					Activate(sessionId, ((object)SeasonalSlotUid(sessionId)).ToString());
					response.GameMode = "pvp-season";
					logger.Success("[FikaFixes] Second character: the client asked for the second card - answering the game's mode and switching the session to the second character.", (Exception)null);
				}
			}
			// The season's personal (red/green) modifiers are picked during the create flow. This runs after
			// the switch above on purpose: the second character's save has to be loaded (and the session on
			// it) before it can be told that it still has to pick. (2.12.6's TraitSetup.)
			if (TraitSetup.OnMode(sessionId, askedMode))
			{
				logger.Success("[FikaFixes] Seasonal modifiers: the second character still has to pick its modifiers - its card is offered as 'empty' so the create flow (the season's trait screen) runs when it is picked.", (Exception)null);
			}
		}
	}

	private void Activate(MongoId sessionId, string? clientUid)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00bf: Unknown result type (might be due to invalid IL or missing references)
		//IL_0116: Unknown result type (might be due to invalid IL or missing references)
		//IL_0142: Unknown result type (might be due to invalid IL or missing references)
		//IL_0143: Unknown result type (might be due to invalid IL or missing references)
		//IL_0030: Unknown result type (might be due to invalid IL or missing references)
		//IL_0152: Unknown result type (might be due to invalid IL or missing references)
		//IL_0059: Unknown result type (might be due to invalid IL or missing references)
		if (ActiveSessions.ContainsKey(sessionId))
		{
			return;
		}
		if (!SeasonalKeyBySession.TryGetValue(sessionId, out var value))
		{
			logger.Warning("[FikaFixes] Second character: the second character is not loaded - staying on the regular character.", (Exception)null);
			return;
		}
		SptProfile val = RawProfile(value);
		if (val == (SptProfile)null)
		{
			logger.Warning("[FikaFixes] Second character: the second character is not loaded - staying on the regular character.", (Exception)null);
			return;
		}
		try
		{
			saveServer.SaveProfileAsync(sessionId, default(CancellationToken)).GetAwaiter().GetResult();
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] Second character: could not save the regular character before switching (" + ex.Message + ").", (Exception)null);
		}
		ActiveSessions[sessionId] = 0;
		string value2 = ((object)sessionId/*cast due to constrained. prefix*/).ToString();
		ClientUidBySession[sessionId] = value2;
		logger.Success($"[FikaFixes] Second character: now playing the second character ({Nickname(val)}). Reported as '{value2}'. Its save: {System.IO.Path.Combine("user/profiles/pve-season", ((object)sessionId).ToString() + ".json")}", (Exception)null);
		SeasonalSystems? instance = SeasonalSystems.Instance;
		if (instance == null)
		{
			return;
		}
		Characters characterData = val.CharacterData;
		if (!instance.EnsurePerkMails(sessionId, (characterData != null) ? characterData.PmcData : null))
		{
			return;
		}
		try
		{
			saveServer.SaveProfileAsync(sessionId, default(CancellationToken)).GetAwaiter().GetResult();
		}
		catch (Exception ex2)
		{
			logger.Warning("[FikaFixes] Second character: could not save after the modifier mail (" + ex2.Message + ").", (Exception)null);
		}
	}

	/// <summary>
	/// A select of the account's own id while the second character is active is one of two things, and
	/// they need opposite answers:
	///
	///   - the client's own re-select after a raid: the client re-selects the account's own id by itself,
	///     with no mode request of its own, and then re-reads the profile from the server - the second
	///     character's save. Following it here would drop the player off the second character mid-play
	///     (that is why the select used to be ignored outright),
	///   - the player picking the account's own (PvE) card in the swap menu: the client announces the
	///     pick with a 'pve' mode request around the select, and then plays the account's own character
	///     with its own inventory. Ignoring that select leaves the client on the PvE character's
	///     inventory while the server keeps serving the second character's save - and every trade after
	///     it fails with "Unable to pay with stack: ..., it does not exist in the players inventory"
	///     (the same for any item operation the two sides disagree about).
	///
	/// So the select is not answered at once: a short wait lets the 'pve' mode request that belongs to a
	/// real card pick arrive (it comes with the select), and only then is the switch honoured.
	/// </summary>
	private void SchedulePveSwitchCheck(MongoId sessionId)
	{
		if (!PveSwitchChecks.TryAdd(sessionId, 0))
		{
			return;
		}
		MongoId session = sessionId;
		Task.Run(async delegate
		{
			try
			{
				await Task.Delay(2500).ConfigureAwait(continueOnCapturedContext: false);
				// Only a 'pve' request that came with (or just before) the select counts - a stale one from an
				// earlier login must not drop the player off the second character.
				bool askedPve = LastAskedModeBySession.TryGetValue(session, out string value) && string.Equals(value, "pve", StringComparison.OrdinalIgnoreCase) && LastAskedModeAtBySession.TryGetValue(session, out DateTimeOffset askedAt) && DateTimeOffset.UtcNow - askedAt <= TimeSpan.FromSeconds(10.0);
				if (askedPve && IsActiveSession(session))
				{
					Deactivate(session);
					logger.Success("[FikaFixes] Second character: the client asked for the pve mode around its select - switching back to the account's own character (that is the character the client is playing).", (Exception)null);
				}
				else
				{
					logger.Info("[FikaFixes] Second character: the account's own id was selected while the second character is active and no pve mode request came with it - staying on the second character (this is the client's own re-select, so the profile it reads is the second character's).", (Exception)null);
				}
			}
			catch
			{
			}
			finally
			{
				PveSwitchChecks.TryRemove(session, out byte _);
			}
		});
	}

	private void Deactivate(MongoId sessionId)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_0015: Unknown result type (might be due to invalid IL or missing references)
		//IL_0023: Unknown result type (might be due to invalid IL or missing references)
		//IL_0033: Unknown result type (might be due to invalid IL or missing references)
		//IL_008b: Unknown result type (might be due to invalid IL or missing references)
		if (!ActiveSessions.TryRemove(sessionId, out var _))
		{
			return;
		}
		ClientUidBySession.TryRemove(sessionId, out string _);
		if (SeasonalKeyBySession.TryGetValue(sessionId, out var value3))
		{
			try
			{
				saveServer.SaveProfileAsync(value3, default(CancellationToken)).GetAwaiter().GetResult();
			}
			catch (Exception ex)
			{
				logger.Warning("[FikaFixes] Second character: could not save the second character (" + ex.Message + ").", (Exception)null);
			}
		}
		logger.Info("[FikaFixes] Second character: back to the regular character.", (Exception)null);
		try
		{
			ProcessWipeMarker(sessionId);
		}
		catch
		{
		}
	}

	/// <summary>
	/// The season's modifiers are applied to the second character, not stripped: the season's common
	/// modifiers (they apply to every character of the season) plus whatever was picked while the
	/// character was created. This is what makes the season's modifier effects live again - the Kappa
	/// Protocol mail (the Kappa secure container) and the Street Tax mail among them. Ids the season does
	/// not know are simply not added.
	/// </summary>
	private void ApplySeasonModifiers(SptProfile? profile, MongoId sessionId)
	{
		//IL_002b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0031: Expected Obj, but got Unknown
		//IL_01c5: Unknown result type (might be due to invalid IL or missing references)
		object obj;
		if (profile == (SptProfile)null)
		{
			obj = null;
		}
		else
		{
			Characters characterData = profile.CharacterData;
			obj = ((characterData != (Characters)null) ? characterData.PmcData : null);
		}
		PmcData val = (PmcData)obj;
		if (val == (PmcData)null)
		{
			return;
		}
		try
		{
			var info = ((BotBase)val).Info;
			if (info != null && info.Nickname != null && info.Nickname.EndsWith("-seasonal", StringComparison.OrdinalIgnoreCase))
			{
				string text = info.Nickname.Substring(0, info.Nickname.Length - "-seasonal".Length) + "-2";
				logger.Success("[FikaFixes] Second character: the old name '" + info.Nickname + "' was replaced with '" + text + "'.", (Exception)null);
				info.Nickname = text;
				if (info.LowerNickname != null && info.LowerNickname.EndsWith("-seasonal", StringComparison.OrdinalIgnoreCase))
				{
					info.LowerNickname = info.LowerNickname.Substring(0, info.LowerNickname.Length - "-seasonal".Length) + "-2";
				}
			}
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] Second character: could not tidy the old name (" + ex.Message + ").", (Exception)null);
		}
		if (((BotBase)val).SeasonalPerks == null)
		{
			List<MongoId> list = (((BotBase)val).SeasonalPerks = new List<MongoId>());
		}
		List<MongoId> seasonalPerks = ((BotBase)val).SeasonalPerks;
		int num = 0;
		foreach (SeasonalPerk item in seasonTable.Perks.Common)
		{
			if (!seasonalPerks.Contains(item.Id))
			{
				seasonalPerks.Add(item.Id);
				num++;
			}
		}
		if (num > 0 && CommonModifiersLogged.TryAdd(sessionId, 0))
		{
			logger.Success($"[FikaFixes] Second character: the season's {num} common modifier(s) are now active on the second character (they apply to every character of the season).", (Exception)null);
		}
		if (!CreationPicksBySession.TryRemove(sessionId, out List<MongoId> value))
		{
			return;
		}
		Dictionary<MongoId, SeasonalPerk> dictionary = SeasonModifierIndex();
		int num2 = 0;
		foreach (MongoId item2 in value)
		{
			if (dictionary.ContainsKey(item2) && !seasonalPerks.Contains(item2))
			{
				seasonalPerks.Add(item2);
				num2++;
			}
		}
		if (num2 > 0)
		{
			logger.Success($"[FikaFixes] Second character: {num2} modifier(s) picked while creating the character were applied to it.", (Exception)null);
		}
	}

	private Dictionary<MongoId, SeasonalPerk> SeasonModifierIndex()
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

	internal static bool HasPendingSeasonal(MongoId sessionId)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		return PendingSeasonal.ContainsKey(sessionId);
	}

	public SptProfile? ProfileForSlotUid(MongoId uid)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_0014: Unknown result type (might be due to invalid IL or missing references)
		//IL_0021: Unknown result type (might be due to invalid IL or missing references)
		if (!SessionBySlotUid.TryGetValue(uid, out var value) || !SeasonalKeyBySession.TryGetValue(value, out var value2))
		{
			return null;
		}
		return RawProfile(value2);
	}

	public void RememberCreationPicks(MongoId sessionId, IEnumerable<string?> values, string source)
	{
		//IL_009d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0109: Unknown result type (might be due to invalid IL or missing references)
		//IL_0114: Unknown result type (might be due to invalid IL or missing references)
		//IL_0053: Unknown result type (might be due to invalid IL or missing references)
		//IL_0058: Unknown result type (might be due to invalid IL or missing references)
		//IL_0129: Unknown result type (might be due to invalid IL or missing references)
		//IL_0060: Unknown result type (might be due to invalid IL or missing references)
		//IL_006a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0074: Unknown result type (might be due to invalid IL or missing references)
		Dictionary<MongoId, SeasonalPerk> dictionary = SeasonModifierIndex();
		List<MongoId> list = new List<MongoId>();
		foreach (string value2 in values)
		{
			if (value2 != null && value2.Length == 24 && value2.All(char.IsAsciiHexDigit))
			{
				MongoId val;
				try
				{
					val = new MongoId(value2);
				}
				catch
				{
					continue;
				}
				if (dictionary.ContainsKey(val) && !list.Contains(val))
				{
					list.Add(val);
				}
			}
		}
		if (list.Count == 0)
		{
			return;
		}
		CreationPicksBySession[sessionId] = list;
		logger.Success($"[FikaFixes] Second character: {list.Count} modifier(s) picked in the character creation ({source}) " + "were noted but are not applied - the character stays a plain PvE one.", (Exception)null);
		if (SeasonalKeyBySession.TryGetValue(sessionId, out var value))
		{
			SptProfile val2 = RawProfile(value);
			if (val2 != (SptProfile)null)
			{
				ApplySeasonModifiers(val2, sessionId);
			}
		}
	}

	public SptProfile? EnsureSeasonal(MongoId sessionId, SptProfile main)
	{
		//IL_0037: Unknown result type (might be due to invalid IL or missing references)
		//IL_0057: Unknown result type (might be due to invalid IL or missing references)
		//IL_0224: Unknown result type (might be due to invalid IL or missing references)
		//IL_0065: Unknown result type (might be due to invalid IL or missing references)
		//IL_00bb: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d8: Unknown result type (might be due to invalid IL or missing references)
		//IL_0078: Unknown result type (might be due to invalid IL or missing references)
		//IL_017d: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f4: Unknown result type (might be due to invalid IL or missing references)
		//IL_0192: Unknown result type (might be due to invalid IL or missing references)
		//IL_01fc: Unknown result type (might be due to invalid IL or missing references)
		if ((object)ProfilesField == null)
		{
			logger.Warning("[FikaFixes] Second character: the server's profile storage is not reachable - the second character is disabled for this run.", (Exception)null);
			_creationFailed = true;
			return null;
		}
		string text = System.IO.Path.Combine("user", "profiles", "pve-season");
		string text2 = System.IO.Path.Combine(text, ((object)sessionId).ToString() + ".json");
		if (SeasonalKeyBySession.TryGetValue(sessionId, out var value))
		{
			SptProfile val = RawProfile(value);
			if (val != (SptProfile)null)
			{
				ProcessWipeMarker(sessionId);
				ApplyAccountEdition(val, main);
				EnsureTutorialOffered(val);
				Characters characterData = val.CharacterData;
				RepairEscapeQuestState((characterData != (Characters)null) ? characterData.PmcData : null);
				EnsureTourStepCounted(val);
				NormalizeSeasonalProfile(val, sessionId);
				return val;
			}
			SeasonalKeyBySession.TryRemove(sessionId, out var value2);
			SessionBySeasonalKey.TryRemove(value, out value2);
			SessionBySlotUid.TryRemove(SeasonalSlotUid(sessionId), out value2);
			if (val != (SptProfile)null && !ActiveSessions.ContainsKey(sessionId))
			{
				logger.Success("[FikaFixes] Second character: the second character's save file is gone - it was wiped.", (Exception)null);
			}
		}
		string text3 = text;
		string text4 = text2;
		try
		{
			Directory.CreateDirectory(text3);
		}
		catch (Exception ex)
		{
			logger.Error($"[FikaFixes] Second character: could not create '{text3}' ({ex.Message}).", (Exception)null);
			return null;
		}
		ProcessWipeMarker(sessionId);
		if (File.Exists(text4))
		{
			SptProfile val2 = TryLoadSeasonal(text4, sessionId);
			if (val2 != (SptProfile)null)
			{
				ApplyAccountEdition(val2, main);
				EnsureTutorialOffered(val2);
				Characters characterData2 = val2.CharacterData;
				RepairEscapeQuestState((characterData2 != (Characters)null) ? characterData2.PmcData : null);
				EnsureTourStepCounted(val2);
				NormalizeSeasonalProfile(val2, sessionId);
				return val2;
			}
			logger.Warning("[FikaFixes] Second character: '" + text4 + "' is not a usable profile - it was moved to '<name>.corrupt.json' and a fresh second character is created.", (Exception)null);
			try
			{
				File.Move(text4, System.IO.Path.Combine(text3, ((object)sessionId).ToString() + ".corrupt.json"), overwrite: true);
			}
			catch
			{
			}
		}
		SptProfile val3 = CreateSeasonal(text4, sessionId, main);
		ApplyAccountEdition(val3, main);
		Characters characterData3 = val3.CharacterData;
		RepairEscapeQuestState((characterData3 != (Characters)null) ? characterData3.PmcData : null);
		EnsureTourStepCounted(val3);
		return val3;
	}

	internal void ApplyAccountEdition(SptProfile? seasonal, SptProfile? main)
	{
		//IL_002b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0031: Expected Obj, but got Unknown
		//IL_0310: Unknown result type (might be due to invalid IL or missing references)
		//IL_0312: Unknown result type (might be due to invalid IL or missing references)
		//IL_031a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0390: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			object obj;
			if (seasonal == (SptProfile)null)
			{
				obj = null;
			}
			else
			{
				Characters characterData = seasonal.CharacterData;
				obj = ((characterData != (Characters)null) ? characterData.PmcData : null);
			}
			PmcData val = (PmcData)obj;
			object obj2;
			if (main == (SptProfile)null)
			{
				obj2 = null;
			}
			else
			{
				var profileInfo = main.ProfileInfo;
				obj2 = ((profileInfo != null) ? profileInfo.Edition : null);
			}
			string text = (string)obj2;
			if (seasonal == (SptProfile)null || val == (PmcData)null || string.IsNullOrEmpty(text))
			{
				return;
			}
			ProfileHelper val2 = profileHelper;
			var info = ((BotBase)val).Info;
			TemplateSide profileTemplateForSide = val2.GetProfileTemplateForSide(text, ((info != null) ? info.Side : null) ?? string.Empty);
			if (profileTemplateForSide == (TemplateSide)null)
			{
				return;
			}
			List<string> list = new List<string>();
			if (seasonal.ProfileInfo != null && !string.Equals(seasonal.ProfileInfo.Edition, text, StringComparison.OrdinalIgnoreCase))
			{
				seasonal.ProfileInfo.Edition = text;
				list.Add("edition '" + text + "'");
			}
			bool flag = false;
			PmcData character = profileTemplateForSide.Character;
			object obj3;
			if (character == (PmcData)null)
			{
				obj3 = null;
			}
			else
			{
				var info2 = ((BotBase)character).Info;
				obj3 = ((info2 != null) ? info2.GameVersion : null);
			}
			string text2 = (string)obj3;
			if (((BotBase)val).Info != null && !string.IsNullOrEmpty(text2) && !string.Equals(((BotBase)val).Info.GameVersion, text2, StringComparison.OrdinalIgnoreCase))
			{
				((BotBase)val).Info.GameVersion = text2;
				flag = true;
				list.Add("game version '" + text2 + "'");
			}
			int num = 0;
			PmcData character2 = profileTemplateForSide.Character;
			List<Bonus> list2 = ((character2 != (PmcData)null) ? ((BotBase)character2).Bonuses : null);
			if (list2 != null && list2.Count > 0)
			{
				PmcData val3 = val;
				if (((BotBase)val3).Bonuses == null)
				{
					List<Bonus> list3 = (((BotBase)val3).Bonuses = new List<Bonus>());
					List<Bonus> list5 = list3;
				}
				foreach (Bonus bonus in list2)
				{
					if (!((BotBase)val).Bonuses.Any((Bonus existing) =>
					{
						//IL_0001: Unknown result type (might be due to invalid IL or missing references)
						//IL_000c: Unknown result type (might be due to invalid IL or missing references)
						return existing.Id == bonus.Id;
					}))
					{
						((BotBase)val).Bonuses.Add(bonus);
						num++;
					}
				}
			}
			if (num > 0)
			{
				list.Add($"{num} bonus(es) (stash size and the like)");
			}
			int num2 = 0;
			ProfileTraderTemplate trader = profileTemplateForSide.Trader;
			Dictionary<string, double?> dictionary = ((trader != (ProfileTraderTemplate)null) ? trader.InitialStanding : null);
			if (dictionary != null && dictionary.Count > 0)
			{
				Dictionary<MongoId, TraderInfo> tradersInfo = ((BotBase)val).TradersInfo;
				if (tradersInfo != null && tradersInfo.Count > 0)
				{
					foreach (var (val6, val7) in tradersInfo)
					{
						double? num3;
						if (dictionary.TryGetValue(((object)val6).ToString(), out var value))
						{
							num3 = value;
						}
						else
						{
							num3 = (dictionary.TryGetValue("default", out var value2) ? value2 : ((double?)null));
						}
						if (num3.HasValue && !(val7.Standing.GetValueOrDefault() >= num3.Value))
						{
							val7.Standing = num3.Value;
							traderHelper.LevelUp(val6, val);
							num2++;
						}
					}
				}
			}
			if (num2 > 0)
			{
				list.Add($"{num2} trader standing base(s)");
			}
			List<MongoId> suits = profileTemplateForSide.Suits;
			if (suits != null && suits.Count > 0)
			{
				int num4 = seasonal.CustomisationUnlocks?.Count ?? 0;
				FullProfileExtensions.AddSuitsToProfile(seasonal, (IEnumerable<MongoId>)suits);
				int num5 = seasonal.CustomisationUnlocks?.Count ?? 0;
				if (num5 > num4)
				{
					list.Add($"{num5 - num4} clothing unlock(s)");
				}
			}
			if (flag)
			{
				if (seasonal.CustomisationUnlocks == null)
				{
					List<CustomisationStorage> list6 = (seasonal.CustomisationUnlocks = new List<CustomisationStorage>());
					List<CustomisationStorage> list8 = list6;
				}
				int count = seasonal.CustomisationUnlocks.Count;
				FullProfileExtensions.AddCustomisationUnlocksToProfile(seasonal);
				if (seasonal.CustomisationUnlocks.Count > count)
				{
					list.Add($"{seasonal.CustomisationUnlocks.Count - count} customisation(s)");
				}
			}
			if (list.Count > 0)
			{
				logger.Success("[FikaFixes] Second character: the account's edition is applied to the second character (" + string.Join(", ", list) + "). Its starting kit comes with a fresh creation.", (Exception)null);
			}
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] Second character: could not apply the account's edition (" + ex.Message + ").", (Exception)null);
		}
	}

	internal static string DescribeStoryState(PmcData? pmc)
	{
		//IL_0053: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b8: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f2: Unknown result type (might be due to invalid IL or missing references)
		if (pmc == (PmcData)null)
		{
			return "no profile";
		}
		List<QuestStatus> quests = ((BotBase)pmc).Quests;
		object obj;
		if (quests == null)
		{
			obj = null;
		}
		else
		{
			QuestStatus val = quests.FirstOrDefault((QuestStatus quest) =>
			{
				//IL_0001: Unknown result type (might be due to invalid IL or missing references)
				//IL_0006: Unknown result type (might be due to invalid IL or missing references)
				return quest.QId == EscapeQuestId;
			});
			obj = ((val != (QuestStatus)null) ? ((object)val.Status).ToString() : null);
		}
		if (obj == null)
		{
			obj = "not in the profile";
		}
		string value = (string)obj;
		List<QuestStatus> quests2 = ((BotBase)pmc).Quests;
		object obj2;
		if (quests2 == null)
		{
			obj2 = null;
		}
		else
		{
			QuestStatus val2 = quests2.FirstOrDefault((QuestStatus quest) =>
			{
				//IL_0001: Unknown result type (might be due to invalid IL or missing references)
				//IL_0006: Unknown result type (might be due to invalid IL or missing references)
				return quest.QId == TourQuestId;
			});
			obj2 = ((val2 != (QuestStatus)null) ? ((object)val2.Status).ToString() : null);
		}
		if (obj2 == null)
		{
			obj2 = "not in the profile";
		}
		string value2 = (string)obj2;
		string value3 = "none";
		if (((BotBase)pmc).TaskConditionCounters != null && ((BotBase)pmc).TaskConditionCounters.TryGetValue(EscapeCounterId, out var value4))
		{
			value3 = ((value4 == (TaskConditionCounter)null) ? null : value4.Value?.ToString()) ?? "0";
		}
		return $"escape quest: {value}, Tour: {value2}, escape condition counter: {value3}";
	}

	internal bool RepairEscapeQuestState(PmcData? pmc)
	{
		//IL_004c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		//IL_0052: Unknown result type (might be due to invalid IL or missing references)
		//IL_0054: Unknown result type (might be due to invalid IL or missing references)
		//IL_0056: Invalid comparison between Unknown and I4
		try
		{
			QuestStatus val = ((pmc == (PmcData)null) ? null : ((BotBase)pmc).Quests?.FirstOrDefault((QuestStatus entry) =>
			{
				//IL_0001: Unknown result type (might be due to invalid IL or missing references)
				//IL_0006: Unknown result type (might be due to invalid IL or missing references)
				return entry.QId == EscapeQuestId;
			}));
			if (val == (QuestStatus)null)
			{
				return false;
			}
			QuestStatusEnum status = val.Status;
			if ((int)status - 5 > 3)
			{
				return false;
			}
			val.Status = (QuestStatusEnum)4;
			logger.Success("[FikaFixes] Second character: the Tour's escape quest was found failed and was set back to success (it is not restartable - the escape has been played). Story state: " + DescribeStoryState(pmc), (Exception)null);
			return true;
		}
		catch
		{
			return false;
		}
	}

	/// <summary>
	/// Credits the Tour's first step ("Escape Ground Zero") on a character whose tutorial has been
	/// played.
	///
	/// The step hangs on the escape quest (6895bbb0e7dac53c7c08797b) and its escape condition counter
	/// (6895bc04162304804bdc056e); the Tour chapter (68cbd33676fe74b1e80bfd91) only ticks when that
	/// quest reads "success". The server's own end-of-raid handling returns early for the tutorial map,
	/// so nothing credited it: the counter was never created (only an existing counter was ever bumped)
	/// and the quest stayed on "started" - which is why the Tour still read "Escape Ground Zero: not
	/// complete" after the tutorial had been played.
	///
	/// Only a character whose tutorial is marked done (SptData.TutorialCompleted, which the tutorial
	/// raid's end sets) is credited - a character that has not played the Tour is left untouched. Every
	/// change is idempotent, so a save that already has the step is left alone.
	/// </summary>
	internal bool EnsureTourStepCounted(SptProfile? profile)
	{
		try
		{
			Spt val = ((profile == (SptProfile)null) ? null : profile.SptData);
			if (val == (Spt)null || val.TutorialCompleted != true)
			{
				return false;
			}
			Characters characterData = profile.CharacterData;
			PmcData val2 = ((characterData == (Characters)null) ? null : characterData.PmcData);
			if (val2 == (PmcData)null)
			{
				return false;
			}
			bool flag = false;
			PmcData val3 = val2;
			if (((BotBase)val3).Quests == null)
			{
				List<QuestStatus> list = (((BotBase)val3).Quests = new List<QuestStatus>());
				List<QuestStatus> list2 = list;
			}
			List<QuestStatus> quests = ((BotBase)val2).Quests;
			QuestStatus val4 = quests.FirstOrDefault((QuestStatus entry) =>
			{
				return entry.QId == EscapeQuestId;
			});
			if (val4 == (QuestStatus)null)
			{
				long num = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
				val4 = new QuestStatus
				{
					QId = EscapeQuestId,
					StartTime = num,
					Status = (QuestStatusEnum)4,
					StatusTimers = new Dictionary<QuestStatusEnum, double> { { (QuestStatusEnum)4, num } }
				};
				quests.Add(val4);
				flag = true;
			}
			else if ((int)val4.Status != 4)
			{
				val4.Status = (QuestStatusEnum)4;
				flag = true;
			}
			if (val4.CompletedConditions == null)
			{
				List<string> list3 = (val4.CompletedConditions = new List<string>());
				List<string> list4 = list3;
			}
			if (!val4.CompletedConditions.Contains("6895bc04162304804bdc056e"))
			{
				val4.CompletedConditions.Add("6895bc04162304804bdc056e");
				flag = true;
			}
			PmcData val5 = val2;
			if (((BotBase)val5).TaskConditionCounters == null)
			{
				Dictionary<MongoId, TaskConditionCounter> dictionary = (((BotBase)val5).TaskConditionCounters = new Dictionary<MongoId, TaskConditionCounter>());
				Dictionary<MongoId, TaskConditionCounter> dictionary2 = dictionary;
			}
			if (!((BotBase)val2).TaskConditionCounters.TryGetValue(EscapeCounterId, out var value) || value == (TaskConditionCounter)null)
			{
				((BotBase)val2).TaskConditionCounters[EscapeCounterId] = new TaskConditionCounter
				{
					Id = EscapeCounterId,
					Value = 1
				};
				flag = true;
			}
			else if ((value.Value ?? 0) < 1)
			{
				value.Value = 1;
				flag = true;
			}
			QuestStatus val6 = quests.FirstOrDefault((QuestStatus entry) =>
			{
				return entry.QId == TourQuestId;
			});
			if (val6 != (QuestStatus)null)
			{
				if (val6.CompletedConditions == null)
				{
					List<string> list5 = (val6.CompletedConditions = new List<string>());
					List<string> list6 = list5;
				}
				if (!val6.CompletedConditions.Contains("68cbeac5899cedfea6c6ef1b"))
				{
					val6.CompletedConditions.Add("68cbeac5899cedfea6c6ef1b");
					flag = true;
				}
			}

			// An earlier build handed the Tour's two continuation quests out here - the Therapist's payout
			// (250 000 RUB) and Ragman's "interchange scouting" - as soon as the escape step read success.
			// Both are story-granted: no trader offers them and they are in no quest chain (2.12.6, the
			// build the Tour is ported from, never handed them out either). Handing them out here made the
			// Tour's NEXT step appear right after the escape - and read as already satisfied, since the
			// money is simply in the stash - while only the escape step had been played. They are taken back
			// once, so the Tour's own ordering is left alone.
			if (val.ReceivedGifts?.Any((ReceivedGift gift) => gift.GiftId == "fikafixes:tour-continuation-taken-back") != true)
			{
				int takenBack = quests.RemoveAll((QuestStatus entry) =>
					(entry.QId == new MongoId("6895bed8e7dac53c7c08797d") || entry.QId == new MongoId("6895bf0872e2151e9e0a59fa"))
					&& (int)entry.Status == 2
					&& (entry.CompletedConditions == null || entry.CompletedConditions.Count == 0));
				if (val.ReceivedGifts == null)
				{
					val.ReceivedGifts = new List<ReceivedGift>();
				}
				val.ReceivedGifts.Add(new ReceivedGift
				{
					GiftId = "fikafixes:tour-continuation-taken-back",
					Current = 1,
					TimestampLastAccepted = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
				});
				flag = true;
				logger.Success("[FikaFixes] Second character: " + takenBack + " Tour continuation quest(s) an earlier build handed out early were taken back - the Tour's next step is the story's to give, not this mod's.", (Exception)null);
			}

			if (flag)
			{
				logger.Success("[FikaFixes] Second character: the Tour's first step was credited - the escape quest is complete and the escape counter is set (the tutorial has been played). Story state: " + DescribeStoryState(val2), (Exception)null);
			}
			return flag;
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] Second character: the Tour's first step could not be credited (" + ex.Message + ").", (Exception)null);
			return false;
		}
	}

	internal void EnsureBeginnerTradersUnlocked(SptProfile? seasonal, MongoId sessionId)
	{
		//IL_002b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0031: Expected Obj, but got Unknown
		//IL_005e: Unknown result type (might be due to invalid IL or missing references)
		//IL_006a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0077: Unknown result type (might be due to invalid IL or missing references)
		//IL_0099: Unknown result type (might be due to invalid IL or missing references)
		//IL_0081: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a4: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a5: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ae: Unknown result type (might be due to invalid IL or missing references)
		//IL_010c: Unknown result type (might be due to invalid IL or missing references)
		//IL_010d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0114: Unknown result type (might be due to invalid IL or missing references)
		//IL_0116: Unknown result type (might be due to invalid IL or missing references)
		//IL_012a: Unknown result type (might be due to invalid IL or missing references)
		//IL_012f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0137: Unknown result type (might be due to invalid IL or missing references)
		//IL_0163: Unknown result type (might be due to invalid IL or missing references)
		//IL_016e: Unknown result type (might be due to invalid IL or missing references)
		object obj;
		if (seasonal == (SptProfile)null)
		{
			obj = null;
		}
		else
		{
			Characters characterData = seasonal.CharacterData;
			obj = ((characterData != (Characters)null) ? characterData.PmcData : null);
		}
		PmcData val = (PmcData)obj;
		if (val == (PmcData)null)
		{
			return;
		}
		PmcData val2 = val;
		if (((BotBase)val2).TradersInfo == null)
		{
			Dictionary<MongoId, TraderInfo> dictionary = (((BotBase)val2).TradersInfo = new Dictionary<MongoId, TraderInfo>());
			Dictionary<MongoId, TraderInfo> dictionary3 = dictionary;
		}
		MongoId val3 = new MongoId("54cb57776803fa99248b456e");
		MongoId val4 = new MongoId("5ac3b934156ae10c4430e83c");
		List<MongoId> list = new List<MongoId>();
		if (UnlockTraderIfLocked(val, val3))
		{
			list.Add(val3);
			logger.Success("[FikaFixes] Second character: the beginner trader (Therapist) is unlocked on the second character.", (Exception)null);
		}
		if (UnlockTraderIfLocked(val, val4))
		{
			list.Add(val4);
			logger.Success("[FikaFixes] Second character: the beginner trader (Ragman) is unlocked on the second character.", (Exception)null);
		}
		List<QuestStatus> quests = ((BotBase)val).Quests;
		if (quests != null && quests.Any((QuestStatus quest) =>
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_0006: Unknown result type (might be due to invalid IL or missing references)
			//IL_0013: Unknown result type (might be due to invalid IL or missing references)
			//IL_0019: Invalid comparison between Unknown and I4
			return quest.QId == EscapeQuestId && (int)quest.Status == 4;
		}) && ((BotBase)val).TradersInfo != null)
		{
			bool flag = false;
			MongoId[] array = new MongoId[2] { val3, val4 };
			MongoId[] array2 = array;
			foreach (MongoId val5 in array2)
			{
				if (((BotBase)val).TradersInfo.TryGetValue(val5, out var value) && value.DialogueAvailable != true)
				{
					value.DialogueAvailable = true;
					if (!list.Contains(val5))
					{
						list.Add(val5);
					}
					flag = true;
				}
			}
			if (flag)
			{
				logger.Success("[FikaFixes] Second character: the story step's dialogue unlock is in place for the Therapist and Ragman - their dialogue is what the Tour's next steps need to be completed.", (Exception)null);
			}
		}
		if (list.Count > 0 && IsActiveSession(sessionId))
		{
			SendTraderRefreshMail(sessionId, list);
		}
	}

	private void SendTraderRefreshMail(MongoId sessionId, IEnumerable<MongoId> traderIds)
	{
		//IL_0036: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			List<ProfileChangeEvent> list = traderIds.Select((Func<MongoId, ProfileChangeEvent>)((MongoId id) =>
			{
				//IL_0000: Unknown result type (might be due to invalid IL or missing references)
				//IL_0005: Unknown result type (might be due to invalid IL or missing references)
				//IL_0006: Unknown result type (might be due to invalid IL or missing references)
				//IL_0015: Unknown result type (might be due to invalid IL or missing references)
				//IL_0020: Unknown result type (might be due to invalid IL or missing references)
				//IL_0034: Unknown result type (might be due to invalid IL or missing references)
				//IL_0035: Unknown result type (might be due to invalid IL or missing references)
				//IL_0046: Expected Obj, but got Unknown
				return new ProfileChangeEvent
				{
					Id = new MongoId(),
					Type = "UnlockTrader",
					Value = 1.0,
					Entity = ((object)id).ToString()
				};
			})).ToList();
			MailSendService val = mailSendService;
			if (val != null)
			{
				val.SendSystemMessageToPlayer(sessionId, "The second character's traders were refreshed.", new List<Item>(), (long?)172800L, list);
			}
			logger.Success("[FikaFixes] Second character: sent the trader refresh to the running client (" + string.Join(", ", traderIds) + ") - the traders update without a restart.", (Exception)null);
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] Second character: the trader refresh mail could not be sent (" + ex.Message + ").", (Exception)null);
		}
	}

	private static bool UnlockTraderIfLocked(PmcData pmc, MongoId traderId)
	{
		//IL_0006: Unknown result type (might be due to invalid IL or missing references)
		//IL_0036: Unknown result type (might be due to invalid IL or missing references)
		//IL_0037: Unknown result type (might be due to invalid IL or missing references)
		//IL_003c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0048: Unknown result type (might be due to invalid IL or missing references)
		//IL_0054: Unknown result type (might be due to invalid IL or missing references)
		//IL_0061: Unknown result type (might be due to invalid IL or missing references)
		//IL_007a: Expected Obj, but got Unknown
		if (((BotBase)pmc).TradersInfo.TryGetValue(traderId, out var value))
		{
			if (value.Unlocked != true)
			{
				value.Unlocked = true;
				return true;
			}
			return false;
		}
		((BotBase)pmc).TradersInfo[traderId] = new TraderInfo
		{
			Unlocked = true,
			LoyaltyLevel = 1,
			SalesSum = 0L,
			Standing = 0.0
		};
		return true;
	}

	private void ProcessWipeMarker(MongoId sessionId)
	{
	}

	private void DeleteSeasonal(MongoId sessionId)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_0014: Unknown result type (might be due to invalid IL or missing references)
		//IL_0022: Unknown result type (might be due to invalid IL or missing references)
		//IL_0023: Unknown result type (might be due to invalid IL or missing references)
		//IL_0048: Unknown result type (might be due to invalid IL or missing references)
		//IL_0036: Unknown result type (might be due to invalid IL or missing references)
		if (SeasonalKeyBySession.TryRemove(sessionId, out var value))
		{
			SessionBySeasonalKey.TryRemove(value, out var value2);
			SessionBySlotUid.TryRemove(SeasonalSlotUid(sessionId), out value2);
			try
			{
				saveServer.DeleteProfileById(value);
			}
			catch
			{
			}
		}
		try
		{
			string path = System.IO.Path.Combine("user/profiles/pve-season", ((object)sessionId).ToString() + ".json");
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] Second character: could not delete the second character's save (" + ex.Message + ").", (Exception)null);
		}
	}

	private SptProfile? TryLoadSeasonal(string filePath, MongoId sessionId)
	{
		//IL_0064: Unknown result type (might be due to invalid IL or missing references)
		//IL_006c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0073: Unknown result type (might be due to invalid IL or missing references)
		//IL_0074: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			string text = File.ReadAllText(filePath);
			JsonObject jsonObject = jsonUtil.Deserialize<JsonObject>(text);
			if (jsonObject == null)
			{
				return null;
			}
			SptProfile val = profileMigrationService.MigrateAndValidateProfile(jsonObject);
			foreach (SaveLoadRouter saveLoadRouter in saveLoadRouters)
			{
				val = saveLoadRouter.HandleLoad(val);
			}
			NormalizeSeasonalProfile(val, sessionId);
			ApplySeasonModifiers(val, sessionId);
			RegisterProfile(sessionId, new MongoId(), val);
			logger.Success($"[FikaFixes] Second character: loaded the second character ({Nickname(val)}) from '{filePath}'.", (Exception)null);
			return val;
		}
		catch (Exception ex)
		{
			logger.Warning($"[FikaFixes] Second character: could not read '{filePath}' ({ex.Message}).", (Exception)null);
			return null;
		}
	}

	private static void NormalizeSeasonalProfile(SptProfile profile, MongoId sessionId)
	{
		//IL_001f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0020: Unknown result type (might be due to invalid IL or missing references)
		//IL_0025: Unknown result type (might be due to invalid IL or missing references)
		//IL_0014: Unknown result type (might be due to invalid IL or missing references)
		//IL_004a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0056: Unknown result type (might be due to invalid IL or missing references)
		//IL_0088: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a1: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a8: Expected Obj, but got Unknown
		if (profile.ProfileInfo != null)
		{
			profile.ProfileInfo.ProfileId = sessionId;
		}
		MongoId value = SeasonalSlotUid(sessionId);
		Characters characterData = profile.CharacterData;
		PmcData val = ((characterData != (Characters)null) ? characterData.PmcData : null);
		if (val != (PmcData)null)
		{
			((BotBase)val).Id = value;
			((BotBase)val).SessionId = value;
		}
		Characters characterData2 = profile.CharacterData;
		PmcData val2 = ((characterData2 != (Characters)null) ? characterData2.ScavData : null);
		if (val2 != (PmcData)null)
		{
			((BotBase)val2).SessionId = value;
		}
		// A TaskConditionCounter with a null Value makes the base game's IncrementSoldToTraderCounters
		// throw "Nullable object must have a value" (breaking selling). Give every counter a real value.
		if (val != (PmcData)null && ((BotBase)val).TaskConditionCounters != null)
		{
			foreach (TaskConditionCounter counter in ((BotBase)val).TaskConditionCounters.Values)
			{
				if (counter != (TaskConditionCounter)null && counter.Value == null)
				{
					counter.Value = 0;
				}
			}
		}
		if (profile.SptData == (Spt)null)
		{
			Spt val3 = (profile.SptData = new Spt());
		}
	}

	private void EnsureTutorialOffered(SptProfile? profile)
	{
		//IL_0068: Unknown result type (might be due to invalid IL or missing references)
		//IL_006d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0078: Unknown result type (might be due to invalid IL or missing references)
		//IL_0091: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a2: Expected Obj, but got Unknown
		Spt val = ((profile != (SptProfile)null) ? profile.SptData : null);
		if (val == (Spt)null)
		{
			return;
		}
		Spt val2 = val;
		if (val2.ReceivedGifts == null)
		{
			List<ReceivedGift> list = (val2.ReceivedGifts = new List<ReceivedGift>());
			List<ReceivedGift> list3 = list;
		}
		if (!val.ReceivedGifts.Any((ReceivedGift gift) => gift.GiftId == "fikafixes:tutorial-offered"))
		{
			val.ReceivedGifts.Add(new ReceivedGift
			{
				GiftId = "fikafixes:tutorial-offered",
				TimestampLastAccepted = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
				Current = 1
			});
			if (val.TutorialCompleted == true)
			{
				val.TutorialCompleted = false;
				logger.Success("[FikaFixes] Second character: the Tour (tutorial) is offered on the second character again - it was suppressed before, and its end counts for the Tour's Ground Zero objective.", (Exception)null);
			}
		}
	}

	private SptProfile? CreateSeasonal(string filePath, MongoId sessionId, SptProfile main)
	{
		//IL_014d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0180: Unknown result type (might be due to invalid IL or missing references)
		//IL_0185: Unknown result type (might be due to invalid IL or missing references)
		//IL_0186: Unknown result type (might be due to invalid IL or missing references)
		//IL_0192: Unknown result type (might be due to invalid IL or missing references)
		//IL_0193: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a4: Expected Obj, but got Unknown
		//IL_0238: Unknown result type (might be due to invalid IL or missing references)
		//IL_0239: Unknown result type (might be due to invalid IL or missing references)
		//IL_0245: Unknown result type (might be due to invalid IL or missing references)
		//IL_0247: Unknown result type (might be due to invalid IL or missing references)
		//IL_0252: Unknown result type (might be due to invalid IL or missing references)
		//IL_0253: Unknown result type (might be due to invalid IL or missing references)
		//IL_0258: Unknown result type (might be due to invalid IL or missing references)
		//IL_025e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0263: Unknown result type (might be due to invalid IL or missing references)
		//IL_026b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0273: Unknown result type (might be due to invalid IL or missing references)
		//IL_0276: Unknown result type (might be due to invalid IL or missing references)
		//IL_0280: Unknown result type (might be due to invalid IL or missing references)
		//IL_0283: Unknown result type (might be due to invalid IL or missing references)
		//IL_028f: Expected Obj, but got Unknown
		//IL_0295: Unknown result type (might be due to invalid IL or missing references)
		//IL_02b2: Unknown result type (might be due to invalid IL or missing references)
		//IL_01f2: Unknown result type (might be due to invalid IL or missing references)
		//IL_02c7: Unknown result type (might be due to invalid IL or missing references)
		//IL_02d0: Unknown result type (might be due to invalid IL or missing references)
		//IL_0305: Unknown result type (might be due to invalid IL or missing references)
		if (_creationFailed)
		{
			return null;
		}
		Characters characterData = main.CharacterData;
		PmcData val = ((characterData != (Characters)null) ? characterData.PmcData : null);
		MongoId? val2;
		if (val == (PmcData)null)
		{
			val2 = null;
		}
		else
		{
			SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization customization = ((BotBase)val).Customization;
			val2 = ((customization != (SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization)null) ? customization.Head : ((MongoId?)null));
		}
		MongoId? val3 = val2;
		MongoId? val4;
		if (val == (PmcData)null)
		{
			val4 = null;
		}
		else
		{
			SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization customization2 = ((BotBase)val).Customization;
			val4 = ((customization2 != (SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization)null) ? customization2.Voice : ((MongoId?)null));
		}
		MongoId? val5 = val4;
		object obj;
		if (val == (PmcData)null)
		{
			obj = null;
		}
		else
		{
			var info = ((BotBase)val).Info;
			obj = ((info != null) ? info.Nickname : null);
		}
		string text = MakeSecondCharacterNickname((string)obj);
		object obj2;
		if (val == (PmcData)null)
		{
			obj2 = null;
		}
		else
		{
			var info2 = ((BotBase)val).Info;
			obj2 = ((info2 != null) ? info2.Side : null);
		}
		string text2 = (string)obj2;
		if (!val3.HasValue || !val5.HasValue || string.IsNullOrEmpty(text) || string.IsNullOrEmpty(text2))
		{
			logger.Warning("[FikaFixes] Second character: the regular character is missing its name/side/customization - the second character was not created.", (Exception)null);
			_creationFailed = true;
			return null;
		}
		try
		{
			MongoId val6 = new MongoId();
			var profileInfo = main.ProfileInfo;
			string text3 = ((profileInfo != null) ? profileInfo.Edition : null);
			if (string.IsNullOrEmpty(text3))
			{
				text3 = "Standard";
			}

			// Test editions (SPT Developer, SPT Easy start, ...) have a template whose character starts
			// advanced - level 69, all skills, all quests. Creating the second character from it makes it a
			// duplicate of the PvE one. Create from a fresh 'Standard' template instead; the edition's stash
			// bonuses, clothing and trader standing are still applied afterwards by ApplyAccountEdition().
			string creationEdition = text3;
			try
			{
				TemplateSide? accountTemplate = profileHelper.GetProfileTemplateForSide(text3, text2);
				PmcData? templateCharacter = accountTemplate?.Character;
				bool startsAdvanced = templateCharacter != null
				                      && (((BotBase)templateCharacter).Info?.Level ?? 1) > 1;
				if (startsAdvanced)
				{
					creationEdition = "Standard";
					logger.Info("[FikaFixes] Second character: the account edition '" + text3 +
					            "' starts advanced - the second character is created from a fresh 'Standard' template " +
					            "(the edition's stash and clothing are applied on top).", (Exception)null);
				}
			}
			catch
			{
			}
			var val7 = new SPTarkov.Server.Core.Models.Eft.Profile.Info
			{
				ProfileId = val6,
				ScavengerId = new MongoId()
			};
			var profileInfo2 = main.ProfileInfo;
			val7.Aid = ((profileInfo2 != null) ? profileInfo2.Aid : ((int?)null));
			var profileInfo3 = main.ProfileInfo;
			val7.Username = (((profileInfo3 != null) ? profileInfo3.Username : null) ?? ((object)sessionId).ToString()) + "-2";
			val7.IsWiped = true;
			val7.Edition = creationEdition;
			var val8 = val7;
			saveServer.CreateProfile(val8);
			SeasonalKeyBySession[sessionId] = val6;
			SessionBySeasonalKey[val6] = sessionId;
			SessionBySlotUid[SeasonalSlotUid(sessionId)] = sessionId;
			ProfileCreateRequestData val9 = new ProfileCreateRequestData
			{
				Side = text2,
				Nickname = text,
				HeadId = val3.Value,
				VoiceId = val5.Value
			};
			createProfileService.CreateProfile(val6, val9).GetAwaiter().GetResult();
			SptProfile val10 = RawProfile(val6);
			if (val10 != (SptProfile)null)
			{
				NormalizeSeasonalProfile(val10, sessionId);
				ApplySeasonModifiers(val10, sessionId);
				EnsureTutorialOffered(val10);
			}
			logger.Success($"[FikaFixes] Second character: created a fresh second character ({Nickname(val10 ?? new SptProfile())}, '{text3}' edition). Save: '{filePath}' - the second character is permanent and never wipes.", (Exception)null);
			return val10;
		}
		catch (Exception ex)
		{
			_creationFailed = true;
			logger.Error("[FikaFixes] Second character: could not create the second character (" + ex.Message + ").", (Exception)null);
			return null;
		}
	}

	private void RegisterProfile(MongoId sessionId, MongoId seasonalKey, SptProfile profile)
	{
		//IL_002d: Unknown result type (might be due to invalid IL or missing references)
		//IL_002e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0039: Unknown result type (might be due to invalid IL or missing references)
		//IL_003a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_0046: Unknown result type (might be due to invalid IL or missing references)
		//IL_004b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0021: Unknown result type (might be due to invalid IL or missing references)
		if (ProfilesField?.GetValue(saveServer) is ConcurrentDictionary<MongoId, SptProfile> concurrentDictionary)
		{
			concurrentDictionary[seasonalKey] = profile;
		}
		SeasonalKeyBySession[sessionId] = seasonalKey;
		SessionBySeasonalKey[seasonalKey] = sessionId;
		SessionBySlotUid[SeasonalSlotUid(sessionId)] = sessionId;
	}

	private static string MakeSecondCharacterNickname(string? mainNickname)
	{
		string text = (string.IsNullOrWhiteSpace(mainNickname) ? "Player" : mainNickname.Trim());
		if (text.Length > 15 - "-2".Length)
		{
			text = text.Substring(0, 15 - "-2".Length);
		}
		return text + "-2";
	}

	private static string Nickname(SptProfile profile)
	{
		Characters characterData = profile.CharacterData;
		object obj;
		if (characterData == (Characters)null)
		{
			obj = null;
		}
		else
		{
			PmcData pmcData = characterData.PmcData;
			if (pmcData == (PmcData)null)
			{
				obj = null;
			}
			else
			{
				var info = ((BotBase)pmcData).Info;
				obj = ((info != null) ? info.Nickname : null);
			}
		}
		if (obj == null)
		{
			obj = "<unnamed>";
		}
		return (string)obj;
	}

	public CharacterSelectionProfileData? BuildSlot(SptProfile profile, MongoId sessionId, bool isSeasonal = false)
	{
		//IL_0033: Unknown result type (might be due to invalid IL or missing references)
		//IL_0038: Unknown result type (might be due to invalid IL or missing references)
		//IL_0044: Unknown result type (might be due to invalid IL or missing references)
		//IL_0045: Unknown result type (might be due to invalid IL or missing references)
		//IL_0056: Expected Obj, but got Unknown
		//IL_01c2: Unknown result type (might be due to invalid IL or missing references)
		//IL_01c7: Unknown result type (might be due to invalid IL or missing references)
		//IL_01c8: Unknown result type (might be due to invalid IL or missing references)
		//IL_01cd: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e5: Unknown result type (might be due to invalid IL or missing references)
		//IL_0206: Unknown result type (might be due to invalid IL or missing references)
		//IL_021e: Unknown result type (might be due to invalid IL or missing references)
		//IL_023f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0260: Unknown result type (might be due to invalid IL or missing references)
		//IL_0281: Unknown result type (might be due to invalid IL or missing references)
		//IL_029e: Expected Obj, but got Unknown
		//IL_029e: Unknown result type (might be due to invalid IL or missing references)
		//IL_029f: Unknown result type (might be due to invalid IL or missing references)
		//IL_02a4: Unknown result type (might be due to invalid IL or missing references)
		//IL_02c5: Unknown result type (might be due to invalid IL or missing references)
		//IL_02e6: Unknown result type (might be due to invalid IL or missing references)
		//IL_0307: Unknown result type (might be due to invalid IL or missing references)
		//IL_0328: Unknown result type (might be due to invalid IL or missing references)
		//IL_0349: Unknown result type (might be due to invalid IL or missing references)
		//IL_036f: Expected Obj, but got Unknown
		//IL_036f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0381: Expected Obj, but got Unknown
		Characters characterData = profile.CharacterData;
		PmcData val = ((characterData != (Characters)null) ? characterData.PmcData : null);
		if (val == (PmcData)null)
		{
			return null;
		}
		var info = ((BotBase)val).Info;
		SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization customization = ((BotBase)val).Customization;
		CharacterSelectionProfileData val2 = new CharacterSelectionProfileData
		{
			Uid = (isSeasonal ? new MongoId?(SeasonalSlotUid(sessionId)) : ((BotBase)val).Id)
		};
		var profileInfo = profile.ProfileInfo;
		val2.Aid = ((profileInfo != null) ? profileInfo.Aid : ((int?)null));
		val2.Nickname = ((info != null) ? info.Nickname : null);
		val2.LowerNickname = ((info != null) ? info.LowerNickname : null) ?? ((info == null) ? null : info.Nickname?.ToLowerInvariant());
		val2.NicknamePref = string.Empty;
		val2.Side = ((info != null) ? info.Side : null);
		val2.Level = ((info != null) ? info.Level : ((int?)null));
		val2.PrestigeLevel = ((info != null) ? new int?(info.PrestigeLevel.GetValueOrDefault()) : ((int?)null));
		val2.GameVersion = ((info != null) ? info.GameVersion : null);
		val2.MemberCategory = ((info != null) ? info.MemberCategory : ((MemberCategory?)null));
		val2.AccountType = 0;
		val2.Status = "available";
		val2.SeasonalInfo = (isSeasonal ? BuildSeasonalInfo(profile) : null);
		val2.BattlePassProgress = new List<BattlePassProgress>();
		val2.PlayerVisualRepresentation = new PlayerVisualRepresentation
		{
			Info = new VisualInfo
			{
				Side = ((info != null) ? info.Side : null),
				Level = ((info != null) ? info.Level : ((int?)null)),
				Nickname = ((info != null) ? info.Nickname : null),
				MemberCategory = ((info != null) ? info.MemberCategory : ((MemberCategory?)null)),
				SelectedMemberCategory = ((info != null) ? info.SelectedMemberCategory : ((MemberCategory?)null)),
				PrestigeLevel = ((info != null) ? info.PrestigeLevel : ((int?)null)),
				GameVersion = ((info != null) ? info.GameVersion : null)
			},
			Customization = new SPTarkov.Server.Core.Models.Eft.Match.Customization
			{
				Head = ((customization != (SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization)null) ? customization.Head : ((MongoId?)null)),
				Body = ((customization != (SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization)null) ? customization.Body : ((MongoId?)null)),
				Feet = ((customization != (SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization)null) ? customization.Feet : ((MongoId?)null)),
				Hands = ((customization != (SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization)null) ? customization.Hands : ((MongoId?)null)),
				DogTag = ((customization != (SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization)null) ? customization.DogTag : ((MongoId?)null)),
				Voice = ((customization != (SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization)null) ? customization.Voice : ((MongoId?)null))
			},
			Equipment = GetWornEquipment(val)
		};
		val2.UnlockedTraders = new List<MongoId>();
		val2.UnlockedRules = new List<MongoId>();
		val2.UnlockedTraderDialogues = new List<MongoId>();
		val2.UnlockedProductionRecipe = new List<MongoId>();
		return val2;
	}

	private static CharacterSelectionSeasonalInfo? BuildSeasonalInfo(SptProfile profile)
	{
		//IL_0025: Unknown result type (might be due to invalid IL or missing references)
		//IL_002a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0036: Unknown result type (might be due to invalid IL or missing references)
		//IL_0073: Expected Obj, but got Unknown
		Characters characterData = profile.CharacterData;
		PmcData val = ((characterData != (Characters)null) ? characterData.PmcData : null);
		if (val == (PmcData)null)
		{
			return null;
		}
		return new CharacterSelectionSeasonalInfo
		{
			SelectedSeasonalPerkIds = ((BotBase)val).SeasonalPerks,
			BattlePassRewards = ((BotBase)val).BattlePassProgress?.Select((Func<ProfileBattlePassProgress, BattlePassProgress>)((ProfileBattlePassProgress entry) =>
			{
				//IL_0000: Unknown result type (might be due to invalid IL or missing references)
				//IL_0005: Unknown result type (might be due to invalid IL or missing references)
				//IL_0007: Unknown result type (might be due to invalid IL or missing references)
				//IL_0011: Unknown result type (might be due to invalid IL or missing references)
				//IL_001d: Unknown result type (might be due to invalid IL or missing references)
				//IL_002a: Expected Obj, but got Unknown
				return new BattlePassProgress
				{
					BattlePassId = entry.BattlePassId,
					Completed = entry.Completed,
					Total = entry.Total
				};
			})).ToList()
		};
	}

	private Equipment? GetWornEquipment(PmcData pmc)
	{
		//IL_0091: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e3: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ec: Expected Obj, but got Unknown
		BotBaseInventory inventory = ((BotBase)pmc).Inventory;
		MongoId? equipmentId = ((inventory != (BotBaseInventory)null) ? inventory.Equipment : ((MongoId?)null));
		BotBaseInventory inventory2 = ((BotBase)pmc).Inventory;
		List<Item> list = ((inventory2 != (BotBaseInventory)null) ? inventory2.Items : null);
		if (!equipmentId.HasValue || list == null)
		{
			return null;
		}
		Item root = list.FirstOrDefault((Item item) =>
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			return item.Id == equipmentId;
		});
		if (root == (Item)null)
		{
			return null;
		}
		Item val = null;
		List<Item> list2 = itemHelper.FindAndReturnChildrenByAssort(equipmentId.Value, ItemExtensions.CreateParentIdLookupCache((IEnumerable<Item>)list, out val, (MongoId?)null));
		if (list2.All((Item item) =>
		{
			//IL_0001: Unknown result type (might be due to invalid IL or missing references)
			//IL_000c: Unknown result type (might be due to invalid IL or missing references)
			return item.Id != root.Id;
		}))
		{
			list2.Insert(0, root);
		}
		return new Equipment
		{
			Id = equipmentId,
			Items = list2
		};
	}

	static SeasonalCharacterProfiles()
	{
		//IL_0091: Unknown result type (might be due to invalid IL or missing references)
		//IL_0096: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a0: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00af: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b4: Unknown result type (might be due to invalid IL or missing references)
		SeasonalKeyBySession = new ConcurrentDictionary<MongoId, MongoId>();
		LastAskedModeBySession = new ConcurrentDictionary<MongoId, string>();
		SessionBySeasonalKey = new ConcurrentDictionary<MongoId, MongoId>();
		SessionBySlotUid = new ConcurrentDictionary<MongoId, MongoId>();
		ActiveSessions = new ConcurrentDictionary<MongoId, byte>();
		SelectionLogged = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
		UnavailableLogged = new ConcurrentDictionary<MongoId, byte>();
		CardStateLogged = new ConcurrentDictionary<MongoId, string>();
		StatusReported = new ConcurrentDictionary<MongoId, byte>();
		PickOfferedLogged = new ConcurrentDictionary<MongoId, byte>();
		PendingSeasonal = new ConcurrentDictionary<MongoId, byte>();
		ClientUidBySession = new ConcurrentDictionary<MongoId, string>();
		CreationPicksBySession = new ConcurrentDictionary<MongoId, List<MongoId>>();
		CommonModifiersLogged = new ConcurrentDictionary<MongoId, byte>();
		PveSwitchChecks = new ConcurrentDictionary<MongoId, byte>();
		LastAskedModeAtBySession = new ConcurrentDictionary<MongoId, DateTimeOffset>();
		ProfilesField = AccessTools.Field(typeof(SaveServer), "profiles");
		EscapeQuestId = new MongoId("6895bbb0e7dac53c7c08797b");
		TourQuestId = new MongoId("68cbd33676fe74b1e80bfd91");
		EscapeCounterId = new MongoId("6895bc04162304804bdc056e");
	}
}
