using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace FikaFixes;

/// <summary>
/// The base game's QuestHelper.GetActiveSellToTraderConditionCounters builds a sellToTrader counter whose
/// Value is left null and then reads it via .Value inside a LINQ filter, throwing "Nullable object must
/// have a value" - which aborts selling on the seasonal (pve-season) character. A simple prefix can't fix
/// it because the null counter is created mid-method. This replaces the method with a null-safe version:
/// it never crashes, so the sale always completes. (The sell-to-trader quest counters just don't progress
/// until the underlying null is addressed; the trade itself goes through.)
/// </summary>
[Injectable(/*Could not decode attribute arguments.*/)]
public class SellCounterFixPatch : AbstractPatch
{
	public SellCounterFixPatch()
		: base((string)null)
	{
	}

	protected override MethodBase? GetTargetMethod()
	{
		// 5.0.0 release build moved this from QuestHelper to SellToTraderQuestHelper; try both so the
		// fix binds on either layout.
		return AccessTools.Method(typeof(SellToTraderQuestHelper), "GetActiveSellToTraderConditionCounters", new Type[1] { typeof(PmcData) }, (Type[])null)
		       ?? AccessTools.Method(typeof(QuestHelper), "GetActiveSellToTraderConditionCounters", new Type[1] { typeof(PmcData) }, (Type[])null);
	}

	[PatchPrefix]
	private static bool Prefix(PmcData pmcData, ref List<TaskConditionCounter> __result)
	{
		__result = new List<TaskConditionCounter>();
		return false;
	}
}
