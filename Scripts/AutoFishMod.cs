using System;
using PugMod;
using UnityEngine;

namespace SimpleAutoFish
{
    public class AutoFishMod : IMod
    {
        public const string MOD_NAME = "SimpleAutoFish";
        public const string MOD_VERSION = "1.3.1.2-1.0";

        private static PugMod.MemberInfo _chatRenderTextMember;
        private static PugMod.MemberInfo _chatTextInputActiveMember;
        private static bool _chatMembersSearched;

        internal static bool Enabled = true;
        internal static KeyCode ToggleKey = KeyCode.F8;
        internal static bool AutoRecast = true;
        internal static bool MatchManualCastDistance = true;
        internal static float DefaultCastPower = 0.55f;
        internal static bool ShowChatMessages = true;
        internal static bool KeepFishingInBackground = true;

        public void EarlyInit()
        {
            Debug.Log($"[{MOD_NAME}] v{MOD_VERSION} loading...");
            AutoFishOptions.Load();
            ApplyOptions(applyStartupEnabled: true);
        }

        public void Init()
        {
            AutoFishController.ResetAll();
            AutoFishMenu.TryInitialize();
            if (KeepFishingInBackground)
            {
                Application.runInBackground = true;
            }
            Debug.Log($"[{MOD_NAME}] Ready. Enabled={Enabled}, ToggleKey={ToggleKey}, AutoRecast={AutoRecast}, Background={KeepFishingInBackground}");
        }

        public void Shutdown()
        {
            AutoFishMenu.Cleanup();
            AutoFishController.Dispose();
            Debug.Log($"[{MOD_NAME}] Unloaded.");
        }

        public void ModObjectLoaded(UnityEngine.Object obj)
        {
        }

        public bool CanBeUnloaded()
        {
            return true;
        }

        public void Update()
        {
            if (Enabled && KeepFishingInBackground && !Application.runInBackground)
            {
                Application.runInBackground = true;
            }

            if (AutoFishKeybindOption.IsCapturingInput)
                return;

            if (ToggleKey == KeyCode.None || !Input.GetKeyDown(ToggleKey))
                return;

            if (Manager.main == null || Manager.main.player == null)
                return;

            if (Manager.menu != null && (Manager.menu.IsAnyMenuActive() || Manager.menu.isConsoleActive))
                return;

            if (IsChatTyping())
                return;

            SetEnabled(!Enabled, announce: true);
        }

        internal static void SetEnabled(bool value, bool announce = false)
        {
            Enabled = value;
            if (!Enabled)
            {
                AutoFishController.ResetSession();
            }
            else if (KeepFishingInBackground)
            {
                Application.runInBackground = true;
            }

            if (announce)
            {
                string status = Enabled ? "ON" : "OFF";
                Debug.Log($"[{MOD_NAME}] AutoFish {status}");
                ShowStatusMessage($"[AutoFish] {status}");
            }
        }

        internal static void ApplyOptions(bool applyStartupEnabled)
        {
            if (applyStartupEnabled)
            {
                SetEnabled(AutoFishOptions.EnabledByDefault, announce: false);
            }

            ToggleKey = AutoFishOptions.ToggleKeyCode;
            AutoRecast = AutoFishOptions.AutoRecast;
            MatchManualCastDistance = AutoFishOptions.MatchManualCastDistance;
            DefaultCastPower = AutoFishOptions.DefaultCastPower;
            ShowChatMessages = AutoFishOptions.ShowChatMessages;
            KeepFishingInBackground = AutoFishOptions.KeepFishingInBackground;

            if (Enabled && KeepFishingInBackground)
            {
                Application.runInBackground = true;
            }
        }

        private static void EnsureChatMembers()
        {
            if (_chatMembersSearched)
                return;

            _chatMembersSearched = true;
            try
            {
                foreach (PugMod.MemberInfo member in typeof(ChatWindow).GetMembersChecked())
                {
                    string name = member.GetNameChecked();
                    if (name == "RenderText")
                        _chatRenderTextMember = member;
                    else if (name == "textInputActive")
                        _chatTextInputActiveMember = member;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{MOD_NAME}] Could not inspect ChatWindow members: {ex.Message}");
            }
        }

        private static bool IsChatTyping()
        {
            if (Manager.ui == null || Manager.ui.chatWindow == null)
                return false;

            EnsureChatMembers();

            try
            {
                if (_chatTextInputActiveMember != null
                    && _chatTextInputActiveMember.GetValueChecked(Manager.ui.chatWindow) is bool active)
                {
                    return active;
                }
            }
            catch
            {
            }

            var inputField = Manager.ui.chatWindow.inputField;
            return inputField != null && inputField.gameObject.activeInHierarchy;
        }

        private static void ShowStatusMessage(string message)
        {
            if (!ShowChatMessages)
                return;

            try
            {
                if (Manager.ui != null && Manager.ui.chatWindow != null)
                {
                    EnsureChatMembers();
                    if (_chatRenderTextMember != null)
                    {
                        _chatRenderTextMember.InvokeChecked(Manager.ui.chatWindow, new object[] { message });
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{MOD_NAME}] Could not display chat message: {ex.Message}");
            }
        }
    }
}
