using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.Data;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ScreenSystem;
using TaleWorlds.InputSystem;
namespace BetterBandits
{
    public class BanditReleaseVM : ViewModel
    {
        private static readonly string[] CrimeLines =
        {
        "He has put down his blade and his banner.",
        "He says the road taught him nothing he wants to keep.",
        "He swears this time he will work honest coin.",
        "Someone told him that a tankard pays better than a bow."
    };

        private readonly Action _close;

        public BanditReleaseVM(Hero hero, string townName, int number, Action close)
        {
            _close = close;

            Character = new CharacterViewModel(CharacterViewModel.StanceTypes.None);
            Character.FillFrom(hero.CharacterObject);

            TitleText = BBText.S("bb_rel_title", "A NEW LIFE");
            NameText = hero.Name.ToString();
            SubText = BBText.S("bb_rel_sub", "Inspired by your courage and skill, he has decided to change his ways.");
            int crimeIdx = MBRandom.RandomInt(1, 5);   // 1..4
            CrimeText = BBText.S("bb_rel_crime_" + crimeIdx, CrimeLines[crimeIdx - 1]);
            HintText = BBText.S("bb_rel_hint", "He now sits in the tavern of {TOWN}, waiting for someone to serve.", ("TOWN", townName));
            SignTop = BBText.S("bb_rel_sign", "TAVERN OF {TOWN}", ("TOWN", townName.ToUpper()));
            ButtonText = BBText.S("bb_rel_button", "Good luck");
        }

        [DataSourceProperty] public CharacterViewModel Character { get; }
        [DataSourceProperty] public string TitleText { get; }
        [DataSourceProperty] public string NameText { get; }
        [DataSourceProperty] public string SubText { get; }
        [DataSourceProperty] public string CrimeText { get; }
        [DataSourceProperty] public string HintText { get; }
        [DataSourceProperty] public string SignTop { get; }
        [DataSourceProperty] public string ButtonText { get; }

        public void ExecuteClose()
        {
            BanditLog.Log("[Popup] Good luck clicked");
            _close();
        }
    }

    public static class BanditReleasePopup
    {
        private class Req
        {
            public Hero Hero;
            public string Town;
            public int Number;
        }
        // Compatibility wrappers for older callers.
        public static void Show(Hero hero, Settlement town) => Enqueue(hero, town);

        // Returns true while a popup is open, so the caller can skip other UI handling.
        public static bool Tick(float dt)
        {
            TryShowPending();
            return _open;
        }
        private static readonly Queue<Req> _queue = new Queue<Req>();
        private static GauntletLayer _layer;
        private static GauntletMovieIdentifier _movie;
        private static BanditReleaseVM _vm;
        private static bool _open;

        public static void Reset()
        {
            _queue.Clear();
            _layer = null;
            _movie = default;
            _vm = null;
            if (_open)
            {
                _open = false;
                PopupPause.Pop();
            }
        }

        public static void Enqueue(Hero hero, Settlement town)
        {
            if (hero == null || town == null) return;
            if (!BanditNotifier.PopupsEnabled)
            {
                BanditNotifier.Message(BBText.S("bb_msg_captured", "{NAME} was captured and is now in your prisoners.", ("NAME", hero.Name.ToString())), BanditNotifier.ReleaseColor);
                return;
            }
            _queue.Enqueue(new Req
            {
                Hero = hero,
                Town = town.Name.ToString(),
                Number = MBRandom.RandomInt(100, 9999)
            });
            TryShowPending();
        }

        // Called on enqueue, hourly, and after closing a popup.
        public static void TryShowPending()
        {
            if (_open || _queue.Count == 0) return;
            if (Campaign.Current == null || Mission.Current != null) return;

            var top = ScreenManager.TopScreen;
            if (top == null || top.GetType().Name != "MapScreen") return;
            if (!PopupQueue.TryBegin()) return;   // نافذة ثانية مفتوحة، ننتظر

            var r = _queue.Dequeue();

            try
            {
                _vm = new BanditReleaseVM(r.Hero, r.Town, r.Number, Close);
                _layer = new GauntletLayer("BanditReleasePopup", 9000, false);
                _movie = _layer.LoadMovie("BanditReleasePopup", _vm);

                PopupPause.RegisterInput(_layer);
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                top.AddLayer(_layer);
                _layer.IsFocusLayer = true;
                ScreenManager.TrySetFocus(_layer);

                _open = true;
                PopupPause.Push();
            }
            catch (Exception e)
            {
                BanditLog.Log("[Popup] show failed: " + e.GetType().Name + ": " + e.Message);
                _layer = null;
                _movie = default;
                _vm = null;
                _open = false;
                PopupQueue.Done();
            }
        }

        private static void Close()
        {
            if (!_open) return;
            _open = false;

            try
            {
                if (_layer != null)
                {
                    try { _layer.InputRestrictions.ResetInputRestrictions(); } catch { }
                    _layer.IsFocusLayer = false;
                    ScreenManager.TopScreen?.RemoveLayer(_layer);
                    try { _layer.ReleaseMovie(_movie); } catch { }
                }
                PopupPause.Pop();
                _vm?.OnFinalize();
            }
            catch (Exception e)
            {
                BanditLog.Log("[Popup] close failed: " + e.Message);
            }
            finally
            {
                _layer = null;
                _movie = default;
                _vm = null;
            }
            PopupQueue.Done();
            TryShowPending();
        }
    }
}