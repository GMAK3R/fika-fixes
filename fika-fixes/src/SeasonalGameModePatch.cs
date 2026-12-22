using System;
using System.Reflection;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Game;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalGameModePatch : AbstractPatch
{
	private static SeasonalCharacterProfiles? _profiles;

	public SeasonalGameModePatch(SeasonalCharacterProfiles profiles)
		: base((string)null)
	{
		_profiles = profiles;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(GameController), "GetGameMode", (Type[])null, (Type[])null);
	}

	[PatchPostfix]
	private static void Postfix(MongoId sessionId, GameModeRequestData requestData, GameModeResponse __result)
	{
		//IL_0011: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			if (_profiles != null && __result != null)
			{
				_profiles.OnGameModeAsked(sessionId, (requestData != null) ? requestData.SessionMode : null, __result);
			}
		}
		catch (Exception ex)
		{
			_profiles?.LogPatchProblem("game mode patch", ex);
		}
	}
}
