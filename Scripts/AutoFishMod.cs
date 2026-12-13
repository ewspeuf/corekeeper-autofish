using System;
using PugMod;
using UnityEngine;

namespace SimpleAutoFish
{
    public class AutoFishMod : IMod
    {
        public const string MOD_NAME = "SimpleAutoFish";
        public const string MOD_VERSION = "1.3.1.2-1.1";

        private static PugMod.MemberInfo _chatRenderTextMember;
        private static PugMod.MemberInfo _chatTextInputActiveMember;
        private static bool _chatMembersSearched;

        internal static bool Enabled = true;

        public void EarlyInit()
        {
            Debug.Log($"[{MOD_NAME}] v{MOD_VERSION} loading...");
            AutoFishOptions.Load();
            Enabled = AutoFishOptions.EnabledByDefault;
        }

        public void Init()
        {
            AutoFishController.ResetAll();
            AutoFishMenu.TryInitialize();
            Debug.Log($"[{MOD_NAME}] Ready. Enabled={Enabled}, ToggleKey={AutoFishOptions.ToggleKeyCode}, AutoRecast={AutoFishOptions.AutoRecast}");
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
            if (AutoFishKeybindOption.IsCapturingInput)
                return;

            KeyCode toggleKey = AutoFishOptions.ToggleKeyCode;
            if (toggleKey == KeyCode.None || !Input.GetKeyDown(toggleKey))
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

            if (announce)
            {
                string status = Enabled ? "ON" : "OFF";
                Debug.Log($"[{MOD_NAME}] AutoFish {status}");
                ShowStatusMessage($"[AutoFish] {status}");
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
            if (!AutoFishOptions.ShowChatMessages)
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
