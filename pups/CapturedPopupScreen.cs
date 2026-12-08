using System;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace BetterBandits
{
    public static class CapturedPopupScreen
    {
        private static GauntletLayer _layer;
        private static GauntletMovieIdentifier _movie;
        private static bool _movieLoaded;
        private static CapturedPopupVM _vm;
        private static TaleWorlds.ScreenSystem.ScreenBase _host;
        private static bool _open;
        private static float _openAge;

        public static void Show(string title, string flavor, string reliefText)
        {
            PopupQueue.Request(() => ShowNow(title, flavor, reliefText));
        }

        private static void ShowNow(string title, string flavor, string reliefText)
        {
            try
            {
                if (!BanditNotifier.PopupsEnabled)
                {
                    BanditNotifier.Message(title + ": " + flavor, BanditNotifier.CapturedColor);
                    if (!string.IsNullOrEmpty(reliefText))
                        BanditNotifier.Message(reliefText, BanditNotifier.CapturedColor);
                    PopupQueue.Done();
                    return;
                }

                var screen = ScreenManager.TopScreen;
                if (screen == null) { PopupQueue.Done(); return; }

                _vm = new CapturedPopupVM(title, flavor, reliefText, CloseNow);
                _layer = new GauntletLayer("CapturedPopup", 9000, false);
                _movie = _layer.LoadMovie("CapturedPopup", _vm);
                _movieLoaded = true;
                PopupPause.RegisterInput(_layer);
                _layer.InputRestrictions.SetInputRestrictions();

                screen.AddLayer(_layer);
                _host = screen;
                _layer.IsFocusLayer = true;
                ScreenManager.TrySetFocus(_layer);
                _open = true;
                _openAge = 0f;
                PopupPause.Push();
            }
            catch (Exception ex)
            {
                BanditLog.Log("[Captured] popup Show failed: " + ex);
                CloseNow();
            }
        }

        // استدعِها من نفس المكان الذي تستدعي منه WantedPopupScreen.Tick
        public static bool Tick(float dt)
        {
            if (!_open || _layer == null || _vm == null) return false;
            _openAge += dt;
            if (_openAge < 0.35f) return false;
            if (PopupPause.IsClosePressed(_layer)) { _vm.ExecuteClose(); return true; }
            return false;
        }

        private static void CloseNow()
        {
            if (_open) PopupPause.Pop();
            try
            {
                if (_layer != null)
                {
                    try { _layer.InputRestrictions.ResetInputRestrictions(); } catch { }
                    _layer.IsFocusLayer = false;
                    if (_movieLoaded) _layer.ReleaseMovie(_movie);
                    var screen = _host ?? ScreenManager.TopScreen;
                    if (screen != null) screen.RemoveLayer(_layer);
                }
                if (_vm != null) _vm.OnFinalize();
            }
            catch (Exception ex) { BanditLog.Log("[Captured] popup close failed: " + ex.Message); }
            _layer = null;
            _movie = default(GauntletMovieIdentifier);
            _movieLoaded = false;
            _vm = null;
            _host = null;
            _open = false;
            PopupQueue.Done();
        }
    }

    public class CapturedPopupVM : ViewModel
    {
        private readonly Action _onClose;

        public CapturedPopupVM(string title, string flavor, string reliefText, Action onClose)
        {
            _onClose = onClose;
            Title = title;
            Flavor = flavor;
            ReliefText = reliefText ?? "";
            HasRelief = !string.IsNullOrEmpty(reliefText);
            ButtonText = BBText.S("bb_captured_button", "Understood");
        }

        [DataSourceProperty] public string Title { get; }
        [DataSourceProperty] public string Flavor { get; }
        [DataSourceProperty] public string ReliefText { get; }
        [DataSourceProperty] public bool HasRelief { get; }
        [DataSourceProperty] public string ButtonText { get; }

        public void ExecuteClose() { if (_onClose != null) _onClose(); }
    }
}
