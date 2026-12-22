using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Request;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Utils;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class ProfilePasswordSelectPatch : AbstractPatch
{
	private static HttpResponseUtil? _http;

	private static ISptLogger<ProfilePasswordSelectPatch>? _logger;

	public ProfilePasswordSelectPatch(HttpResponseUtil http, ISptLogger<ProfilePasswordSelectPatch> logger)
		: base((string)null)
	{
		_http = http;
		_logger = logger;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(NotifierCallbacks), "SelectProfile", (Type[])null, (Type[])null);
	}

	[PatchPrefix]
	private static bool Prefix(UIDRequestData info, MongoId sessionID, ref ValueTask<string> __result)
	{
		//IL_00b9: Unknown result type (might be due to invalid IL or missing references)
		//IL_0056: Unknown result type (might be due to invalid IL or missing references)
		//IL_0121: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			string text = FikaFixesProfilePasswords.Resolve((info != null) ? info.Uid : null);
			if (!FikaFixesProfilePasswords.HasClient(text))
			{
				_logger?.Warning($"[FikaFixes] the select of '{text}' was refused for session '{sessionID}' - no FikaFixes client has spoken to this server (the plugin is not installed).", (Exception)null);
				HttpResponseUtil? http = _http;
				__result = new ValueTask<string>(((http != null) ? http.GetBody<object>((object)null, (BackendErrorCodes)201, "This server requires the FikaFixes client plugin. Install it in BepInEx/plugins to play here.", true) : null) ?? "{}");
				return false;
			}
			if (FikaFixesProfilePasswords.IsAllowed(sessionID, text))
			{
				return true;
			}
			string text2 = (FikaFixesProfilePasswords.HasPassword(text) ? "This character is password protected - enter its password on the character selection screen." : "Set a password for this character on the character selection screen to play it.");
			_logger?.Warning($"[FikaFixes] profile password: the select of '{text}' was refused for session '{sessionID}' - no password was entered for it.", (Exception)null);
			HttpResponseUtil? http2 = _http;
			__result = new ValueTask<string>(((http2 != null) ? http2.GetBody<object>((object)null, (BackendErrorCodes)201, text2, true) : null) ?? "{}");
			return false;
		}
		catch
		{
			return true;
		}
	}
}
