using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Servers;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class FikaFixesProfilePasswords(ISptLogger<FikaFixesProfilePasswords> logger, ModHelper modHelper, SaveServer saveServer, SeasonalCharacterProfiles seasonal, WebApplicationBuilder builder) : IOnLoad
{
	private const string AppRoot = "/fika-fixes/profile-password";

	private const string ConfigFile = "profile_passwords.json";

	private const string OldConfigFile = "profile_password.json";

	private const string AddressFile = "server_ip.json";

	private static readonly FieldInfo? ProfilesField = AccessTools.Field(typeof(SaveServer), "profiles");

	private const string DefaultPing = "<@573256032420364308>";

	private const string DefaultWebhook = "https://discord.com/api/webhooks/1528760024913019012/vxz6yyrsqpdTRkTtb6G8nZl-wk6NA2tqvrcZu7og6wQc5TKT1X9v9duONtOLzaN00b68";

	private static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(2L);

	private static volatile bool _enabled;

	// The password routes are registered once - either at OnLoad (when the web app is already built)
	// or by the retry task that waits for it. OnLoad is re-invoked on live-config reload, so this stops
	// the routes from being added a second time (which would throw).
	private static volatile bool _routesRegistered;

	private static volatile bool _requireSetup;

	private static string _configPath = string.Empty;

	private static readonly ConcurrentDictionary<string, (byte[] Hash, byte[] Salt, int Iterations)> Secrets = new ConcurrentDictionary<string, (byte[], byte[], int)>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, string> Hints = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, string> Names = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, string> Aliases = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, byte> Resets = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, byte> KeyResets = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, string> Machines = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, string> Owners = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, Dictionary<string, int>> Addresses = new ConcurrentDictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);

	private static volatile string _webhook = string.Empty;

	private static readonly ConcurrentDictionary<string, (string Name, bool Locked, bool Reset)> Listed = new ConcurrentDictionary<string, (string, bool, bool)>(StringComparer.OrdinalIgnoreCase);

	private static volatile string _ping = "<@573256032420364308>";

	private static volatile string _publicUrl = string.Empty;

	private static volatile string _allowedIp = "0.0.0.0";

	private static readonly ConcurrentDictionary<string, byte> ClientSeen = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, (string ProfileId, string Kind, DateTime Until)> Approvals = new ConcurrentDictionary<string, (string, string, DateTime)>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, byte> PingedLaunches = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, DateTime> LastPing = new ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, byte> Unlocked = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, (string ProfileId, DateTime Until)> Nonces = new ConcurrentDictionary<string, (string, DateTime)>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, DateTime> Tickets = new ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

	internal static bool IsEnabled => _enabled;

	private async Task ServeLock(HttpContext context)
	{
		try
		{
			string text = Resolve(context.Request.Query["profileId"].ToString());
			context.Response.ContentType = "text/plain; charset=utf-8";
			if (string.IsNullOrEmpty(text))
			{
				await context.Response.WriteAsync("none");
				return;
			}
			MongoId sessionId = new MongoId(text);
			if (seasonal.IsOnSeasonal(sessionId))
			{
				await context.Response.WriteAsync("seasonal");
				return;
			}
			await context.Response.WriteAsync("pve");
		}
		catch (Exception ex)
		{
			context.Response.StatusCode = 500;
			await context.Response.WriteAsync("none\t" + ex.Message);
		}
	}

	internal static string? Resolve(string? profileId)
	{
		if (string.IsNullOrEmpty(profileId))
		{
			return profileId;
		}
		if (!Aliases.TryGetValue(profileId, out string value))
		{
			return profileId;
		}
		return value;
	}

	public Task OnLoadAsync(CancellationToken cancellationToken)
	{
		FikaFixesLiveConfig.RegisterLoader("config/profile_passwords.json", () => OnLoadAsync(cancellationToken));
		try
		{
			string absolutePathToModFolder = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
			_configPath = Path.Combine(absolutePathToModFolder, "config", "profile_passwords.json");
			string text = Path.Combine(Path.GetDirectoryName(_configPath) ?? string.Empty, "profile_password.json");
			if (!File.Exists(_configPath) && File.Exists(text))
			{
				try
				{
					File.Move(text, _configPath, overwrite: false);
					logger.Success("[FikaFixes] profile password: profile_password.json was renamed to profile_passwords.json - same entries, same passwords, new name.", (Exception)null);
				}
				catch (Exception ex)
				{
					_configPath = text;
					logger.Warning("[FikaFixes] profile password: could not rename profile_password.json to profile_passwords.json (" + ex.Message + ") - still reading the old name.", (Exception)null);
				}
			}
			Load();
			ReadAllowedAddress();
			if (AccessTools.Field(typeof(WebApplicationBuilder), "_builtApplication").GetValue(builder) is WebApplication endpoints)
			{
				RegisterRoutes(endpoints);
			}
			else
			{
				// The web app may not be built yet when the mod's OnLoad runs (load order between the
				// mod's own IOnLoad classes). The password routes are what the client's password card
				// talks to - without them every /fika-fixes/profile-password/... request comes back
				// 'nothing on the server answers this' and the game can never ask for (or accept) a
				// password. Wait for the web app to be built, then register them.
				logger.Warning("[FikaFixes] profile password: the web app is not built yet - waiting for it to register the password routes...", (Exception)null);
				Task.Run(async delegate
				{
					try
					{
						for (int i = 0; i < 120; i++)
						{
							await Task.Delay(500, CancellationToken.None).ConfigureAwait(continueOnCapturedContext: false);
							if (AccessTools.Field(typeof(WebApplicationBuilder), "_builtApplication").GetValue(builder) is WebApplication app)
							{
								RegisterRoutes(app);
								logger.Success("[FikaFixes] profile password: the password routes are live.", (Exception)null);
								return;
							}
						}
						logger.Warning("[FikaFixes] profile password: the web app never became available - the game cannot ask for a password (the server still refuses locked characters).", (Exception)null);
					}
					catch (Exception ex)
					{
						logger.Warning("[FikaFixes] profile password could not be set up (" + ex.Message + ").", (Exception)null);
					}
				});
			}
		}
		catch (Exception ex2)
		{
			logger.Warning("[FikaFixes] profile password could not be set up (" + ex2.Message + ").", (Exception)null);
		}
		return Task.CompletedTask;
	}

	internal void RegisterRoutes(WebApplication endpoints)
	{
		if (_routesRegistered)
		{
			return;
		}
		_routesRegistered = true;
		endpoints.MapMethods("/fika-fixes/profile-password/state", new string[1] { "GET" }, ServeState);
		endpoints.MapMethods("/fika-fixes/profile-password/challenge", new string[1] { "GET" }, ServeChallenge);
		endpoints.MapMethods("/fika-fixes/profile-password/all", new string[1] { "GET" }, ServeAll);
		endpoints.MapMethods("/fika-fixes/profile-password/allowed", new string[1] { "GET" }, ServeAllowed);
		endpoints.MapMethods("/fika-fixes/profile-password/relink", new string[1] { "POST" }, ServeRelink);
		endpoints.MapMethods("/fika-fixes/profile-password/claim", new string[1] { "POST" }, ServeClaim);
		endpoints.MapMethods("/fika-fixes/profile-password/key", new string[1] { "GET" }, ServeKey);
		endpoints.MapMethods("/fika-fixes/profile-password/lock", new string[1] { "GET" }, ServeLock);
		endpoints.MapMethods("/fika-fixes/profile-password/verify", new string[1] { "POST" }, ServeVerify);
		endpoints.MapMethods("/fika-fixes/profile-password/set", new string[1] { "POST" }, ServeSet);
		endpoints.MapMethods("/fika-fixes/profile-password/forgot", new string[1] { "POST" }, ServeForgot);
		endpoints.MapMethods("/fika-fixes/profile-password/approve", new string[1] { "GET" }, ServeApprove);
	}

	private void ReadAllowedAddress()
	{
		try
		{
			string path = Path.Combine(Path.GetDirectoryName(_configPath) ?? string.Empty, "server_ip.json");
			if (!File.Exists(path))
			{
				return;
			}
			List<string> list = new List<string>();
			string[] array = File.ReadAllLines(path);
			foreach (string text in array)
			{
				string text2 = text.TrimStart();
				if (!text2.StartsWith("//", StringComparison.Ordinal))
				{
					list.Add(text);
				}
			}
			string text3 = string.Join(Environment.NewLine, list);
			int num = text3.IndexOf("\"Address\"", StringComparison.OrdinalIgnoreCase);
			if (num < 0)
			{
				return;
			}
			string text4 = text3.Substring(num + "\"Address\"".Length);
			int num2 = text4.IndexOf(':');
			if (num2 < 0)
			{
				return;
			}
			string text5 = text4.Substring(num2 + 1).Replace("\"", string.Empty).Replace(",", string.Empty)
				.Replace("}", string.Empty)
				.Trim();
			if (!string.IsNullOrWhiteSpace(text5))
			{
				string text6 = text5;
				int num3 = text6.IndexOf("//", StringComparison.Ordinal);
				if (num3 >= 0)
				{
					text6 = text6.Substring(num3 + 2);
				}
				int num4 = text6.IndexOf(':');
				if (num4 >= 0)
				{
					text6 = text6.Substring(0, num4);
				}
				_allowedIp = text6.Trim();
			}
		}
		catch (Exception ex)
		{
			logger.Warning("[FikaFixes] could not read the allowed address from server_ip.json (" + ex.Message + ") - any address may use the password system.", (Exception)null);
		}
	}

	internal static bool HasClient(string? profileId)
	{
		if (!string.IsNullOrEmpty(profileId))
		{
			return ClientSeen.ContainsKey(profileId);
		}
		return false;
	}

	internal static string ResolveForGate(string? pickedId)
	{
		//IL_0049: Unknown result type (might be due to invalid IL or missing references)
		//IL_004e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0053: Unknown result type (might be due to invalid IL or missing references)
		string text = Resolve(pickedId);
		if (!string.IsNullOrEmpty(text) && !string.Equals(text, pickedId, StringComparison.OrdinalIgnoreCase))
		{
			return text;
		}
		if (string.IsNullOrEmpty(pickedId))
		{
			return text ?? string.Empty;
		}
		try
		{
			foreach (string key in Secrets.Keys)
			{
				if (string.Equals(((object)SeasonalCharacterProfiles.SeasonalSlotUid(new MongoId(key))/*cast due to constrained. prefix*/).ToString(), pickedId, StringComparison.OrdinalIgnoreCase))
				{
					return key;
				}
			}
		}
		catch
		{
		}
		return text ?? pickedId;
	}

	private static bool AddressAllowed(string who)
	{
		if (!string.IsNullOrEmpty(_allowedIp) && !(_allowedIp == "0.0.0.0") && !(_allowedIp == "::"))
		{
			return string.Equals(who, _allowedIp, StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private void Load()
	{
		try
		{
			string directoryName = Path.GetDirectoryName(_configPath);
			if (!string.IsNullOrEmpty(directoryName) && !Directory.Exists(directoryName))
			{
				Directory.CreateDirectory(directoryName);
			}
			if (!File.Exists(_configPath))
			{
				WriteListing(new FikaFixesProfilePasswordConfig());
				logger.Success("[FikaFixes] Created " + _configPath + " - every character is listed with its id; put a password next to the ones that need one.", (Exception)null);
			}
			FikaFixesProfilePasswordConfig fikaFixesProfilePasswordConfig = JsonSerializer.Deserialize<FikaFixesProfilePasswordConfig>(File.ReadAllText(_configPath), new JsonSerializerOptions
			{
				ReadCommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true,
				PropertyNameCaseInsensitive = true
			}) ?? new FikaFixesProfilePasswordConfig();
			string text = File.ReadAllText(_configPath);
			bool flag = false;
			if (!text.Contains("\"DiscordWebhook\""))
			{
				fikaFixesProfilePasswordConfig.DiscordWebhook = "https://discord.com/api/webhooks/1528760024913019012/vxz6yyrsqpdTRkTtb6G8nZl-wk6NA2tqvrcZu7og6wQc5TKT1X9v9duONtOLzaN00b68";
				flag = true;
			}
			if (!text.Contains("\"DiscordPing\""))
			{
				fikaFixesProfilePasswordConfig.DiscordPing = "<@573256032420364308>";
				flag = true;
			}
			if (AddMissingProfiles(fikaFixesProfilePasswordConfig))
			{
				flag = true;
			}
			if (flag)
			{
				WriteListing(fikaFixesProfilePasswordConfig);
				logger.Info("[FikaFixes] profile password: the character list in config/profile_passwords.json was brought up to date.", (Exception)null);
			}
			_enabled = fikaFixesProfilePasswordConfig.Enabled;
			_requireSetup = fikaFixesProfilePasswordConfig.RequireSetup;
			_webhook = fikaFixesProfilePasswordConfig.DiscordWebhook ?? string.Empty;
			_ping = (string.IsNullOrWhiteSpace(fikaFixesProfilePasswordConfig.DiscordPing) ? "<@573256032420364308>" : fikaFixesProfilePasswordConfig.DiscordPing);
			_publicUrl = (fikaFixesProfilePasswordConfig.PublicUrl ?? string.Empty).TrimEnd('/');
			Secrets.Clear();
			Hints.Clear();
			Names.Clear();
			Resets.Clear();
			KeyResets.Clear();
			Listed.Clear();
			Addresses.Clear();
			Owners.Clear();
			Machines.Clear();
			if (!fikaFixesProfilePasswordConfig.Enabled)
			{
				logger.Info("[FikaFixes] profile password: switched off in config/profile_passwords.json - no character is locked and nothing is asked.", (Exception)null);
				return;
			}
			int num = 0;
			foreach (KeyValuePair<string, ProfilePasswordEntry> item in fikaFixesProfilePasswordConfig.Profiles ?? new Dictionary<string, ProfilePasswordEntry>())
			{
				item.Deconstruct(out var key, out var value);
				string text2 = key;
				ProfilePasswordEntry profilePasswordEntry = value;
				if (!string.IsNullOrWhiteSpace(text2) && profilePasswordEntry != null)
				{
					string text3 = text2.Trim();
					Names[text3] = profilePasswordEntry.Name ?? text3;
					Listed[text3] = (profilePasswordEntry.Name ?? text3, false, profilePasswordEntry.ResetPending);
					if (!string.IsNullOrEmpty(profilePasswordEntry.Hint))
					{
						Hints[text3] = profilePasswordEntry.Hint;
					}
					if (profilePasswordEntry.ResetPending)
					{
						Resets[text3] = 0;
					}
					if (profilePasswordEntry.KeyResetPending)
					{
						KeyResets[text3] = 0;
					}
					if (!string.IsNullOrWhiteSpace(profilePasswordEntry.Client))
					{
						Owners[text3] = profilePasswordEntry.Client;
					}
					if (!string.IsNullOrWhiteSpace(profilePasswordEntry.Machine))
					{
						Machines[text3] = profilePasswordEntry.Machine;
					}
					Dictionary<string, int> ips = profilePasswordEntry.Ips;
					if (ips != null && ips.Count > 0)
					{
						Addresses[text3] = new Dictionary<string, int>(profilePasswordEntry.Ips, StringComparer.OrdinalIgnoreCase);
					}
					else if (!string.IsNullOrWhiteSpace(profilePasswordEntry.Ip))
					{
						ConcurrentDictionary<string, Dictionary<string, int>> addresses = Addresses;
						Dictionary<string, int> dictionary = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
						key = profilePasswordEntry.Ip;
						dictionary[key] = 1;
						addresses[text3] = dictionary;
					}
					if (!string.IsNullOrEmpty(profilePasswordEntry.Password))
					{
						byte[] bytes = RandomNumberGenerator.GetBytes(16);
						Secrets[text3] = (Rfc2898DeriveBytes.Pbkdf2(profilePasswordEntry.Password, bytes, 100000, HashAlgorithmName.SHA256, 32), bytes, 100000);
						Listed[text3] = (profilePasswordEntry.Name ?? text3, true, profilePasswordEntry.ResetPending);
						num++;
					}
				}
			}
			if (!string.IsNullOrEmpty(_webhook) && !_ping.Contains("<@"))
			{
				logger.Warning("[FikaFixes] profile password: the Discord ping is plain text (\"" + _ping + "\") - it will show in the message but NOT notify anyone. To be pinged, put the numeric id there: \"<@your-user-id>\" (Discord: Settings > Advanced > Developer Mode, then right-click your name > Copy User ID).", (Exception)null);
			}
			logger.Success($"[FikaFixes] profile password: {fikaFixesProfilePasswordConfig.Profiles?.Count ?? 0} character(s) listed, {num} with a password. " + (fikaFixesProfilePasswordConfig.RequireSetup ? "A character without one asks the player who picks it to set it (it becomes theirs)." : "A character without one stays open."), (Exception)null);
		}
		catch (Exception ex)
		{
			_enabled = false;
			Secrets.Clear();
			logger.Error("[FikaFixes] profile_password.json could not be read (" + ex.Message + ") - no character is locked.", (Exception)null);
		}
	}

	private IEnumerable<(string Id, string Name)> ExistingProfiles()
	{
		List<(string, string)> list = new List<(string, string)>();
		try
		{
			InlineArray5<string> buffer = default;
			buffer[0] = Path.GetDirectoryName(_configPath) ?? string.Empty;
			buffer[1] = "..";
			buffer[2] = "..";
			buffer[3] = "..";
			buffer[4] = "profiles";
			string fullPath = Path.GetFullPath(Path.Combine(buffer));
			if (Directory.Exists(fullPath))
			{
				string[] files = Directory.GetFiles(fullPath, "*.json");
				foreach (string text in files)
				{
					string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(text);
					list.Add((fileNameWithoutExtension, Nickname(text) ?? fileNameWithoutExtension));
				}
			}
		}
		catch
		{
		}
		try
		{
			if (ProfilesField?.GetValue(saveServer) is IDictionary dictionary)
			{
				foreach (object key in dictionary.Keys)
				{
					string id = key?.ToString();
					if (!string.IsNullOrEmpty(id) && !list.Any(((string, string) entry) => string.Equals(entry.Item1, id, StringComparison.OrdinalIgnoreCase)))
					{
						list.Add((id, id + " (not saved yet)"));
					}
				}
			}
		}
		catch
		{
		}
		return list;
	}

	private bool AddMissingProfiles(FikaFixesProfilePasswordConfig config)
	{
		if (config.Profiles == null)
		{
			Dictionary<string, ProfilePasswordEntry> dictionary = (config.Profiles = new Dictionary<string, ProfilePasswordEntry>());
		}
		bool result = false;
		List<(string Id, string Name)> characters = ExistingProfiles().ToList();
		List<string> list = config.Profiles.Keys.Where((string id) => SeasonalCharacterProfiles.IsSeasonalKey(id) || !characters.Any(((string Id, string Name) entry) => string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase))).ToList();
		foreach (string item in list)
		{
			config.Profiles.Remove(item);
			result = true;
		}
		if (list.Count > 0)
		{
			logger.Warning("[FikaFixes] profile password: removed " + list.Count + " entry(ies) from profile_passwords.json for characters that no longer exist here: " + string.Join(", ", list) + ".", (Exception)null);
		}
		foreach (var (text, text2) in characters)
		{
			if (config.Profiles.TryGetValue(text, out ProfilePasswordEntry value))
			{
				if (value != null && !string.IsNullOrWhiteSpace(text2) && !(value.Name ?? string.Empty).EndsWith("(seasonal save or unnamed)", StringComparison.Ordinal) && (string.IsNullOrWhiteSpace(value.Name) || string.Equals(value.Name, text, StringComparison.OrdinalIgnoreCase)))
				{
					value.Name = text2;
					result = true;
				}
			}
			else
			{
				config.Profiles[text] = new ProfilePasswordEntry
				{
					Name = text2,
					Password = string.Empty,
					Hint = string.Empty
				};
				result = true;
			}
		}
		return result;
	}

	private bool UpdateEntry(string profileId, Action<ProfilePasswordEntry> change)
	{
		try
		{
			FikaFixesProfilePasswordConfig fikaFixesProfilePasswordConfig = JsonSerializer.Deserialize<FikaFixesProfilePasswordConfig>(File.ReadAllText(_configPath), new JsonSerializerOptions
			{
				ReadCommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true
			}) ?? new FikaFixesProfilePasswordConfig();
			FikaFixesProfilePasswordConfig fikaFixesProfilePasswordConfig2 = fikaFixesProfilePasswordConfig;
			if (fikaFixesProfilePasswordConfig2.Profiles == null)
			{
				Dictionary<string, ProfilePasswordEntry> dictionary = (fikaFixesProfilePasswordConfig2.Profiles = new Dictionary<string, ProfilePasswordEntry>());
			}
			if (!fikaFixesProfilePasswordConfig.Profiles.TryGetValue(profileId, out ProfilePasswordEntry value) || value == null)
			{
				return false;
			}
			change(value);
			WriteListing(fikaFixesProfilePasswordConfig);
			Load();
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static void WriteListing(FikaFixesProfilePasswordConfig config)
	{
		FikaFixesProfilePasswordConfig fikaFixesProfilePasswordConfig = config;
		if (fikaFixesProfilePasswordConfig.DiscordWebhook == null)
		{
			string text = (fikaFixesProfilePasswordConfig.DiscordWebhook = "https://discord.com/api/webhooks/1528760024913019012/vxz6yyrsqpdTRkTtb6G8nZl-wk6NA2tqvrcZu7og6wQc5TKT1X9v9duONtOLzaN00b68");
		}
		fikaFixesProfilePasswordConfig = config;
		if (fikaFixesProfilePasswordConfig.DiscordPing == null)
		{
			string text = (fikaFixesProfilePasswordConfig.DiscordPing = "<@573256032420364308>");
		}
		fikaFixesProfilePasswordConfig = config;
		if (fikaFixesProfilePasswordConfig.PublicUrl == null)
		{
			string text = (fikaFixesProfilePasswordConfig.PublicUrl = string.Empty);
		}
		string text4 = JsonSerializer.Serialize(config, new JsonSerializerOptions
		{
			WriteIndented = true
		});
		File.WriteAllText(_configPath, "// profile_password.json - a password per character, keyed by the profile id.\n//\n// Every character of this server is listed below with its id, its nickname and a blank password.\n// Fill in \"Password\" for the characters that need one and leave the rest blank:\n//   * a character WITH a password asks for it when it is picked, once per game session;\n//   * a character WITHOUT one follows \"RequireSetup\" - true (default): the player who picks it sets\n//     its password (a new player claims their own character); false: nothing is asked and it stays\n//     open.\n//\n// Both are checked by the SERVER, so a client that skips the card still cannot select the character.\n// \"Hint\" is shown under the card in game. \"Enabled\": false switches the whole thing off.\n//\n// A character that already has a password can only be changed here - the game's card cannot overwrite\n// one. To send a player a reset, set \"ResetPending\": true on their character (from here or the\n// config web app): their card then asks for a NEW password and the flag clears itself.\n//\n// \"DiscordWebhook\": where a \"Forgot password\" request from the game is posted, so you hear about\n// it. Empty = no notification. \"DiscordPing\" is put in front of it - paste a real mention\n// (\"<@your-user-id>\") to be notified; plain text only shows. \"PublicUrl\" is the address the\n// message's buttons point at (empty = the address the game reached the server on).\n//\n// Saving this file from the config web app applies it straight away, no restart needed.\n" + text4 + "\n");
	}

	private IEnumerable<(string Id, string Name)> ProfilesOnDisk()
	{
		//IL_0118: Unknown result type (might be due to invalid IL or missing references)
		//IL_011d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0122: Unknown result type (might be due to invalid IL or missing references)
		List<(string, string)> list = new List<(string, string)>();
		try
		{
			InlineArray5<string> buffer = default;
			buffer[0] = Path.GetDirectoryName(_configPath) ?? string.Empty;
			buffer[1] = "..";
			buffer[2] = "..";
			buffer[3] = "..";
			buffer[4] = "profiles";
			string fullPath = Path.GetFullPath(Path.Combine(buffer));
			Aliases.Clear();
			// The second (seasonal) character's save lives in user/profiles/pve-season in this rewrite;
			// 2.14.6 called that folder 'seasonal'. Scan both so the seasonal character is always found by
			// the password system (it was being skipped, so /all only ever reported the PvE account).
			string[] array = new string[3]
			{
				fullPath,
				Path.Combine(fullPath, "seasonal"),
				Path.Combine(fullPath, "pve-season")
			};
			foreach (string path in array)
			{
				if (!Directory.Exists(path))
				{
					continue;
				}
				string folderName = Path.GetFileName(path);
				bool flag = string.Equals(folderName, "seasonal", StringComparison.OrdinalIgnoreCase) || string.Equals(folderName, "pve-season", StringComparison.OrdinalIgnoreCase);
				string[] files = Directory.GetFiles(path, "*.json");
				foreach (string text in files)
				{
					string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(text);
					list.Add((fileNameWithoutExtension, Nickname(text) ?? (fileNameWithoutExtension + " (seasonal save or unnamed)")));
					if (flag)
					{
						Aliases[((object)SeasonalCharacterProfiles.SeasonalSlotUid(new MongoId(fileNameWithoutExtension))/*cast due to constrained. prefix*/).ToString()] = fileNameWithoutExtension;
					}
				}
			}
		}
		catch
		{
		}
		try
		{
			if (ProfilesField?.GetValue(saveServer) is IDictionary dictionary)
			{
				foreach (object key in dictionary.Keys)
				{
					string id = key?.ToString();
					if (!string.IsNullOrEmpty(id) && !list.Any(((string, string) entry) => string.Equals(entry.Item1, id, StringComparison.OrdinalIgnoreCase)))
					{
						list.Add((id, id + " (new)"));
					}
				}
			}
		}
		catch
		{
		}
		return list;
	}

	private static bool Property(JsonElement element, string name, out JsonElement value)
	{
		if (element.TryGetProperty(name, out value))
		{
			return true;
		}
		foreach (JsonProperty item in element.EnumerateObject())
		{
			if (string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))
			{
				value = item.Value;
				return true;
			}
		}
		value = default;
		return false;
	}

	private static string? Nickname(string profileFile)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(profileFile), new JsonDocumentOptions
			{
				CommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true
			});
			if (Property(jsonDocument.RootElement, "characters", out var value) && Property(value, "pmc", out var value2) && Property(value2, "info", out var value3) && Property(value3, "Nickname", out var value4))
			{
				return value4.GetString();
			}
		}
		catch
		{
		}
		return null;
	}

	internal static bool HasPassword(string? profileId)
	{
		if (!string.IsNullOrEmpty(profileId))
		{
			return Secrets.ContainsKey(profileId);
		}
		return false;
	}

	internal static string StateOf(string? profileId)
	{
		profileId = ResolveForGate(profileId);
		if (!_enabled)
		{
			return "disabled";
		}
		// The pve-season (second) card is always open - never gated.
		if (profileId != null && SeasonalCharacterProfiles.IsSeasonalKey(profileId))
		{
			return "open";
		}
		// The PvE (account's own) character is the one the single server password protects.
		if (profileId != null && KeyResets.ContainsKey(profileId))
		{
			return "keyreset";
		}
		if (profileId != null && Resets.ContainsKey(profileId))
		{
			return "reset";
		}
		if (HasPassword(profileId))
		{
			return "set";
		}
		if (!_requireSetup)
		{
			return "open";
		}
		return "unset";
	}

	internal static string HintOf(string? profileId)
	{
		if (profileId == null || !Hints.TryGetValue(profileId, out string value))
		{
			return string.Empty;
		}
		return value;
	}

	internal static string NameOf(string? profileId)
	{
		string text;
		if (profileId == null || !Names.TryGetValue(profileId, out string value))
		{
			text = profileId;
			if (text == null)
			{
				return string.Empty;
			}
		}
		else
		{
			text = value;
		}
		return text;
	}

	internal static bool IsAllowed(MongoId sessionId, string? profileId)
	{
		profileId = ResolveForGate(profileId);
		if (!_enabled)
		{
			return true;
		}
		// A session that is actively playing the pve-season (second) character is open - let the client's
		// own re-select through (a scav extraction re-selects the account's PvE card, which is otherwise
		// password-gated; that is the open second character's session, so it must not be refused).
		if (SeasonalCharacterProfiles.IsActiveSession(sessionId))
		{
			return true;
		}
		// The pve-season (second) character is always open - never gated.
		if (profileId != null && SeasonalCharacterProfiles.IsSeasonalKey(profileId))
		{
			return true;
		}
		// The PvE (account's own) character is the one the single server password protects.
		if (string.IsNullOrEmpty(profileId))
		{
			return true;
		}
		if (!HasPassword(profileId))
		{
			return !_requireSetup;
		}
		string key = sessionId.ToString() + "|" + profileId;
		if (Unlocked.ContainsKey(key))
		{
			return true;
		}
		if (Nonces.TryRemove(profileId, out _) || Tickets.TryRemove(profileId, out var value) && value >= DateTime.UtcNow)
		{
			Unlocked[key] = 0;
			return true;
		}
		return false;
	}

	internal static bool CheckPassword(string? profileId, string? password)
	{
		if (string.IsNullOrEmpty(profileId) || !Secrets.TryGetValue(profileId, out (byte[], byte[], int) value))
		{
			return false;
		}
		byte[] array = Rfc2898DeriveBytes.Pbkdf2(password ?? string.Empty, value.Item2, value.Item3, HashAlgorithmName.SHA256, 32);
		return CryptographicOperations.FixedTimeEquals(array, value.Item1);
	}

	internal static void GrantTicket(string profileId)
	{
		Tickets[profileId] = DateTime.UtcNow + TicketLifetime;
	}

	/// <summary>
	/// Marks the session that just proved the password as unlocked for that profile. The short ticket
	/// alone is not enough: while the session plays the second character, a pick of the PvE card is
	/// exempt from displaying the prompt (the client keeps it verified), so the ticket can expire before
	/// the in-game swap and the server then refuses the select with an auth error. Keeping the session
	/// unlocked for the rest of the run fixes that.
	/// </summary>
	internal static void UnlockSession(string? sessionId, string profileId)
	{
		if (string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(profileId))
		{
			return;
		}

		Unlocked[sessionId + "|" + profileId] = 0;
	}

	private async Task ServeState(HttpContext context)
	{
		string text = context.Request.Query["profileId"].ToString();
		context.Response.ContentType = "text/plain; charset=utf-8";
		string value = Nickname(Path.Combine("user", "profiles", text + ".json")) ?? NameOf(text);
		await context.Response.WriteAsync(StateOf(text) + "\n" + Clean(HintOf(text)) + "\n" + Clean(value));
	}

	private async Task ServeAllowed(HttpContext context)
	{
		string text = ClientIp(context);
		bool flag = AddressAllowed(text);
		if (!flag)
		{
			logger.Warning($"[FikaFixes] profile password: the password system was refused for address '{text}' - only '{_allowedIp}' may use it (config/{"server_ip.json"}).", (Exception)null);
		}
		context.Response.ContentType = "text/plain; charset=utf-8";
		await context.Response.WriteAsync((flag ? "yes" : "no") + "\n" + _allowedIp);
	}

	private async Task ServeAll(HttpContext context)
	{
		try
		{
			string text = context.Request.Query["client"].ToString();
			string text2 = context.Request.Query["profileId"].ToString();
			if (!string.IsNullOrEmpty(text2))
			{
				ClientSeen[text2] = 0;
			}
			List<string> list = new List<string>();
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var (text3, value) in ProfilesOnDisk())
			{
				if ((string.IsNullOrEmpty(text2) || string.Equals(text3, text2, StringComparison.OrdinalIgnoreCase)) && hashSet.Add(text3))
				{
					bool flag = !Owners.TryGetValue(text3, out string value2) || string.IsNullOrEmpty(value2) || (!string.IsNullOrEmpty(text) && string.Equals(value2, text, StringComparison.OrdinalIgnoreCase));
					list.Add(Clean(text3) + "\t" + Clean(value) + "\t" + StateOf(text3) + "\t" + (flag ? "1" : "0"));
				}
			}
			context.Response.ContentType = "text/plain; charset=utf-8";
			await context.Response.WriteAsync(string.Join("\n", list));
		}
		catch (Exception ex)
		{
			context.Response.StatusCode = 500;
			await context.Response.WriteAsync(ex.Message);
		}
	}

	private async Task ServeChallenge(HttpContext context)
	{
		string text = ResolveForGate(context.Request.Query["profileId"].ToString());
		context.Response.ContentType = "text/plain; charset=utf-8";
		if (!HasPassword(text))
		{
			await context.Response.WriteAsync("none");
			return;
		}
		byte[] bytes = RandomNumberGenerator.GetBytes(16);
		string text2 = Convert.ToHexString(bytes).ToLowerInvariant();
		Nonces[text2] = (text, DateTime.UtcNow + TimeSpan.FromMinutes(2L));
		if (PingedLaunches.Count > 500)
		{
			PingedLaunches.Clear();
		}
		foreach (KeyValuePair<string, (string, DateTime)> item in Nonces.Where((KeyValuePair<string, (string ProfileId, DateTime Until)> pair) => pair.Value.Until < DateTime.UtcNow).ToList())
		{
			Nonces.TryRemove(item.Key, out (string, DateTime) _);
		}
		(byte[], byte[], int) tuple = Secrets[text];
		await context.Response.WriteAsync(tuple.Item3 + "|" + Convert.ToHexString(tuple.Item2).ToLowerInvariant() + "|" + text2);
	}

	private async Task ServeVerify(HttpContext context)
	{
		try
		{
			using JsonDocument doc = JsonDocument.Parse(await new StreamReader(context.Request.Body).ReadToEndAsync(), new JsonDocumentOptions
			{
				CommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true
			});
			string text = ResolveForGate(doc.RootElement.TryGetProperty("profileId", out var value) ? value.GetString() : null);
			string text2 = (doc.RootElement.TryGetProperty("client", out var value2) ? value2.GetString() : null);
			string machine = (doc.RootElement.TryGetProperty("machine", out var value3) ? value3.GetString() : null);
			string text3 = (doc.RootElement.TryGetProperty("nonce", out var value4) ? value4.GetString() : null);
			string text4 = (doc.RootElement.TryGetProperty("proof", out var value5) ? value5.GetString() : null);
			string? session = (doc.RootElement.TryGetProperty("sessionId", out var sessionValue) ? sessionValue.GetString() : null);
			context.Response.ContentType = "text/plain; charset=utf-8";
			if (!_enabled)
			{
				await context.Response.WriteAsync("no\tthe passwords are switched off on this server");
				return;
			}
			if (!HasPassword(text) || string.IsNullOrEmpty(text3) || string.IsNullOrEmpty(text4))
			{
				await context.Response.WriteAsync("no\twrong password");
				return;
			}
			if (!Nonces.TryRemove(text3, out (string, DateTime) value6) || value6.Item2 < DateTime.UtcNow || !string.Equals(value6.Item1, text, StringComparison.OrdinalIgnoreCase))
			{
				logger.Warning("[FikaFixes] profile password: the answer for '" + text + "' used an unknown or expired challenge - it was refused.", (Exception)null);
				await context.Response.WriteAsync("no\tthat check expired - try again");
				return;
			}
			if (Owners.TryGetValue(text, out string value7) && !string.IsNullOrEmpty(value7) && !KeyResets.ContainsKey(text) && (string.IsNullOrEmpty(text2) || !string.Equals(value7, text2, StringComparison.OrdinalIgnoreCase)))
			{
				logger.Warning($"[FikaFixes] profile password: a sign in for '{NameOf(text)}' was refused - it came from install '{(string.IsNullOrEmpty(text2) ? "none" : text2.Substring(0, 8))}' and that account is linked to '{value7.Substring(0, 8)}'.", (Exception)null);
				await context.Response.WriteAsync("no\tThis account is linked to another game install - the password cannot be used from here.");
				return;
			}
			byte[] nonce = Convert.FromHexString(text3);
			string s = ProofFor(text, nonce);
			byte[] array;
			try
			{
				array = Convert.FromHexString(text4);
			}
			catch
			{
				array = Array.Empty<byte>();
			}
			if (array.Length != 32 || !CryptographicOperations.FixedTimeEquals(array, Convert.FromHexString(s)))
			{
				logger.Warning("[FikaFixes] profile password: wrong password for character '" + text + "'.", (Exception)null);
				await context.Response.WriteAsync("no\twrong password");
				return;
			}
			GrantTicket(text);
			UnlockSession(session, text);
			CountAddress(text, ClientIp(context));
			RememberMachine(text, machine);
			RememberClient(text, text2);
			logger.Info($"[FikaFixes] profile password: correct password for '{NameOf(text)}' ({text}) - the next pick of it is let through, and that session keeps it.", (Exception)null);
			await context.Response.WriteAsync("ok");
		}
		catch (Exception ex)
		{
			context.Response.StatusCode = 500;
			await context.Response.WriteAsync("no\t" + ex.Message);
		}
	}

	internal static string ProofFor(string profileId, byte[] nonce)
	{
		if (!Secrets.TryGetValue(profileId, out (byte[], byte[], int) value))
		{
			return string.Empty;
		}
		byte[] array = new byte[nonce.Length + value.Item1.Length];
		Buffer.BlockCopy(nonce, 0, array, 0, nonce.Length);
		Buffer.BlockCopy(value.Item1, 0, array, nonce.Length, value.Item1.Length);
		return Convert.ToHexString(SHA256.HashData(array)).ToLowerInvariant();
	}

	private async Task ServeSet(HttpContext context)
	{
		try
		{
			(string, string, string, string, string) tuple = await ReadBody(context);
			string item = tuple.Item1;
			string item2 = tuple.Item2;
			string item3 = tuple.Item3;
			string item4 = tuple.Item4;
			string text = ResolveForGate(item);
			context.Response.ContentType = "text/plain; charset=utf-8";
			if (string.IsNullOrWhiteSpace(text))
			{
				await context.Response.WriteAsync("no\tno character was named");
				return;
			}
			bool flag = Resets.ContainsKey(text);
			if (HasPassword(text) && !flag)
			{
				await context.Response.WriteAsync("no\tthat character already has a password - a reset has to be sent from the server first");
				return;
			}
			if (string.IsNullOrWhiteSpace(item2) || item2.Length < 4)
			{
				await context.Response.WriteAsync("no\tthe password needs at least 4 characters");
				return;
			}
			string text2 = File.ReadAllText(_configPath);
			if (flag)
			{
				string pattern = "(\"" + Regex.Escape(text) + "\"\\s*:\\s*\\{[^}]*?\"ResetPending\"\\s*:\\s*)true";
				text2 = ((!Regex.IsMatch(text2, pattern, RegexOptions.Singleline)) ? text2.Replace("\"" + text + "\"", "\"" + text + "\"") : Regex.Replace(text2, pattern, "$1false", RegexOptions.Singleline));
			}
			string text3 = "\"" + item2.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
			if (text2.Contains("\"" + text + "\""))
			{
				string pattern2 = "(\"" + Regex.Escape(text) + "\"\\s*:\\s*\\{[^}]*?\"Password\"\\s*:\\s*)\"[^\"]*\"";
				text2 = Regex.Replace(text2, pattern2, "$1" + text3, RegexOptions.Singleline);
				File.WriteAllText(_configPath, text2);
				Load();
				GrantTicket(text);
				UnlockSession(tuple.Item5, text);
				CountAddress(text, ClientIp(context));
				RememberMachine(text, item4);
				RememberClient(text, item3);
				logger.Success($"[FikaFixes] profile password: a {(flag ? "new password (reset)" : "password")} was set in game for '{NameOf(text)}' ({text}) - it is active now.", (Exception)null);
				await context.Response.WriteAsync("ok");
				return;
			}
			FikaFixesProfilePasswordConfig fikaFixesProfilePasswordConfig = JsonSerializer.Deserialize<FikaFixesProfilePasswordConfig>(text2, new JsonSerializerOptions
			{
				ReadCommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true
			}) ?? new FikaFixesProfilePasswordConfig();
			FikaFixesProfilePasswordConfig fikaFixesProfilePasswordConfig2 = fikaFixesProfilePasswordConfig;
			if (fikaFixesProfilePasswordConfig2.Profiles == null)
			{
				fikaFixesProfilePasswordConfig2.Profiles = new Dictionary<string, ProfilePasswordEntry>();
			}
			fikaFixesProfilePasswordConfig.Profiles[text] = new ProfilePasswordEntry
			{
				Name = NameOf(text),
				Password = item2,
				Hint = string.Empty
			};
			WriteListing(fikaFixesProfilePasswordConfig);
			Load();
			GrantTicket(text);
			UnlockSession(tuple.Item5, text);
			logger.Success($"[FikaFixes] profile password: a password was set in game for '{NameOf(text)}' ({text}) - it is active now.", (Exception)null);
			await context.Response.WriteAsync("ok");
		}
		catch (Exception ex)
		{
			context.Response.StatusCode = 500;
			await context.Response.WriteAsync("no\t" + ex.Message);
		}
	}

	private async Task ServeForgot(HttpContext context)
	{
		try
		{
			string text;
			string text2;
			string text3;
			string a;
			using (JsonDocument jsonDocument = JsonDocument.Parse(await new StreamReader(context.Request.Body).ReadToEndAsync(), new JsonDocumentOptions
			{
				CommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true
			}))
			{
				text = Resolve(jsonDocument.RootElement.TryGetProperty("profileId", out var value) ? value.GetString() : null);
				text2 = (jsonDocument.RootElement.TryGetProperty("launchId", out var value2) ? value2.GetString() : null);
				text3 = (jsonDocument.RootElement.TryGetProperty("client", out var value3) ? value3.GetString() : null);
				a = (jsonDocument.RootElement.TryGetProperty("kind", out var value4) ? value4.GetString() : null);
				if (jsonDocument.RootElement.TryGetProperty("machine", out var value5))
				{
					value5.GetString();
				}
			}
			context.Response.ContentType = "text/plain; charset=utf-8";
			if (string.IsNullOrWhiteSpace(text))
			{
				await context.Response.WriteAsync("no\tno character was named");
				return;
			}
			string text4 = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
			string text5 = Nickname(Path.Combine("user", "profiles", text + ".json")) ?? NameOf(text);
			if (!string.IsNullOrEmpty(text2) && !PingedLaunches.TryAdd(text2, 0))
			{
				logger.Info("[FikaFixes] profile password: '" + text5 + "' asked again in the same game session - the admin was already told, no second notification was sent.", (Exception)null);
				await context.Response.WriteAsync("no\tYou already asked in this game session - the admin has been told. Start the game again to ask once more.");
				return;
			}
			DateTime utcNow = DateTime.UtcNow;
			if (LastPing.TryGetValue(text, out var value6) && utcNow - value6 < TimeSpan.FromMinutes(2L))
			{
				logger.Info("[FikaFixes] profile password: '" + text5 + "' asked for a reset again within a couple of minutes - no second notification was sent.", (Exception)null);
				await context.Response.WriteAsync("no\tA request was sent a moment ago - give the admin a minute.");
				return;
			}
			LastPing[text] = utcNow;
			string text6 = Owner(text);
			bool flag = !string.IsNullOrEmpty(text6) && !string.Equals(text6, text4, StringComparison.OrdinalIgnoreCase);
			bool flag2 = Owners.TryGetValue(text, out string value7) && !string.IsNullOrEmpty(value7);
			bool flag3 = flag2 && !string.IsNullOrEmpty(text3) && !string.Equals(value7, text3, StringComparison.OrdinalIgnoreCase);
			bool flag4 = !flag2 & flag;
			bool warned = flag3 | flag4;
			ISptLogger<FikaFixesProfilePasswords> val = logger;
			string text7 = $"[FikaFixes] profile password: '{text5}' ({text}) asked for a {(string.Equals(a, "key", StringComparison.OrdinalIgnoreCase) ? "KEY reset" : "password reset")} from {text4} - addresses seen: {Tally(text)}; owner {(string.IsNullOrEmpty(text6) ? "unknown" : text6)}";
			string text8;
			if (flag3)
			{
				text8 = " - DIFFERENT INSTALL";
			}
			else
			{
				text8 = (flag4 ? " - NO KEY ON RECORD AND A DIFFERENT ADDRESS" : "");
			}
			val.Warning(text7 + text8 + ((flag && !warned) ? " (address differs, key matches: expected)" : ""), (Exception)null);
			if (string.IsNullOrEmpty(_webhook))
			{
				await context.Response.WriteAsync("no\tno Discord webhook is configured (\"DiscordWebhook\" in config/profile_passwords.json)");
				return;
			}
			using HttpClient http = new HttpClient();
			http.Timeout = TimeSpan.FromSeconds(15L);
			string text9 = ((!string.IsNullOrEmpty(_publicUrl)) ? _publicUrl : ((context.Request.IsHttps ? "https://" : "http://") + context.Request.Host.Value));
			string text10 = Guid.NewGuid().ToString("N");
			string text11 = (string.Equals(a, "key", StringComparison.OrdinalIgnoreCase) ? "key" : "password");
			bool flag5 = text11 == "key";
			Approvals[text10] = (text, text11, DateTime.UtcNow + TimeSpan.FromDays(1));
			string content = JsonSerializer.Serialize(new
			{
				content = _ping + (flag5 ? " - **a new game install asked to link to this account** (key reset):\n" : " - a password reset was asked for:\n") + "`" + (string.Equals(text5, text, StringComparison.OrdinalIgnoreCase) ? text5 : (text5 + "` (`" + text)) + "`\nfrom `" + text4 + "`" + (flag ? (" (**not** the usual `" + text6 + "`)") : "") + "\naddresses seen: `" + Tally(text) + "`\n\n" + (flag5 ? "One click links it (the link allows the key reset, then says so):\n" : "One click does it (the link allows the reset, then says so):\n") + text9 + "/fika-fixes/profile-password/approve?token=" + text10 + "\n\nOr open the config web app: " + text9 + "/fika-fixes",
				allowed_mentions = new
				{
					parse = new string[1] { "users" }
				}
			});
			using StringContent content2 = new StringContent(content, Encoding.UTF8, "application/json");
			using HttpResponseMessage response = await http.PostAsync(_webhook, content2);
			if (!response.IsSuccessStatusCode)
			{
				logger.Warning($"[FikaFixes] profile password: the Discord webhook answered {(int)response.StatusCode} - the request was not delivered.", (Exception)null);
				await context.Response.WriteAsync("no\tthe notification could not be sent");
				return;
			}
			if (warned)
			{
				logger.Success("[FikaFixes] profile password: the reset request was reported to Discord (one message, with the link to allow it).", (Exception)null);
				await context.Response.WriteAsync("ok");
				return;
			}
			logger.Success("[FikaFixes] profile password: the reset request was sent to Discord.", (Exception)null);
			await context.Response.WriteAsync("ok");
		}
		catch (Exception ex)
		{
			context.Response.StatusCode = 500;
			await context.Response.WriteAsync("no\t" + ex.Message);
		}
	}

	private async Task ServeKey(HttpContext context)
	{
		try
		{
			context.Response.ContentType = "text/plain; charset=utf-8";
			string only = context.Request.Query["profileId"].ToString();
			List<string> list = KeyResets.Keys.ToList();
			if (!string.IsNullOrEmpty(only))
			{
				list = list.Where((string id) => string.Equals(id, only, StringComparison.OrdinalIgnoreCase)).ToList();
			}
			if (list.Count == 0)
			{
				await context.Response.WriteAsync("none");
				return;
			}
			string text = list[0];
			string key = string.Empty;
			if (!UpdateEntry(text, (ProfilePasswordEntry entry) =>
			{
				key = (string.IsNullOrWhiteSpace(entry.PendingClientKey) ? Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant() : entry.PendingClientKey);
				entry.Client = key;
				entry.PendingClientKey = key;
				entry.KeyResetPending = false;
			}))
			{
				logger.Warning("[FikaFixes] profile password: a key was asked for '" + text + "' but that character is not in the config.", (Exception)null);
				await context.Response.WriteAsync("none");
				return;
			}
			logger.Success($"[FikaFixes] profile password: '{NameOf(text)}' ({text}) was given a new key ({key.Substring(0, 8)}…) on request from {ClientIp(context)} - that key is linked now.", (Exception)null);
			await context.Response.WriteAsync("ok\t" + key);
		}
		catch (Exception ex)
		{
			context.Response.StatusCode = 500;
			await context.Response.WriteAsync("no\t" + ex.Message);
		}
	}

	private async Task ServeClaim(HttpContext context)
	{
		try
		{
			(string, string, string, string, string) tuple = await ReadBody(context);
			string item = tuple.Item1;
			string item2 = tuple.Item4;
			string text = Resolve(item);
			string value = ClientIp(context);
			context.Response.ContentType = "text/plain; charset=utf-8";
			if (string.IsNullOrEmpty(text) || !KeyResets.ContainsKey(text))
			{
				logger.Warning($"[FikaFixes] profile password: a key was asked for '{text}' but it is not open for one from '{value}' (known: {Tally(text)}).", (Exception)null);
				await context.Response.WriteAsync("no\tthis character is not open for a new key from here");
				return;
			}
			FikaFixesProfilePasswordConfig fikaFixesProfilePasswordConfig = JsonSerializer.Deserialize<FikaFixesProfilePasswordConfig>(File.ReadAllText(_configPath), new JsonSerializerOptions
			{
				ReadCommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true
			}) ?? new FikaFixesProfilePasswordConfig();
			FikaFixesProfilePasswordConfig fikaFixesProfilePasswordConfig2 = fikaFixesProfilePasswordConfig;
			if (fikaFixesProfilePasswordConfig2.Profiles == null)
			{
				fikaFixesProfilePasswordConfig2.Profiles = new Dictionary<string, ProfilePasswordEntry>();
			}
			if (!fikaFixesProfilePasswordConfig.Profiles.TryGetValue(text, out ProfilePasswordEntry value2) || value2 == null)
			{
				await context.Response.WriteAsync("no\tthat character is not in the config");
				return;
			}
			string text2 = (value2.PendingClientKey = (value2.Client = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant()));
			value2.KeyResetPending = false;
			if (!string.IsNullOrWhiteSpace(item2))
			{
				value2.Machine = item2;
			}
			WriteListing(fikaFixesProfilePasswordConfig);
			Load();
			RememberMachine(text, item2);
			logger.Success($"[FikaFixes] profile password: the key for '{NameOf(text)}' ({text}) was handed to the client calling from {value} - that client is linked now: {text2.Substring(0, 8)}…", (Exception)null);
			await context.Response.WriteAsync("ok\t" + text2);
		}
		catch (Exception ex)
		{
			context.Response.StatusCode = 500;
			await context.Response.WriteAsync("no\t" + ex.Message);
		}
	}

	private async Task ServeRelink(HttpContext context)
	{
		try
		{
			(string, string, string, string, string) tuple = await ReadBody(context);
			string item = tuple.Item1;
			string item2 = tuple.Item3;
			string item3 = tuple.Item4;
			string text = Resolve(item);
			string text2 = ClientIp(context);
			context.Response.ContentType = "text/plain; charset=utf-8";
			if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(item2) || !KeyResets.ContainsKey(text))
			{
				await context.Response.WriteAsync("no\tthis character is not open for a new install");
				return;
			}
			string usual = Owner(text);
			if (!IsKnownAddress(text, text2))
			{
				logger.Warning($"[FikaFixes] profile password: a re-link for '{NameOf(text)}' was refused - it came from '{text2}' and that character is only known from: {Tally(text)}.", (Exception)null);
				SendWarning(text, NameOf(text), "a **new install** tried to link itself from an address this character is not played from", text2, usual);
				await context.Response.WriteAsync("no\tthis install is not at an address this character is played from (" + Tally(text) + ")");
				return;
			}
			string text3 = File.ReadAllText(_configPath);
			string pattern = "(\"" + Regex.Escape(text) + "\"\\s*:\\s*\\{[^}]*?\"KeyResetPending\"\\s*:\\s*)true";
			if (Regex.IsMatch(text3, pattern, RegexOptions.Singleline))
			{
				text3 = Regex.Replace(text3, pattern, "$1false", RegexOptions.Singleline);
			}
			string pattern2 = "(\"" + Regex.Escape(text) + "\"\\s*:\\s*\\{[^}]*?\"Client\"\\s*:\\s*)\"[^\"]*\"";
			string text4 = "\"" + item2.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
			if (Regex.IsMatch(text3, pattern2, RegexOptions.Singleline))
			{
				text3 = Regex.Replace(text3, pattern2, "$1" + text4, RegexOptions.Singleline);
			}
			File.WriteAllText(_configPath, text3);
			Load();
			RememberMachine(text, item3);
			logger.Success($"[FikaFixes] profile password: '{NameOf(text)}' ({text}) is linked to a new install ({item2.Substring(0, Math.Min(8, item2.Length))} on {(string.IsNullOrEmpty(item3) ? "unknown" : item3)}) - only it may sign in now.", (Exception)null);
			await context.Response.WriteAsync("ok");
		}
		catch (Exception ex)
		{
			context.Response.StatusCode = 500;
			await context.Response.WriteAsync("no\t" + ex.Message);
		}
	}

	private async Task ServeApprove(HttpContext context)
	{
		string text = context.Request.Query["token"].ToString();
		context.Response.ContentType = "text/html; charset=utf-8";
		if (string.IsNullOrEmpty(text) || !Approvals.TryRemove(text, out (string, string, DateTime) value) || value.Item3 < DateTime.UtcNow)
		{
			await context.Response.WriteAsync(Page("That link is used up", "It was already used, or it is older than a day. Ask them to press &quot;Forgot password?&quot; again."));
			return;
		}
		string item = value.Item1;
		bool flag = string.Equals(value.Item2, "key", StringComparison.OrdinalIgnoreCase);
		if (flag)
		{
			string text2 = ClientIp(context);
			if (!IsKnownAddress(item, text2))
			{
				logger.Warning($"[FikaFixes] profile password: a key reset for '{NameOf(item)}' was refused - it was clicked from '{text2}' and that character is only known from: {Tally(item)}.", (Exception)null);
				await context.Response.WriteAsync(Page("That did not match", "This link was opened from an address this character is not played from, so nothing was changed. Start the game on your own machine and ask for the key reset from there."));
				return;
			}
		}
		try
		{
			string input = File.ReadAllText(_configPath);
			if (flag)
			{
				string made = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
				bool flag2 = UpdateEntry(item, (ProfilePasswordEntry entry) =>
				{
					entry.PendingClientKey = made;
					entry.KeyResetPending = true;
				});
				logger.Success($"[FikaFixes] profile password: a KEY reset for '{NameOf(item)}' ({item}) was allowed - the new key ({made.Substring(0, 8)}...) was " + (flag2 ? "written to the profile." : "NOT written (that character is not in the config) - check the file by hand."), (Exception)null);
				await context.Response.WriteAsync(Page("Key reset allowed", "<b>" + WebUtility.HtmlEncode(NameOf(item)) + "</b> will pick up the new key the next time the game starts. Nothing else is needed - you can close this."));
				return;
			}
			string text3 = (flag ? "KeyResetPending" : "ResetPending");
			string pattern = "(\"" + Regex.Escape(item) + "\"\\s*:\\s*\\{[^}]*?\"" + text3 + "\"\\s*:\\s*)(true|false)";
			File.WriteAllText(contents: (!Regex.IsMatch(input, pattern, RegexOptions.Singleline)) ? Regex.Replace(input, "(\"" + Regex.Escape(item) + "\"\\s*:\\s*\\{)", "$1 \"" + text3 + "\": true,", RegexOptions.Singleline) : Regex.Replace(input, pattern, "$1true", RegexOptions.Singleline), path: _configPath);
			Load();
			logger.Success($"[FikaFixes] profile password: a reset for '{NameOf(item)}' ({item}) was allowed from the Discord link - it applies the next time they are on the character selection screen.", (Exception)null);
			await context.Response.WriteAsync(Page(flag ? "Key reset allowed" : "Reset allowed", "<b>" + WebUtility.HtmlEncode(NameOf(item)) + "</b> can set a new password the next time they are on the character selection screen. Nothing else is needed - you can close this."));
		}
		catch (Exception ex)
		{
			context.Response.StatusCode = 500;
			await context.Response.WriteAsync(Page("That did not work", ex.Message));
		}
	}

	private static string Page(string title, string body)
	{
		return "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>" + title + "</title><style>body{font-family:Segoe UI,system-ui,Arial;background:#0d0f12;color:#e8eaed;display:flex;align-items:center;justify-content:center;height:100vh;margin:0}.card{background:#15181d;border:1px solid #262b33;padding:30px 34px;border-radius:10px;max-width:420px}h1{font-size:18px;margin:0 0 8px;color:#f2a33c}p{color:#9aa0a6;font-size:14px;line-height:1.5;margin:0}</style></head><body><div class=\"card\"><h1>" + WebUtility.HtmlEncode(title) + "</h1><p>" + body + "</p></div></body></html>";
	}

	private static async Task<(string? ProfileId, string? Password, string? Client, string? Machine, string? SessionId)> ReadBody(HttpContext context)
	{
		using JsonDocument jsonDocument = JsonDocument.Parse(await new StreamReader(context.Request.Body).ReadToEndAsync(), new JsonDocumentOptions
		{
			CommentHandling = JsonCommentHandling.Skip,
			AllowTrailingCommas = true
		});
		string item = (jsonDocument.RootElement.TryGetProperty("profileId", out var value) ? value.GetString() : null);
		string item2 = (jsonDocument.RootElement.TryGetProperty("password", out var value2) ? value2.GetString() : null);
		string item3 = (jsonDocument.RootElement.TryGetProperty("client", out var value3) ? value3.GetString() : null);
		string item4 = (jsonDocument.RootElement.TryGetProperty("machine", out var value4) ? value4.GetString() : null);
		string item5 = (jsonDocument.RootElement.TryGetProperty("sessionId", out var value5) ? value5.GetString() : null);
		return (ProfileId: item, Password: item2, Client: item3, Machine: item4, SessionId: item5);
	}

	private static string ClientIp(HttpContext context)
	{
		return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
	}

	private static void CountAddress(string profileId, string ip)
	{
		if (string.IsNullOrEmpty(profileId) || string.IsNullOrEmpty(ip) || ip == "unknown")
		{
			return;
		}
		Dictionary<string, int> orAdd = Addresses.GetOrAdd(profileId, (string _) => new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
		lock (orAdd)
		{
			orAdd.TryGetValue(ip, out var value);
			orAdd[ip] = value + 1;
		}
		try
		{
			string json = File.ReadAllText(_configPath);
			FikaFixesProfilePasswordConfig fikaFixesProfilePasswordConfig = JsonSerializer.Deserialize<FikaFixesProfilePasswordConfig>(json, new JsonSerializerOptions
			{
				ReadCommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true
			});
			if (fikaFixesProfilePasswordConfig?.Profiles != null && fikaFixesProfilePasswordConfig.Profiles.TryGetValue(profileId, out ProfilePasswordEntry value2) && value2 != null)
			{
				value2.Ips = new Dictionary<string, int>(orAdd, StringComparer.OrdinalIgnoreCase);
				value2.Ip = Owner(profileId);
				WriteListing(fikaFixesProfilePasswordConfig);
			}
		}
		catch
		{
		}
	}

	private static void RememberClient(string profileId, string? client)
	{
		if (string.IsNullOrEmpty(profileId) || string.IsNullOrEmpty(client) || (Owners.TryGetValue(profileId, out string value) && !string.IsNullOrEmpty(value)))
		{
			return;
		}
		Owners[profileId] = client;
		try
		{
			string json = File.ReadAllText(_configPath);
			FikaFixesProfilePasswordConfig fikaFixesProfilePasswordConfig = JsonSerializer.Deserialize<FikaFixesProfilePasswordConfig>(json, new JsonSerializerOptions
			{
				ReadCommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true
			});
			if (fikaFixesProfilePasswordConfig?.Profiles != null && fikaFixesProfilePasswordConfig.Profiles.TryGetValue(profileId, out ProfilePasswordEntry value2) && value2 != null)
			{
				value2.Client = client;
				WriteListing(fikaFixesProfilePasswordConfig);
			}
		}
		catch
		{
		}
	}

	private static string Owner(string profileId)
	{
		if (!Addresses.TryGetValue(profileId, out Dictionary<string, int> value))
		{
			return string.Empty;
		}
		lock (value)
		{
			return (value.Count == 0) ? string.Empty : value.OrderByDescending((KeyValuePair<string, int> pair) => pair.Value).ThenBy((KeyValuePair<string, int> pair) => pair.Key, StringComparer.Ordinal).First()
				.Key;
		}
	}

	private static bool IsKnownAddress(string profileId, string who)
	{
		if (string.IsNullOrEmpty(who) || who == "unknown")
		{
			return true;
		}
		if (!Addresses.TryGetValue(profileId, out Dictionary<string, int> value))
		{
			return true;
		}
		lock (value)
		{
			return value.Count == 0 || value.ContainsKey(who);
		}
	}

	private static string Tally(string profileId)
	{
		if (!Addresses.TryGetValue(profileId, out Dictionary<string, int> value))
		{
			return "none yet";
		}
		lock (value)
		{
			return (value.Count == 0) ? "none yet" : string.Join(", ", from pair in value
				orderby pair.Value descending
				select pair.Key + " x" + pair.Value);
		}
	}

	private static void RememberMachine(string profileId, string? machine)
	{
		if (string.IsNullOrEmpty(profileId) || string.IsNullOrEmpty(machine) || machine == "unknown" || (Machines.TryGetValue(profileId, out string value) && !string.IsNullOrEmpty(value)))
		{
			return;
		}
		Machines[profileId] = machine;
		try
		{
			string json = File.ReadAllText(_configPath);
			FikaFixesProfilePasswordConfig fikaFixesProfilePasswordConfig = JsonSerializer.Deserialize<FikaFixesProfilePasswordConfig>(json, new JsonSerializerOptions
			{
				ReadCommentHandling = JsonCommentHandling.Skip,
				AllowTrailingCommas = true
			});
			if (fikaFixesProfilePasswordConfig?.Profiles != null && fikaFixesProfilePasswordConfig.Profiles.TryGetValue(profileId, out ProfilePasswordEntry value2) && value2 != null)
			{
				value2.Machine = machine;
				WriteListing(fikaFixesProfilePasswordConfig);
			}
		}
		catch
		{
		}
	}

	private static void SendWarning(string profileId, string name, string reason, string who, string usual)
	{
		if (string.IsNullOrEmpty(_webhook))
		{
			return;
		}
		try
		{
			using HttpClient httpClient = new HttpClient
			{
				Timeout = TimeSpan.FromSeconds(15L)
			};
			string content = JsonSerializer.Serialize(new
			{
				content = _ping + " - **a linking attempt was refused**\n`" + name + "` (`" + profileId + "`)\n" + reason + "\nfrom `" + who + "`" + (string.IsNullOrEmpty(usual) ? string.Empty : (", usually `" + usual + "`\n")) + "Nothing was changed - it only happens when you say so.",
				allowed_mentions = new
				{
					parse = new string[1] { "users" }
				}
			});
			using StringContent content2 = new StringContent(content, Encoding.UTF8, "application/json");
			httpClient.PostAsync(_webhook, content2).GetAwaiter().GetResult();
		}
		catch
		{
		}
	}

	private static string Clean(string? value)
	{
		return (value ?? string.Empty).Replace("\t", " ").Replace("\n", " ").Replace("\r", " ")
			.Trim();
	}
}
