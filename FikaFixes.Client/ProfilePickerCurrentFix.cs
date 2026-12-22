using System;
using BepInEx.Configuration;
using BepInEx.Logging;
using EFT;
using EFT.UI;
using HarmonyLib;

namespace FikaFixes;

/// <summary>
/// The character selection screen decides "is this the profile I am playing" from the payload's own
/// bookkeeping, and the server's selection payload has no stock 'regular' (PvP) slot - so that check is
/// misaligned and the PvE card can read as the character in use and refuse to be picked ("Character
/// already selected" / a dead card). This answers it from the card's own game mode instead: the card for
/// the mode the session is playing is the current one, nothing else. (2.12.6's picker fix, restored.)
/// </summary>
internal static class ProfilePickerCurrentFix
{
	private static ConfigEntry<bool> _enabled;

	private static bool _logged;

	public static void Install(Harmony harmony, ConfigEntry<bool> enabled)
	{
		_enabled = enabled;
		Plugin.TryPatch(harmony, typeof(ProfilePickerCurrentFix), AccessTools.Method(typeof(CharacterSelectionScreen), "IsCurrentProfile", (System.Type[])null, (System.Type[])null), "CharacterSelectionScreen.IsCurrentProfile (pick by game mode)", null, "Postfix");
	}

	private static void Postfix(EGameMode gameMode, CharacterSelectionProfileData profileData, CharacterSelectionScreen.CharacterSelectionScreenController controller, ref bool __result)
	{
		//IL_004d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0052: Unknown result type (might be due to invalid IL or missing references)
		ConfigEntry<bool> enabled = _enabled;
		if (enabled == null || !enabled.Value)
		{
			return;
		}
		try
		{
			if (controller == null || profileData == null || string.IsNullOrEmpty(profileData.ProfileId))
			{
				return;
			}
			Il2CppSystem.Nullable<EGameMode> currentGameMode = controller.CurrentGameMode;
			if (currentGameMode == null || !currentGameMode.HasValue)
			{
				return;
			}
			bool flag = currentGameMode.Value == gameMode;
			if (flag == __result)
			{
				return;
			}
			__result = flag;
			if (!_logged)
			{
				_logged = true;
				ManualLogSource logger = Plugin.Logger;
				if (logger != null)
				{
					logger.LogInfo((object)"Character selection: the picker decides by game mode now - the PvE card stays pickable and both characters can be swapped, payload or not.");
				}
			}
			else if (Plugin.Verbose)
			{
				ManualLogSource logger2 = Plugin.Logger;
				if (logger2 != null)
				{
					logger2.LogDebug((object)("Character selection: picker answer corrected for mode " + ((object)gameMode/*cast due to constrained. prefix*/).ToString() + "."));
				}
			}
		}
		catch (Exception ex)
		{
			ManualLogSource logger3 = Plugin.Logger;
			if (logger3 != null)
			{
				logger3.LogWarning((object)("Character selection: picker fix failed (" + ex.Message + ")."));
			}
		}
	}
}
