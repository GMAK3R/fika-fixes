using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalCreatePicksPatch : AbstractPatch
{
	private static SeasonalCharacterProfiles? _profiles;

	public SeasonalCreatePicksPatch(SeasonalCharacterProfiles profiles)
		: base((string)null)
	{
		_profiles = profiles;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(ProfileCallbacks), "CreateProfile", (Type[])null, (Type[])null);
	}

	[PatchPrefix]
	private static void Prefix(ProfileCreateRequestData info, MongoId sessionID)
	{
		//IL_006b: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			Dictionary<string, object> dictionary = ((info != null) ? info.ExtensionData : null);
			if (dictionary == null || dictionary.Count <= 0)
			{
				return;
			}
			List<string> list = new List<string>();
			foreach (object value in dictionary.Values)
			{
				SeasonalSystems.CollectStrings(value, list);
			}
			if (list.Count > 0)
			{
				_profiles?.RememberCreationPicks(sessionID, list, "create request");
			}
		}
		catch
		{
		}
	}

	// After the normal /create has made the base (pve) profile, if this session is waiting on its
	// seasonal character, generate the pve-season profile immediately from that freshly-created base
	// (read back via the session, not __result - ProfileCallbacks.CreateProfile's return shape is not
	// something a postfix should bind to, which previously failed the patch with an IL Compile Error).
	[PatchPostfix]
	private static void Postfix(MongoId sessionID)
	{
		try
		{
			_profiles?.CompleteSeasonalAfterCreate(sessionID, _profiles.RawProfile(sessionID));
		}
		catch
		{
		}
	}
}
