using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalProfileStatusPatch : AbstractPatch
{
	private static SeasonalCharacterProfiles? _profiles;

	public SeasonalProfileStatusPatch(SeasonalCharacterProfiles profiles)
		: base((string)null)
	{
		_profiles = profiles;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(ProfileController), "GetProfileStatus", (Type[])null, (Type[])null);
	}

	[PatchPostfix]
	private static void Postfix(MongoId sessionId, GetProfileStatusResponseData __result)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_009d: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			string text = SeasonalCharacterProfiles.ReportedUid(sessionId);
			List<ProfileStatusData> list = ((__result != null) ? __result.Profiles : null);
			if (text == null || list == null)
			{
				return;
			}
			string b = ((object)sessionId/*cast due to constrained. prefix*/).ToString();
			bool flag = false;
			foreach (ProfileStatusData item in list)
			{
				if (((item != null) ? item.ProfileId : null) != null && string.Equals(item.ProfileId, b, StringComparison.OrdinalIgnoreCase))
				{
					item.ProfileId = text;
					flag = true;
				}
			}
			if (flag && !string.Equals(text, b, StringComparison.OrdinalIgnoreCase))
			{
				_profiles?.LogStatusReported(sessionId, text);
			}
		}
		catch
		{
		}
	}
}
