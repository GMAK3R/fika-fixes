using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Security;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using EFT;
using EFT.UI;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace FikaFixes;

internal static class ProfilePasswordGate
{
	private static ConfigEntry<bool> _enabled;

	private static readonly Dictionary<string, string> States = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private static readonly HashSet<string> Foreign = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, string> Hints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private static readonly HashSet<string> Verified = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static readonly List<string> Waiting = new List<string>();

	private static string _hint = string.Empty;

	private static string _confirm = string.Empty;

	private static bool _setup;

	private static bool _keyNeeded;

	private static bool _showExit;

	private static bool _reset;

	private static DateTime _fetchedAt = DateTime.MinValue;

	private static bool _fetching;

	private static readonly HttpClient Http = new HttpClient(new HttpClientHandler
	{
		ServerCertificateCustomValidationCallback = (HttpRequestMessage _, X509Certificate2 _, X509Chain _, SslPolicyErrors _) => true
	});

	private static string _pendingId = string.Empty;

	private static string _pendingName = string.Empty;

	private static bool _showPrompt;

	private static string _password = string.Empty;

	private static string _message = string.Empty;

	private static string _lockedCard = "none";

	// True while the character selection was opened from the in-game menu (the swap screen). Only
	// there is picking the card you are already on a no-op worth blocking - at login that card is
	// exactly the one the player has to click to enter the game.
	private static bool _selectionFromMenu;

	private static bool _messageDrawn;

	private static bool _busy;

	private static CharacterSelectionScreen.CharacterSelectionScreenController _controller;

	private static EGameMode _gameMode;

	private static CharacterSelectionProfileData _profileData;

	private static bool _retryReady;

	private static readonly int WindowId = "FikaFixesProfilePassword".GetHashCode();

	private static string _url = "https://127.0.0.1:6969";

	private const int ServerPort = 6969;

	private static string ClientKey = LoadOrCreateClientKey();

	private static readonly string LaunchProfileId = ReadLaunchProfileId();

	private static readonly string LaunchId = Guid.NewGuid().ToString("N");

	private static readonly ConcurrentQueue<Action> MainThread = new ConcurrentQueue<Action>();

	private static readonly Color CardColor = new Color(0.118f, 0.133f, 0.157f, 1f);

	private static readonly Color LineColor = new Color(0.2f, 0.2f, 0.2f, 1f);

	private static readonly Color InputColor = new Color(0.078f, 0.086f, 0.102f, 1f);

	private static readonly Color TextColor = new Color(0.91f, 0.91f, 0.91f, 1f);

	private static readonly Color MutedColor = new Color(0.604f, 0.627f, 0.651f, 1f);

	private static readonly Color LabelColor = new Color(0.812f, 0.824f, 0.839f, 1f);

	private static readonly Color ButtonColor = new Color(0.227f, 0.49f, 1f, 1f);

	private static readonly Color ErrorColor = new Color(1f, 0.42f, 0.42f, 1f);

	private static Texture2D _cardTexture;

	private static Texture2D _inputTexture;

	private static Texture2D _buttonTexture;

	private static Texture2D _buttonHoverTexture;

	private static Texture2D _buttonActiveTexture;

	private static Texture2D _dimTexture;

	private static GUIStyle _cardStyle;

	private static GUIStyle _titleStyle;

	private static GUIStyle _subStyle;

	private static GUIStyle _labelStyle;

	private static GUIStyle _fieldStyle;

	private static GUIStyle _buttonStyle;

	private static GUIStyle _messageStyle;

	private static GUIStyle _keyButtonStyle;

	private static GUIStyle _exitStyle;

	private static string MachineName
	{
		get
		{
			try
			{
				return string.IsNullOrWhiteSpace(Environment.MachineName) ? "unknown" : Environment.MachineName.Trim();
			}
			catch
			{
				return "unknown";
			}
		}
	}

	private static string ServerUrl => _url;

	private static List<string> CandidatesNow()
	{
		return BuildCandidates();
	}

	private static async Task EarlyKeyCheckAsync()
	{
		_ = 1;
		try
		{
			await Task.Delay(4000).ConfigureAwait(continueOnCapturedContext: false);
			string text = (await GetAsync("/fika-fixes/profile-password/key?profileId=" + Uri.EscapeDataString(LaunchProfileId)).ConfigureAwait(continueOnCapturedContext: false)).Trim();
			string[] array = text.Split('\t');
			ManualLogSource logger = Plugin.Logger;
			if (logger != null)
			{
				logger.LogInfo((object)("[FikaFixes] profile password: early key check - " + text + "."));
			}
			if (array.Length >= 2 && string.Equals(array[0], "ok", StringComparison.OrdinalIgnoreCase) && array[1].Length >= 32)
			{
				ClientKey = array[1].Trim();
				SaveClientKey(ClientKey);
				ManualLogSource logger2 = Plugin.Logger;
				if (logger2 != null)
				{
					logger2.LogInfo((object)("[FikaFixes] profile password: a new key was picked up before login - " + ClientKey.Substring(0, 8) + "…"));
				}
			}
		}
		catch (Exception ex)
		{
			ManualLogSource logger3 = Plugin.Logger;
			if (logger3 != null)
			{
				logger3.LogWarning((object)("[FikaFixes] profile password: the early key check failed (" + ex.Message + ")."));
			}
		}
	}

	private static bool SubmitAsyncPrefix(object[] __args)
	{
		try
		{
			string text = null;
			object[] array = __args;
			foreach (object obj in array)
			{
				if (obj != null)
				{
					PropertyInfo property = obj.GetType().GetProperty("ProfileId");
					if ((object)property != null && property.GetValue(obj) is string text2 && !string.IsNullOrEmpty(text2))
					{
						text = text2;
						break;
					}
				}
			}
			ManualLogSource logger = Plugin.Logger;
			if (logger != null)
			{
				logger.LogInfo((object)("[FikaFixes] profile password: the welcome screen submitted " + ((text == null) ? "<no profile id in the payload>" : ("'" + text + "'")) + " while the lock is '" + _lockedCard + "'."));
			}
			string text3 = string.Empty;
			array = __args;
			foreach (object obj2 in array)
			{
				if (obj2 != null && obj2.GetType().Name.Contains("GameMode", StringComparison.Ordinal))
				{
					text3 = obj2.ToString() ?? string.Empty;
					break;
				}
			}
			bool flag = text3.IndexOf("season", StringComparison.OrdinalIgnoreCase) >= 0;
			if (_selectionFromMenu && ((_lockedCard == "pve" && !flag) || ((_lockedCard == "seasonal") & flag)))
			{
				ManualLogSource logger2 = Plugin.Logger;
				if (logger2 != null)
				{
					logger2.LogInfo((object)("[FikaFixes] profile password: the " + _lockedCard + " card was picked while it is locked (mode '" + text3 + "') - the swap in the game menu moves the lock."));
				}
				return false;
			}
		}
		catch
		{
		}
		return true;
	}

	/// <summary>Marks the selection screen as the in-game swap screen (not the login screen).</summary>
	private static void FromMenuPrefix()
	{
		_selectionFromMenu = true;
	}

	/// <summary>A pick was accepted - the swap screen (if this was one) is done.</summary>
	private static bool AllowPick()
	{
		_selectionFromMenu = false;
		return true;
	}

	private static void CardSetupPrefix(MethodBase __originalMethod)
	{
		try
		{
			ManualLogSource logger = Plugin.Logger;
			if (logger != null)
			{
				logger.LogInfo((object)("[FikaFixes] profile password: the selection screen called " + __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name + "."));
			}
		}
		catch
		{
		}
	}

	private static string? BackendUrlFromArguments()
	{
		try
		{
			char c = '\'';
			string[] commandLineArgs = Environment.GetCommandLineArgs();
			foreach (string text in commandLineArgs)
			{
				int num = text.IndexOf("BackendUrl", StringComparison.OrdinalIgnoreCase);
				if (num < 0)
				{
					continue;
				}
				string text2 = text.Substring(num + "BackendUrl".Length);
				int num2 = text2.IndexOf(':');
				if (num2 < 0)
				{
					continue;
				}
				int j;
				for (j = num2 + 1; j < text2.Length && (text2[j] == ' ' || text2[j] == '"' || text2[j] == c); j++)
				{
				}
				if (j + 1 < text2.Length && text2[j] == 'h' && text2[j + 1] == 't')
				{
					int k;
					for (k = j; k < text2.Length && text2[k] != '"' && text2[k] != c && text2[k] != ',' && text2[k] != '}' && text2[k] != ' '; k++)
					{
					}
					string text3 = text2.Substring(j, k - j).TrimEnd('/');
					if (!string.IsNullOrEmpty(text3) && Uri.TryCreate(text3, UriKind.Absolute, out Uri _))
					{
						return text3;
					}
				}
			}
		}
		catch
		{
		}
		return null;
	}

	private static IEnumerable<string> AddressFiles()
	{
		List<string> list = new List<string>();
		try
		{
			string directoryName = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
			if (!string.IsNullOrEmpty(directoryName))
			{
				list.Add(directoryName);
			}
		}
		catch
		{
		}
		List<string> list2 = new List<string>();
		try
		{
			string[] commandLineArgs = Environment.GetCommandLineArgs();
			foreach (string text in commandLineArgs)
			{
				int num = text.IndexOf("SPT_Runtime", StringComparison.OrdinalIgnoreCase);
				if (num >= 0)
				{
					string directoryName2 = Path.GetDirectoryName(text.Substring(0, num + "SPT_Runtime".Length).Replace("\"", string.Empty).Replace("'", string.Empty)
						.Trim(' ', '='));
					if (!string.IsNullOrEmpty(directoryName2))
					{
						list2.Add(directoryName2);
					}
				}
			}
		}
		catch
		{
		}
		foreach (string item in list2)
		{
			list.Add(Path.Combine(item, "SPT_Runtime", "user", "mods", "fika-fixes", "config"));
			list.Add(item);
		}
		foreach (string item2 in list)
		{
			yield return Path.Combine(item2, "server_ip.json");
		}
	}

	private static string? AddressFrom(string file)
	{
		try
		{
			if (!File.Exists(file))
			{
				return null;
			}
			string text = File.ReadAllText(file);
			int num = text.IndexOf("\"Address\"", StringComparison.OrdinalIgnoreCase);
			if (num < 0)
			{
				return null;
			}
			string text2 = text.Substring(num + "\"Address\"".Length);
			int num2 = text2.IndexOf(':');
			if (num2 < 0)
			{
				return null;
			}
			string text3 = text2.Substring(num2 + 1).Replace("\"", string.Empty).Replace(",", string.Empty)
				.Replace("}", string.Empty)
				.Trim();
			return string.IsNullOrWhiteSpace(text3) ? null : text3;
		}
		catch
		{
			return null;
		}
	}

	private static List<string> BuildCandidates()
	{
		List<string> list = new List<string>();
		foreach (string item in AddressFiles())
		{
			string text = AddressFrom(item);
			if (!string.IsNullOrWhiteSpace(text))
			{
				string clean = text.Trim().TrimEnd('/');
				if (!clean.StartsWith("http", StringComparison.OrdinalIgnoreCase))
				{
					clean = "https://" + clean;
				}
				clean = clean.Replace("//0.0.0.0", "//127.0.0.1");
				if (Uri.TryCreate(clean, UriKind.Absolute, out Uri _) && !list.Exists((string item) => string.Equals(item, clean, StringComparison.OrdinalIgnoreCase)))
				{
					list.Add(clean);
				}
			}
		}
		string launched = BackendUrlFromArguments();
		if (!string.IsNullOrEmpty(launched) && !list.Exists((string item) => string.Equals(item, launched, StringComparison.OrdinalIgnoreCase)))
		{
			list.Add(launched);
		}
		if (list.Count == 0)
		{
			list.Add("https://127.0.0.1:" + 6969);
		}
		return list;
	}

	private static async Task<string> GetAsync(string path)
	{
		Exception ex = null;
		foreach (string candidate in CandidatesNow())
		{
			if (!Uri.TryCreate(candidate + path, UriKind.Absolute, out Uri _))
			{
				ManualLogSource logger = Plugin.Logger;
				if (logger != null)
				{
					logger.LogWarning((object)("[FikaFixes] profile password: skipping an address that is not a usable URL ('" + candidate + "')."));
				}
				continue;
			}
			try
			{
				string result2 = await Http.GetStringAsync(candidate + path).ConfigureAwait(continueOnCapturedContext: false);
				_url = candidate;
				return result2;
			}
			catch (Exception ex2)
			{
				ex = ex2;
			}
		}
		throw ex ?? new Exception("no address answered");
	}

	private static void SaveClientKey(string key)
	{
		try
		{
			string text = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? string.Empty, "client.key");
			File.WriteAllText(text, key);
			ManualLogSource logger = Plugin.Logger;
			if (logger != null)
			{
				logger.LogInfo((object)("[FikaFixes] profile password: this install's key was updated (" + text + ")."));
			}
		}
		catch (Exception ex)
		{
			ManualLogSource logger2 = Plugin.Logger;
			if (logger2 != null)
			{
				logger2.LogWarning((object)("[FikaFixes] profile password: could not save the new key (" + ex.Message + ")."));
			}
		}
	}

	private static string NewClientKey()
	{
		try
		{
			Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? string.Empty, "client.key");
			byte[] array = new byte[32];
			using (RandomNumberGenerator randomNumberGenerator = RandomNumberGenerator.Create())
			{
				randomNumberGenerator.GetBytes(array);
			}
			string result = ToHex(array);
			ManualLogSource logger = Plugin.Logger;
			if (logger != null)
			{
				logger.LogInfo((object)"[FikaFixes] profile password: a new key was made for a link.");
			}
			return result;
		}
		catch (Exception ex)
		{
			ManualLogSource logger2 = Plugin.Logger;
			if (logger2 != null)
			{
				logger2.LogWarning((object)("[FikaFixes] profile password: could not make a new key (" + ex.Message + ")."));
			}
			return Guid.NewGuid().ToString("N");
		}
	}

	private static string LoadOrCreateClientKey()
	{
		try
		{
			string text = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? string.Empty, "client.key");
			if (File.Exists(text))
			{
				string text2 = File.ReadAllText(text).Trim();
				if (text2.Length >= 32)
				{
					return text2;
				}
			}
			byte[] array = new byte[32];
			using (RandomNumberGenerator randomNumberGenerator = RandomNumberGenerator.Create())
			{
				randomNumberGenerator.GetBytes(array);
			}
			string text3 = ToHex(array);
			File.WriteAllText(text, text3);
			ManualLogSource logger = Plugin.Logger;
			if (logger != null)
			{
				logger.LogInfo((object)("[FikaFixes] profile password: made this install's key (" + text + ")."));
			}
			return text3;
		}
		catch (Exception ex)
		{
			ManualLogSource logger2 = Plugin.Logger;
			if (logger2 != null)
			{
				logger2.LogWarning((object)("[FikaFixes] profile password: could not keep this install's key (" + ex.Message + ") - it is per game start instead."));
			}
			return Guid.NewGuid().ToString("N");
		}
	}

	private static string ReadLaunchProfileId()
	{
		try
		{
			string[] commandLineArgs = Environment.GetCommandLineArgs();
			foreach (string text in commandLineArgs)
			{
				if (text.StartsWith("-token=", StringComparison.OrdinalIgnoreCase))
				{
					return text.Substring("-token=".Length).Trim().Trim('"');
				}
			}
		}
		catch
		{
		}
		return string.Empty;
	}

	private static void FindServerUrl()
	{
		try
		{
			string[] commandLineArgs = Environment.GetCommandLineArgs();
			foreach (string text in commandLineArgs)
			{
				if (!text.StartsWith("-config=", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				Match match = Regex.Match(text.Substring("-config=".Length), "BackendUrl\\s*:\\s*[\"'`]([^\"'`]+)");
				if (match.Success && match.Groups[1].Value.Length > 0)
				{
					string text2 = match.Groups[1].Value.Trim().TrimEnd('/');
					_url = (text2.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? text2 : ("https://" + text2));
					ManualLogSource logger = Plugin.Logger;
					if (logger != null)
					{
						logger.LogInfo((object)("[FikaFixes] profile password: the game's server is " + _url + "."));
					}
					return;
				}
			}
		}
		catch (Exception ex)
		{
			ManualLogSource logger2 = Plugin.Logger;
			if (logger2 != null)
			{
				logger2.LogWarning((object)("[FikaFixes] profile password: could not read the server address (" + ex.Message + ")."));
			}
		}
		ManualLogSource logger3 = Plugin.Logger;
		if (logger3 != null)
		{
			logger3.LogInfo((object)("[FikaFixes] profile password: no server address in the launch arguments - using " + _url + "."));
		}
	}

	private static bool _uiBlocked;
	private static UnityEngine.EventSystems.EventSystem? _blockedEventSystem;

	/// <summary>
	/// While the password prompt is up the game's own UI must not react to clicks: the prompt is an
	/// IMGUI overlay, so it keeps working while the uGUI EventSystem under it is disabled. Disabling
	/// the component clears <c>EventSystem.current</c>, so the instance is kept - the unblock has to
	/// re-enable that exact object, otherwise the UI stays dead after the password is accepted.
	/// </summary>
	private static void BlockGameUi(bool block)
	{
		if (!block)
		{
			UnityEngine.EventSystems.EventSystem? blocked = _blockedEventSystem;
			_uiBlocked = false;
			_blockedEventSystem = null;
			if (blocked != null)
			{
				try
				{
					blocked.enabled = true;
				}
				catch
				{
				}
			}
			return;
		}

		try
		{
			_uiBlocked = true;
			UnityEngine.EventSystems.EventSystem? current = UnityEngine.EventSystems.EventSystem.current;
			if (current != null)
			{
				_blockedEventSystem = current;
				current.enabled = false;
			}
		}
		catch
		{
		}
	}

	internal static void PumpMainThread()
	{
		BlockGameUi(_showPrompt);
		Action result;
		while (MainThread.TryDequeue(out result))
		{
			try
			{
				result();
			}
			catch (Exception ex)
			{
				ManualLogSource logger = Plugin.Logger;
				if (logger != null)
				{
					logger.LogWarning((object)("[FikaFixes] profile password: " + ex.Message));
				}
			}
		}
	}

	private static void OnMainThread(Action action)
	{
		MainThread.Enqueue(action);
	}

	internal static void Install(Harmony harmony, ConfigEntry<bool> enabled)
	{
		//IL_00ba: Unknown result type (might be due to invalid IL or missing references)
		//IL_00bf: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cd: Expected Obj, but got Unknown
		//IL_0206: Unknown result type (might be due to invalid IL or missing references)
		//IL_0214: Expected Obj, but got Unknown
		//IL_010d: Unknown result type (might be due to invalid IL or missing references)
		//IL_011b: Expected Obj, but got Unknown
		_enabled = enabled;
		Plugin.TryPatch(harmony, typeof(ProfilePasswordGate), AccessTools.Method(typeof(CharacterSelectionScreen.CharacterSelectionScreenController), "Submit", (Type[])null, (Type[])null), "CharacterSelectionScreenController.Submit (the server's password is asked here)", "SubmitPrefix");
		Plugin.TryPatch(harmony, typeof(ProfilePasswordGate), AccessTools.Method(typeof(TarkovApplication), "OpenCharacterSelectionFromMenu", (Type[])null, (Type[])null), "TarkovApplication.OpenCharacterSelectionFromMenu (in-game swap screen)", "FromMenuPrefix");
		Plugin.TryPatch(harmony, typeof(ProfilePasswordGate), AccessTools.Method(typeof(CharacterSelectionScreen), "Show", new Type[1] { typeof(CharacterSelectionScreen.CharacterSelectionScreenController) }, (Type[])null), "CharacterSelectionScreen.Show (ask the server for its password state)", null, "ShowPostfix");
		try
		{
			ManualLogSource logger = Plugin.Logger;
			if (logger != null)
			{
				logger.LogInfo((object)("[FikaFixes] profile password: launch arguments: " + string.Join(" | ", Environment.GetCommandLineArgs())));
			}
		}
		catch
		{
		}
		try
		{
			if (!ClassInjector.IsTypeRegisteredInIl2Cpp<ProfilePasswordPrompt>())
			{
				ClassInjector.RegisterTypeInIl2Cpp<ProfilePasswordPrompt>();
			}
			GameObject val = new GameObject("FikaFixes_ProfilePasswordPrompt")
			{
				hideFlags = (HideFlags)61
			};
			UnityEngine.Object.DontDestroyOnLoad((UnityEngine.Object)val);
			val.AddComponent<ProfilePasswordPrompt>();
			try
			{
				Type type = AccessTools.TypeByName("EFT.UI.CharacterSelectionScreen");
				MethodInfo methodInfo = (((object)type == null) ? null : AccessTools.Method(type, "SubmitAsync", (Type[])null, (Type[])null));
				if ((object)methodInfo != null)
				{
					harmony.Patch((MethodBase)methodInfo, new HarmonyMethod(typeof(ProfilePasswordGate).GetMethod("SubmitAsyncPrefix", BindingFlags.Static | BindingFlags.NonPublic)), (HarmonyMethod)null, (HarmonyMethod)null, (HarmonyMethod)null, (HarmonyMethod)null);
					ManualLogSource logger2 = Plugin.Logger;
					if (logger2 != null)
					{
						logger2.LogInfo((object)"[FikaFixes] profile password: the welcome screen's submit path is patched for the card lock.");
					}
				}
				else
				{
					ManualLogSource logger3 = Plugin.Logger;
					if (logger3 != null)
					{
						logger3.LogWarning((object)"[FikaFixes] profile password: the welcome screen's submit path was not found - only the first path carries the lock.");
					}
				}
			}
			catch (Exception ex)
			{
				ManualLogSource logger4 = Plugin.Logger;
				if (logger4 != null)
				{
					logger4.LogWarning((object)("[FikaFixes] profile password: could not patch the second submit path (" + ex.Message + ")."));
				}
			}
			try
			{
				Type type2 = AccessTools.TypeByName("EFT.UI.CharacterSelectionScreen");
				if ((object)type2 != null)
				{
					MethodInfo[] methods = type2.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
					foreach (MethodInfo methodInfo2 in methods)
					{
						string name = methodInfo2.Name;
						if (!name.Contains("Show") && !name.Contains("Setup") && !name.Contains("Init") && !name.Contains("Card") && !name.Contains("Update"))
						{
							continue;
						}
						try
						{
							harmony.Patch((MethodBase)methodInfo2, new HarmonyMethod(typeof(ProfilePasswordGate).GetMethod("CardSetupPrefix", BindingFlags.Static | BindingFlags.NonPublic)), (HarmonyMethod)null, (HarmonyMethod)null, (HarmonyMethod)null, (HarmonyMethod)null);
							ManualLogSource logger5 = Plugin.Logger;
							if (logger5 != null)
							{
								logger5.LogInfo((object)("[FikaFixes] profile password: watching " + type2.Name + "." + name + " (card setup diagnostic)."));
							}
						}
						catch
						{
						}
					}
				}
			}
			catch (Exception ex2)
			{
				ManualLogSource logger6 = Plugin.Logger;
				if (logger6 != null)
				{
					logger6.LogWarning((object)("[FikaFixes] profile password: could not watch the selection screen (" + ex2.Message + ")."));
				}
			}
			EarlyKeyCheckAsync();
			ManualLogSource logger7 = Plugin.Logger;
			if (logger7 != null)
			{
				logger7.LogInfo((object)("[FikaFixes] profile password: the prompt is ready (server " + ServerUrl + ")."));
			}
		}
		catch (Exception ex3)
		{
			ManualLogSource logger8 = Plugin.Logger;
			if (logger8 != null)
			{
				logger8.LogWarning((object)("[FikaFixes] profile password: could not set the prompt up (" + ex3.Message + ") - the server still refuses a locked character."));
			}
		}
	}

	private static void ShowPostfix()
	{
		ConfigEntry<bool> enabled = _enabled;
		if (enabled != null && enabled.Value)
		{
			_showPrompt = false;
			BlockGameUi(false);
			_password = string.Empty;
			_confirm = string.Empty;
			_message = string.Empty;
			RefreshAsync();
		}
	}

	private static void AskForTheRest(string justDone)
	{
		lock (Verified)
		{
			Verified.Add(justDone);
		}
		Waiting.RemoveAll((string id) => string.Equals(id, justDone, StringComparison.OrdinalIgnoreCase));
		if (Waiting.Count == 0)
		{
			_showPrompt = false;
			BlockGameUi(false);
			if (_controller != null && _profileData != null)
			{
				RetryPick();
			}
		}
		else
		{
			string text = Waiting[0];
			string value;
			lock (States)
			{
				States.TryGetValue(text, out value);
			}
			OpenCard(text, string.IsNullOrEmpty(value) ? "set" : value);
		}
	}

	private static bool SubmitPrefix(CharacterSelectionScreen.CharacterSelectionScreenController __instance, EGameMode gameMode, CharacterSelectionProfileData profileData)
	{
		//IL_01bd: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			try
			{
				bool flag = ((object)gameMode/*cast due to constrained. prefix*/).ToString().IndexOf("season", StringComparison.OrdinalIgnoreCase) >= 0;
				if (_selectionFromMenu && ((_lockedCard == "pve" && !flag) || ((_lockedCard == "seasonal") & flag)))
				{
					ManualLogSource logger = Plugin.Logger;
					if (logger != null)
					{
						logger.LogInfo((object)("[FikaFixes] profile password: the " + _lockedCard + " card was picked while it is the one being played - use the swap after loading."));
					}
					return false;
				}
			}
			catch
			{
			}
			ConfigEntry<bool> enabled = _enabled;
			if (enabled == null || !enabled.Value)
			{
				return AllowPick();
			}
			// The single server password protects the account, and both cards belong to it - so a pick is
			// gated until the password is entered whether the PvE card or the pve-season card is picked.
			// (Both cards can report the same account id, so the gate is keyed on the account either way.)
			try
			{
				bool flag2 = false;
				lock (Verified)
				{
					flag2 = !string.IsNullOrEmpty(LaunchProfileId) && Verified.Contains(LaunchProfileId);
				}
				if (_showPrompt && !flag2)
				{
					ManualLogSource logger2 = Plugin.Logger;
					if (logger2 != null)
					{
						logger2.LogInfo((object)"[FikaFixes] profile password: a pick was held - the password has not been entered for this profile yet.");
					}
					return false;
				}
			}
			catch
			{
			}
			string text = ((profileData != null) ? profileData.ProfileId : null);
			if (string.IsNullOrEmpty(text))
			{
				return AllowPick();
			}
			// Gate by the account id (it is the one that holds the password) so the pve-season pick does not
			// slip through just because the seasonal card's own id has no recorded state.
			string gateId = (string.IsNullOrEmpty(LaunchProfileId) ? text : LaunchProfileId);
			lock (Verified)
			{
				if (Verified.Contains(gateId))
				{
					return AllowPick();
				}
			}
			string value;
			lock (States)
			{
				States.TryGetValue(gateId, out value);
			}
			bool flag3;
			if (value != null)
			{
				switch (value)
				{
				default:
					if (value.Length == 0)
					{
						break;
					}
					goto case null;
				case "disabled":
				case "open":
					break;
				case null:
					flag3 = false;
					goto IL_01b4;
				}
			}
			flag3 = true;
			goto IL_01b4;
			IL_01b4:
			if (flag3)
			{
				return AllowPick();
			}
			RememberPick(__instance, gameMode, profileData, gateId);
			OpenCard(gateId, string.IsNullOrEmpty(value) ? "set" : value);
			return false;
		}
		catch
		{
			return AllowPick();
		}
	}

	private static void RememberPick(CharacterSelectionScreen.CharacterSelectionScreenController controller, EGameMode gameMode, CharacterSelectionProfileData profileData, string id)
	{
		//IL_0006: Unknown result type (might be due to invalid IL or missing references)
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		_controller = controller;
		_gameMode = gameMode;
		_profileData = profileData;
		_pendingId = id;
		_pendingName = ((Names.TryGetValue(id, out var value) && !string.IsNullOrEmpty(value)) ? value : id);
	}

	private static void OpenCard(string id, string state)
	{
		lock (Foreign)
		{
			_keyNeeded = Foreign.Contains(id);
			_showExit = false;
		}
		_pendingId = id;
		_pendingName = ((Names.TryGetValue(id, out var value) && !string.IsNullOrEmpty(value)) ? value : id);
		_reset = state == "reset";
		bool setup = ((state == "unset" || state == "reset") ? true : false);
		_setup = setup;
		_password = string.Empty;
		_confirm = string.Empty;
		string message;
		if (_reset)
		{
			message = "The admin allowed a reset - set a new password.";
		}
		else if (_setup)
		{
			message = "Set a password for this character to play it.";
		}
		else
		{
			message = ((Hints.TryGetValue(id, out var value2) && !string.IsNullOrEmpty(value2)) ? ("Hint: " + value2) : string.Empty);
		}
		_message = message;
		_busy = false;
		_showPrompt = true;
	}

	private static async Task RefreshAsync()
	{
		ConfigEntry<bool> enabled = _enabled;
		if (enabled == null || !enabled.Value)
		{
			return;
		}
		string url = ServerUrl;
		try
		{
			if (string.IsNullOrEmpty(url))
			{
				return;
			}
			string[] array = (await GetAsync("/fika-fixes/profile-password/allowed").ConfigureAwait(continueOnCapturedContext: false)).Replace("\r", string.Empty).Split('\n');
			bool flag = array.Length != 0 && array[0].Trim().Equals("yes", StringComparison.OrdinalIgnoreCase);
			ManualLogSource logger = Plugin.Logger;
			if (logger != null)
			{
				logger.LogInfo((object)("[FikaFixes] profile password: this address " + (flag ? "may" : "may NOT") + " use the password system (allowed: " + ((array.Length > 1) ? array[1].Trim() : "?") + ")."));
			}
			if (!flag)
			{
				return;
			}
			try
			{
				string text = (await GetAsync("/fika-fixes/profile-password/lock?profileId=" + Uri.EscapeDataString(LaunchProfileId)).ConfigureAwait(continueOnCapturedContext: false)).Trim();
				string lockedCard;
				if (text.StartsWith("none", StringComparison.OrdinalIgnoreCase))
				{
					lockedCard = "none";
				}
				else
				{
					lockedCard = (text.StartsWith("seasonal", StringComparison.OrdinalIgnoreCase) ? "seasonal" : "pve");
				}
				_lockedCard = lockedCard;
				ManualLogSource logger2 = Plugin.Logger;
				if (logger2 != null)
				{
					logger2.LogInfo((object)("[FikaFixes] profile password: the card lock is '" + _lockedCard + "'."));
				}
			}
			catch (Exception ex)
			{
				_lockedCard = "none";
				ManualLogSource logger3 = Plugin.Logger;
				if (logger3 != null)
				{
					logger3.LogWarning((object)("[FikaFixes] profile password: could not read the card lock (" + ex.Message + ")."));
				}
			}
			string text2 = await GetAsync("/fika-fixes/profile-password/all?client=" + ClientKey + "&profileId=" + Uri.EscapeDataString(LaunchProfileId)).ConfigureAwait(continueOnCapturedContext: false);
			List<string> relinked = new List<string>();
			string[] array2 = text2.Replace("\r", string.Empty).Split('\n');
			for (int i = 0; i < array2.Length; i++)
			{
				string[] array3 = array2[i].Trim().Split('\t');
				if (array3.Length < 3 || !string.Equals(array3[2].Trim(), "keyreset", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				string id = array3[0];
				string content = "{\"profileId\":\"" + JsonEscape(id) + "\",\"machine\":\"" + JsonEscape(MachineName) + "\"}";
				using StringContent claimContent = new StringContent(content, Encoding.UTF8, "application/json");
				using HttpResponseMessage claimResponse = await Http.PostAsync(ServerUrl + "/fika-fixes/profile-password/claim", claimContent).ConfigureAwait(continueOnCapturedContext: false);
				string text3 = (await claimResponse.Content.ReadAsStringAsync().ConfigureAwait(continueOnCapturedContext: false)).Trim();
				string[] array4 = text3.Split('\t');
				ManualLogSource logger4 = Plugin.Logger;
				if (logger4 != null)
				{
					logger4.LogInfo((object)("[FikaFixes] profile password: asking for the key for '" + id + "' - " + text3 + "."));
				}
				if (array4.Length > 1 && string.Equals(array4[0], "ok", StringComparison.OrdinalIgnoreCase) && array4[1].Length >= 32)
				{
					ClientKey = array4[1].Trim();
					SaveClientKey(ClientKey);
					relinked.Add(id);
					lock (States)
					{
						States[id] = "set";
					}
					lock (Foreign)
					{
						Foreign.Remove(id);
					}
				}
			}
			string[] lines = text2.Replace("\r", string.Empty).Split('\n');
			List<string> locked = new List<string>();
			string[] array5 = lines;
			for (int j = 0; j < array5.Length; j++)
			{
				string[] array6 = array5[j].Trim().Split('\t');
				if (array6.Length < 3 || string.IsNullOrWhiteSpace(array6[0]))
				{
					continue;
				}
				string text4 = array6[2].Trim().ToLowerInvariant();
				bool flag2 = array6.Length < 4 || array6[3].Trim() != "0";
				lock (States)
				{
					States[array6[0]] = text4;
				}
				lock (Foreign)
				{
					if (flag2)
					{
						Foreign.Remove(array6[0]);
					}
					else
					{
						Foreign.Add(array6[0]);
					}
				}
				if (!string.IsNullOrWhiteSpace(array6[1]))
				{
					Names[array6[0]] = array6[1];
				}
				bool flag3;
				switch (text4)
				{
				case "set":
				case "unset":
				case "reset":
					flag3 = true;
					break;
				default:
					flag3 = false;
					break;
				}
				if (flag3)
				{
					locked.Add(array6[0]);
				}
			}
			foreach (string item in relinked)
			{
				if (!locked.Contains(item))
				{
					locked.Add(item);
				}
			}
			OnMainThread(() =>
			{
				Waiting.Clear();
				foreach (string item2 in locked)
				{
					lock (Verified)
					{
						if (Verified.Contains(item2))
						{
							continue;
						}
					}
					Waiting.Add(item2);
				}
				ManualLogSource logger6 = Plugin.Logger;
				if (logger6 != null)
				{
					logger6.LogInfo((object)("[FikaFixes] profile password: the server lists " + lines.Length + " character(s), " + locked.Count + " needing a password, " + Waiting.Count + " still open" + ((Waiting.Count > 0) ? (" - showing the card for " + Waiting[0]) : "") + "."));
				}
				if (Waiting.Count > 0 && !_showPrompt)
				{
					string text5 = Waiting[0];
					string value;
					lock (States)
					{
						States.TryGetValue(text5, out value);
					}
					OpenCard(text5, string.IsNullOrEmpty(value) ? "set" : value);
				}
			});
		}
		catch (Exception ex2)
		{
			ManualLogSource logger5 = Plugin.Logger;
			if (logger5 != null)
			{
				logger5.LogWarning((object)("[FikaFixes] profile password: could not ask the server at " + url + " (" + ex2.Message + ")."));
			}
		}
	}

	private static async Task FetchStateAsync(string profileId)
	{
		string url = ServerUrl;
		try
		{
			if (!string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(profileId))
			{
				string[] array = (await Http.GetStringAsync(url + "/fika-fixes/profile-password/state?profileId=" + Uri.EscapeDataString(profileId)).ConfigureAwait(continueOnCapturedContext: false)).Replace("\r", string.Empty).Split('\n');
				lock (States)
				{
					States[profileId] = ((array.Length != 0) ? array[0].Trim().ToLowerInvariant() : "disabled");
				}
				if (array.Length > 1 && !string.IsNullOrWhiteSpace(array[1]))
				{
					Hints[profileId] = array[1].Trim();
				}
				if (array.Length > 2 && !string.IsNullOrWhiteSpace(array[2]))
				{
					Names[profileId] = array[2].Trim();
				}
				ManualLogSource logger = Plugin.Logger;
				if (logger != null)
				{
					logger.LogInfo((object)("[FikaFixes] profile password: character '" + profileId + "' is " + (States.TryGetValue(profileId, out var value) ? value : "?") + "."));
				}
			}
		}
		catch (Exception ex)
		{
			ManualLogSource logger2 = Plugin.Logger;
			if (logger2 != null)
			{
				logger2.LogWarning((object)("[FikaFixes] profile password: could not ask the server at " + url + " for '" + profileId + "' (" + ex.Message + ")."));
			}
		}
	}

	private static async Task SetPasswordAsync()
	{
		if (_busy)
		{
			return;
		}
		_busy = true;
		try
		{
			string serverUrl = ServerUrl;
			if (_password != _confirm)
			{
				_message = "The two passwords do not match.";
				return;
			}
			if (_password.Length < 4)
			{
				_message = "The password needs at least 4 characters.";
				return;
			}
			string content = "{\"profileId\":\"" + JsonEscape(_pendingId) + "\",\"password\":\"" + JsonEscape(_password) + "\",\"client\":\"" + ClientKey + "\",\"machine\":\"" + JsonEscape(MachineName) + "\",\"sessionId\":\"" + JsonEscape(LaunchProfileId) + "\"}";
			using StringContent content2 = new StringContent(content, Encoding.UTF8, "application/json");
			using HttpResponseMessage response = await Http.PostAsync(serverUrl + "/fika-fixes/profile-password/set", content2).ConfigureAwait(continueOnCapturedContext: false);
			string[] array = (await response.Content.ReadAsStringAsync().ConfigureAwait(continueOnCapturedContext: false)).Trim().Split('\t');
			if (!string.Equals(array[0], "ok", StringComparison.OrdinalIgnoreCase))
			{
				_message = ((array.Length > 1 && !string.IsNullOrWhiteSpace(array[1])) ? array[1] : "The server did not accept it.");
				return;
			}
			lock (States)
			{
				States[_pendingId] = "set";
			}
			_message = string.Empty;
			ManualLogSource logger = Plugin.Logger;
			if (logger != null)
			{
				logger.LogInfo((object)("[FikaFixes] profile password: the password for '" + _pendingId + "' was set on the server."));
			}
			AskForTheRest(_pendingId);
			RetryPick();
		}
		catch (Exception ex)
		{
			_message = "Could not reach the server: " + ex.Message;
		}
		finally
		{
			_busy = false;
		}
	}

	private static async Task ForgotAsync(string kind = "password")
	{
		if (_busy)
		{
			return;
		}
		_busy = true;
		try
		{
			string serverUrl = ServerUrl;
			string content = "{\"profileId\":\"" + JsonEscape(_pendingId) + "\",\"launchId\":\"" + LaunchId + "\",\"client\":\"" + ClientKey + "\",\"machine\":\"" + JsonEscape(MachineName) + "\",\"kind\":\"" + kind + "\"}";
			using StringContent content2 = new StringContent(content, Encoding.UTF8, "application/json");
			using HttpResponseMessage response = await Http.PostAsync(serverUrl + "/fika-fixes/profile-password/forgot", content2).ConfigureAwait(continueOnCapturedContext: false);
			string text = (await response.Content.ReadAsStringAsync().ConfigureAwait(continueOnCapturedContext: false)).Trim();
			string[] array = text.Split('\t');
			ManualLogSource logger = Plugin.Logger;
			if (logger != null)
			{
				logger.LogInfo((object)("[FikaFixes] profile password: the " + kind + " request was answered '" + string.Join(" | ", array) + "'."));
			}
			if (kind == "key" && string.Equals(array[0], "ok", StringComparison.OrdinalIgnoreCase))
			{
				_showExit = true;
			}
			string message;
			if (string.Equals(array[0], "ok", StringComparison.OrdinalIgnoreCase))
			{
				message = ((kind == "key") ? "The admin has been sent the request - once allowed, this install links itself on the next launch." : "The admin has been sent the request - wait for them to allow it, then ask again from this screen.");
			}
			else
			{
				message = ((array.Length > 1 && !string.IsNullOrWhiteSpace(array[1])) ? array[1] : "The request could not be sent.");
			}
			_message = message;
			ManualLogSource logger2 = Plugin.Logger;
			if (logger2 != null)
			{
				logger2.LogInfo((object)("[FikaFixes] profile password: asked for a reset for '" + _pendingId + "' - " + text + "."));
			}
		}
		catch (Exception ex)
		{
			_message = "Could not reach the server: " + ex.Message;
		}
		finally
		{
			_busy = false;
		}
	}

	private static async Task VerifyAsync()
	{
		if (_busy)
		{
			return;
		}
		_busy = true;
		try
		{
			string url = ServerUrl;
			string[] array = (await Http.GetStringAsync(url + "/fika-fixes/profile-password/challenge?profileId=" + Uri.EscapeDataString(_pendingId)).ConfigureAwait(continueOnCapturedContext: false)).Trim().Split('|');
			if (array.Length != 3 || !int.TryParse(array[0], out var result))
			{
				_message = "The server has no password for this character.";
				return;
			}
			byte[] derived = Derive(_password, FromHex(array[1]), result);
			string text = ToHex(Answer(FromHex(array[2]), derived));
			string content = "{\"profileId\":\"" + JsonEscape(_pendingId) + "\",\"nonce\":\"" + array[2] + "\",\"proof\":\"" + text + "\",\"client\":\"" + ClientKey + "\",\"machine\":\"" + JsonEscape(MachineName) + "\",\"sessionId\":\"" + JsonEscape(LaunchProfileId) + "\"}";
			using StringContent content2 = new StringContent(content, Encoding.UTF8, "application/json");
			using HttpResponseMessage response = await Http.PostAsync(url + "/fika-fixes/profile-password/verify", content2).ConfigureAwait(continueOnCapturedContext: false);
			string text2 = (await response.Content.ReadAsStringAsync().ConfigureAwait(continueOnCapturedContext: false)).Trim();
			string[] array2 = text2.Split('\t');
			if (!string.Equals(array2[0], "ok", StringComparison.OrdinalIgnoreCase))
			{
				_message = ((array2.Length > 1 && !string.IsNullOrWhiteSpace(array2[1])) ? array2[1] : "wrong password");
				ManualLogSource logger = Plugin.Logger;
				if (logger != null)
				{
					logger.LogInfo((object)("[FikaFixes] profile password: the server refused the password (" + text2 + ")."));
				}
				return;
			}
			_message = string.Empty;
			_password = string.Empty;
			ManualLogSource logger2 = Plugin.Logger;
			if (logger2 != null)
			{
				logger2.LogInfo((object)("[FikaFixes] profile password: the server accepted the password for '" + _pendingId + "'."));
			}
			AskForTheRest(_pendingId);
			RetryPick();
		}
		catch (Exception ex)
		{
			_message = "Could not reach the server: " + ex.Message;
		}
		finally
		{
			_busy = false;
		}
	}

	private static byte[] Derive(string password, byte[] salt, int iterations)
	{
		using HMACSHA256 hMACSHA = new HMACSHA256(Encoding.UTF8.GetBytes(password ?? string.Empty));
		byte[] array = new byte[salt.Length + 4];
		Buffer.BlockCopy(salt, 0, array, 0, salt.Length);
		array[salt.Length + 3] = 1;
		byte[] array2 = hMACSHA.ComputeHash(array);
		byte[] array3 = (byte[])array2.Clone();
		for (int i = 1; i < iterations; i++)
		{
			array2 = hMACSHA.ComputeHash(array2);
			for (int j = 0; j < array3.Length; j++)
			{
				array3[j] ^= array2[j];
			}
		}
		byte[] array4 = new byte[32];
		Buffer.BlockCopy(array3, 0, array4, 0, array4.Length);
		return array4;
	}

	private static byte[] Answer(byte[] nonce, byte[] derived)
	{
		byte[] array = new byte[nonce.Length + derived.Length];
		Buffer.BlockCopy(nonce, 0, array, 0, nonce.Length);
		Buffer.BlockCopy(derived, 0, array, nonce.Length, derived.Length);
		using SHA256 sHA = SHA256.Create();
		return sHA.ComputeHash(array);
	}

	private static string ToHex(byte[] bytes)
	{
		StringBuilder stringBuilder = new StringBuilder(bytes.Length * 2);
		foreach (byte b in bytes)
		{
			stringBuilder.Append(b.ToString("x2"));
		}
		return stringBuilder.ToString();
	}

	private static byte[] FromHex(string hex)
	{
		byte[] array = new byte[hex.Length / 2];
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
		}
		return array;
	}

	private static string JsonEscape(string value)
	{
		StringBuilder stringBuilder = new StringBuilder();
		string text = value ?? string.Empty;
		foreach (char c in text)
		{
			switch (c)
			{
			case '"':
				stringBuilder.Append("\\\"");
				break;
			case '\\':
				stringBuilder.Append("\\\\");
				break;
			case '\n':
				stringBuilder.Append("\\n");
				break;
			case '\r':
				stringBuilder.Append("\\r");
				break;
			case '\t':
				stringBuilder.Append("\\t");
				break;
			default:
				stringBuilder.Append(c);
				break;
			}
		}
		return stringBuilder.ToString();
	}

	private static void BuildStyles()
	{
		//IL_000a: Unknown result type (might be due to invalid IL or missing references)
		//IL_000f: Unknown result type (might be due to invalid IL or missing references)
		//IL_001f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0024: Unknown result type (might be due to invalid IL or missing references)
		//IL_0034: Unknown result type (might be due to invalid IL or missing references)
		//IL_0039: Unknown result type (might be due to invalid IL or missing references)
		//IL_0049: Unknown result type (might be due to invalid IL or missing references)
		//IL_0053: Unknown result type (might be due to invalid IL or missing references)
		//IL_0058: Unknown result type (might be due to invalid IL or missing references)
		//IL_0068: Unknown result type (might be due to invalid IL or missing references)
		//IL_0072: Unknown result type (might be due to invalid IL or missing references)
		//IL_0077: Unknown result type (might be due to invalid IL or missing references)
		//IL_009a: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a9: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ae: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00c1: Expected Obj, but got Unknown
		//IL_00c6: Expected Obj, but got Unknown
		//IL_00da: Unknown result type (might be due to invalid IL or missing references)
		//IL_00df: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ee: Unknown result type (might be due to invalid IL or missing references)
		//IL_00fa: Expected Obj, but got Unknown
		//IL_0104: Unknown result type (might be due to invalid IL or missing references)
		//IL_010e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0113: Unknown result type (might be due to invalid IL or missing references)
		//IL_011b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0127: Expected Obj, but got Unknown
		//IL_0131: Unknown result type (might be due to invalid IL or missing references)
		//IL_013b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0140: Unknown result type (might be due to invalid IL or missing references)
		//IL_0148: Unknown result type (might be due to invalid IL or missing references)
		//IL_0154: Expected Obj, but got Unknown
		//IL_015e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0168: Unknown result type (might be due to invalid IL or missing references)
		//IL_016d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0175: Unknown result type (might be due to invalid IL or missing references)
		//IL_017c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0186: Expected Obj, but got Unknown
		//IL_0186: Unknown result type (might be due to invalid IL or missing references)
		//IL_018b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0195: Expected Obj, but got Unknown
		//IL_019a: Expected Obj, but got Unknown
		//IL_01cc: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e0: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ea: Unknown result type (might be due to invalid IL or missing references)
		//IL_01ef: Unknown result type (might be due to invalid IL or missing references)
		//IL_01f7: Unknown result type (might be due to invalid IL or missing references)
		//IL_01fe: Unknown result type (might be due to invalid IL or missing references)
		//IL_0205: Unknown result type (might be due to invalid IL or missing references)
		//IL_020a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0214: Expected Obj, but got Unknown
		//IL_0219: Expected Obj, but got Unknown
		//IL_025f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0273: Unknown result type (might be due to invalid IL or missing references)
		//IL_0287: Unknown result type (might be due to invalid IL or missing references)
		//IL_0291: Unknown result type (might be due to invalid IL or missing references)
		//IL_0296: Unknown result type (might be due to invalid IL or missing references)
		//IL_029e: Unknown result type (might be due to invalid IL or missing references)
		//IL_02a5: Unknown result type (might be due to invalid IL or missing references)
		//IL_02ac: Unknown result type (might be due to invalid IL or missing references)
		//IL_02b1: Unknown result type (might be due to invalid IL or missing references)
		//IL_02bb: Expected Obj, but got Unknown
		//IL_02c0: Expected Obj, but got Unknown
		//IL_0306: Unknown result type (might be due to invalid IL or missing references)
		//IL_031a: Unknown result type (might be due to invalid IL or missing references)
		//IL_032e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0338: Unknown result type (might be due to invalid IL or missing references)
		//IL_033d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0345: Unknown result type (might be due to invalid IL or missing references)
		//IL_034c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0351: Unknown result type (might be due to invalid IL or missing references)
		//IL_035b: Expected Obj, but got Unknown
		//IL_0360: Expected Obj, but got Unknown
		//IL_03ba: Unknown result type (might be due to invalid IL or missing references)
		//IL_03ce: Unknown result type (might be due to invalid IL or missing references)
		//IL_03e2: Unknown result type (might be due to invalid IL or missing references)
		//IL_03ec: Unknown result type (might be due to invalid IL or missing references)
		//IL_03f1: Unknown result type (might be due to invalid IL or missing references)
		//IL_03f9: Unknown result type (might be due to invalid IL or missing references)
		//IL_0400: Unknown result type (might be due to invalid IL or missing references)
		//IL_040c: Expected Obj, but got Unknown
		//IL_0416: Unknown result type (might be due to invalid IL or missing references)
		if (_cardStyle == null)
		{
			_cardTexture = Rounded(12, CardColor, LineColor);
			_inputTexture = Rounded(6, InputColor, LineColor);
			_buttonTexture = Rounded(6, ButtonColor, ButtonColor);
			_buttonHoverTexture = Rounded(6, ButtonColor * 1.12f, ButtonColor);
			_buttonActiveTexture = Rounded(6, ButtonColor * 0.88f, ButtonColor);
			_dimTexture = Solid(new Color(0f, 0f, 0f, 0.55f));
			_cardStyle = new GUIStyle
			{
				border = new RectOffset(12, 12, 12, 12)
			};
			_cardStyle.normal.background = _cardTexture;
			_titleStyle = new GUIStyle
			{
				fontSize = 20,
				fontStyle = (FontStyle)1,
				alignment = (TextAnchor)3
			};
			_titleStyle.normal.textColor = TextColor;
			_subStyle = new GUIStyle
			{
				fontSize = 12,
				alignment = (TextAnchor)3
			};
			_subStyle.normal.textColor = MutedColor;
			_labelStyle = new GUIStyle
			{
				fontSize = 13,
				alignment = (TextAnchor)3
			};
			_labelStyle.normal.textColor = LabelColor;
			_fieldStyle = new GUIStyle
			{
				fontSize = 14,
				padding = new RectOffset(10, 10, 6, 6),
				border = new RectOffset(6, 6, 6, 6)
			};
			_fieldStyle.normal.background = _inputTexture;
			_fieldStyle.focused.background = _inputTexture;
			_fieldStyle.normal.textColor = Color.white;
			_fieldStyle.focused.textColor = Color.white;
			_buttonStyle = new GUIStyle
			{
				fontSize = 14,
				fontStyle = (FontStyle)1,
				alignment = (TextAnchor)4,
				border = new RectOffset(6, 6, 6, 6)
			};
			_buttonStyle.normal.background = _buttonTexture;
			_buttonStyle.hover.background = _buttonHoverTexture;
			_buttonStyle.active.background = _buttonActiveTexture;
			_buttonStyle.normal.textColor = Color.white;
			_buttonStyle.hover.textColor = Color.white;
			_buttonStyle.active.textColor = Color.white;
			_keyButtonStyle = new GUIStyle
			{
				fontSize = 15,
				fontStyle = (FontStyle)1,
				alignment = (TextAnchor)4,
				border = new RectOffset(6, 6, 6, 6)
			};
			_keyButtonStyle.normal.background = _buttonTexture;
			_keyButtonStyle.hover.background = _buttonHoverTexture;
			_keyButtonStyle.active.background = _buttonActiveTexture;
			_keyButtonStyle.normal.textColor = Color.white;
			_keyButtonStyle.hover.textColor = Color.white;
			_keyButtonStyle.active.textColor = Color.white;
			_exitStyle = new GUIStyle
			{
				fontSize = 13,
				alignment = (TextAnchor)4,
				border = new RectOffset(6, 6, 6, 6)
			};
			_exitStyle.normal.background = _inputTexture;
			_exitStyle.hover.background = _inputTexture;
			_exitStyle.active.background = _inputTexture;
			_exitStyle.normal.textColor = new Color(0.7f, 0.7f, 0.7f, 1f);
			_exitStyle.hover.textColor = Color.white;
			_exitStyle.active.textColor = Color.white;
			_messageStyle = new GUIStyle
			{
				fontSize = 12,
				alignment = (TextAnchor)3,
				wordWrap = true
			};
			_messageStyle.normal.textColor = ErrorColor;
		}
	}

	private static Texture2D Solid(Color color)
	{
		//IL_0004: Unknown result type (might be due to invalid IL or missing references)
		//IL_0009: Unknown result type (might be due to invalid IL or missing references)
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		//IL_0019: Expected Obj, but got Unknown
		Texture2D val = new Texture2D(1, 1, (TextureFormat)4, false);
		val.SetPixel(0, 0, color);
		val.Apply();
		return val;
	}

	private static Texture2D Rounded(int radius, Color fill, Color border)
	{
		//IL_000a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0010: Expected Obj, but got Unknown
		//IL_0044: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cf: Unknown result type (might be due to invalid IL or missing references)
		//IL_00cc: Unknown result type (might be due to invalid IL or missing references)
		int num = radius * 2 + 2;
		Texture2D val = new Texture2D(num, num, (TextureFormat)4, false);
		for (int i = 0; i < num; i++)
		{
			for (int j = 0; j < num; j++)
			{
				if (!InsideRounded(j + 1, i + 1, num, radius))
				{
					val.SetPixel(j, i, new Color(0f, 0f, 0f, 0f));
					continue;
				}
				bool flag = !InsideRounded(j + 2, i + 1, num, radius) || !InsideRounded(j, i + 1, num, radius) || !InsideRounded(j + 1, i + 2, num, radius) || !InsideRounded(j + 1, i, num, radius) || !InsideRounded(j + 2, i + 2, num, radius) || !InsideRounded(j, i, num, radius) || !InsideRounded(j + 2, i, num, radius) || !InsideRounded(j, i + 2, num, radius);
				val.SetPixel(j, i, flag ? border : fill);
			}
		}
		val.Apply();
		return val;
	}

	private static bool InsideRounded(int x, int y, int size, int radius)
	{
		int num = size - radius - 1;
		int num2 = size - radius - 1;
		int num3;
		if (x < radius)
		{
			num3 = radius;
		}
		else
		{
			num3 = ((x > num) ? num : x);
		}
		int num4;
		if (y < radius)
		{
			num4 = radius;
		}
		else
		{
			num4 = ((y > num2) ? num2 : y);
		}
		int num5 = x - num3;
		int num6 = y - num4;
		return num5 * num5 + num6 * num6 <= radius * radius;
	}

	private static void RetryPick()
	{
		//IL_0012: Unknown result type (might be due to invalid IL or missing references)
		//IL_0017: Unknown result type (might be due to invalid IL or missing references)
		CharacterSelectionScreen.CharacterSelectionScreenController controller = _controller;
		EGameMode mode = _gameMode;
		CharacterSelectionProfileData data = _profileData;
		if (controller != null && data != null)
		{
			OnMainThread(() =>
			{
				//IL_000d: Unknown result type (might be due to invalid IL or missing references)
				_retryReady = true;
				controller.Submit(mode, data);
				_retryReady = false;
			});
		}
	}

	internal static void DrawGui()
	{
		//IL_003f: Unknown result type (might be due to invalid IL or missing references)
		//IL_008f: Unknown result type (might be due to invalid IL or missing references)
		//IL_009e: Expected Obj, but got Unknown
		//IL_0118: Unknown result type (might be due to invalid IL or missing references)
		//IL_011d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0153: Unknown result type (might be due to invalid IL or missing references)
		if (!_showPrompt)
		{
			return;
		}
		ConfigEntry<bool> enabled = _enabled;
		if (enabled == null || !enabled.Value)
		{
			return;
		}
		bool setup = _setup;
		try
		{
			BuildStyles();
			GUI.DrawTexture(new Rect(0f, 0f, (float)Screen.width, (float)Screen.height), (Texture)(object)_dimTexture);
			float num = 78f;
			num += 54f;
			if (setup)
			{
				num += 62f;
			}
			num += 8f + Math.Max(16f, _messageStyle.CalcHeight(new GUIContent(string.IsNullOrEmpty(_message) ? " " : _message), 300f));
			if (_keyNeeded && _showExit)
			{
				num += 40f;
			}
			num += 48f;
			if (!setup)
			{
				num += 26f;
				num += 24f;
			}
			else if (_reset)
			{
				num += 26f;
			}
			num += 20f;
			Rect val = new Rect(((float)Screen.width - 340f) / 2f, ((float)Screen.height - num) / 2f, 340f, num);
			GUI.Box(val, GUIContent.none, _cardStyle);
			GUILayout.BeginArea(new Rect(val.x + 20f, val.y + 20f, 300f, num - 40f));
			string text;
			if (_keyNeeded)
			{
				text = "Reset Key";
			}
			else if (_reset)
			{
				text = "Reset password";
			}
			else
			{
				text = (setup ? "Set a password" : "Sign in");
			}
			GUILayout.Label(text, _titleStyle, new GUILayoutOption[1] { GUILayout.Height(26f) });
			string text2 = _pendingName ?? string.Empty;
			if (text2.EndsWith("-seasonal", StringComparison.OrdinalIgnoreCase))
			{
				text2 = text2.Substring(0, text2.Length - "-seasonal".Length);
			}
			string text3 = (string.Equals(text2, _pendingId, StringComparison.OrdinalIgnoreCase) ? text2 : (text2 + " (" + _pendingId + ")"));
			string text4;
			if (_reset)
			{
				text4 = text3 + " - a reset was sent for this character.";
			}
			else
			{
				text4 = (setup ? (text3 + " has no password yet - set one to play it.") : (text3 + " is password protected."));
			}
			GUILayout.Label(text4, _subStyle, new GUILayoutOption[1] { GUILayout.Height(18f) });
			GUILayout.Space(14f);
			if (_keyNeeded)
			{
				GUILayout.Label("A key reset is needed for this profile - key does not match.", _subStyle, (Il2CppReferenceArray<GUILayoutOption>)null);
				GUILayout.Space(14f);
				if (!_busy && GUILayout.Button("Reset Key", _keyButtonStyle, new GUILayoutOption[1] { GUILayout.Height(34f) }))
				{
					ForgotAsync("key");
				}
				if (!string.IsNullOrEmpty(_message))
				{
					GUILayout.Space(8f);
					GUILayout.Label(_message, _messageStyle, (Il2CppReferenceArray<GUILayoutOption>)null);
					_messageDrawn = true;
				}
				if (_showExit)
				{
					GUILayout.FlexibleSpace();
					if (GUILayout.Button("Exit Game", _exitStyle, new GUILayoutOption[1] { GUILayout.Height(20f) }))
					{
						ManualLogSource logger = Plugin.Logger;
						if (logger != null)
						{
							logger.LogInfo((object)"[FikaFixes] profile password: leaving the game so the new key can be picked up on the next start.");
						}
						Application.Quit();
					}
				}
				GUILayout.EndArea();
				return;
			}
			GUILayout.Label("Password", _labelStyle, new GUILayoutOption[1] { GUILayout.Height(18f) });
			GUILayout.Space(4f);
			_password = GUILayout.PasswordField(_password, '*', _fieldStyle, new GUILayoutOption[1] { GUILayout.Height(32f) });
			if (setup)
			{
				GUILayout.Space(8f);
				GUILayout.Label("Repeat password", _labelStyle, new GUILayoutOption[1] { GUILayout.Height(18f) });
				GUILayout.Space(4f);
				_confirm = GUILayout.PasswordField(_confirm, '*', _fieldStyle, new GUILayoutOption[1] { GUILayout.Height(32f) });
			}
			if (!string.IsNullOrEmpty(_message))
			{
				GUILayout.Space(8f);
				GUILayout.Label(_message, _messageStyle, (Il2CppReferenceArray<GUILayoutOption>)null);
			}
			GUILayout.Space(14f);
			GUI.enabled = !_busy;
			string text5;
			if (_busy)
			{
				text5 = "Saving...";
			}
			else
			{
				text5 = (setup ? "Save password" : "Sign in");
			}
			if (GUILayout.Button(text5, _buttonStyle, new GUILayoutOption[1] { GUILayout.Height(34f) }))
			{
				if (!setup)
				{
					VerifyAsync();
				}
				else
				{
					SetPasswordAsync();
				}
			}
			GUI.enabled = true;
			if (!setup)
			{
				GUILayout.Space(6f);
				GUILayout.BeginHorizontal((Il2CppReferenceArray<GUILayoutOption>)null);
				if (GUILayout.Button("Forgot password?", _subStyle, new GUILayoutOption[1] { GUILayout.Height(20f) }))
				{
					ForgotAsync();
				}
				GUILayout.EndHorizontal();
			}
			GUILayout.EndArea();
		}
		catch (Exception ex)
		{
			ManualLogSource logger2 = Plugin.Logger;
			if (logger2 != null)
			{
				logger2.LogWarning((object)("[FikaFixes] profile password: could not draw the prompt (" + ex.Message + ")."));
			}
		}
	}

	static ProfilePasswordGate()
	{
		//IL_012c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0131: Unknown result type (might be due to invalid IL or missing references)
		//IL_014a: Unknown result type (might be due to invalid IL or missing references)
		//IL_014f: Unknown result type (might be due to invalid IL or missing references)
		//IL_0168: Unknown result type (might be due to invalid IL or missing references)
		//IL_016d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0186: Unknown result type (might be due to invalid IL or missing references)
		//IL_018b: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a4: Unknown result type (might be due to invalid IL or missing references)
		//IL_01a9: Unknown result type (might be due to invalid IL or missing references)
		//IL_01c2: Unknown result type (might be due to invalid IL or missing references)
		//IL_01c7: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e0: Unknown result type (might be due to invalid IL or missing references)
		//IL_01e5: Unknown result type (might be due to invalid IL or missing references)
		//IL_01fe: Unknown result type (might be due to invalid IL or missing references)
		//IL_0203: Unknown result type (might be due to invalid IL or missing references)
	}
}
