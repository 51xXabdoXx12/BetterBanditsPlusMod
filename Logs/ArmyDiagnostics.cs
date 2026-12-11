using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;

namespace BetterBandits
{
    internal static class ArmyDiagnostics
    {
        private static bool _dumped;

        public static void Dump()
        {
            // BanditLog لا يكتب إلا إذا كان Debug Logging مفعلاً.
            var settings = BetterBanditsSettings.Instance;
            if (settings == null || !settings.DebugLog || _dumped)
                return;

            _dumped = true;

            try
            {
                BanditLog.Log("===== ARMY DIAGNOSTICS BEGIN =====");
                BanditLog.Log(
                    "CampaignSystem assembly: " +
                    typeof(Army).Assembly.GetName().FullName);

                var flags = BindingFlags.Instance
                          | BindingFlags.Public
                          | BindingFlags.NonPublic
                          | BindingFlags.DeclaredOnly;

                var constructors = typeof(Army).GetConstructors(flags);

                BanditLog.Log("Army constructors found: " + constructors.Length);

                foreach (var constructor in constructors)
                    DumpMethod(constructor);

                DumpNamedMethods(typeof(Army), "OnAfterLoad", flags);
                DumpNamedMethods(typeof(Army), "DisperseInternal", flags);
                DumpNamedMethods(typeof(MobileParty), "set_Army", flags);
                BanditLog.Log("===== ARMY EXTRA DIAGNOSTICS BEGIN =====");

                DumpNamedMethods(typeof(Army), "set_Kingdom", flags);
                DumpNamedMethods(typeof(Army), "OnAddPartyInternal", flags);
                DumpNamedMethods(typeof(Army), "OnRemovePartyInternal", flags);
                DumpNamedMethods(typeof(Army), "Gather", flags);
                DumpNamedMethods(typeof(Army), "HourlyTick", flags);
                DumpNamedMethods(typeof(Army), "Tick", flags);
                DumpNamedMethods(typeof(Kingdom), "CreateArmy", flags);
                DumpNamedMethods(typeof(Army), "CheckArmyDispersion", flags);
                DumpNamedMethods(typeof(Army), "ApplyHostileActionInfluenceAwards", flags);

                Type armyModel = AccessTools.TypeByName(
                    "TaleWorlds.CampaignSystem.GameComponents.DefaultArmyManagementCalculationModel");

                if (armyModel != null)
                {
                    DumpNamedMethods(armyModel, "CalculateDailyCohesionChange", flags);
                }
                else
                {
                    BanditLog.Log("[ArmyDiagnostics] Default army model not found.");
                }
                BanditLog.Log("===== ARMY EXTRA DIAGNOSTICS END =====");

                BanditLog.Log("===== ARMY DIAGNOSTICS END =====");
            }
            catch (Exception ex)
            {
                BanditLog.Log("[ArmyDiagnostics] ERROR: " + ex);
                BanditLog.Log("===== ARMY DIAGNOSTICS END =====");
            }
        }

        private static void DumpNamedMethods(
            Type type,
            string name,
            BindingFlags flags)
        {
            bool found = false;

            foreach (var method in type.GetMethods(flags))
            {
                if (method.Name != name)
                    continue;

                found = true;
                DumpMethod(method);
            }

            if (!found)
                BanditLog.Log("[ArmyDiagnostics] NOT FOUND: "
                    + type.FullName + "." + name);
        }

        private static void DumpMethod(MethodBase method)
        {
            BanditLog.Log("--- METHOD: "
                + method.DeclaringType.FullName + " :: " + method + " ---");

            try
            {
                if (method.GetMethodBody() == null)
                {
                    BanditLog.Log("[ArmyDiagnostics] No managed method body.");
                    return;
                }

                var instructions = PatchProcessor.GetOriginalInstructions(method);
                var targets = new Dictionary<Label, int>();

                for (int i = 0; i < instructions.Count; i++)
                {
                    foreach (var label in instructions[i].labels)
                        targets[label] = i;
                }

                for (int i = 0; i < instructions.Count; i++)
                {
                    var instruction = instructions[i];

                    BanditLog.Log(
                        "IL_" + i.ToString("D4") + ": "
                        + instruction.opcode + " "
                        + FormatOperand(instruction.operand, targets));
                }
            }
            catch (Exception ex)
            {
                BanditLog.Log("[ArmyDiagnostics] Could not read method: " + ex);
            }
        }

        private static string FormatOperand(
            object operand,
            Dictionary<Label, int> targets)
        {
            if (operand == null)
                return "";

            if (operand is Label label)
                return FormatLabel(label, targets);

            if (operand is Label[] labels)
            {
                var parts = new List<string>();

                foreach (var item in labels)
                    parts.Add(FormatLabel(item, targets));

                return string.Join(", ", parts);
            }

            if (operand is MemberInfo member)
            {
                string owner = member.DeclaringType != null
                    ? member.DeclaringType.FullName + "::"
                    : "";

                return owner + member;
            }

            return operand.ToString();
        }

        private static string FormatLabel(
            Label label,
            Dictionary<Label, int> targets)
        {
            if (targets.TryGetValue(label, out int index))
                return "IL_" + index.ToString("D4");

            return "<unknown label>";
        }
    }
}