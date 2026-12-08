using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;

namespace BetterBandits
{
    // Shared by PlunderPopupScreen and WantedPopupScreen:
    //  - pauses campaign time while any popup is open (counter, resumes when the LAST one closes)
    //  - shared keyboard / controller input for closing a popup
    public static class PopupPause
    {
        private static int _openCount;
        private static CampaignTimeControlMode _prevMode = CampaignTimeControlMode.Stop;

        // ---------------- time pause ----------------

        public static void Push()
        {
            try
            {
                _openCount++;
                if (_openCount == 1 && Campaign.Current != null)
                {
                    _prevMode = Campaign.Current.TimeControlMode;
                    Campaign.Current.TimeControlMode = CampaignTimeControlMode.Stop;
                    Campaign.Current.SetTimeControlModeLock(true);
                }
            }
            catch (Exception ex)
            {
                TaleWorlds.Library.Debug.Print("[BetterBandits] PopupPause.Push fail: " + ex.Message);
            }
        }

        public static void Pop()
        {
            try
            {
                if (_openCount <= 0) { _openCount = 0; return; }
                _openCount--;
                if (_openCount > 0) return;

                if (Campaign.Current == null) return;
                Campaign.Current.SetTimeControlModeLock(false);
                if (_prevMode != CampaignTimeControlMode.Stop)
                    Campaign.Current.TimeControlMode = _prevMode;
            }
            catch (Exception ex)
            {
                _openCount = 0;
                TaleWorlds.Library.Debug.Print("[BetterBandits] PopupPause.Pop fail: " + ex.Message);
            }
        }

        // ---------------- input (keyboard + controller) ----------------

        // Call once after LoadMovie: lets the layer receive the generic panel
        // buttons (Confirm / Exit), which map to A / B on a controller.
        public static void RegisterInput(GauntletLayer layer)
        {
            try
            {
                if (layer == null) return;
                var cat = HotKeyManager.GetCategory("GenericPanelGameKeyCategory");
                if (cat != null) layer.Input.RegisterHotKeyCategory(cat);
            }
            catch (Exception ex)
            {
                TaleWorlds.Library.Debug.Print("[BetterBandits] PopupPause.RegisterInput fail: " + ex.Message);
            }
        }

        // True when the player pressed a "close / confirm" button this frame:
        // Space, Enter, Escape, or A / B on a controller.
        public static bool IsClosePressed(GauntletLayer layer)
        {
            // 1) الإدخال العام: كيبورد + A و B في جهاز التحكم
            if (TaleWorlds.InputSystem.Input.IsKeyReleased(InputKey.Space)
                || TaleWorlds.InputSystem.Input.IsKeyReleased(InputKey.Enter)
                || TaleWorlds.InputSystem.Input.IsKeyReleased(InputKey.Escape)
                || TaleWorlds.InputSystem.Input.IsKeyReleased(InputKey.ControllerRDown)    // A
                || TaleWorlds.InputSystem.Input.IsKeyReleased(InputKey.ControllerRRight))  // B
                return true;

            // 2) إدخال الـ layer (احتياط)
            if (layer == null) return false;
            var input = layer.Input;
            try
            {
                if (input.IsHotKeyReleased("Confirm") || input.IsHotKeyReleased("Exit"))
                    return true;
            }
            catch { }

            return input.IsKeyReleased(InputKey.Space)
                || input.IsKeyReleased(InputKey.Enter)
                || input.IsKeyReleased(InputKey.Escape);
        }
    }
}