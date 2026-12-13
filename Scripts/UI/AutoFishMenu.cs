using System;
using System.Collections.Generic;
using HarmonyLib;
using PugMod;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimpleAutoFish
{
    internal static class AutoFishMenu
    {
        private const int AUTOFISH_MENU_ID = 19942;
        private const string PUSH_BUTTON_OBJECT_NAME = "Go to AutoFish settings";
        private static readonly RadicalMenu.MenuType AutoFishMenuType = (RadicalMenu.MenuType)AUTOFISH_MENU_ID;

        private static readonly int MinCastPowerPercent = Mathf.RoundToInt(AutoFishOptions.MIN_CAST_POWER * 100f);
        private static readonly int MaxCastPowerPercent = Mathf.RoundToInt(AutoFishOptions.MAX_CAST_POWER * 100f);
        private static readonly List<int> CastPowerChoices = BuildCastPowerChoices();

        private static readonly Dictionary<RadicalMenu.MenuType, RadicalMenu> MenusByType = new Dictionary<RadicalMenu.MenuType, RadicalMenu>();
        private static readonly List<AutoFishOptionBase> ActiveOptions = new List<AutoFishOptionBase>();

        private static RadicalOptionsMenu _autoFishMenu;
        private static RadicalOptionsMenuOption_PushMenu _goToAutoFishButton;
        private static RadicalMenu _gameplayMenu;

        internal static bool TryResolveMenu(RadicalMenu.MenuType type, out RadicalMenu menu)
        {
            return MenusByType.TryGetValue(type, out menu) && menu != null;
        }

        internal static void TryInitialize()
        {
            if (_autoFishMenu != null && _goToAutoFishButton != null)
                return;

            if (Manager.menu == null || Manager.menu.gameplayOptionsMenu == null || Manager.menu.uiOptionsMenuPrefab == null || Manager.menu.optionsMenu == null)
                return;

            try
            {
                BuildMenu();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{AutoFishMod.MOD_NAME}] Failed to build Gameplay Settings menu: {ex}");
            }
        }

        internal static void Cleanup()
        {
            AutoFishKeybindOption.CancelActiveCapture();
            MenusByType.Clear();
            ActiveOptions.Clear();

            if (_gameplayMenu != null && _goToAutoFishButton != null && _gameplayMenu.menuOptions != null)
            {
                _gameplayMenu.menuOptions.Remove(_goToAutoFishButton);
            }

            if (_goToAutoFishButton != null)
            {
                Object.Destroy(_goToAutoFishButton.gameObject);
                _goToAutoFishButton = null;
            }

            if (_autoFishMenu != null)
            {
                Object.Destroy(_autoFishMenu.gameObject);
                _autoFishMenu = null;
            }

            _gameplayMenu = null;
        }

        internal static void RefreshAllOptions()
        {
            for (int i = 0; i < ActiveOptions.Count; i++)
            {
                if (ActiveOptions[i] != null)
                {
                    ActiveOptions[i].RefreshValueText();
                }
            }
        }

        private static void BuildMenu()
        {
            _gameplayMenu = Manager.menu.gameplayOptionsMenu;

            Transform gameplayScroll = _gameplayMenu.transform.Find("Options/Scroll");
            if (gameplayScroll == null)
            {
                gameplayScroll = _gameplayMenu.transform.Find("Options");
            }

            if (gameplayScroll == null)
            {
                Debug.LogWarning($"[{AutoFishMod.MOD_NAME}] Could not find Options/Scroll in Gameplay Settings.");
                return;
            }

            // Remove any stale button left behind from a previous reload.
            Transform existingButton = gameplayScroll.Find(PUSH_BUTTON_OBJECT_NAME);
            if (existingButton != null)
            {
                RadicalMenuOption existingOpt = existingButton.GetComponent<RadicalMenuOption>();
                if (existingOpt != null && _gameplayMenu.menuOptions != null)
                {
                    _gameplayMenu.menuOptions.Remove(existingOpt);
                }
                Object.DestroyImmediate(existingButton.gameObject);
            }

            Transform uiRoot = API.Rendering.UICamera != null
                ? API.Rendering.UICamera.transform
                : (Manager.camera != null && Manager.camera.uiCamera != null ? Manager.camera.uiCamera.transform : _gameplayMenu.transform.parent);

            RadicalMenuOption pushTemplate = FindPushButtonTemplate();
            RadicalMenuOption toggleTemplate = FindToggleOptionTemplate(_gameplayMenu)
                ?? FindToggleOptionTemplate(Manager.menu.uiOptionsMenu);

            if (pushTemplate == null || toggleTemplate == null)
            {
                Debug.LogWarning($"[{AutoFishMod.MOD_NAME}] Missing UI templates (push={pushTemplate != null}, toggle={toggleTemplate != null}).");
                return;
            }

            GameObject menuObj = Object.Instantiate(Manager.menu.uiOptionsMenuPrefab, uiRoot);
            menuObj.name = "AutoFishOptionsMenu";
            _autoFishMenu = menuObj.GetComponent<RadicalOptionsMenu>();
            if (_autoFishMenu == null)
            {
                Object.Destroy(menuObj);
                return;
            }

            _autoFishMenu.gameObject.SetActive(false);
            _autoFishMenu.writeSettings = false;

            SetStaticText(_autoFishMenu.transform.Find("Title/Title bigtext"), "AutoFish Settings");
            SetStaticText(_autoFishMenu.transform.Find("Title/Title bigtext shadow"), "AutoFish Settings");

            Transform modMenuScroll = _autoFishMenu.transform.Find("Options/Scroll");
            if (modMenuScroll == null)
            {
                Object.Destroy(menuObj);
                _autoFishMenu = null;
                return;
            }

            if (_autoFishMenu.menuOptions != null)
            {
                _autoFishMenu.menuOptions.Clear();
            }

            for (int i = modMenuScroll.childCount - 1; i >= 0; i--)
            {
                Object.DestroyImmediate(modMenuScroll.GetChild(i).gameObject);
            }

            ActiveOptions.Clear();

            AddToggleOption(
                modMenuScroll,
                toggleTemplate,
                "AutoFish",
                () => AutoFishMod.Enabled,
                v => AutoFishMod.SetEnabled(v, announce: false));

            AddToggleOption(
                modMenuScroll,
                toggleTemplate,
                "Enabled on Launch",
                () => AutoFishOptions.EnabledByDefault,
                v => AutoFishOptions.EnabledByDefault = v);

            AddKeybindOption(
                modMenuScroll,
                toggleTemplate,
                "Toggle Key",
                () => AutoFishOptions.ToggleKeyCode,
                v => AutoFishOptions.ToggleKeyCode = v);

            AddToggleOption(
                modMenuScroll,
                toggleTemplate,
                "Auto Recast",
                () => AutoFishOptions.AutoRecast,
                v => AutoFishOptions.AutoRecast = v);

            AddToggleOption(
                modMenuScroll,
                toggleTemplate,
                "Match Cast Distance",
                () => AutoFishOptions.MatchManualCastDistance,
                v => AutoFishOptions.MatchManualCastDistance = v);

            AddCycleOption(
                modMenuScroll,
                toggleTemplate,
                "Default Cast Power",
                CastPowerChoices,
                () => Mathf.Clamp(Mathf.RoundToInt(AutoFishOptions.DefaultCastPower * 20f) * 5, MinCastPowerPercent, MaxCastPowerPercent),
                v => AutoFishOptions.DefaultCastPower = v / 100f,
                v => v + "%");

            AddToggleOption(
                modMenuScroll,
                toggleTemplate,
                "Chat Notifications",
                () => AutoFishOptions.ShowChatMessages,
                v => AutoFishOptions.ShowChatMessages = v);

            AddResetOption(modMenuScroll, pushTemplate);

            // Add the "AutoFish" button into Gameplay Settings.
            GameObject buttonObj = Object.Instantiate(pushTemplate.gameObject, gameplayScroll);
            buttonObj.name = PUSH_BUTTON_OBJECT_NAME;
            _goToAutoFishButton = buttonObj.GetComponent<RadicalOptionsMenuOption_PushMenu>();
            if (_goToAutoFishButton == null)
            {
                Object.Destroy(buttonObj);
                Object.Destroy(menuObj);
                _autoFishMenu = null;
                return;
            }

            _goToAutoFishButton.menuToPush = AutoFishMenuType;
            _goToAutoFishButton.activeInSPStage = true;
            _goToAutoFishButton.activeInTitle = true;
            _goToAutoFishButton.activeInDebugOnly = false;
            _goToAutoFishButton.forceDeactive = false;
            _goToAutoFishButton.canBeActivated = true;
            _goToAutoFishButton.SetParentMenu(_gameplayMenu);
            SetStaticText(_goToAutoFishButton.labelText, "AutoFish");

            if (_gameplayMenu.menuOptions != null && _gameplayMenu.menuOptions.Count > 0)
            {
                // Rebuild menuOptions in exact hierarchy order (same as RadicalMenu.Awake) so Back stays last.
                _gameplayMenu.GetComponentsInChildren<RadicalMenuOption>(true, _gameplayMenu.menuOptions);
            }

            MenusByType[AutoFishMenuType] = _autoFishMenu;
            Debug.Log($"[{AutoFishMod.MOD_NAME}] Added AutoFish menu to Gameplay Settings.");
        }

        private static RadicalMenuOption FindPushButtonTemplate()
        {
            Transform direct = Manager.menu.optionsMenu.transform.Find("Options/Scroll/Go to UI settings");
            if (direct != null)
            {
                RadicalOptionsMenuOption_PushMenu push = direct.GetComponent<RadicalOptionsMenuOption_PushMenu>();
                if (push != null)
                    return push;
            }

            RadicalOptionsMenuOption_PushMenu[] pushes = Manager.menu.optionsMenu.GetComponentsInChildren<RadicalOptionsMenuOption_PushMenu>(true);
            return pushes != null && pushes.Length > 0 ? pushes[0] : null;
        }

        private static RadicalMenuOption FindToggleOptionTemplate(RadicalMenu menu)
        {
            if (menu == null)
                return null;

            RadicalOptionsMenuOption_FishingMiniGameOption fishingOpt = menu.GetComponentInChildren<RadicalOptionsMenuOption_FishingMiniGameOption>(true);
            if (fishingOpt != null && fishingOpt.labelText != null && fishingOpt.valueText != null)
                return fishingOpt;

            RadicalMenuOption[] options = menu.GetComponentsInChildren<RadicalMenuOption>(true);
            if (options == null)
                return null;

            for (int i = 0; i < options.Length; i++)
            {
                if (options[i] != null && options[i].labelText != null && options[i].valueText != null)
                    return options[i];
            }

            return null;
        }

        private static T CreateClonedOption<T>(Transform parentScroll, RadicalMenuOption template, string objectName, string label, bool isOnOffToggle, float extraSpacing = 0f)
            where T : AutoFishOptionBase
        {
            GameObject obj = Object.Instantiate(template.gameObject, parentScroll);
            obj.name = objectName;

            RadicalMenuOption oldOpt = obj.GetComponent<RadicalMenuOption>();
            PugText labelText = oldOpt != null ? oldOpt.labelText : null;
            PugText valueText = oldOpt != null ? oldOpt.valueText : null;

            if (oldOpt != null)
            {
                Object.DestroyImmediate(oldOpt);
            }

            // Destroy any pre-existing BoxCollider so RadicalMenuOption.Awake() creates a clean one.
            BoxCollider existingCollider = obj.GetComponent<BoxCollider>();
            if (existingCollider != null)
            {
                Object.DestroyImmediate(existingCollider);
            }

            T newOpt = obj.AddComponent<T>();
            newOpt.labelText = labelText;
            newOpt.valueText = valueText;
            newOpt.activeInSPStage = true;
            newOpt.activeInTitle = true;
            newOpt.activeInDebugOnly = false;
            newOpt.forceDeactive = false;
            newOpt.visibleButNotSelectableWhenInactive = false;
            newOpt.canBeActivated = true;
            newOpt.isOnOffToggle = isOnOffToggle;
            newOpt.extraVerticalSpacing = extraSpacing;
            newOpt.SetParentMenu(_autoFishMenu);

            PugTextEffectMenuOption[] effects = obj.GetComponentsInChildren<PugTextEffectMenuOption>(true);
            if (effects != null)
            {
                for (int i = 0; i < effects.Length; i++)
                {
                    if (effects[i] != null)
                    {
                        effects[i].optionComponent = newOpt;
                    }
                }
            }

            SetStaticText(newOpt.labelText, label);

            if (_autoFishMenu.menuOptions != null)
            {
                _autoFishMenu.menuOptions.Add(newOpt);
            }

            ActiveOptions.Add(newOpt);
            return newOpt;
        }

        private static void AddToggleOption(Transform scroll, RadicalMenuOption template, string label, Func<bool> getter, Action<bool> setter)
        {
            AutoFishToggleOption opt = CreateClonedOption<AutoFishToggleOption>(scroll, template, "AutoFish_" + label, label, isOnOffToggle: true);
            opt.Configure(getter, setter);
        }

        private static void AddCycleOption<T>(Transform scroll, RadicalMenuOption template, string label, List<T> choices, Func<T> getter, Action<T> setter, Func<T, string> formatter)
        {
            AutoFishCycleOption opt = CreateClonedOption<AutoFishCycleOption>(scroll, template, "AutoFish_" + label, label, isOnOffToggle: false);
            opt.Configure(
                () =>
                {
                    if (choices == null || choices.Count == 0)
                        return string.Empty;
                    T current = getter();
                    int idx = choices.IndexOf(current);
                    if (idx < 0) idx = 0;
                    return formatter(choices[idx]);
                },
                step =>
                {
                    if (choices == null || choices.Count == 0)
                        return;
                    T current = getter();
                    int idx = choices.IndexOf(current);
                    if (idx < 0) idx = 0;
                    int next = (idx + step) % choices.Count;
                    if (next < 0) next += choices.Count;
                    setter(choices[next]);
                });
        }

        private static void AddKeybindOption(Transform scroll, RadicalMenuOption template, string label, Func<KeyCode> getter, Action<KeyCode> setter)
        {
            AutoFishKeybindOption opt = CreateClonedOption<AutoFishKeybindOption>(scroll, template, "AutoFish_" + label, label, isOnOffToggle: false);
            opt.Configure(getter, setter);
        }

        private static List<int> BuildCastPowerChoices()
        {
            List<int> list = new List<int>();
            for (int p = MinCastPowerPercent; p <= MaxCastPowerPercent; p += 5)
            {
                list.Add(p);
            }
            return list;
        }

        private static void AddResetOption(Transform scroll, RadicalMenuOption pushTemplate)
        {
            CreateClonedOption<AutoFishResetOption>(scroll, pushTemplate, "AutoFish_ResetToDefaults", "Reset to Defaults", isOnOffToggle: false, extraSpacing: 0.4f);
        }

        internal static string FormatKeyCode(KeyCode key)
        {
            if (key == KeyCode.None)
                return "Disabled";

            if (key >= KeyCode.Alpha0 && key <= KeyCode.Alpha9)
                return ((int)(key - KeyCode.Alpha0)).ToString();

            if (key >= KeyCode.Keypad0 && key <= KeyCode.Keypad9)
                return "Num " + (int)(key - KeyCode.Keypad0);

            switch (key)
            {
                case KeyCode.Mouse2: return "Mouse 3";
                case KeyCode.Mouse3: return "Mouse 4";
                case KeyCode.Mouse4: return "Mouse 5";
                case KeyCode.Mouse5: return "Mouse 6";
                case KeyCode.Mouse6: return "Mouse 7";
                case KeyCode.BackQuote: return "Tilde";
                case KeyCode.LeftShift: return "L-Shift";
                case KeyCode.RightShift: return "R-Shift";
                case KeyCode.LeftControl: return "L-Ctrl";
                case KeyCode.RightControl: return "R-Ctrl";
                case KeyCode.LeftAlt: return "L-Alt";
                case KeyCode.RightAlt: return "R-Alt";
                case KeyCode.Return: return "Enter";
                case KeyCode.KeypadEnter: return "Num Enter";
                case KeyCode.KeypadPlus: return "Num Plus";
                case KeyCode.KeypadMinus: return "Num Minus";
                case KeyCode.KeypadMultiply: return "Num Mul";
                case KeyCode.KeypadDivide: return "Num Div";
                case KeyCode.KeypadPeriod: return "Num Dot";
                default: return key.ToString();
            }
        }

        private static void SetStaticText(Transform target, string text)
        {
            if (target == null)
                return;
            SetStaticText(target.GetComponent<PugText>(), text);
        }

        private static void SetStaticText(PugText pugText, string text)
        {
            if (pugText == null)
                return;
            pugText.localize = false;
            pugText.Render(text, false, true, true);
        }
    }

    [HarmonyPatch]
    internal static class AutoFishMenuPatches
    {
        [HarmonyPatch(typeof(MenuManager), "Init")]
        [HarmonyPostfix]
        private static void MenuManagerInitPostfix()
        {
            AutoFishMenu.TryInitialize();
        }

        [HarmonyPatch(typeof(RadicalMenu), "TypeToMenu")]
        [HarmonyPrefix]
        private static bool RadicalMenuTypeToMenuPrefix(RadicalMenu.MenuType type, ref RadicalMenu __result)
        {
            if (!AutoFishMenu.TryResolveMenu(type, out RadicalMenu menu))
                return true;

            __result = menu;
            return false;
        }

        [HarmonyPatch(typeof(MenuManager), nameof(MenuManager.UpdateInputAndApplyToCurrentMenu))]
        [HarmonyPrefix]
        private static bool MenuManagerUpdateInputPrefix(ref bool __result)
        {
            if (AutoFishKeybindOption.IsCapturingInput)
            {
                __result = false;
                return false;
            }

            return true;
        }
    }
}
