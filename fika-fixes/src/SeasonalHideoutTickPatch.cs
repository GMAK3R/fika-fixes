using System;
using System.Reflection;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers.Profile;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalHideoutTickPatch : AbstractPatch
{
	public SeasonalHideoutTickPatch()
		: base((string)null)
	{
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(HideoutHelper), "UpdatePlayerHideout", (Type[])null, (Type[])null);
	}

	[PatchPrefix]
	private static void Prefix()
	{
		SeasonalCharacterProfiles.PushRawLookup();
	}

	[PatchFinalizer]
	private static Exception? Finalizer(Exception? __exception)
	{
		SeasonalCharacterProfiles.PopRawLookup();
		return __exception;
	}
}
