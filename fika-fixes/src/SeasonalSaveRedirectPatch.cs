using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Servers;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalSaveRedirectPatch : AbstractPatch
{
	private static SaveServer? _saveServer;

	public SeasonalSaveRedirectPatch(SaveServer saveServer)
		: base((string)null)
	{
		_saveServer = saveServer;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(SaveServer), "SaveProfileAsync", (Type[])null, (Type[])null);
	}

	[PatchPrefix]
	private static bool Prefix(MongoId sessionID, CancellationToken cancellationToken, ref Task<long> __result)
	{
		//IL_0007: Unknown result type (might be due to invalid IL or missing references)
		//IL_0013: Unknown result type (might be due to invalid IL or missing references)
		//IL_002f: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			if (_saveServer == null || !SeasonalCharacterProfiles.IsActiveSession(sessionID))
			{
				return true;
			}
			MongoId? val = SeasonalCharacterProfiles.ActiveSeasonalKey(sessionID);
			if (!val.HasValue)
			{
				return true;
			}
			__result = _saveServer.SaveProfileAsync(val.Value, cancellationToken);
			return false;
		}
		catch
		{
			return true;
		}
	}
}
