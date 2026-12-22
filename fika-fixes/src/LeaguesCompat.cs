using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;

namespace FikaFixes;

/// <summary>
/// The 5.0.0 release client has a Leagues screen that asks for /client/leagues/state and
/// /client/leagues/leaderboard, but this server build ships no handlers for them - every return to
/// the menu after a raid logs them as UNHANDLED and the client gets a 404. These routes answer with a
/// valid empty state (rank 0, no rewards, empty leaderboard).
///
/// A StaticRouter is used (not a raw ASP.NET endpoint) on purpose: SPT's own listener is what wraps
/// the body in the { err, errmsg, data } envelope, zlib-compresses it and sets the PHPSESSID cookie -
/// the client's backend transport expects exactly that for /client routes.
/// </summary>
[Injectable]
public class LeaguesCompat : StaticRouter
{
    public LeaguesCompat(JsonUtil jsonUtil, HttpResponseUtil http)
        : base(jsonUtil, Routes(http))
    {
    }

    private static IEnumerable<RouteAction> Routes(HttpResponseUtil http)
    {
        // UI.Seasons.SeasonsRanksPlayerState
        yield return new RouteAction("/client/leagues/state",
            (string url, IRequestData info, MongoId sessionId, string output, CancellationToken ct) =>
                new ValueTask<object>(http.GetBody<object>(new
                {
                    Rank = 0,
                    ChangeRank = 0,
                    MaxRank = 0,
                    PlayerNotified = true,
                    HasRewards = false,
                    RoundEndTime = (int?)null
                }, (BackendErrorCodes)0, (string)null, true)),
            typeof(EmptyRequestData));

        // UI.Seasons.SeasonsLeaderboardInfo
        yield return new RouteAction("/client/leagues/leaderboard",
            (string url, IRequestData info, MongoId sessionId, string output, CancellationToken ct) =>
                new ValueTask<object>(http.GetBody<object>(new
                {
                    RoundEndTime = 0,
                    PromoteCount = 0,
                    DemoteCount = 0,
                    NotChangedCount = 0,
                    CohortSize = 0,
                    Players = Array.Empty<object>()
                }, (BackendErrorCodes)0, (string)null, true)),
            typeof(EmptyRequestData));
    }
}
