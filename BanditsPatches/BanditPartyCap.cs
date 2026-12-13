using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace BetterBandits
{
    // Spawn: random size in [BanditCapMin, BanditCapMax].
    // Afterwards: if a bandit party grows above BanditCapMax it is trimmed back to it.
    public static class BanditPartyCap
    {
        private static readonly ConditionalWeakTable<MobileParty, object> _done
            = new ConditionalWeakTable<MobileParty, object>();
        private static readonly HashSet<MobileParty> _pending = new HashSet<MobileParty>();

        public static void Reset() { _pending.Clear(); }

        public static bool TryGetRange(MobileParty party, out int min, out int max)
        {
            min = 0; max = 0;
            var s = BetterBanditsSettings.Instance;
            if (party == null || s == null || !s.ModEnabled || !s.EnableBanditCap) return false;
            if (!party.IsBandit || party.IsBanditBossParty) return false;

            if (party.MemberRoster == null) return false;

            min = Math.Max(1, Math.Min(s.BanditCapMin, s.BanditCapMax));
            max = Math.Max(1, Math.Max(s.BanditCapMin, s.BanditCapMax));
            return true;
        }

        private static int CountTroops(TroopRoster roster)
        {
            return roster.TotalManCount - roster.TotalHeroes;
        }

        // يستدعيه Harmony بعد تهيئة الطرف
        public static void OnPartyInitialized(MobileParty party)
        {
            int min, max;
            if (!TryGetRange(party, out min, out max)) return;
            if (!CanModifyPartyRoster(party))
            {
                // نحاول مجدداً في الفحص الساعي عندما تصبح الفرقة آمنة للتعديل.
                _pending.Add(party);
                return;
            }
            object dummy;
            if (_done.TryGetValue(party, out dummy)) return;

            // القائمة لسه فاضية؟ ننتظر أول فحص ساعي
            if (CountTroops(party.MemberRoster) <= 0) { _pending.Add(party); return; }

            ResizeToRange(party, min, max);
        }

        // يستدعيه HourlyTickParty لكل طرف قطاع طرق
        public static void OnHourly(MobileParty party)
        {
            int min, max;
            if (!TryGetRange(party, out min, out max)) return;
            if (!CanModifyPartyRoster(party))
                return;
            if (_pending.Contains(party))
            {
                if (CountTroops(party.MemberRoster) <= 0) return;
                _pending.Remove(party);
                ResizeToRange(party, min, max);
                return;
            }

            EnforceCap(party);
        }

        private static void ResizeToRange(MobileParty party, int min, int max)
        {
            try
            {
                object dummy;
                if (!_done.TryGetValue(party, out dummy)) _done.Add(party, new object());

                var roster = party.MemberRoster;
                int troops = CountTroops(roster);
                int target = MBRandom.RandomInt(min, max + 1);   // الحد الأعلى مستثنى، لذلك +1

                if (troops > target) RemoveTroops(roster, troops - target);
                else if (troops < target) AddTroops(party, target - troops);

                BanditLog.Log("[PartySizeCap] Spawn " + party.StringId + ": " + troops
                    + " -> " + CountTroops(roster) + " (target " + target
                    + ", range " + min + "-" + max + ")");
            }
            catch (Exception ex)
            {
                BanditLog.Log("[PartySizeCap] ResizeToRange failed: " + ex.Message);
            }
        }

        public static void EnforceCap(MobileParty party)
        {
            try
            {
                int min, max;
                if (!TryGetRange(party, out min, out max)) return;
                if (!CanModifyPartyRoster(party))
                    return;
                var roster = party.MemberRoster;
                int troops = CountTroops(roster);
                if (troops <= max) return;
                int RandomDelete = MBRandom.RandomInt(min, max);
                RemoveTroops(roster, troops - RandomDelete);

                BanditLog.Log("[PartySizeCap] Trimmed " + party.StringId
                    + ": " + troops + " -> " + CountTroops(roster) + " (max " + max + ")");
            }
            catch (Exception ex)
            {
                BanditLog.Log("[PartySizeCap] EnforceCap failed: " + ex.Message);
            }
        }

        private static int CollectTroops(TroopRoster roster,
            List<CharacterObject> entries, List<int> counts, List<int> wounded)
        {
            int total = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                var c = roster.GetCharacterAtIndex(i);
                if (c == null || c.IsHero) continue;
                int n = roster.GetElementNumber(i);
                if (n <= 0) continue;

                entries.Add(c);
                counts.Add(n);
                wounded.Add(roster.GetElementWoundedNumber(i));
                total += n;
            }
            return total;
        }

        // يحذف عشوائياً حسب عدد كل نوع (الأنواع الكثيرة تتأثر أكثر) ويبدأ بالجرحى
        private static void RemoveTroops(TroopRoster roster, int toRemove)
        {
           
            var entries = new List<CharacterObject>();
            var counts = new List<int>();
            var wounded = new List<int>();
            int total = CollectTroops(roster, entries, counts, wounded);
            if (total <= 0) return;

            toRemove = Math.Min(toRemove, total);
            var remaining = new List<int>(counts);

            for (int k = 0; k < toRemove; k++)
            {
                int roll = MBRandom.RandomInt(0, total);
                int acc = 0;
                for (int j = 0; j < remaining.Count; j++)
                {
                    acc += remaining[j];
                    if (roll < acc) { remaining[j]--; total--; break; }
                }
            }

            for (int j = 0; j < entries.Count; j++)
            {
                int r = counts[j] - remaining[j];
                if (r <= 0) continue;
                int woundedRemoved = Math.Min(r, wounded[j]);
                roster.AddToCounts(entries[j], -r, false, -woundedRemoved);
            }
        }
        private static bool CanModifyPartyRoster(MobileParty party)
        {
            try
            {
                if (party == null || !party.IsActive)
                    return false;

                if (party == MobileParty.MainParty)
                    return false;

                // لا نعدل القوات أثناء المعركة أو أثناء الانضمام إليها.
                if (party.MapEvent != null || party.MapEventSide != null)
                    return false;

                // لا نعدل فرق المهام أو الجيوش.
                if (party.IsCurrentlyUsedByAQuest || party.Army != null)
                    return false;

                // لا نعدل فرقة مطلوبة حالياً.
                if (BanditBountyBehavior.IsWantedParty(party))
                    return false;

                // لا نعدل فرق عشيرة اللاعب.
                Clan playerClan = Clan.PlayerClan;

                if (playerClan != null)
                {
                    if (party.ActualClan == playerClan)
                        return false;

                    if (party.LeaderHero != null &&
                        party.LeaderHero.Clan == playerClan)
                    {
                        return false;
                    }

                    if (party.Party != null &&
                        party.Party.Owner != null &&
                        party.Party.Owner.Clan == playerClan)
                    {
                        return false;
                    }
                }

                // حماية أتباع Fourberie.
                // إذا تعذر التأكد من التوافق، لا نعدل الفرقة.
                if (!BanditPartyCapBehavior.CanRemoveWithFourberie(party))
                    return false;

                return true;
            }
            catch (Exception ex)
            {
                BanditLog.Log(
                    "[PartySizeCap] Safety check failed: " + ex);

                return false;
            }
        }
        // يضيف جنوداً بنفس تركيبة الطرف الحالية
        private static void AddTroops(MobileParty party, int toAdd)
        {
            var roster = party.MemberRoster;
            var entries = new List<CharacterObject>();
            var counts = new List<int>();
            var wounded = new List<int>();
            int total = CollectTroops(roster, entries, counts, wounded);

            if (total <= 0)
            {
                var basic = party.ActualClan?.BasicTroop;
                if (basic != null) roster.AddToCounts(basic, toAdd);
                return;
            }

            var add = new int[entries.Count];
            for (int k = 0; k < toAdd; k++)
            {
                int roll = MBRandom.RandomInt(0, total);
                int acc = 0;
                for (int j = 0; j < counts.Count; j++)
                {
                    acc += counts[j];
                    if (roll < acc) { add[j]++; break; }
                }
            }

            for (int j = 0; j < entries.Count; j++)
                if (add[j] > 0) roster.AddToCounts(entries[j], add[j]);
        }
    }
}