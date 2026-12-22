using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using Info = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace FikaFixes;

[Injectable(/*Could not decode attribute arguments.*/)]
public class SeasonalSelectionSlotsPatch : AbstractPatch
{
	private static SeasonalCharacterProfiles? _profiles;

	public SeasonalSelectionSlotsPatch(SeasonalCharacterProfiles profiles)
		: base((string)null)
	{
		_profiles = profiles;
	}

	protected override MethodBase? GetTargetMethod()
	{
		return AccessTools.Method(typeof(ProfileController), "GetCharacterSelectionProfiles", (Type[])null, (Type[])null);
	}

	[PatchPostfix]
	private static void Postfix(MongoId sessionId, Dictionary<string, CharacterSelectionProfileData> __result)
	{
		//IL_004a: Unknown result type (might be due to invalid IL or missing references)
		//IL_026b: Unknown result type (might be due to invalid IL or missing references)
		//IL_00f5: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ab: Unknown result type (might be due to invalid IL or missing references)
		//IL_00bb: Expected Obj, but got Unknown
		//IL_00c0: Unknown result type (might be due to invalid IL or missing references)
		//IL_02a2: Unknown result type (might be due to invalid IL or missing references)
		//IL_02a7: Unknown result type (might be due to invalid IL or missing references)
		//IL_02b7: Expected Obj, but got Unknown
		//IL_02bc: Unknown result type (might be due to invalid IL or missing references)
		//IL_0279: Unknown result type (might be due to invalid IL or missing references)
		//IL_027e: Unknown result type (might be due to invalid IL or missing references)
		//IL_028e: Expected Obj, but got Unknown
		//IL_0293: Unknown result type (might be due to invalid IL or missing references)
		//IL_0158: Unknown result type (might be due to invalid IL or missing references)
		//IL_0103: Unknown result type (might be due to invalid IL or missing references)
		//IL_0108: Unknown result type (might be due to invalid IL or missing references)
		//IL_0118: Expected Obj, but got Unknown
		//IL_011d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0315: Unknown result type (might be due to invalid IL or missing references)
		//IL_031a: Unknown result type (might be due to invalid IL or missing references)
		//IL_0174: Unknown result type (might be due to invalid IL or missing references)
		//IL_01bf: Unknown result type (might be due to invalid IL or missing references)
		//IL_0184: Unknown result type (might be due to invalid IL or missing references)
		//IL_038e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0393: Unknown result type (might be due to invalid IL or missing references)
		//IL_023a: Unknown result type (might be due to invalid IL or missing references)
		//IL_01f7: Unknown result type (might be due to invalid IL or missing references)
		//IL_01fc: Unknown result type (might be due to invalid IL or missing references)
		//IL_0221: Unknown result type (might be due to invalid IL or missing references)
		//IL_0226: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			if (_profiles == null || __result == null)
			{
				_profiles?.LogCardLockProblem("selection screen exit #1 - cards offered: " + CardsOffered(__result));
				return;
			}
			__result.Remove("regular");
			SptProfile val = _profiles.RawProfile(sessionId);
			if (val == null)
			{
				_profiles?.LogCardLockProblem("selection screen exit #2 - cards offered: " + CardsOffered(__result));
				return;
			}
			Info profileInfo = val.ProfileInfo;
			if (profileInfo != null && profileInfo.IsWiped == true)
			{
				// Fresh account: the second (seasonal) character is the one to create first, so the PvE
				// card is shown but locked and only the season card offers creation. Creating the seasonal
				// character is what carries the modifier (trait) selection screen - as in 2.14.6. (If the
				// PvE card were create-able instead, the modifier screen never shows.)
				__result["pve"] = new CharacterSelectionProfileData
				{
					Status = "locked"
				};
				__result[SeasonalCharacterProfiles.SecondCardMode] = new CharacterSelectionProfileData
				{
					Status = "empty"
				};
				_profiles.LogNoCharacterYet(sessionId);
				_profiles?.LogCardState(sessionId, "cards offered: " + CardsOffered(__result) + " (fresh account)");
				return;
			}
			if (!SeasonalCharacterProfiles.SeasonalSaveExists(sessionId))
			{
				__result[SeasonalCharacterProfiles.SecondCardMode] = new CharacterSelectionProfileData
				{
					Status = "empty"
				};
				_profiles.LogSeasonalNeedsCreation(sessionId);
				_profiles?.LogCardState(sessionId, "cards offered: " + CardsOffered(__result) + " (no second character yet)");
				return;
			}
			CharacterSelectionProfileData val2 = _profiles.BuildSlot(val, sessionId);
			if (val2 != null)
			{
				__result["pve"] = val2;
			}
			SptProfile val3 = _profiles.EnsureSeasonal(sessionId, val);
			if (val3 == null)
			{
				_profiles.LogSeasonalUnavailable(sessionId);
				_profiles?.LogCardLockProblem("selection screen exit #5 - cards offered: " + CardsOffered(__result));
				return;
			}
			CharacterSelectionProfileData val4 = _profiles.BuildSlot(val3, sessionId, isSeasonal: true);
			if (val4 != null)
			{
				__result[SeasonalCharacterProfiles.SecondCardMode] = val4;
				SeasonalCharacterProfiles? profiles = _profiles;
				object regularUid;
				MongoId? uid;
				if (val2 == null)
				{
					regularUid = null;
				}
				else
				{
					uid = val2.Uid;
					regularUid = (uid.HasValue ? ((object)uid.GetValueOrDefault()/*cast due to constrained. prefix*/).ToString() : null);
				}
				uid = val4.Uid;
				profiles.LogSelectionServed((string?)regularUid, uid.HasValue ? ((object)uid.GetValueOrDefault()/*cast due to constrained. prefix*/).ToString() : null);
			}
		}
		catch (Exception ex)
		{
			_profiles?.LogPatchProblem("selection screen patch", ex);
		}
		try
		{
			if (_profiles != null)
			{
				if (_profiles.IsOnSeasonal(sessionId))
				{
					__result[SeasonalCharacterProfiles.SecondCardMode] = new CharacterSelectionProfileData
					{
						Status = "locked"
					};
					_profiles.LogCardLock(sessionId, seasonalCardLocked: true);
				}
				else
				{
					__result["pve"] = new CharacterSelectionProfileData
					{
						Status = "locked"
					};
					_profiles.LogCardLock(sessionId, seasonalCardLocked: false);
				}
			}
		}
		catch (Exception ex2)
		{
			_profiles?.LogCardLockProblem(ex2.Message);
		}
		// The modifier pick comes last, on purpose: while the second character still has to pick its
		// modifiers its card has to read 'empty' (the create flow is what carries the trait screen), even
		// though the lock above would otherwise mark it 'locked' as the character being played. Every
		// other card is left exactly as the locks put it. (2.12.6's TraitSetup, moved after the lock so
		// it is not overwritten.)
		if (TraitSetup.Selection(sessionId, __result))
		{
			_profiles?.LogSeasonalPickOffered(sessionId);
		}
		try
		{
			string text;
			if (!__result.TryGetValue("pve", out CharacterSelectionProfileData value))
			{
				text = "<absent>";
			}
			else
			{
				object obj;
				if (value == null)
				{
					obj = null;
				}
				else
				{
					MongoId? uid = value.Uid;
					obj = (uid.HasValue ? ((object)uid.GetValueOrDefault()/*cast due to constrained. prefix*/).ToString() : null);
				}
				if (obj == null)
				{
					obj = "<null>";
				}
				text = (string?)obj + " (" + (((value != null) ? value.Status : null) ?? "-") + ")";
			}
			string text2 = text;
			string text3;
			if (!__result.TryGetValue(SeasonalCharacterProfiles.SecondCardMode, out CharacterSelectionProfileData value2))
			{
				text3 = "<absent>";
			}
			else
			{
				object obj2;
				if (value2 == null)
				{
					obj2 = null;
				}
				else
				{
					MongoId? uid = value2.Uid;
					obj2 = (uid.HasValue ? ((object)uid.GetValueOrDefault()/*cast due to constrained. prefix*/).ToString() : null);
				}
				if (obj2 == null)
				{
					obj2 = "<null>";
				}
				text3 = (string?)obj2 + " (" + (((value2 != null) ? value2.Status : null) ?? "-") + ")";
			}
			string text4 = text3;
			_profiles?.LogCardState(sessionId, "pve card: " + text2 + "; second card: " + text4);
		}
		catch
		{
		}
	}

	private static string CardsOffered(Dictionary<string, CharacterSelectionProfileData> cards)
	{
		return string.Join(", ", cards.Keys.Select(key => (key == SeasonalCharacterProfiles.SecondCardMode) ? "<second-character card>" : key));
	}
}
