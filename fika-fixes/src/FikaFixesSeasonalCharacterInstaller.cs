using System;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils.Cloners;

namespace FikaFixes;

/// <summary>
/// Enables the second-character feature: a second PvE character on the same account, saved in
/// user/profiles/pve-season - a normal PvE profile; the folder name is just where its save lives.
/// </summary>
[Injectable]
public class SecondCharacterInstaller(
    ISptLogger<SecondCharacterInstaller> logger,
    SeasonalCharacterProfiles profiles,
    ModHelper modHelper,
    LocaleTable localeTable,
    SeasonalGetProfilePatch getProfilePatch,
    SeasonalGetFullProfilePatch getFullProfilePatch,
    SelectedCharacterListPatch selectedCharacterListPatch,
    SeasonalSaveRedirectPatch saveRedirectPatch,
    SeasonalFileRedirectPatch fileRedirectPatch,
    SeasonalSelectionSlotsPatch selectionSlotsPatch,
    SeasonalSelectPatch selectPatch,
    SeasonalGameModePatch gameModePatch,
    SeasonalHideoutTickPatch hideoutTickPatch,
    SeasonalLauncherListPatch launcherListPatch,
    SeasonalProfileStatusPatch profileStatusPatch,
    SeasonalCreatePicksPatch createPicksPatch,
    TraitSetupCreatePatch traitSetupCreatePatch,
    TraitSetupNicknamePatch traitSetupNicknamePatch,
    TutorGameCheckLogPatch tutorGameCheckLogPatch,
    TutorialCheckRoutingPatch tutorialCheckRoutingPatch,
    TutorialProfileRoutingPatch tutorialProfileRoutingPatch,
    TutorialEndRoutingPatch tutorialEndRoutingPatch,
    SecondCharacterProfileChangesPatch secondCharacterProfileChangesPatch,
    EscapeQuestFailGuardPatch escapeQuestFailGuardPatch,
    StoryQuestDialogueUnlockPatch storyQuestDialogueUnlockPatch,
    QuestListStoryStatePatch questListStoryStatePatch,
    SeasonalQuestAddPatch seasonalQuestAddPatch,
    SeasonalQuestGatePatch seasonalQuestGatePatch,
    SeasonalSystems seasonalSystems,
    SellCounterFixPatch sellCounterFixPatch,
    SeasonTable seasonTable,
    ICloner cloner) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        // A pve-season save that is a copy of the PvE character is set aside before anything loads it,
        // so the next selection offers a real (fresh) second character instead of the same PvE one.
        profiles.RemoveCopiedSeasonalSaves();

        getProfilePatch.Enable();
        // Scav regeneration (and any other base path that resolves the full profile by session id) needs
        // the second character's save when its session is active - without this GetFullProfile(sessionId)
        // finds no profile for the account id and /client/game/profile/savage/regenerate fails.
        getFullProfilePatch.Enable();
        // The full character list the client's own screens draw from (skills / the Modifiers panel)
        // is served as the character being played - the second character carries the season's perks.
        selectedCharacterListPatch.Enable();
        saveRedirectPatch.Enable();
        fileRedirectPatch.Enable();
        selectionSlotsPatch.Enable();
        selectPatch.Enable();
        gameModePatch.Enable();
        hideoutTickPatch.Enable();
        launcherListPatch.Enable();
        profileStatusPatch.Enable();
        createPicksPatch.Enable();
        traitSetupCreatePatch.Enable();
        traitSetupNicknamePatch.Enable();
        tutorGameCheckLogPatch.Enable();
        tutorialCheckRoutingPatch.Enable();
        tutorialProfileRoutingPatch.Enable();
        tutorialEndRoutingPatch.Enable();
        secondCharacterProfileChangesPatch.Enable();
        escapeQuestFailGuardPatch.Enable();
        storyQuestDialogueUnlockPatch.Enable();
        questListStoryStatePatch.Enable();
        // The seasonal battlepass quests (Reverse Gear, Forbidden Knowledge, Sheep in Wolf's Clothing,
        // Digital Puzzle, Historical Prospects) ride in via the quest table and are gated so only the
        // seasonal (pve-season) character sees them. These were present in 2.14.6 but not wired into
        // the rewrite's installer, so they were never added - restore them.
        try
        {
            seasonalQuestAddPatch.Enable();
            seasonalQuestGatePatch.Enable();
        }
        catch (Exception ex)
        {
            logger.Warning("[FikaFixes] Second character: the seasonal quest patches could not be applied (" + ex.Message + ").", (Exception)null);
        }
        // Selling fix: give every quest-condition counter a real value just before the base game reads
        // them (a null Value makes SellItem throw). Wrap it so a target-resolution miss can't crash boot.
        try
        {
            sellCounterFixPatch.Enable();
        }
        catch (Exception ex)
        {
            logger.Warning("[FikaFixes] Second character: the sell counter fix could not be applied (" + ex.Message + ").", (Exception)null);
        }
        ProfileRouting.Install(cloner);
        // The season's personal (red/green) modifiers are picked during the create flow; this takes that
        // flow over for the second character so the picks are written onto it (2.12.6's TraitSetup).
        TraitSetup.Install(seasonTable);

        // The season's own systems (its modifier mails among them) are back. The parameter above makes
        // the container build SeasonalSystems at startup, so its Instance is live from the first
        // request on - the modifier mails are ensured when the second character is picked.
        seasonalSystems.LogModifierAudit();

        BrandCardAsPveCard(localeTable, logger);

        logger.Success("[FikaFixes] Second character: enabled - it is a plain PvE profile saved in " +
                       "user/profiles/pve-season.");

        return Task.CompletedTask;
    }

    /// <summary>
    /// Clones the PvE card's texts onto the second card: the game builds the card's title, its details
    /// list and its small mode tag from the menu locale, so those entries are rewritten to the PvE
    /// card's own values - for every language. The rewrite rides the locale table's own lazy-load
    /// transformers (the same mechanism the server uses for mod content), so it applies on every
    /// reload of a locale and needs no client changes.
    /// </summary>
    private static void BrandCardAsPveCard(LocaleTable localeTable, ISptLogger<SecondCharacterInstaller> logger)
    {
        const string pveTitleKey = "CharacterSelection/Title/Pve";
        const string secondCardTitleKey = "CharacterSelection/Title/Seasonal";
        const string pveDetailsKey = "CharacterSelection/Slot/Pve/Details";
        const string secondCardDetailsKey = "CharacterSelection/Slot/Seasonal/Details";
        const string secondCardModeTypeKey = "CharacterSelection/ModeType/Seasonal";

        var languages = 0;
        foreach (var language in localeTable.Global)
        {
            language.Value.AddTransformer((GlobalLocaleDictionary? localeData) =>
            {
                if (localeData == null)
                {
                    return null;
                }

                if (localeData.TryGetValue(pveTitleKey, out var pveTitle))
                {
                    localeData[secondCardTitleKey] = pveTitle;
                }

                if (localeData.TryGetValue(pveDetailsKey, out var pveDetails))
                {
                    localeData[secondCardDetailsKey] = pveDetails;
                }

                // the small mode tag under the title would read "Seasonal"; the PvE card shows none
                localeData[secondCardModeTypeKey] = string.Empty;

                return localeData;
            });
            languages++;
        }

        logger.Info($"[FikaFixes] Second character: the card's texts now clone the PvE card " +
                    $"(title 'PvE Zone', its details, no mode tag) - applied for {languages} languages.");
    }
}
