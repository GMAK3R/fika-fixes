using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Seasons;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Launcher;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;

namespace FikaFixes;

/// <summary>
/// The season's personal (red/green) modifiers are picked while the character is created - the client
/// shows the trait screen, the player spends their points, and the picks travel in the create request.
/// The second (seasonal) character is a plain PvE profile that this mod writes itself, so it never goes
/// through the season's own trait flow: its picks would be thrown away and the character would run
/// without its modifiers (and the season's "pick your modifiers" prompt would never come up).
///
/// This is 2.12.6's TraitSetup: while the seasonal character still has to pick its modifiers - it has
/// no personal perk and has not been confirmed yet - the seasonal card is offered as 'empty' (so the
/// game runs the create flow and the player sees the trait screen) and the create request is taken
/// over: the picked ids are applied to the character's own perk list (the season's common perks plus
/// the picked ones), the perk mails are ensured and the character is saved. A marker gift records that
/// the pick is done, so it only happens once.
/// </summary>
public static class TraitSetup
{
    private const string SetupMarker = "fikafixes:personal-traits-confirmed";

    private static readonly ConcurrentDictionary<MongoId, byte> Pending = new();

    private static SeasonTable? _season;

    internal static void Install(SeasonTable season)
    {
        _season = season;
    }

    /// <summary>
    /// True while this session's seasonal character is waiting for its modifier pick - the create flow
    /// is the one that carries it, so the profile list is served empty and the create request is taken over.
    /// </summary>
    internal static bool IsPending(MongoId session)
    {
        return Pending.ContainsKey(session) && SeasonalCharacterProfiles.IsActiveSession(session);
    }

    /// <summary>
    /// True when the character still has to pick its personal modifiers: it exists, has not been wiped,
    /// has not been confirmed yet, and carries none of the season's personal perks.
    /// </summary>
    internal static bool NeedsChoices(SptProfile? profile, SeasonalPerksResponse? perks)
    {
        if (profile?.ProfileInfo?.IsWiped == true)
        {
            return false;
        }

        if (profile?.CharacterData?.PmcData == null)
        {
            return false;
        }

        if (profile.SptData?.ReceivedGifts?.Any(gift => gift.GiftId == SetupMarker) == true)
        {
            return false;
        }

        var personal = perks?.Personal?.Select(perk => perk.Id).ToHashSet() ?? new HashSet<MongoId>();
        return !(profile.CharacterData.PmcData.SeasonalPerks?.Any(personal.Contains) ?? false);
    }

    /// <summary>
    /// Called when the client asks for its mode. A 'pve' ask means the player is back on the regular
    /// character (drop any pending pick); a 'pvp-season' ask while playing the seasonal character whose
    /// modifiers are still missing starts the pick flow.
    /// </summary>
    internal static bool OnMode(MongoId sessionId, string? askedMode)
    {
        if (askedMode == "pve")
        {
            Pending.TryRemove(sessionId, out _);
            return false;
        }

        if (askedMode != SeasonalCharacterProfiles.SecondCardMode
            || !SeasonalCharacterProfiles.IsActiveSession(sessionId)
            || _season == null
            || !NeedsChoices(SafeSelectedProfile(sessionId), _season.Perks))
        {
            return false;
        }

        return Pending.TryAdd(sessionId, 0);
    }

    /// <summary>
    /// Called when the character selection screen is served: while the seasonal character still has to
    /// pick its modifiers, its card is offered as 'empty' so the game runs the create flow (which is the
    /// screen that carries the trait pick).
    /// </summary>
    internal static bool Selection(MongoId sessionId, Dictionary<string, CharacterSelectionProfileData> result)
    {
        // While the second character still has to pick its personal (red/green) modifiers, its card is
        // offered as 'empty' so the game runs the create flow (the screen that carries the season's
        // trait pick) and the request that comes out of it is taken over (see CompleteCreateBody)
        // instead of creating anything. This is 2.12.6's behaviour: it is offered on every character
        // selection screen - the one the game starts with AND the in-game character menu - because the
        // player is exactly as likely to be already on the second character when they open it. Once the
        // pick is done the marker gift is set (see Confirm), so NeedsChoices turns false, the card reads
        // 'available' again, and ordinary swapping is unaffected - the 'empty' offer only ever appears
        // while the modifiers are genuinely still missing.
        MongoId? seasonalKey = SeasonalCharacterProfiles.ActiveSeasonalKey(sessionId);
        SptProfile? seasonal = seasonalKey.HasValue
            ? SeasonalCharacterProfiles.Instance?.RawProfile(seasonalKey.Value)
            : null;
        if (seasonal == null || _season == null || !NeedsChoices(seasonal, _season.Perks))
        {
            return false;
        }

        // Offer the card as 'empty' only. The take-over (the armed Pending flag) is NOT set here, even
        // though the game runs the create flow off this empty card: arming it here means that merely
        // opening a character-selection screen - inside the in-game menu, where the session is already
        // on the second character - marks the session as mid-pick, and ProfileRouting.ReplaceProfiles
        // then serves that session an EMPTY profile list until a pick (or a pve ask) clears it, which
        // empties the running character's inventory and breaks every trade ("Unable to sell item ...
        // cannot be found in player inventory"). The armed flag belongs to OnMode, which sets it only
        // once the second card is actually picked and the pvp-season mode is asked for; only then does
        // the create request get taken over (see CompleteCreateBody) instead of creating anything.
        result[SeasonalCharacterProfiles.SecondCardMode] = new CharacterSelectionProfileData
        {
            Status = "empty"
        };
        return true;
    }

    /// <summary>
    /// True while the create request for this session belongs to the modifier pick (the card was offered
    /// as 'empty' and the player picked it). Deliberately not tied to the session being active on the
    /// second character: the create flow starts from the selection screen, and the request must be taken
    /// over rather than let the game create a character.
    /// </summary>
    internal static bool PendingCreate(MongoId sessionId)
    {
        return Pending.ContainsKey(sessionId);
    }

    /// <summary>
    /// Takes over the create request: the picked modifier ids are written onto the character's own perk
    /// list, the perk mails are ensured, the character is saved, and the game is answered as if the
    /// profile had been created (it already exists - this is only the pick being confirmed).
    /// </summary>
    internal static (string Body, int Applied, int Picked) CompleteCreateBody(MongoId sessionId, ProfileCreateRequestData info, HttpResponseUtil http, SaveServer saveServer)
    {
        // The picks always land on the SECOND character's own save - never on the account's own one.
        MongoId? seasonalKey = SeasonalCharacterProfiles.ActiveSeasonalKey(sessionId);
        SptProfile profile = (seasonalKey.HasValue
                                 ? SeasonalCharacterProfiles.Instance?.RawProfile(seasonalKey.Value)
                                 : null)
                             ?? ProfileRouting.SelectedProfile(sessionId);
        List<string> ids = ChoiceIds(info);
        if (ids.Count == 0)
        {
            ids = profile.CharacterData?.PmcData?.SeasonalPerks?.Select(perk => perk.ToString()).ToList()
                  ?? new List<string>();
        }

        Confirm(profile, _season?.Perks, ids);

        List<MongoId> applied = profile.CharacterData?.PmcData?.SeasonalPerks ?? new List<MongoId>();
        int picked = applied.Count(id => _season?.Perks?.Personal?.Any(perk => perk.Id == id) == true);

        // EnsurePerkMails keys everything off the session (it resolves the seasonal save itself), so it
        // is handed the session id - handing it the save key (as 2.12.6 did) makes it a no-op.
        SeasonalSystems.Instance?.EnsurePerkMails(sessionId, profile.CharacterData?.PmcData);
        MongoId saveKey = seasonalKey ?? ProfileRouting.SelectedKey(sessionId);
        saveServer.SaveProfileAsync(saveKey, default).GetAwaiter().GetResult();
        Pending.TryRemove(sessionId, out _);

        string body = http.GetBody<CreateProfileResponse>(new CreateProfileResponse
        {
            UserId = saveKey.ToString()
        }, (BackendErrorCodes)0, (string)null, true);

        return (body, applied.Count, picked);
    }

    /// <summary>
    /// While the modifier pick is running the game asks whether the chosen nickname is free. The character
    /// already exists, so its own nickname must pass (anything else keeps the game's own check).
    /// </summary>
    internal static bool NicknameAllowed(MongoId sessionId, ValidateNicknameRequestData request, ref NicknameValidationResult __result)
    {
        if (!IsPending(sessionId))
        {
            return true;
        }

        string? current = SafeSelectedProfile(sessionId)?.CharacterData?.PmcData?.Info?.Nickname;
        if (!string.Equals(request?.Nickname, current, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        __result = (NicknameValidationResult)2;
        return false;
    }

    /// <summary>The modifier ids carried in the create request's extension data.</summary>
    internal static List<string> ChoiceIds(ProfileCreateRequestData request)
    {
        var ids = new List<string>();
        Dictionary<string, object>? extension = request?.ExtensionData;
        if (extension == null)
        {
            return ids;
        }

        foreach (object value in extension.Values)
        {
            SeasonalSystems.CollectStrings(value, ids);
        }

        return ids;
    }

    /// <summary>
    /// Writes the picked modifiers onto the character: the season's common perks plus the picked personal
    /// ones, with the same conflict and point guards the season itself uses, then records the marker so
    /// the pick is only asked for once.
    /// </summary>
    internal static void Confirm(SptProfile profile, SeasonalPerksResponse? perks, IEnumerable<string> ids)
    {
        if (perks == null)
        {
            return;
        }

        HashSet<string> wanted = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var chosen = perks.Personal.Where(perk => wanted.Contains(perk.Id.ToString())).ToList();
        HashSet<MongoId> chosenIds = chosen.Select(perk => perk.Id).ToHashSet();

        if (chosen.Any(perk => perk.MutuallyExclusiveSeasonalPerkIds?.Any(chosenIds.Contains) ?? false))
        {
            throw new InvalidOperationException("The selected seasonal traits conflict.");
        }

        if (chosen.Sum(perk => perk.Points ?? 0) < 0)
        {
            throw new InvalidOperationException("The selected seasonal traits exceed the available points.");
        }

        PmcData pmc = profile.CharacterData?.PmcData ?? throw new InvalidOperationException("The seasonal character is missing.");
        pmc.SeasonalPerks = perks.Common.Select(perk => perk.Id).Concat(chosenIds).Distinct().ToList();

        profile.SptData ??= new Spt();
        profile.SptData.ReceivedGifts ??= new List<ReceivedGift>();
        if (profile.SptData.ReceivedGifts.All(gift => gift.GiftId != SetupMarker))
        {
            profile.SptData.ReceivedGifts.Add(new ReceivedGift
            {
                GiftId = SetupMarker,
                Current = 1,
                TimestampLastAccepted = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            });
        }
    }

    private static SptProfile? SafeSelectedProfile(MongoId sessionId)
    {
        try
        {
            return ProfileRouting.SelectedProfile(sessionId);
        }
        catch
        {
            return null;
        }
    }
}
