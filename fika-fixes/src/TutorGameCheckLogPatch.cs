using System;
using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class TutorGameCheckLogPatch : AbstractPatch
{
	private static ProfileHelper? _profileHelper;

	private static ISptLogger<SeasonalCharacterProfiles>? _logger;

	public TutorGameCheckLogPatch(ProfileHelper profileHelper, ISptLogger<SeasonalCharacterProfiles> logger)
		: base((string)null)
	{
		_profileHelper = profileHelper;
		_logger = logger;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(ProfileCallbacks), "GetTutorGameCheck", (Type[])null, (Type[])null);
	}

	[PatchPrefix]
	private static void Prefix(TutorGameCheckRequest info, MongoId sessionID)
	{
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f1: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			ProfileHelper? profileHelper = _profileHelper;
			SptProfile val = ((profileHelper != null) ? profileHelper.GetFullProfile(sessionID) : null);
			bool? flag;
			if (val == null)
			{
				flag = null;
			}
			else
			{
				Spt sptData = val.SptData;
				flag = ((sptData != null) ? sptData.TutorialCompleted : ((bool?)null));
			}
			bool? flag2 = flag;
			bool flag3 = info != null && info.SkipTutorial;
			bool value = !flag3 && flag2 != true;
			_logger?.Info($"[FikaFixes] Second character: tutor-game check - the server answers LaunchTutorGame = {value} (the client asked to skip: {flag3}, the profile's tutorial-done flag: {flag2?.ToString() ?? "<none>"}, session on the second character: {SeasonalCharacterProfiles.IsActiveSession(sessionID)}).", (Exception)null);
		}
		catch
		{
		}
	}
}
