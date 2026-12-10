using BetterBandits;
using HarmonyLib;
using System;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;

[HarmonyPatch]
public static class BanditPartyExecutionPatch
{
    private const string PartyCharacterVmTypeName =
        "TaleWorlds.CampaignSystem.ViewModelCollection.Party.PartyCharacterVM";

    private static Type GetVmType()
    {
        return AccessTools.TypeByName(PartyCharacterVmTypeName);
    }

    // Avoid applying a patch with a missing target method.
    private static bool Prepare()
    {
        Type type = GetVmType();

        MethodInfo method = type != null
            ? AccessTools.Method(type, "ExecuteExecuteTroop", Type.EmptyTypes)
            : null;

        if (method == null)
        {
            BanditLog.Log(
                "[PartyExecution] patch not applied: " +
                "ExecuteExecuteTroop was not found.");

            return false;
        }

        return true;
    }

    private static MethodBase TargetMethod()
    {
        Type type = GetVmType();

        return type != null
            ? AccessTools.Method(type, "ExecuteExecuteTroop", Type.EmptyTypes)
            : null;
    }

    private static bool Prefix(object __instance)
    {
        Hero hero;

        try
        {
            if (__instance == null)
                throw new InvalidOperationException("Party VM is null.");

            PropertyInfo property = AccessTools.Property(
                __instance.GetType(),
                "Character");

            if (property == null)
                throw new MissingMemberException(
                    __instance.GetType().FullName,
                    "Character");

            CharacterObject character =
                property.GetValue(__instance, null) as CharacterObject;

            if (character == null)
                throw new InvalidOperationException(
                    "Could not read the selected character.");

            hero = character.HeroObject;
        }
        catch (Exception e)
        {
            BanditLog.Log(
                "[PartyExecution] selected character lookup failed: " + e);

            InformationManager.DisplayMessage(
                new InformationMessage(
                    BBText.S(
                "bb_exec_start_failed",
                "Execution could not be started."),
                    Color.FromUint(0xFFFF0000)));

            // Do not risk running the original execution when we could
            // not determine which character was selected.
            return false;
        }

        if (hero == null)
            return true;

        BanditLeaderBehavior leaderBehavior =
            BanditLeaderBehavior.Current;

        if (leaderBehavior == null ||
            leaderBehavior._banditLeaders == null)
        {
            BanditLog.Log(
                "[PartyExecution] leader tracker is unavailable.");

            InformationManager.DisplayMessage(
                new InformationMessage(
                    BBText.S(
                    "bb_exec_start_failed",
                    "Execution could not be started."),
                    Color.FromUint(0xFFFF0000)));

            return false;
        }

        // Other heroes, including ordinary lords, use vanilla execution.
        if (!leaderBehavior._banditLeaders.Contains(hero))
            return true;

        try
        {
            BanditExecutionGroundBehavior executionBehavior =
                Campaign.Current != null
                    ? Campaign.Current
                        .GetCampaignBehavior<BanditExecutionGroundBehavior>()
                    : null;

            if (executionBehavior == null)
            {
                BanditLog.Log(
                    "[PartyExecution] execution behavior is unavailable.");

                InformationManager.DisplayMessage(
                    new InformationMessage(
                        BBText.S(
    "bb_exec_start_failed",
    "Execution could not be started."),
                        Color.FromUint(0xFFFF0000)));

                return false;
            }

            BanditLog.Log(
                "[PartyExecution] intercepted: " + hero.StringId);

            object partyState = Game.Current?.GameStateManager?.ActiveState;

            executionBehavior.ShowPartyExecutionConfirmation(
                hero,
                () => TryRefreshPartyScreen(__instance, partyState));
        }
        catch (Exception e)
        {
            BanditLog.Log(
                "[PartyExecution] interception failed: " + e);

            InformationManager.DisplayMessage(
                new InformationMessage(
                    BBText.S(
    "bb_exec_start_failed",
    "Execution could not be started."),
                    Color.FromUint(0xFFFF0000)));
        }

        // A tracked leader must not also run the vanilla button handler.
        return false;
    }
    private static void TryRefreshPartyScreen(
    object partyCharacterVm,
    object originalPartyState)
    {
        try
        {
            // Do not touch a screen that is no longer the active state.
            object currentState = Game.Current?.GameStateManager?.ActiveState;

            if (originalPartyState == null ||
                !ReferenceEquals(originalPartyState, currentState))
            {
                BanditLog.Log(
                    "[PartyExecution] refresh skipped: party state changed.");
                return;
            }

            FieldInfo logicField = AccessTools.Field(
                partyCharacterVm.GetType(),
                "_partyScreenLogic");

            object logic = logicField != null
                ? logicField.GetValue(partyCharacterVm)
                : null;

            if (logic == null)
            {
                BanditLog.Log(
                    "[PartyExecution] refresh skipped: party logic not found.");
                return;
            }

            MethodInfo hasChanges = AccessTools.Method(
                logic.GetType(),
                "IsThereAnyChanges",
                Type.EmptyTypes);

            if (hasChanges == null ||
                !(hasChanges.Invoke(logic, null) is bool))
            {
                BanditLog.Log(
                    "[PartyExecution] refresh skipped: " +
                    "cannot check pending changes.");
                return;
            }

            if ((bool)hasChanges.Invoke(logic, null))
            {
                BanditLog.Log(
                    "[PartyExecution] refresh skipped: pending party changes.");
                return;
            }

            MethodInfo onReset = AccessTools.Method(
                logic.GetType(),
                "OnReset",
                new[] { typeof(bool) });

            if (onReset == null)
            {
                BanditLog.Log(
                    "[PartyExecution] refresh skipped: OnReset not found.");
                return;
            }

            // Experimental UI notification; does not call Reset().
            onReset.Invoke(logic, new object[] { false });

            BanditLog.Log(
                "[PartyExecution] requested party screen refresh.");
        }
        catch (Exception e)
        {
            BanditLog.Log(
                "[PartyExecution] refresh failed: " + e);
        }
    }
}