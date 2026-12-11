using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;

namespace BetterBandits
{
    internal static class PartyScreenMethodDump
    {
        private static bool _written;
        private static float _elapsed;

        public static void Tick(float dt)
        {
            if (_written)
                return;

            // البحث كل ثانيتين بدلاً من كل إطار.
            _elapsed += dt;

            if (_elapsed < 2f)
                return;

            _elapsed = 0f;

            try
            {
                Type partyScreenType = FindLoadedType("GauntletPartyScreen");
                Type partyLogicType = FindLoadedType("PartyScreenLogic");

                // افتح شاشة الفرقة مرة حتى تُحمّل واجهتها.
                if (partyScreenType == null || partyLogicType == null)
                    return;

                var output = new StringBuilder();

                output.AppendLine("Better Bandits - Party Screen Method Dump");
                output.AppendLine("Generated: " + DateTime.Now);
                output.AppendLine();

                DumpMethods(output, partyScreenType, "OnResume");

                DumpMethods(output, partyLogicType, "DoneLogic");
                DumpMethods(output, partyLogicType, "Reset");
                DumpMethods(output, partyLogicType, "ResetLogic");

                Type partyVmType = FindLoadedType("PartyVM");

                if (partyVmType != null)
                {
                    DumpMethods(output, partyVmType, "InitializeTroopLists");
                    DumpMethods(output, partyVmType, "InitializePartyList");
                    DumpMethods(output, partyVmType, "RefreshPartyInformation");
                    DumpMethods(output, partyVmType, "AfterReset");
                    DumpMethods(
                        output,
                        partyVmType,
                        "EnsureLogicRostersAreInSyncWithVMLists");
                    DumpMethods(output, partyVmType, "ExecuteCancelInternal");
                    DumpMethods(output, partyVmType, "ExecuteTalk");
                }
                else
                {
                    output.AppendLine("PartyVM type was not found.");
                }

                Type partyDataType = FindLoadedType("PartyScreenData");

                if (partyDataType != null)
                {
                    DumpMethods(output, partyDataType, "CopyFromScreenData");
                    DumpMethods(output, partyDataType, "ResetUsing");
                }
                else
                {
                    output.AppendLine("PartyScreenData type was not found.");
                }
                DumpMethods(output, partyLogicType, "DoneLogic");
                DumpMethods(output, partyLogicType, "Reset");


                if (partyVmType != null)
                {
                    DumpMethods(output, partyVmType, "RemoveConversationCharacter");
                    DumpMethods(output, partyVmType, "InitializeTroopLists");
                    DumpMethods(output, partyVmType, "RefreshPartyInformation");
                    DumpMethods(output, partyVmType, "AfterReset");
                    DumpMethods(output, partyVmType, "OnRefresh");

                }
                else
                {
                    output.AppendLine("PartyVM type was not found.");
                }

                string directory = Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.MyDocuments),
                    "BetterBanditsDiagnostics");

                Directory.CreateDirectory(directory);

                string path = Path.Combine(
                    directory,
                    "party_screen_methods.txt");

                File.WriteAllText(path, output.ToString(), Encoding.UTF8);

                _written = true;

                BanditLog.Log(
                    "[PartyScreenDump] Written to: " + path);
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[PartyScreenDump] Failed: " + ex);
            }
        }

        private static Type FindLoadedType(string typeName)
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

                Type match = types.FirstOrDefault(
                    t => t != null && t.Name == typeName);

                if (match != null)
                    return match;
            }

            return null;
        }

        private static void DumpMethods(
            StringBuilder output,
            Type type,
            string methodName)
        {
            output.AppendLine("========================================");
            output.AppendLine("TYPE: " + type.FullName);
            output.AppendLine("ASSEMBLY: " + type.Assembly.FullName);
            output.AppendLine("LOOKING FOR: " + methodName);
            output.AppendLine("========================================");

            const BindingFlags flags =
                BindingFlags.Public |
                BindingFlags.NonPublic |
                BindingFlags.Instance |
                BindingFlags.Static |
                BindingFlags.DeclaredOnly;

            MethodInfo[] allMethods = type.GetMethods(flags);

            MethodInfo[] matches = allMethods
                .Where(m =>
                    m.Name == methodName ||
                    m.Name.EndsWith("." + methodName))
                .ToArray();

            if (matches.Length == 0)
            {
                output.AppendLine("METHOD NOT FOUND.");
                output.AppendLine("Methods declared by this type:");

                foreach (MethodInfo method in allMethods)
                    output.AppendLine("  " + method);

                output.AppendLine();
                return;
            }

            foreach (MethodInfo method in matches)
            {
                output.AppendLine();
                output.AppendLine("METHOD: " + method);
                output.AppendLine();

                try
                {
                    var instructions =
                        PatchProcessor.GetOriginalInstructions(method);

                    for (int i = 0; i < instructions.Count; i++)
                    {
                        var instruction = instructions[i];

                        foreach (Label label in instruction.labels)
                        {
                            output.AppendLine(
                                "LABEL_" + label.GetHashCode() + ":");
                        }

                        foreach (var block in instruction.blocks)
                        {
                            output.AppendLine(
                                "  EXCEPTION BLOCK: " + block);
                        }

                        output.AppendLine(
                            i.ToString("D4") + "  " +
                            instruction.opcode + "  " +
                            FormatOperand(instruction.operand));
                    }
                }
                catch (Exception ex)
                {
                    output.AppendLine("Could not read method IL:");
                    output.AppendLine(ex.ToString());
                }
            }

            output.AppendLine();
        }

        private static string FormatOperand(object operand)
        {
            if (operand == null)
                return "";

            if (operand is Label label)
                return "LABEL_" + label.GetHashCode();

            if (operand is Label[] labels)
            {
                return string.Join(
                    ", ",
                    labels.Select(
                        item => "LABEL_" + item.GetHashCode()));
            }

            return operand.ToString();
        }
    }
}