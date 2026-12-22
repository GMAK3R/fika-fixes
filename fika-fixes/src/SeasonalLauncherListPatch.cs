using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Eft.Launcher;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalLauncherListPatch : AbstractPatch
{
	private static ISptLogger<SeasonalLauncherListPatch>? Logger;

	public SeasonalLauncherListPatch(ISptLogger<SeasonalLauncherListPatch> logger)
		: base((string)null)
	{
		Logger = logger;
	}

	private static string Describe(MiniProfile? entry)
	{
		if (entry != null)
		{
			return (entry.ProfileId?.ToString() ?? "?") + " (" + (entry.Nickname ?? "?") + ")";
		}
		return "<null>";
	}

	private static bool IsSeasonalNamed(MiniProfile? entry)
	{
		return (((entry != null) ? entry.Nickname : null) ?? string.Empty).EndsWith("-seasonal", StringComparison.OrdinalIgnoreCase);
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(ProfileController), "GetMiniProfiles", (Type[])null, (Type[])null);
	}

	[PatchPostfix]
	private static void Postfix(List<MiniProfile> __result)
	{
		try
		{
			List<string> first = __result?.Select((MiniProfile entry) => Describe(entry)).ToList() ?? new List<string>();
			HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			__result?.RemoveAll((MiniProfile entry) => SeasonalCharacterProfiles.IsSeasonalKey((entry != null) ? entry.ProfileId : null) || !SeasonalCharacterProfiles.IsRealProfile((entry != null) ? entry.ProfileId : null) || !seen.Add(((entry == null) ? null : entry.ProfileId?.ToString()) ?? string.Empty));
			HashSet<string> ownNames = new HashSet<string>(__result?.Where((MiniProfile entry) => !IsSeasonalNamed(entry)).Select((MiniProfile entry) => ((entry == null) ? null : entry.ProfileId?.ToString()) ?? string.Empty) ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
			__result?.RemoveAll((MiniProfile entry) => IsSeasonalNamed(entry) && ownNames.Contains(((entry == null) ? null : entry.ProfileId?.ToString()) ?? string.Empty));
			List<string> list = __result?.Select((MiniProfile entry) => Describe(entry)).ToList() ?? new List<string>();
			Logger?.Info("[FikaFixes] launcher profile list: served [" + string.Join(", ", list) + "], dropped [" + string.Join(", ", first.Except(list)) + "]", (Exception)null);
		}
		catch
		{
		}
	}
}
