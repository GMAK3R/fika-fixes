using System;
using BepInEx.Configuration;
using BepInEx.Logging;
using EFT;
using EFT.UI;
using HarmonyLib;
using Il2CppSystem.Collections.Generic;

namespace FikaFixes;

/// <summary>
/// Gives every character-selection card its own mode's character and corrects a pick on its way out when
/// it carries the wrong one. The server's payload has no stock 'regular' (PvP) slot, which misaligns the
/// client's own per-card bookkeeping: the PvE card can end up showing the character in use and the swap
/// to PvE does nothing. (2.12.6's card fix, restored.)
/// </summary>
internal static class CharacterSelectionCardFix
{
	private static ConfigEntry<bool> _enabled;

	private static CharacterSelectionScreen.CharacterSelectionScreenController _controller;

	private static string _lastReport = string.Empty;

	private static bool _loggedSubmitFix;

	public static void Install(Harmony harmony, ConfigEntry<bool> enabled)
	{
		_enabled = enabled;
		Plugin.TryPatch(harmony, typeof(CharacterSelectionCardFix), AccessTools.Method(typeof(CharacterSelectionScreen), "ShowSlot", (System.Type[])null, (System.Type[])null), "CharacterSelectionScreen.ShowSlot (cards carry their own character)", null, "ShowSlotPostfix");
		Plugin.TryPatch(harmony, typeof(CharacterSelectionCardFix), AccessTools.Method(typeof(CharacterSelectionScreen), "Show", new System.Type[1] { typeof(CharacterSelectionScreen.CharacterSelectionScreenController) }, (System.Type[])null), "CharacterSelectionScreen.Show (cards carry their own character)", null, "ShowPostfix");
		Plugin.TryPatch(harmony, typeof(CharacterSelectionCardFix), AccessTools.Method(typeof(CharacterSelectionScreen.CharacterSelectionScreenController), "Submit", (System.Type[])null, (System.Type[])null), "CharacterSelectionScreenController.Submit (pick carries the mode's own character)", "SubmitPrefix");
		Plugin.TryPatch(harmony, typeof(CharacterSelectionCardFix), AccessTools.Method(typeof(CharacterSelectionScreen.CharacterSelectionScreenController), "SubmitAsync", (System.Type[])null, (System.Type[])null), "CharacterSelectionScreenController.SubmitAsync (pick carries the mode's own character)", "SubmitPrefix");
	}

	private static void ShowSlotPostfix(CharacterSelectionScreen __instance, EGameMode gameMode)
	{
		//IL_0016: Unknown result type (might be due to invalid IL or missing references)
		ConfigEntry<bool> enabled = _enabled;
		if (enabled != null && enabled.Value && (int)gameMode != 0)
		{
			Repair(__instance, _controller);
		}
	}

	private static void ShowPostfix(CharacterSelectionScreen __instance, CharacterSelectionScreen.CharacterSelectionScreenController __0)
	{
		ConfigEntry<bool> enabled = _enabled;
		if (enabled != null && enabled.Value)
		{
			_controller = __0;
			Repair(__instance, __0);
		}
	}

	private static void Repair(CharacterSelectionScreen screen, CharacterSelectionScreen.CharacterSelectionScreenController controller)
	{
		//IL_00b2: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b7: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			CharacterSelectionDataResponse val = ((controller != null) ? controller.Data : null);
			if (screen == null || controller == null || val == null)
			{
				return;
			}
			// Reading CurrentGameMode can throw inside Il2CppInterop (it constructs a Nullable wrapper from a
			// null/invalid native pointer early on the selection screen), which previously aborted the whole
			// card check. Treat an unreadable mode as "no current game mode" so the repair still runs.
			Il2CppSystem.Nullable<EGameMode> currentGameMode = null;
			bool flag = false;
			try
			{
				currentGameMode = controller.CurrentGameMode;
				flag = currentGameMode?.HasValue ?? false;
			}
			catch
			{
				currentGameMode = null;
				flag = false;
			}
			string text = RepairCard(val, screen._pveSlotView, (EGameMode)1, currentGameMode, flag, controller.ExpansionsSettings);
			string text2 = RepairCard(val, screen._seasonSlotView, (EGameMode)2, currentGameMode, flag, controller.ExpansionsSettings);
			string text3 = "PvE card: " + text + "; season card: " + text2;
			if (!string.Equals(text3, _lastReport, StringComparison.Ordinal))
			{
				_lastReport = text3;
				ManualLogSource logger = Plugin.Logger;
				if (logger != null)
				{
					logger.LogInfo((object)("Character selection: card check - " + text3 + " (session mode: " + (flag ? ((object)currentGameMode.Value/*cast due to constrained. prefix*/).ToString() : "none") + ")."));
				}
			}
		}
		catch (Exception ex)
		{
			ManualLogSource logger2 = Plugin.Logger;
			if (logger2 != null)
			{
				// Log the full exception (stack + inner) so the exact dereference that throws is visible.
				logger2.LogWarning((object)("Character selection: could not check the cards - " + ex));
			}
		}
	}

	private static string RepairCard(CharacterSelectionDataResponse data, CharacterSelectionSlotViewBase view, EGameMode mode, Il2CppSystem.Nullable<EGameMode> currentMode, bool hasCurrent, ExtensionsSettings extensionsSettings)
	{
		//IL_0015: Unknown result type (might be due to invalid IL or missing references)
		//IL_004c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b1: Unknown result type (might be due to invalid IL or missing references)
		if (view == null || ((UIElement)view).GameObject == null)
		{
			return "not on screen";
		}
		CharacterSelectionProfileData val = default;
		if (data == null || !((Dictionary<EGameMode, CharacterSelectionProfileData>)(object)data).TryGetValue(mode, out val) || val == null || string.IsNullOrEmpty(val.ProfileId))
		{
			return "no entry for " + ((object)mode/*cast due to constrained. prefix*/).ToString();
		}
		bool flag = hasCurrent && currentMode.Value == mode;
		CharacterSelectionProfileData profileData = view.ProfileData;
		bool flag2 = profileData != null && string.Equals(profileData.ProfileId, val.ProfileId, StringComparison.OrdinalIgnoreCase);
		// The card's view model may not have been created yet when the screen first shows the slot - only
		// read it once it exists, otherwise this throws a NullReference and aborts the whole repair.
		bool viewModelReady = view._viewModel != null;
		if (flag2 && (flag || (viewModelReady && view._viewModel.ActionAvailable)))
		{
			return val.ProfileId + (flag ? " (current)" : string.Empty);
		}
		// Create can return null on a slot that is still being set up; do not hand a null view model to Show.
		CharacterSelectionSlotViewModel val2 = CharacterSelectionSlotViewModel.Create(mode, val, flag, extensionsSettings);
		if (val2 != null)
		{
			view.Show(mode, val, val2);
		}
		return val.ProfileId + (flag ? " (current)" : string.Empty) + (flag2 ? string.Empty : (" [was " + (((profileData != null) ? profileData.ProfileId : null) ?? "<none>") + "]"));
	}

	private static void SubmitPrefix(CharacterSelectionScreen.CharacterSelectionScreenController __instance, EGameMode gameMode, ref CharacterSelectionProfileData profileData)
	{
		//IL_0016: Unknown result type (might be due to invalid IL or missing references)
		//IL_002c: Unknown result type (might be due to invalid IL or missing references)
		ConfigEntry<bool> enabled = _enabled;
		if (enabled == null || !enabled.Value || (int)gameMode == 0)
		{
			return;
		}
		try
		{
			CharacterSelectionDataResponse val = ((__instance != null) ? __instance.Data : null);
			CharacterSelectionProfileData val2 = default;
			if (val == null || !((Dictionary<EGameMode, CharacterSelectionProfileData>)(object)val).TryGetValue(gameMode, out val2) || val2 == null || string.IsNullOrEmpty(val2.ProfileId) || (profileData != null && string.Equals(profileData.ProfileId, val2.ProfileId, StringComparison.OrdinalIgnoreCase)))
			{
				return;
			}
			if (!_loggedSubmitFix)
			{
				_loggedSubmitFix = true;
				ManualLogSource logger = Plugin.Logger;
				if (logger != null)
				{
					string[] array = new string[7] { "Character selection: a pick carried '", null, null, null, null, null, null };
					CharacterSelectionProfileData obj = profileData;
					array[1] = ((obj != null) ? obj.ProfileId : null) ?? "<none>";
					array[2] = "' for mode ";
					array[3] = ((object)gameMode/*cast due to constrained. prefix*/).ToString();
					array[4] = " - the mode's own character '";
					array[5] = val2.ProfileId;
					array[6] = "' is used instead.";
					logger.LogInfo((object)string.Concat(array));
				}
			}
			profileData = val2;
		}
		catch (Exception ex)
		{
			ManualLogSource logger2 = Plugin.Logger;
			if (logger2 != null)
			{
				logger2.LogWarning((object)("Character selection: could not correct a pick (" + ex.Message + ")."));
			}
		}
	}
}
