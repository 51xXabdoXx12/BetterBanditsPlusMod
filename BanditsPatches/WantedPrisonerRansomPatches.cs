using HarmonyLib;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;

internal static class WantedPrisonerProtection
{
    internal static bool IsProtected(CharacterObject character)
    {
        Hero hero = character != null
            ? character.HeroObject
            : null;

        return hero != null
            && hero.IsAlive
            && hero.IsPrisoner
            && hero.PartyBelongedToAsPrisoner == PartyBase.MainParty
            && BanditBountyBehavior.IsWantedLeader(hero);
    }
}

// يستثني المطلوب من قائمة البيع الجماعي.
// ينشئ قائمة جديدة ولا يغيّر قائمة أسرى اللاعب الأصلية.
[HarmonyPatch(
    typeof(MobilePartyHelper),
    nameof(MobilePartyHelper.GetPlayerPrisonersPlayerCanSell))]
internal static class WantedPrisonerBulkRansomPatch
{
    private static void Postfix(ref TroopRoster __result)
    {
        if (__result == null)
            return;

        TroopRoster filtered =
            TroopRoster.CreateDummyTroopRoster();

        foreach (TroopRosterElement entry in
                 __result.GetTroopRoster())
        {
            if (!WantedPrisonerProtection.IsProtected(
                    entry.Character))
            {
                filtered.Add(entry);
            }
        }

        __result = filtered;
    }
}

// يحسب المبلغ الظاهر لخيار البيع الجماعي من نفس
// القائمة المفلترة، حتى لا يشمل سعر القائد المحمي.
[HarmonyPatch(
    typeof(PlayerTownVisitCampaignBehavior),
    "GetRansomValueOfAllTransferablePrisoners")]
internal static class WantedPrisonerBulkRansomPricePatch
{
    private static bool Prefix(ref int __result)
    {
        // إذا لم يكن لدى اللاعب أسير محمي، نترك اللعبة والمودات
        // الأخرى تحسب السعر بالطريقة الأصلية.
        bool hasProtectedPrisoner = false;

        var prisonRoster = MobileParty.MainParty != null
            ? MobileParty.MainParty.PrisonRoster
            : null;

        if (prisonRoster != null)
        {
            foreach (TroopRosterElement entry in
                     prisonRoster.GetTroopRoster())
            {
                if (WantedPrisonerProtection.IsProtected(entry.Character))
                {
                    hasProtectedPrisoner = true;
                    break;
                }
            }
        }

        if (!hasProtectedPrisoner)
            return true;

        
        TroopRoster sellable =
            MobilePartyHelper.GetPlayerPrisonersPlayerCanSell();

        int total = 0;

        if (sellable != null)
        {
            foreach (TroopRosterElement entry in
                     sellable.GetTroopRoster())
            {
                if (entry.Character == null || entry.Number <= 0)
                    continue;

                int price = Campaign.Current.Models
                    .RansomValueCalculationModel
                    .PrisonerRansomValue(
                        entry.Character,
                        Hero.MainHero);

                total += price * entry.Number;
            }
        }

        __result = total;
        return false;
    }
}

// يمنع اختيار المطلوب يدوياً في شاشة فدية التافرن.
// لا يمنع نقله في الشاشات الأخرى.
[HarmonyPatch(
    typeof(PartyScreenHelper),
    nameof(PartyScreenHelper.TroopTransferableDelegate))]
internal static class WantedPrisonerManualRansomPatch
{
    private static void Postfix(
        CharacterObject character,
        PartyScreenLogic.TroopType type,
        PartyScreenLogic.PartyRosterSide side,
        ref bool __result)
    {
        PartyState state =
            GameStateManager.Current != null
                ? GameStateManager.Current.ActiveState as PartyState
                : null;

        if (state == null ||
            state.PartyScreenMode != PartyScreenHelper.PartyScreenMode.Ransom)
        {
            return;
        }

        if (type == PartyScreenLogic.TroopType.Prisoner &&
            side == PartyScreenLogic.PartyRosterSide.Right &&
            WantedPrisonerProtection.IsProtected(character))
        {
            __result = false;
        }
    }
}