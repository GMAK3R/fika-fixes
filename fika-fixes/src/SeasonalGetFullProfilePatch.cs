using System;
using System.Reflection;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;

namespace FikaFixes;

/// <summary>
/// Routes ProfileHelper.GetFullProfile(sessionId) to the second (pve-season) character's save when the
/// session is playing the second character. The base game calls this with the logged-in account id -
/// for the second character that id does not name any saved profile (its save lives under the seasonal
/// key), so scav regeneration (/client/game/profile/savage/regenerate -> PlayerScavGenerator ->
/// SetScavCooldownTimer -> GetFullProfile) threw "no profile found for sessionId". The mod's own calls
/// already pass the seasonal key, which is not an active session, so they keep using the real lookup.
/// Mirrors SeasonalGetProfilePatch (SaveServer.GetProfile) for the ProfileHelper entry point.
/// </summary>
[Injectable]
public class SeasonalGetFullProfilePatch : AbstractPatch
{
    private static SeasonalCharacterProfiles? _profiles;

    public SeasonalGetFullProfilePatch(SeasonalCharacterProfiles profiles)
        : base((string)null)
    {
        _profiles = profiles;
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(typeof(ProfileHelper), "GetFullProfile", new[] { typeof(MongoId) }, (Type[])null);
    }

    [PatchPrefix]
    private static bool Prefix(MongoId sessionId, ref SptProfile __result)
    {
        try
        {
            if (_profiles == null)
            {
                return true;
            }

            SptProfile slot = _profiles.ProfileForSlotUid(sessionId);
            if (slot != null)
            {
                __result = slot;
                return false;
            }

            if (SeasonalCharacterProfiles.RawLookupActive || !SeasonalCharacterProfiles.IsActiveSession(sessionId))
            {
                return true;
            }

            MongoId? key = SeasonalCharacterProfiles.ActiveSeasonalKey(sessionId);
            if (!key.HasValue)
            {
                return true;
            }

            SptProfile seasonal = _profiles.RawProfile(key.Value);
            if (seasonal == null)
            {
                return true;
            }

            __result = seasonal;
            return false;
        }
        catch
        {
            return true;
        }
    }
}
