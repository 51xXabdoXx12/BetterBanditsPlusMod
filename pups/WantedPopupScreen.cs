// WantedPopupScreen.cs — identical layer/focus/scrim handling to PlunderPopupScreen,
// just a different Gauntlet movie/prefab ("WantedPopup" instead of "PlunderPopup").
using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace BetterBandits
{
    public static class WantedPopupScreen
    {
        private static GauntletLayer _layer;
        private static GauntletMovieIdentifier _movie;   // نحتاجه لتحرير الـ movie عند الإغلاق
        private static bool _movieLoaded;
        private static WantedPopupVM _vm;
        private static ScreenBase _host;
        private static bool _open;
        private static float _openAge;
        private static bool _loggedTick;

        public static void Show(string title, string flavor, string locationText, Hero hero = null)
        {
            PopupQueue.Request(() => ShowNow(title, flavor, locationText, hero));
        }

        private static void ShowNow(string title, string flavor, string locationText, Hero hero)
        {
            try
            {
                if (!BanditNotifier.PopupsEnabled)
                {
                    BanditNotifier.Message(title + ": " + flavor + "  " + locationText,
                        BanditNotifier.WantedColor);
                    PopupQueue.Done();
                    return;
                }

                var screen = ScreenManager.TopScreen;
                if (screen == null) { PopupQueue.Done(); return; }

                _vm = new WantedPopupVM(title, flavor, locationText, hero, CloseNow);
                _layer = new GauntletLayer("WantedPopup", 9000, false);
                _movie = _layer.LoadMovie("WantedPopup", _vm);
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
                BanditLog.Log("[Wanted] popup Show failed: " + ex);
                CloseNow();
            }
        }

        // Returns true if it closed the popup this frame
        public static bool Tick(float dt)
        {
            if (!_open || _layer == null || _vm == null) return false;

            if (!_loggedTick) { _loggedTick = true; BanditLog.Log("[Wanted] Tick running"); }

            _openAge += dt;
            if (_openAge < 0.35f) return false;

            if (PopupPause.IsClosePressed(_layer))
            {
                BanditLog.Log("[Wanted] close key detected");
                _vm.ExecuteClaim();
                return true;
            }
            return false;
        }

        private static void CloseNow()
        {
            _loggedTick = false;
            if (_open) PopupPause.Pop();
            try
            {
                if (_layer != null)
                {
                    try { _layer.InputRestrictions.ResetInputRestrictions(); } catch { }
                    _layer.IsFocusLayer = false;
                    if (_movieLoaded) _layer.ReleaseMovie(_movie);   // بدونها يتسرب الـ movie مع كل نافذة
                    var screen = _host ?? ScreenManager.TopScreen;
                    if (screen != null) screen.RemoveLayer(_layer);
                }
                if (_vm != null) _vm.OnFinalize();                   // يحرر مشهد الشخصية ثلاثي الأبعاد
            }
            catch (Exception ex)
            {
                BanditLog.Log("[Wanted] popup close failed: " + ex.Message);
            }
            _layer = null;
            _movie = default(GauntletMovieIdentifier);
            _movieLoaded = false;
            _vm = null;
            _host = null;
            _open = false;
            PopupQueue.Done();
        }
    }
}



namespace BetterBandits
{
    public class WantedPopupVM : ViewModel
    {
        private readonly Action _onClose;
        private string _title;
        private string _flavor;
        private string _locationText;
        private CharacterViewModel _character;
        private bool _hasCharacter;

        public WantedPopupVM(string title, string flavor, string locationText, Hero hero, Action onClose)
        {
            _onClose = onClose;
            _title = title;
            _flavor = flavor;
            _locationText = locationText;
            SignTop = BBText.S("bb_wanted_sign", "MOST WANTED");
            SignNumber = BBText.S("bb_sign_number", "No. {NUM}", ("NUM", MBRandom.RandomInt(100, 9999).ToString()));
            ButtonText = BBText.S("bb_wanted_button", "Understood");

            if (hero != null && hero.CharacterObject != null)
            {
                _character = new CharacterViewModel(CharacterViewModel.StanceTypes.None);
                _character.FillFrom(hero.CharacterObject);
                _hasCharacter = true;
            }
        }

        [DataSourceProperty]
        public CharacterViewModel Character
        {
            get { return _character; }
        }

        [DataSourceProperty]
        public bool HasCharacter
        {
            get { return _hasCharacter; }
        }

        [DataSourceProperty] public string SignTop { get; }
        [DataSourceProperty] public string SignNumber { get; }
        [DataSourceProperty] public string ButtonText { get; }

        [DataSourceProperty]
        public string Title
        {
            get { return _title; }
            set { if (value != _title) { _title = value; OnPropertyChangedWithValue(value, "Title"); } }
        }

        [DataSourceProperty]
        public string Flavor
        {
            get { return _flavor; }
            set { if (value != _flavor) { _flavor = value; OnPropertyChangedWithValue(value, "Flavor"); } }
        }

        [DataSourceProperty]
        public string LocationText
        {
            get { return _locationText; }
            set { if (value != _locationText) { _locationText = value; OnPropertyChangedWithValue(value, "LocationText"); } }
        }

        // يُربط بزر الإغلاق، ويستدعيه WantedPopupScreen.Tick أيضاً
        public void ExecuteClaim()
        {
            if (_onClose != null) _onClose();
        }

        // يحرر شخصية الـ 3D (CharacterViewModel) عند إغلاق النافذة
        public override void OnFinalize()
        {
            base.OnFinalize();
            if (_character != null) _character.OnFinalize();
        }
    }
}