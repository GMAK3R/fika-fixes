using System;
using System.Reflection;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Request;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalSelectPatch : AbstractPatch
{
	private static SeasonalCharacterProfiles? _profiles;

	public SeasonalSelectPatch(SeasonalCharacterProfiles profiles)
		: base((string)null)
	{
		_profiles = profiles;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(NotifierCallbacks), "SelectProfile", (Type[])null, (Type[])null);
	}

	[PatchPostfix]
	private static void Postfix(UIDRequestData info, MongoId sessionID)
	{
		//IL_000b: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			_profiles?.OnProfileSelected(sessionID, (info != null) ? info.Uid : null);
		}
		catch (Exception ex)
		{
			_profiles?.LogPatchProblem("select patch", ex);
		}
	}
}
