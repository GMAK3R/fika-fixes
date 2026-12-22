using System;
using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.Models.Eft.Seasons;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalEndlessPatch : AbstractPatch
{
	private const long FarYears = 3153600000L;

	private static ISptLogger<SeasonalSystems>? _logger;

	private static SeasonTable? _table;

	private static bool _done;

	public SeasonalEndlessPatch(ISptLogger<SeasonalSystems> logger, SeasonTable seasonTable)
		: base((string)null)
	{
		_logger = logger;
		_table = seasonTable;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(GameCallbacks), "GetActiveSeason", (Type[])null, (Type[])null);
	}

	[PatchPostfix]
	private static void Postfix()
	{
		try
		{
			if (_done || _table == null)
			{
				return;
			}
			_done = true;
			SeasonActiveResponse active = _table.Active;
			Season val = ((active != null) ? active.Season : null);
			if (val != null)
			{
				long? endTs = val.EndTs;
				if (endTs.HasValue)
				{
					long valueOrDefault = endTs.GetValueOrDefault();
					val.EndTs = Math.Min(2147483647L, valueOrDefault + 3153600000u);
				}
				_logger?.Info("[FikaFixes] Season normalized: endless (endTs capped at int.MaxValue, so the wipe countdown never reaches a wipe).", (Exception)null);
			}
		}
		catch (Exception ex)
		{
			if (!_done)
			{
				_done = true;
				_logger?.Warning("[FikaFixes] Could not normalize the season (" + ex.Message + ").", (Exception)null);
			}
		}
	}
}
