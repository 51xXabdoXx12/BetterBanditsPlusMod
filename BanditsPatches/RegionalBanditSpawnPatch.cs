using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TaleWorlds.CampaignSystem;

namespace BetterBandits
{
    [HarmonyPatch]
    public static class RegionalBanditSpawnPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            Type type = AccessTools.TypeByName(
                "TaleWorlds.CampaignSystem.CampaignBehaviors." +
                "BanditSpawnCampaignBehavior");

            if (type == null)
            {
                BanditLog.Log(
                    "[RegionalSecurity] spawn behavior type not found.");

                return new MethodBase[0];
            }

            BindingFlags flags =
                BindingFlags.Instance |
                BindingFlags.Public |
                BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly;

            return type.GetMethods(flags)
                .Where(m =>
                {
                    if (m.ReturnType != typeof(void))
                        return false;

                    ParameterInfo[] p = m.GetParameters();

                    if (m.Name == "SpawnBanditParty")
                    {
                        return p.Length == 1 &&
                               p[0].ParameterType == typeof(Clan);
                    }

                    if (m.Name == "SpawnLooterParty")
                    {
                        return p.Length == 2 &&
                               p[0].ParameterType == typeof(Clan) &&
                               p[1].ParameterType == typeof(bool);
                    }

                    return false;
                })
                .Cast<MethodBase>()
                .ToArray();
        }

        private static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions,
            ILGenerator generator,
            MethodBase original)
        {
            var codes = instructions.ToList();

            try
            {
                MethodBody body = original.GetMethodBody();

                if (body == null ||
                    body.LocalVariables.Count <= 1 ||
                    body.LocalVariables[1].LocalType != typeof(CampaignVec2))
                {
                    BanditLog.Log(
                        "[RegionalSecurity] patch skipped; unexpected locals: " +
                        original.Name);

                    return codes;
                }

                var matches = new List<int>();

                for (int i = 0; i < codes.Count - 2; i++)
                {
                    MethodInfo called = codes[i].operand as MethodInfo;

                    if (called == null ||
                        called.Name != "GetSpawnPositionAroundSettlement" ||
                        called.ReturnType != typeof(CampaignVec2))
                    {
                        continue;
                    }

                    if (codes[i].opcode != OpCodes.Call &&
                        codes[i].opcode != OpCodes.Callvirt)
                    {
                        continue;
                    }

                    if (codes[i + 1].opcode != OpCodes.Stloc_1)
                        continue;

                    matches.Add(i);
                }

                if (matches.Count != 1)
                {
                    BanditLog.Log(
                        "[RegionalSecurity] patch skipped; position pattern " +
                        "matches=" + matches.Count +
                        " method=" + original.Name);

                    return codes;
                }

                int insertAt = matches[0] + 2;

                // Refuse to patch an unexpected branch/exception boundary.
                if (codes[insertAt].labels.Count != 0 ||
                    codes[insertAt].blocks.Count != 0)
                {
                    BanditLog.Log(
                        "[RegionalSecurity] patch skipped; unexpected " +
                        "branch or exception boundary: " + original.Name);

                    return codes;
                }

                MethodInfo shouldBlock = AccessTools.Method(
                    typeof(RegionalBanditSpawnPatch),
                    nameof(ShouldBlockSpawn));

                if (shouldBlock == null)
                {
                    BanditLog.Log(
                        "[RegionalSecurity] patch skipped; helper not found.");

                    return codes;
                }

                Label continueOriginal = generator.DefineLabel();
                codes[insertAt].labels.Add(continueOriginal);

                codes.InsertRange(
                    insertAt,
                    new[]
                    {
                        // Local 1 is the actual spawn position in your log.
                        new CodeInstruction(OpCodes.Ldloc_1),

                        new CodeInstruction(
                            OpCodes.Call,
                            shouldBlock),

                        // False: continue vanilla code.
                        new CodeInstruction(
                            OpCodes.Brfalse,
                            continueOriginal),

                        // True: exit before creating the party.
                        new CodeInstruction(OpCodes.Ret)
                    });

                BanditLog.Log(
                    "[RegionalSecurity] spawn patch applied: " +
                    original.Name);

                return codes;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[RegionalSecurity] transpiler failed for " +
                    original.Name + ": " + ex);

                // This method has only modified the instruction list after
                // validation; an exception during insertion is not expected.
                // Test on a separate save and inspect the startup log.
                return codes;
            }
        }

        public static bool ShouldBlockSpawn(CampaignVec2 position)
        {
            try
            {
                Campaign campaign = Campaign.Current;

                if (campaign == null)
                    return false;

                RegionalBanditSecurityBehavior behavior =
                    campaign.GetCampaignBehavior<
                        RegionalBanditSecurityBehavior>();

                if (behavior == null)
                    return false;

                bool blocked = behavior.IsSpawnBlockedAt(position);

                if (blocked)
                {
                    BanditLog.Log(
                        "[RegionalSecurity] vanilla spawn blocked by cooldown.");
                }

                return blocked;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[RegionalSecurity] spawn helper failed: " + ex);

                return false;
            }
        }
    }
}