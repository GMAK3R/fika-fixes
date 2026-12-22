using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.DI.Routing;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.BattlePass;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Request;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public sealed class SeasonalItemEventsRouter : ItemEventRouter
{
	public SeasonalItemEventsRouter(SeasonalSystems systems, BattlePassCallbacks battlePassCallbacks)
		: base((IEnumerable<ItemRouteAction>)new ItemRouteAction[13]
		{
			Perks("ReplacePerks", systems),
			Perks("SetSeasonalPerks", systems),
			Perks("SetSelectedPerks", systems),
			Perks("SelectedSeasonalPerks", systems),
			Perks("ApplyPerksChanges", systems),
			Perks("TogglePerkSelection", systems),
			Perks("ResetSeasonalPerks", systems),
			Perks("SelectSeasonalPerk", systems),
			Reward("ObtainSeasonalReward", systems),
			Reward("ObtainSeasonalRewards", systems),
			(ItemRouteAction)new ItemRouteAction<BattlePassUnlockRewardRequest>("BattlePassClaimRewardOperation", (Func<string, PmcData, BattlePassUnlockRewardRequest, MongoId, ItemEventRouterResponse, CancellationToken, ValueTask<ItemEventRouterResponse>>)(async (string url, PmcData pmcData, BattlePassUnlockRewardRequest body, MongoId sessionID, ItemEventRouterResponse output, CancellationToken cancellationToken) =>
			{
				//IL_0026: Unknown result type (might be due to invalid IL or missing references)
				//IL_0028: Unknown result type (might be due to invalid IL or missing references)
				return await battlePassCallbacks.UnlockReward(pmcData, body, sessionID);
			})),
			(ItemRouteAction)new ItemRouteAction<BattlePassExchangeDocumentsRequest>("BattlePassExchangeDocumentsOperation", (Func<string, PmcData, BattlePassExchangeDocumentsRequest, MongoId, ItemEventRouterResponse, CancellationToken, ValueTask<ItemEventRouterResponse>>)(async (string url, PmcData pmcData, BattlePassExchangeDocumentsRequest body, MongoId sessionID, ItemEventRouterResponse output, CancellationToken cancellationToken) =>
			{
				//IL_0026: Unknown result type (might be due to invalid IL or missing references)
				//IL_0028: Unknown result type (might be due to invalid IL or missing references)
				return await battlePassCallbacks.ExchangeDocuments(pmcData, body, sessionID);
			})),
			(ItemRouteAction)new ItemRouteAction<BattlePassExchangeDocumentsRequest>("ExchangeBattlePassDocuments", (Func<string, PmcData, BattlePassExchangeDocumentsRequest, MongoId, ItemEventRouterResponse, CancellationToken, ValueTask<ItemEventRouterResponse>>)(async (string url, PmcData pmcData, BattlePassExchangeDocumentsRequest body, MongoId sessionID, ItemEventRouterResponse output, CancellationToken cancellationToken) =>
			{
				//IL_0026: Unknown result type (might be due to invalid IL or missing references)
				//IL_0028: Unknown result type (might be due to invalid IL or missing references)
				return await battlePassCallbacks.ExchangeDocuments(pmcData, body, sessionID);
			}))
		})
	{
	}

	private static ItemRouteAction Perks(string name, SeasonalSystems systems)
	{
		return (ItemRouteAction)(object)new ItemRouteAction<SeasonalActionRequest>(name, (Func<string, PmcData, SeasonalActionRequest, MongoId, ItemEventRouterResponse, CancellationToken, ValueTask<ItemEventRouterResponse>>)(async (string url, PmcData pmcData, SeasonalActionRequest body, MongoId sessionID, ItemEventRouterResponse output, CancellationToken cancellationToken) =>
		{
			//IL_0026: Unknown result type (might be due to invalid IL or missing references)
			//IL_0028: Unknown result type (might be due to invalid IL or missing references)
			return await systems.ApplyPerks(sessionID, pmcData, (BaseInteractionRequestData)(object)body, output, cancellationToken);
		}));
	}

	private static ItemRouteAction Reward(string name, SeasonalSystems systems)
	{
		return (ItemRouteAction)(object)new ItemRouteAction<SeasonalActionRequest>(name, (Func<string, PmcData, SeasonalActionRequest, MongoId, ItemEventRouterResponse, CancellationToken, ValueTask<ItemEventRouterResponse>>)(async (string url, PmcData pmcData, SeasonalActionRequest body, MongoId sessionID, ItemEventRouterResponse output, CancellationToken cancellationToken) =>
		{
			//IL_0026: Unknown result type (might be due to invalid IL or missing references)
			//IL_0028: Unknown result type (might be due to invalid IL or missing references)
			return await systems.ObtainSeasonalReward(sessionID, pmcData, (BaseInteractionRequestData)(object)body, output, cancellationToken);
		}));
	}
}
