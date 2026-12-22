using System;
using System.Reflection;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalGetProfilePatch : AbstractPatch
{
	private static SeasonalCharacterProfiles? _profiles;

	public SeasonalGetProfilePatch(SeasonalCharacterProfiles profiles)
		: base((string)null)
	{
		_profiles = profiles;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(SaveServer), "GetProfile", (Type[])null, (Type[])null);
	}

	[PatchPrefix]
	private static bool Prefix(MongoId sessionId, ref SptProfile __result)
	{
		//IL_0010: Unknown result type (might be due to invalid IL or missing references)
		//IL_0028: Unknown result type (might be due to invalid IL or missing references)
		//IL_0034: Unknown result type (might be due to invalid IL or missing references)
		//IL_004f: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			if (_profiles == null)
			{
				return true;
			}
			SptProfile val = _profiles.ProfileForSlotUid(sessionId);
			if (val != null)
			{
				__result = val;
				return false;
			}
			if (SeasonalCharacterProfiles.RawLookupActive || !SeasonalCharacterProfiles.IsActiveSession(sessionId))
			{
				return true;
			}
			MongoId? val2 = SeasonalCharacterProfiles.ActiveSeasonalKey(sessionId);
			if (!val2.HasValue)
			{
				return true;
			}
			SptProfile val3 = _profiles.RawProfile(val2.Value);
			if (val3 == null)
			{
				return true;
			}
			__result = val3;
			return false;
		}
		catch
		{
			return true;
		}
	}
}
