using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TaleWorlds.CampaignSystem;

namespace BetterBandits
{
    internal static class PrisonerApiDiagnostics
    {
        private static bool _dumped;

        public static void Dump()
        {
            var settings = BetterBanditsSettings.Instance;

            // لا تكتب شيئاً إلا عند تفعيل Debug Logging.
            if (_dumped || settings == null || !settings.DebugLog)
                return;

            _dumped = true;

            try
            {
                Log("========== PRISONER API DIAGNOSTICS BEGIN ==========");

                Log("Campaign assembly: " +
                    typeof(Hero).Assembly.FullName);

                DumpEvent("HeroPrisonerTaken");
                DumpEvent("HeroPrisonerReleased");
                DumpEvent("PrisonersChangeInSettlement");

                DumpMethods(
                    "TaleWorlds.CampaignSystem.Actions.EndCaptivityAction",
                    new[]
                    {
                        "ApplyInternal",
                        "ApplyByEscape",
                        "ApplyByDeath",
                        "ApplyByReleasedByChoice"
                    });

                DumpMethods(
                    "TaleWorlds.CampaignSystem.Actions.TransferPrisonerAction",
                    new[]
                    {
                        "Apply",
                        "ApplyInternal"
                    });

                DumpMethods(
                    "TaleWorlds.CampaignSystem.Actions.TakePrisonerAction",
                    new[]
                    {
                        "Apply",
                        "ApplyInternal"
                    });

                DumpMethods(
                    "TaleWorlds.CampaignSystem.Actions.AddHeroToPartyAction",
                    new[]
                    {
                        "Apply",
                        "ApplyInternal"
                    });

                DumpMethods(
                    "TaleWorlds.CampaignSystem.Party.MobileParty",
                    new[]
                    {
                        "ChangePartyLeader"
                    });

                DumpProperties(
                    "TaleWorlds.CampaignSystem.Party.PartyBase",
                    new[]
                    {
                        "IsMobile",
                        "IsSettlement",
                        "MobileParty",
                        "Settlement",
                        "Owner",
                        "MapFaction",
                        "PrisonRoster"
                    });

                DumpProperties(
                    "TaleWorlds.CampaignSystem.Party.MobileParty",
                    new[]
                    {
                        "ActualClan",
                        "LeaderHero",
                        "PartyComponent",
                        "IsActive",
                        "IsBandit",
                        "MapEvent",
                        "CurrentSettlement"
                    });

                DumpProperties(
                    "TaleWorlds.CampaignSystem.Settlements.Settlement",
                    new[]
                    {
                        "OwnerClan",
                        "Party",
                        "IsTown",
                        "IsCastle"
                    });
                DumpSpawnMethods();
                Log("========== PRISONER API DIAGNOSTICS END ==========");
            }
            catch (Exception ex)
            {
                Log("Diagnostics failed: " + ex);
                Log("========== PRISONER API DIAGNOSTICS END ==========");
            }
        }
        private static void DumpSpawnMethods()
        {
            Log("========== BANDIT SPAWN DIAGNOSTICS BEGIN ==========");

            try
            {
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type[] types;

                    try
                    {
                        types = assembly.GetTypes();
                    }
                    catch (ReflectionTypeLoadException ex)
                    {
                        types = ex.Types;
                    }
                    catch
                    {
                        continue;
                    }

                    if (types == null)
                        continue;

                    foreach (Type type in types)
                    {
                        if (type == null)
                            continue;

                        if (type.Name != "BanditSpawnCampaignBehavior" &&
                            type.Name != "PiratesCampaignBehavior")
                        {
                            continue;
                        }

                        Log("SPAWN TYPE: " + type.FullName +
                            " | Assembly: " + assembly.GetName().Name);

                        var flags =
                            BindingFlags.Public |
                            BindingFlags.NonPublic |
                            BindingFlags.Static |
                            BindingFlags.Instance |
                            BindingFlags.DeclaredOnly;

                        foreach (MethodInfo method in type.GetMethods(flags))
                        {
                            string name = method.Name;

                            if (name.IndexOf(
                                    "Spawn",
                                    StringComparison.OrdinalIgnoreCase) < 0 &&
                                name.IndexOf(
                                    "SelectBanditHideout",
                                    StringComparison.OrdinalIgnoreCase) < 0 &&
                                name.IndexOf(
                                    "SelectARandomSettlementForLooterParty",
                                    StringComparison.OrdinalIgnoreCase) < 0)
                            {
                                continue;
                            }

                            DumpMethod(method);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log("Spawn diagnostics failed: " + ex);
            }

            Log("========== BANDIT SPAWN DIAGNOSTICS END ==========");
        }
        private static void Log(string text)
        {
            BanditLog.Log("[PrisonerApi] " + text);
        }

        private static Type FindType(string fullName)
        {
            try
            {
                return AccessTools.TypeByName(fullName);
            }
            catch (Exception ex)
            {
                Log("Type lookup failed: " + fullName + " | " + ex);
                return null;
            }
        }

        private static void DumpEvent(string eventName)
        {
            try
            {
                var property = typeof(CampaignEvents).GetProperty(
                    eventName,
                    BindingFlags.Public |
                    BindingFlags.NonPublic |
                    BindingFlags.Static);

                if (property == null)
                {
                    Log("EVENT NOT FOUND: " + eventName);
                    return;
                }

                Type eventType = property.PropertyType;

                Log("EVENT: " + eventName +
                    " | Type: " + eventType);

                foreach (MethodInfo method in eventType.GetMethods())
                {
                    if (method.Name == "AddNonSerializedListener")
                        Log("  Listener: " + method);
                }

                foreach (Type argument in eventType.GetGenericArguments())
                {
                    Log("  Generic argument: " + argument);

                    if (argument.IsEnum)
                    {
                        foreach (string name in Enum.GetNames(argument))
                        {
                            object value = Enum.Parse(argument, name);
                            Log("    Enum: " + name + " = " + value);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log("Event dump failed: " + eventName + " | " + ex);
            }
        }

        private static void DumpMethods(
            string typeName,
            string[] wantedNames)
        {
            Type type = FindType(typeName);

            if (type == null)
            {
                Log("TYPE NOT FOUND: " + typeName);
                return;
            }

            Log("TYPE: " + type.FullName);

            var flags =
                BindingFlags.Public |
                BindingFlags.NonPublic |
                BindingFlags.Static |
                BindingFlags.Instance |
                BindingFlags.DeclaredOnly;

            MethodInfo[] methods = type.GetMethods(flags);

            foreach (string wantedName in wantedNames)
            {
                bool found = false;

                foreach (MethodInfo method in methods)
                {
                    if (method.Name != wantedName)
                        continue;

                    found = true;
                    DumpMethod(method);
                }

                if (!found)
                    Log("METHOD NOT FOUND: " + wantedName);
            }
        }

        private static void DumpMethod(MethodInfo method)
        {
            Log("--- METHOD BEGIN: " +
                method.DeclaringType.FullName +
                " :: " + method + " ---");

            try
            {
                if (method.GetMethodBody() == null)
                {
                    Log("No managed method body.");
                    return;
                }

                var instructions =
                    PatchProcessor.GetOriginalInstructions(method);

                var labels = new Dictionary<Label, int>();

                for (int i = 0; i < instructions.Count; i++)
                {
                    foreach (Label label in instructions[i].labels)
                        labels[label] = i;
                }

                for (int i = 0; i < instructions.Count; i++)
                {
                    var instruction = instructions[i];

                    Log(
                        "IL_" + i.ToString("D4") + ": " +
                        instruction.opcode + " " +
                        FormatOperand(instruction.operand, labels));
                }
            }
            catch (Exception ex)
            {
                Log("Could not read method: " + ex);
            }
            finally
            {
                Log("--- METHOD END ---");
            }
        }

        private static string FormatOperand(
            object operand,
            Dictionary<Label, int> labels)
        {
            if (operand == null)
                return "";

            if (operand is Label label)
                return FormatLabel(label, labels);

            if (operand is Label[] labelArray)
            {
                var parts = new List<string>();

                foreach (Label item in labelArray)
                    parts.Add(FormatLabel(item, labels));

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
            Dictionary<Label, int> labels)
        {
            int index;

            return labels.TryGetValue(label, out index)
                ? "IL_" + index.ToString("D4")
                : "<unknown label>";
        }

        private static void DumpProperties(
            string typeName,
            string[] wantedNames)
        {
            Type type = FindType(typeName);

            if (type == null)
            {
                Log("TYPE NOT FOUND: " + typeName);
                return;
            }

            var flags =
                BindingFlags.Public |
                BindingFlags.NonPublic |
                BindingFlags.Static |
                BindingFlags.Instance;

            foreach (string name in wantedNames)
            {
                try
                {
                    PropertyInfo property =
                        type.GetProperty(name, flags);

                    Log(property != null
                        ? "PROPERTY: " + typeName + " :: " + property
                        : "PROPERTY NOT FOUND: " + typeName + " :: " + name);
                }
                catch (Exception ex)
                {
                    Log("Property lookup failed: " +
                        typeName + " :: " + name + " | " + ex);
                }
            }
        }
    }
}