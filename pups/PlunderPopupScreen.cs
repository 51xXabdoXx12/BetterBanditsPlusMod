using System;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;   // top of file
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;
using System;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.ImageIdentifiers;
using TaleWorlds.Library;

namespace BetterBandits
{
    // Shows the custom "Plunder of War" Gauntlet popup as a focus layer on top
    // of whatever screen is active (the campaign map). Modeled on the author's
    // main-mod BanditToastScreen, but a FOCUS layer with input restriction so
    // it's modal. Closes via the Claim button or a click on the dim scrim
    // (both bound to ExecuteClaim -> _onClose -> CloseNow).
    public static class PlunderPopupScreen
    {
        private static GauntletLayer _layer;
        private static PlunderPopupVM _vm;
        private static ScreenBase _host;
        private static bool _open;
        private static bool _loggedTick;
        public static bool IsOpen => _open;
        private static float _openAge;  // next to the other fields

        public static void Show(string title, string flavor, string goldText, string totalText,
            MBBindingList<PlunderSectionVM> sections)
        {
            PopupQueue.Request(() => ShowNow(title, flavor, goldText, totalText, sections));
        }

        private static void ShowNow(string title, string flavor, string goldText, string totalText,
            MBBindingList<PlunderSectionVM> sections)
        {
            try
            {
                if (!BanditNotifier.PopupsEnabled)
                {
                    BanditNotifier.Message(title + ": " + flavor + "  " + goldText + "  |  " + totalText,
                        BanditNotifier.PlunderColor);
                    PopupQueue.Done();
                    return;
                }

                _vm = new PlunderPopupVM(title, flavor, goldText, totalText, sections, CloseNow);
                _layer = new GauntletLayer("PlunderPopup", 9000, false);
                _layer.LoadMovie("PlunderPopup", _vm);
                PopupPause.RegisterInput(_layer);
                _layer.InputRestrictions.SetInputRestrictions();

                var screen = ScreenManager.TopScreen;
                if (screen == null) { _layer = null; _vm = null; PopupQueue.Done(); return; }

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
                Debug.Print("[BetterBandits] PlunderPopup Show fail: " + ex.GetType().Name + ": " + ex.Message);
                CloseNow();
            }
        }
        // Returns true if it closed the popup this frame
        public static bool Tick(float dt)
        {
            if (!_open || _layer == null || _vm == null) return false;

            if (!_loggedTick) { _loggedTick = true; BanditLog.Log("[Plunder] Tick running"); }

            _openAge += dt;
            if (_openAge < 0.35f) return false;

            if (PopupPause.IsClosePressed(_layer))
            {
                BanditLog.Log("[Plunder] close key detected");
                _vm.ExecuteClaim();
                return true;
            }
            return false;
        }
        private static void CloseNow()
        {
            _loggedTick = false;
            if (_open) PopupPause.Pop();   // <-- add
            try
            {
                if (_layer != null)
                {
                    try { _layer.InputRestrictions.ResetInputRestrictions(); } catch { }
                    _layer.IsFocusLayer = false;
                    var screen = _host ?? ScreenManager.TopScreen;
                    if (screen != null) screen.RemoveLayer(_layer);
                }
            }
            catch (Exception ex)
            {
                Debug.Print("[BetterBandits] PlunderPopup Close fail: " + ex.Message);
            }
            _layer = null;
            _vm = null;
            _host = null;
            _open = false;
            PopupQueue.Done();
        }
    }
}

namespace BetterBandits
{
    // ViewModels behind the custom "Plunder of War" Gauntlet popup (GUI/Prefabs/
    // PlunderPopup.xml). One popup -> many sections -> many items, each item
    // carrying an ImageIdentifierVM so the prefab can render the real item icon.

    // A single looted item row: icon + name + a one-line info descriptor.
    public class PlunderItemVM : ViewModel
    {
        private string _name;
        private string _info;
        private ImageIdentifierVM _icon;

        public PlunderItemVM(ItemObject item, string name, string info)
        {
            _name = name;
            _info = info;
            // Item icon — ItemImageIdentifierVM is the concrete subclass of the
            // abstract ImageIdentifierVM, same as the inventory uses for items.
            _icon = item != null ? new ItemImageIdentifierVM(item) : null;
        }

        [DataSourceProperty]
        public string Name
        {
            get { return _name; }
            set { if (value != _name) { _name = value; OnPropertyChangedWithValue(value, "Name"); } }
        }

        [DataSourceProperty]
        public string Info
        {
            get { return _info; }
            set { if (value != _info) { _info = value; OnPropertyChangedWithValue(value, "Info"); } }
        }

        [DataSourceProperty]
        public ImageIdentifierVM Icon
        {
            get { return _icon; }
            set { if (value != _icon) { _icon = value; OnPropertyChangedWithValue(value, "Icon"); } }
        }
    }

    // A titled section (WEAPONS / ARMOUR / …) holding its item rows.
    public class PlunderSectionVM : ViewModel
    {
        private string _header;
        private MBBindingList<PlunderItemVM> _items;

        public PlunderSectionVM(string header)
        {
            _header = header;
            _items = new MBBindingList<PlunderItemVM>();
        }

        [DataSourceProperty]
        public string Header
        {
            get { return _header; }
            set { if (value != _header) { _header = value; OnPropertyChangedWithValue(value, "Header"); } }
        }

        [DataSourceProperty]
        public MBBindingList<PlunderItemVM> Items
        {
            get { return _items; }
            set { if (value != _items) { _items = value; OnPropertyChangedWithValue(value, "Items"); } }
        }
    }

    public class PlunderPopupVM : ViewModel
    {
        private readonly Action _onClose;
        private string _title;
        private string _flavor;
        private string _goldText;
        private string _totalText;
        private MBBindingList<PlunderSectionVM> _sections;
        private int _panelHeight;

        private const int MaxRealItemsShown = 7;   // keeps worst case (3 sections + 7 items + 1 summary row) safely under MaxPanelHeight

        public PlunderPopupVM(string title, string flavor, string goldText, string totalText,
            MBBindingList<PlunderSectionVM> sections, Action onClose)
        {
            _title = title;
            _flavor = flavor;
            _goldText = goldText;
            _totalText = totalText;
            _sections = TruncateForDisplay(sections ?? new MBBindingList<PlunderSectionVM>());
            _onClose = onClose;
            _panelHeight = ComputePanelHeight(_sections);
        }


        private const int MaxSectionsShown = 3; // matches the comment's worst-case assumption

        private static MBBindingList<PlunderSectionVM> TruncateForDisplay(MBBindingList<PlunderSectionVM> sections)
        {
            int shown = 0, hidden = 0, sectionsShown = 0;
            var result = new MBBindingList<PlunderSectionVM>();

            foreach (var sec in sections)
            {
                if (sec == null) continue;

                if (sectionsShown >= MaxSectionsShown)
                {
                    hidden += sec.Items?.Count ?? 0;
                    continue;
                }

                var newSec = new PlunderSectionVM(sec.Header);
                foreach (var item in sec.Items)
                {
                    if (shown < MaxRealItemsShown) { newSec.Items.Add(item); shown++; }
                    else hidden++;
                }
                if (newSec.Items.Count > 0) { result.Add(newSec); sectionsShown++; }
            }

            if (hidden > 0 && result.Count > 0)
            {
                string moreText = hidden == 1
                    ? BBText.S("bb_plunder_more_one", "+1 more item")
                    : BBText.S("bb_plunder_more_many", "+{COUNT} more items", ("COUNT", hidden.ToString()));

                result[result.Count - 1].Items.Add(new PlunderItemVM(null,
                    moreText,
                    BBText.S("bb_plunder_more_hint", "Check your inventory for the full haul")));
            }

            return result;
        }
        // ── popup height ────────────────────────────────────────────────────
        // The card is a FIXED-height panel whose height we compute here and bind
        // via SuggestedHeight="@PanelHeight". We cannot let Gauntlet size the
        // panel to its content (HeightSizePolicy="CoverChildren"), because the
        // panel also carries StretchToParent background sprites (canvas /
        // canvas_gradient / frame_9): those children ask for the parent's height
        // while the parent asks for the children's, and that circle resolves to
        // the maximum — which is why the card stayed huge even with no loot.
        // These constants mirror GUI/Prefabs/PlunderPopup.xml exactly.
        private const int ChromeHeight = 279;   // outer margins + title/divider/flavor/gold + total + Claim
        private const int SectionHeight = 34;   // section header (26) + its MarginTop (8)
        private const int ItemRowHeight = 54;   // one item row (50) + its MarginTop (4)
        private const int MinPanelHeight = 280; // the "no loot" card
        private const int MaxPanelHeight = 860; // keep the card on screen

        private static int ComputePanelHeight(MBBindingList<PlunderSectionVM> sections)
        {
            int h = ChromeHeight;
            if (sections != null)
            {
                foreach (var sec in sections)
                {
                    if (sec == null) continue;
                    h += SectionHeight;
                    if (sec.Items != null) h += sec.Items.Count * ItemRowHeight;
                }
            }
            if (h < MinPanelHeight) h = MinPanelHeight;
            if (h > MaxPanelHeight) h = MaxPanelHeight;
            return h;
        }

        // Bound to the Claim button (Command.Click="ExecuteClaim").
        public void ExecuteClaim()
        {
            if (_onClose != null) _onClose();
        }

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
        public string GoldText
        {
            get { return _goldText; }
            set { if (value != _goldText) { _goldText = value; OnPropertyChangedWithValue(value, "GoldText"); } }
        }

        [DataSourceProperty]
        public string TotalText
        {
            get { return _totalText; }
            set { if (value != _totalText) { _totalText = value; OnPropertyChangedWithValue(value, "TotalText"); } }
        }

        [DataSourceProperty]
        public MBBindingList<PlunderSectionVM> Sections
        {
            get { return _sections; }
            set { if (value != _sections) { _sections = value; OnPropertyChangedWithValue(value, "Sections"); } }
        }

        // Bound to the panel's SuggestedHeight so the card is exactly as tall as
        // its contents need — small with no loot, taller with it, capped on screen.
        [DataSourceProperty]
        public int PanelHeight
        {
            get { return _panelHeight; }
            set { if (value != _panelHeight) { _panelHeight = value; OnPropertyChangedWithValue(value, "PanelHeight"); } }
        }
    }
}
