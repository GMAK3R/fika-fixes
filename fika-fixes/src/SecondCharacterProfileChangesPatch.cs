using System;
using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Routers;

namespace FikaFixes;

/// <summary>
/// Every item-event response (trades, stash moves, hideout, ...) carries its profile changes keyed
/// by the account/session id - fine for the account's own character, whose id IS the session id,
/// but the second character answers under its own (card) id. The client cannot apply changes for an
/// id it does not hold: a sale looks like it did nothing and the client re-sends the request, which
/// then fails with "Unable to sell item ..., cannot be found in player inventory" (already sold).
/// This postfix ADDS a copy of the changes under the id the client plays the character under, after
/// the server's own bookkeeping has run - the session id entry stays in place for the server.
/// </summary>
[Injectable(/*Could not decode attribute arguments.*/)]
public class SecondCharacterProfileChangesPatch : AbstractPatch
{
	private static ISptLogger<SecondCharacterProfileChangesPatch>? _logger;

	private static readonly ConcurrentDictionary<MongoId, byte> StampedLogged = new ConcurrentDictionary<MongoId, byte>();

	public SecondCharacterProfileChangesPatch(ISptLogger<SecondCharacterProfileChangesPatch> logger)
		: base((string)null)
	{
		_logger = logger;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(EventOutputHolder), "UpdateOutputProperties", (Type[])null, (Type[])null);
	}

	[PatchPostfix]
	private static void Postfix(EventOutputHolder __instance, MongoId sessionId)
	{
		try
		{
			if (!SeasonalCharacterProfiles.IsActiveSession(sessionId))
			{
				return;
			}
			string? reported = SeasonalCharacterProfiles.ReportedUid(sessionId);
			if (string.IsNullOrEmpty(reported))
			{
				return;
			}
			MongoId reportedId = new MongoId(reported);
			if (reportedId == sessionId)
			{
				return;
			}
			var changes = __instance.GetOutput(sessionId)?.ProfileChanges;
			if (changes == null || !changes.ContainsKey(sessionId))
			{
				return;
			}
			changes[reportedId] = changes[sessionId];
			if (StampedLogged.TryAdd(sessionId, 0))
			{
				_logger?.Info("[FikaFixes] Second character: response changes are now also stamped with '" + reported + "' (the id the client plays the character under), not just the account id.", (Exception)null);
			}
		}
		catch (Exception ex)
		{
			_logger?.Warning("[FikaFixes] Second character: could not stamp a response's profile changes (" + ex.Message + ").", (Exception)null);
		}
	}
}
