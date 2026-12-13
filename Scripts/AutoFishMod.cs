using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json;
using PlayerEquipment;
using PlayerState;
using PugMod;
using Unity.Entities;
using Unity.NetCode;
using UnityEngine;
using Object = UnityEngine.Object;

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

    internal static class AutoFishController
    {
        private const float MIN_CAST_RATIO = 0.15f;
        private const float MAX_CAST_RATIO = 0.95f;
        private const float PULL_UP_RECAST_THRESHOLD = 0.25f;
        private const float TENSION_PAUSE_THRESHOLD = 0.88f;
        private const float TENSION_RESUME_THRESHOLD = 0.65f;

        // Per-SendClientInputSystem.OnUpdate frame flags read by PlayerInput patches and Postfix.
        internal static bool InSendClientInput;
        internal static bool VirtualDown;
        internal static bool VirtualPressedThisFrame;
        internal static bool VirtualReleasedThisFrame;
        internal static bool ForceRelease;
        internal static bool ShouldOverrideClientInput;

        private static bool _prevVirtualDown;
        private static bool _isAutoCasting;
        private static bool _shouldRecastAfterPullUp;
        private static bool _tensionCoolingDown;
        private static float _lastManualCastRatio = 0.55f;

        private static World _cachedWorld;
        private static EntityQuery _networkTimeQuery;
        private static bool _hasNetworkTimeQuery;

        internal static void ResetSession()
        {
            InSendClientInput = false;
            VirtualDown = false;
            VirtualPressedThisFrame = false;
            VirtualReleasedThisFrame = false;
            ForceRelease = false;
            ShouldOverrideClientInput = false;
            _prevVirtualDown = false;
            _isAutoCasting = false;
            _shouldRecastAfterPullUp = false;
            _tensionCoolingDown = false;
        }

        internal static void ResetAll()
        {
            ResetSession();
            _lastManualCastRatio = AutoFishMod.DefaultCastPower;
        }

        internal static void Dispose()
        {
            ResetAll();
            if (_hasNetworkTimeQuery && _cachedWorld != null && _cachedWorld.IsCreated)
            {
                _networkTimeQuery.Dispose();
            }

            _hasNetworkTimeQuery = false;
            _cachedWorld = null;
        }

        internal static bool IsPlayerCurrentlyFishing()
        {
            if (Manager.main == null || Manager.main.player == null)
                return false;

            PlayerController pc = Manager.main.player;
            World world = pc.world;
            if (world == null || !world.IsCreated)
                return false;

            Entity playerEntity = pc.entity;
            EntityManager em = world.EntityManager;
            if (playerEntity == Entity.Null
                || !em.Exists(playerEntity)
                || !em.HasComponent<PlayerStateCD>(playerEntity))
            {
                return false;
            }

            return em.GetComponentData<PlayerStateCD>(playerEntity).HasAnyState(PlayerStateEnum.Fishing);
        }

        internal static void BeginInputSample(SendClientInputSystem system)
        {
            bool wantDown = false;
            bool forceRelease = false;
            bool forceReleaseEdge = false;

            try
            {
                EvaluateFishingState(system, out wantDown, out forceRelease, out forceReleaseEdge);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{AutoFishMod.MOD_NAME}] Error evaluating fishing state: {ex}");
                ResetSession();
                return;
            }

            VirtualDown = wantDown;
            VirtualPressedThisFrame = wantDown && !_prevVirtualDown;
            VirtualReleasedThisFrame = (!wantDown && _prevVirtualDown) || forceReleaseEdge;
            ForceRelease = forceRelease;
            ShouldOverrideClientInput = VirtualDown || ForceRelease || VirtualPressedThisFrame || VirtualReleasedThisFrame;
            _prevVirtualDown = wantDown;
            InSendClientInput = true;
        }

        internal static void EndInputSample(SendClientInputSystem system)
        {
            try
            {
                if (ShouldOverrideClientInput)
                {
                    ApplyClientInputOverride(system);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{AutoFishMod.MOD_NAME}] Error applying client input override: {ex}");
            }
            finally
            {
                InSendClientInput = false;
            }
        }

        private static void ApplyClientInputOverride(SendClientInputSystem system)
        {
            if (system == null || Manager.main == null || Manager.main.player == null)
                return;

            PlayerController pc = Manager.main.player;
            World world = system.World;
            if (world == null || !world.IsCreated)
                return;

            Entity playerEntity = pc.entity;
            EntityManager em = world.EntityManager;
            if (playerEntity == Entity.Null || !em.Exists(playerEntity))
                return;

            // Always update PlayerController.clientInput, ClientInputForLatestFrameCD, and ClientInputData
            // so fishing works even when UI/health bar/inventory/map/unfocused window would otherwise
            // cause SendClientInputSystem.OnUpdate to skip reading PlayerInput.
            ApplyButtonState(ref pc.clientInput);

            if (em.HasComponent<ClientInputForLatestFrameCD>(playerEntity))
            {
                var latest = em.GetComponentData<ClientInputForLatestFrameCD>(playerEntity);
                ApplyButtonState(ref latest.clientInput);
                em.SetComponentData(playerEntity, latest);
            }

            if (em.HasComponent<ClientInputData>(playerEntity))
            {
                ClientInputData data = em.GetComponentData<ClientInputData>(playerEntity);
                data.dataOffset60 = ApplyButtonMask(data.dataOffset60);
                em.SetComponentData(playerEntity, data);
            }
        }

        private static void ApplyButtonState(ref ClientInput input)
        {
            input.buttonSetMask = ApplyButtonMask(input.buttonSetMask);
        }

        private static uint ApplyButtonMask(uint mask)
        {
            const uint heldBit = (uint)CommandInputButtonStateNames.SecondInteract_HeldDown;
            const uint pressedBit = (uint)CommandInputButtonStateNames.SecondInteract_Pressed;
            const uint releasedBit = (uint)CommandInputButtonStateNames.SecondInteract_Released;

            if (VirtualDown)
                mask |= heldBit;
            else if (ForceRelease)
                mask &= ~heldBit;

            if (VirtualPressedThisFrame)
                mask |= pressedBit;
            else if (ForceRelease)
                mask &= ~pressedBit;

            if (VirtualReleasedThisFrame)
                mask |= releasedBit;

            return mask;
        }

        private static void EvaluateFishingState(
            SendClientInputSystem system,
            out bool wantDown,
            out bool forceRelease,
            out bool forceReleaseEdge)
        {
            wantDown = false;
            forceRelease = false;
            forceReleaseEdge = false;

            if (!AutoFishMod.Enabled || system == null)
            {
                ClearFishingSessionFlags();
                return;
            }

            if (Manager.main == null || Manager.main.player == null)
            {
                ClearFishingSessionFlags();
                return;
            }

            if (Time.timeScale == 0f
                || Manager.main.currentSceneHandler == null
                || !Manager.main.currentSceneHandler.isSceneHandlerReady
                || (Manager.load != null && Manager.load.IsLoadingAndScreenBlack()))
            {
                ClearFishingSessionFlags();
                return;
            }

            PlayerController pc = Manager.main.player;

            World world = system.World;
            if (world == null || !world.IsCreated)
            {
                ClearFishingSessionFlags();
                return;
            }

            if (_cachedWorld != null && _cachedWorld != world)
            {
                ResetSession();
            }

            Entity playerEntity = pc.entity;
            EntityManager em = world.EntityManager;
            if (playerEntity == Entity.Null
                || !em.Exists(playerEntity)
                || !em.HasComponent<PlayerStateCD>(playerEntity)
                || !em.HasComponent<FishingStateCD>(playerEntity)
                || !em.HasComponent<FishingMiniGameStateCD>(playerEntity))
            {
                ClearFishingSessionFlags();
                return;
            }

            PlayerStateCD playerState = em.GetComponentData<PlayerStateCD>(playerEntity);
            if (!playerState.HasAnyState(PlayerStateEnum.Fishing))
            {
                ClearFishingSessionFlags();
                return;
            }

            if (!TryGetCurrentTick(world, out NetworkTick currentTick))
            {
                return;
            }

            FishingStateCD fishingState = em.GetComponentData<FishingStateCD>(playerEntity);
            FishingMiniGameStateCD miniGameState = em.GetComponentData<FishingMiniGameStateCD>(playerEntity);

            bool secondInteractBlocked = false;
            bool isFishingRodSlot = true;
            if (em.HasComponent<EquipmentSlotCD>(playerEntity))
            {
                EquipmentSlotCD slotCD = em.GetComponentData<EquipmentSlotCD>(playerEntity);
                secondInteractBlocked = slotCD.secondInteractBlockedUntilRelease;
                isFishingRodSlot = slotCD.slotType == EquipmentSlotType.FishingRodSlot;
            }

            if (em.HasComponent<ClientInputHistoryCD>(playerEntity))
            {
                secondInteractBlocked |= em.GetComponentData<ClientInputHistoryCD>(playerEntity).secondInteractBlockedUntilRelease;
            }

            bool rodBroken = pc.HeldItemIsBroken();
            if (!rodBroken && em.HasComponent<EquippedObjectCD>(playerEntity))
            {
                rodBroken = em.GetComponentData<EquippedObjectCD>(playerEntity).isBroken;
            }

            bool playerTryingToMove = IsPlayerTryingToMove(pc);

            // 1. Casting phase (charging throw power)
            if (fishingState.castTimer.isRunning)
            {
                _shouldRecastAfterPullUp = false;
                _tensionCoolingDown = false;

                float castRatio = fishingState.castTimer.GetElapsedRatio(currentTick);

                if (!_isAutoCasting)
                {
                    // Manual cast: let the player control it and remember their cast power.
                    if (castRatio > 0.01f)
                    {
                        _lastManualCastRatio = Mathf.Clamp(castRatio, MIN_CAST_RATIO, MAX_CAST_RATIO);
                    }
                    return;
                }

                if (playerTryingToMove)
                {
                    _isAutoCasting = false;
                    return;
                }

                float targetRatio = AutoFishMod.MatchManualCastDistance
                    ? Mathf.Clamp(_lastManualCastRatio, MIN_CAST_RATIO, MAX_CAST_RATIO)
                    : Mathf.Clamp(AutoFishMod.DefaultCastPower, MIN_CAST_RATIO, MAX_CAST_RATIO);

                if (castRatio < targetRatio)
                {
                    wantDown = true;
                }
                else
                {
                    wantDown = false;
                    forceRelease = true;
                }
                return;
            }

            // 2. Bobber flying through the air
            if (fishingState.throwTimer.isRunning)
            {
                _isAutoCasting = false;
                _shouldRecastAfterPullUp = false;
                _tensionCoolingDown = false;
                return;
            }

            // 3. Pulling up phase (after catching or cancelling)
            if (fishingState.IsPullingUp)
            {
                _tensionCoolingDown = false;

                bool canAutoRecast = AutoFishMod.AutoRecast
                    && isFishingRodSlot
                    && fishingState.isSuccessfullyFishing
                    && _shouldRecastAfterPullUp
                    && !playerTryingToMove
                    && !rodBroken;

                if (!canAutoRecast)
                {
                    _isAutoCasting = false;
                    return;
                }

                if (fishingState.queueThrowAgain)
                {
                    // Seamless handoff into StartFishing -> castTimer.
                    _isAutoCasting = true;
                    wantDown = true;
                    return;
                }

                float pullRatio = fishingState.pullUpTimer.GetElapsedRatio(currentTick);
                if (pullRatio <= PULL_UP_RECAST_THRESHOLD)
                {
                    // Wait past the 0.2f threshold in FishingRodSlot.PlaceItem and ensure clean release.
                    wantDown = false;
                    forceRelease = true;
                    return;
                }

                if (secondInteractBlocked)
                {
                    wantDown = false;
                    forceRelease = true;
                    forceReleaseEdge = true;
                    return;
                }

                _isAutoCasting = true;
                wantDown = true;
                return;
            }

            // 4. Fishing mini-game (when enabled in game settings and a fish is hooked)
            bool inMiniGame = fishingState.useFishingMiniGame && miniGameState.isInFishingMiniGame;
            if (inMiniGame)
            {
                _isAutoCasting = false;
                _shouldRecastAfterPullUp = true;

                if (miniGameState.beginMiniGameTimer.isRunning || miniGameState.miniGameOverTimer.isRunning)
                {
                    _tensionCoolingDown = false;
                    wantDown = false;
                    forceRelease = true;
                    return;
                }

                if (miniGameState.lineTension >= TENSION_PAUSE_THRESHOLD)
                {
                    _tensionCoolingDown = true;
                }
                else if (miniGameState.lineTension <= TENSION_RESUME_THRESHOLD)
                {
                    _tensionCoolingDown = false;
                }

                if (!miniGameState.fishIsStruggling && !_tensionCoolingDown)
                {
                    wantDown = true;
                }
                else
                {
                    wantDown = false;
                    forceRelease = true;
                }
                return;
            }

            // 5. Bobber in water, waiting for a bite or hooking a nibbling fish/item
            if (fishingState.isSuccessfullyFishing)
            {
                _isAutoCasting = false;
                _tensionCoolingDown = false;

                if (fishingState.fishIsNibbling)
                {
                    _shouldRecastAfterPullUp = true;

                    if (secondInteractBlocked)
                    {
                        wantDown = false;
                        forceRelease = true;
                        forceReleaseEdge = true;
                        return;
                    }

                    wantDown = true;
                    return;
                }

                // Waiting quietly for a bite: pass through real user input untouched
                // so the player can manually reel in/cancel or walk away at any time.
                return;
            }
        }

        private static void ClearFishingSessionFlags()
        {
            _isAutoCasting = false;
            _shouldRecastAfterPullUp = false;
            _tensionCoolingDown = false;
        }

        private static bool IsPlayerTryingToMove(PlayerController pc)
        {
            if (pc.PlayerInputBlockedThisFrame() || SendClientInputSystem.PlayerInputBlocked())
                return false;

            PlayerInput input = pc.inputModule;
            if (input == null)
                return false;

            Vector2 move = input.GetInputAxisValue(
                PlayerInput.InputAxisType.CHARACTER_MOVEMENT_HORIZONTAL,
                PlayerInput.InputAxisType.CHARACTER_MOVEMENT_VERTICAL);

            return move.sqrMagnitude > 0.04f;
        }

        private static bool TryGetCurrentTick(World world, out NetworkTick currentTick)
        {
            currentTick = default;

            if (_cachedWorld != world || !_hasNetworkTimeQuery)
            {
                if (_hasNetworkTimeQuery && _cachedWorld != null && _cachedWorld.IsCreated)
                {
                    _networkTimeQuery.Dispose();
                }

                _cachedWorld = world;
                _networkTimeQuery = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<NetworkTime>());
                _hasNetworkTimeQuery = true;
            }

            if (_networkTimeQuery.TryGetSingleton(out NetworkTime networkTime))
            {
                currentTick = networkTime.ServerTick;
                return currentTick.IsValid;
            }

            return false;
        }
    }

    [HarmonyPatch(typeof(SendClientInputSystem), "OnUpdate")]
    internal static class SendClientInputSystemPatch
    {
        [HarmonyPrefix]
        private static void Prefix(SendClientInputSystem __instance)
        {
            AutoFishController.BeginInputSample(__instance);
        }

        [HarmonyFinalizer]
        private static void Finalizer(SendClientInputSystem __instance)
        {
            AutoFishController.EndInputSample(__instance);
        }
    }

    [HarmonyPatch(typeof(MenuManager), "ApplicationFocusChanged")]
    internal static class MenuManagerFocusPatch
    {
        [HarmonyPrefix]
        private static bool Prefix()
        {
            if (AutoFishMod.Enabled
                && AutoFishMod.KeepFishingInBackground
                && AutoFishController.IsPlayerCurrentlyFishing())
            {
                return false;
            }

            return true;
        }
    }

    [HarmonyPatch(typeof(PlayerInput))]
    internal static class PlayerInputPatches
    {
        [HarmonyPatch(nameof(PlayerInput.IsButtonCurrentlyDown))]
        [HarmonyPostfix]
        private static void IsButtonCurrentlyDownPostfix(PlayerInput.InputType inputType, ref bool __result)
        {
            if (!AutoFishController.InSendClientInput || inputType != PlayerInput.InputType.SECOND_INTERACT)
                return;

            if (AutoFishController.VirtualDown)
                __result = true;
            else if (AutoFishController.ForceRelease)
                __result = false;
        }

        [HarmonyPatch(nameof(PlayerInput.WasButtonPressedDownThisFrame))]
        [HarmonyPostfix]
        private static void WasButtonPressedDownThisFramePostfix(PlayerInput.InputType inputType, ref bool __result)
        {
            if (!AutoFishController.InSendClientInput || inputType != PlayerInput.InputType.SECOND_INTERACT)
                return;

            if (AutoFishController.VirtualPressedThisFrame)
                __result = true;
            else if (AutoFishController.ForceRelease)
                __result = false;
        }

        [HarmonyPatch(nameof(PlayerInput.WasButtonReleasedThisFrame))]
        [HarmonyPostfix]
        private static void WasButtonReleasedThisFramePostfix(PlayerInput.InputType inputType, ref bool __result)
        {
            if (!AutoFishController.InSendClientInput || inputType != PlayerInput.InputType.SECOND_INTERACT)
                return;

            if (AutoFishController.VirtualReleasedThisFrame)
                __result = true;
        }
    }

    internal static class AutoFishOptions
    {
        private const string FILE_PATH = AutoFishMod.MOD_NAME + "/Options.json";
        internal const float MIN_CAST_POWER = 0.15f;
        internal const float MAX_CAST_POWER = 0.95f;

        private static OptionsData _data = new OptionsData();
        private static KeyCode _parsedToggleKey = KeyCode.F8;

        internal static bool EnabledByDefault
        {
            get => _data.EnabledByDefault;
            set
            {
                if (_data.EnabledByDefault == value)
                    return;
                _data.EnabledByDefault = value;
                SaveAndApply();
            }
        }

        internal static KeyCode ToggleKeyCode
        {
            get => _parsedToggleKey;
            set
            {
                if (_parsedToggleKey == value && string.Equals(_data.ToggleKey, value.ToString(), StringComparison.OrdinalIgnoreCase))
                    return;
                _parsedToggleKey = value;
                _data.ToggleKey = value.ToString();
                SaveAndApply();
            }
        }

        internal static bool AutoRecast
        {
            get => _data.AutoRecast;
            set
            {
                if (_data.AutoRecast == value)
                    return;
                _data.AutoRecast = value;
                SaveAndApply();
            }
        }

        internal static bool MatchManualCastDistance
        {
            get => _data.MatchManualCastDistance;
            set
            {
                if (_data.MatchManualCastDistance == value)
                    return;
                _data.MatchManualCastDistance = value;
                SaveAndApply();
            }
        }

        internal static float DefaultCastPower
        {
            get => _data.DefaultCastPower;
            set
            {
                float clamped = Mathf.Round(Mathf.Clamp(value, MIN_CAST_POWER, MAX_CAST_POWER) * 100f) / 100f;
                if (Mathf.Approximately(_data.DefaultCastPower, clamped))
                    return;
                _data.DefaultCastPower = clamped;
                SaveAndApply();
            }
        }

        internal static bool ShowChatMessages
        {
            get => _data.ShowChatMessages;
            set
            {
                if (_data.ShowChatMessages == value)
                    return;
                _data.ShowChatMessages = value;
                SaveAndApply();
            }
        }

        internal static bool KeepFishingInBackground
        {
            get => _data.KeepFishingInBackground;
            set
            {
                if (_data.KeepFishingInBackground == value)
                    return;
                _data.KeepFishingInBackground = value;
                SaveAndApply();
            }
        }

        internal static void Load()
        {
            try
            {
                if (!API.ConfigFilesystem.FileExists(FILE_PATH))
                {
                    _data = new OptionsData();
                    Sanitize();
                    Save();
                    return;
                }

                byte[] bytes = API.ConfigFilesystem.Read(FILE_PATH);
                string json = Encoding.UTF8.GetString(bytes);
                OptionsData loaded = JsonConvert.DeserializeObject<OptionsData>(json);
                _data = loaded ?? new OptionsData();
                Sanitize();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{AutoFishMod.MOD_NAME}] Failed to load Options.json, using defaults: {ex.Message}");
                _data = new OptionsData();
                Sanitize();
                Save();
            }
        }

        internal static void ResetToDefaults()
        {
            _data = new OptionsData();
            Sanitize();
            Save();
            AutoFishMod.ApplyOptions(applyStartupEnabled: true);
            AutoFishMenu.RefreshAllOptions();
        }

        private static void Sanitize()
        {
            _data.DefaultCastPower = Mathf.Round(Mathf.Clamp(_data.DefaultCastPower, MIN_CAST_POWER, MAX_CAST_POWER) * 100f) / 100f;

            if (string.IsNullOrWhiteSpace(_data.ToggleKey) || !Enum.TryParse(_data.ToggleKey.Trim(), true, out _parsedToggleKey))
            {
                Debug.LogWarning($"[{AutoFishMod.MOD_NAME}] Invalid ToggleKey '{_data.ToggleKey}', falling back to F8.");
                _parsedToggleKey = KeyCode.F8;
                _data.ToggleKey = KeyCode.F8.ToString();
            }
            else
            {
                _data.ToggleKey = _parsedToggleKey.ToString();
            }
        }

        private static void SaveAndApply()
        {
            Save();
            AutoFishMod.ApplyOptions(applyStartupEnabled: false);
        }

        internal static void Save()
        {
            try
            {
                if (!API.ConfigFilesystem.DirectoryExists(AutoFishMod.MOD_NAME))
                {
                    API.ConfigFilesystem.CreateDirectory(AutoFishMod.MOD_NAME);
                }

                string json = JsonConvert.SerializeObject(_data, Formatting.Indented);
                API.ConfigFilesystem.Write(FILE_PATH, Encoding.UTF8.GetBytes(json));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{AutoFishMod.MOD_NAME}] Failed to save Options.json: {ex.Message}");
            }
        }

        private sealed class OptionsData
        {
            public bool EnabledByDefault { get; set; } = true;
            public string ToggleKey { get; set; } = "F8";
            public bool AutoRecast { get; set; } = true;
            public bool MatchManualCastDistance { get; set; } = true;
            public float DefaultCastPower { get; set; } = 0.55f;
            public bool ShowChatMessages { get; set; } = true;
            public bool KeepFishingInBackground { get; set; } = true;
        }
    }

    internal static class AutoFishMenu
    {
        private const int AUTOFISH_MENU_ID = 19942;
        private const string PUSH_BUTTON_OBJECT_NAME = "Go to AutoFish settings";
        private static readonly RadicalMenu.MenuType AutoFishMenuType = (RadicalMenu.MenuType)AUTOFISH_MENU_ID;

        private static readonly int[] CastPowerPercents =
        {
            15, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 75, 80, 85, 90, 95
        };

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
                GetCastPowerChoices,
                () => Mathf.Clamp(Mathf.RoundToInt(AutoFishOptions.DefaultCastPower * 20f) * 5, 15, 95),
                v => AutoFishOptions.DefaultCastPower = v / 100f,
                v => v + "%");

            AddToggleOption(
                modMenuScroll,
                toggleTemplate,
                "Chat Notifications",
                () => AutoFishOptions.ShowChatMessages,
                v => AutoFishOptions.ShowChatMessages = v);

            AddToggleOption(
                modMenuScroll,
                toggleTemplate,
                "Background Fishing",
                () => AutoFishOptions.KeepFishingInBackground,
                v => AutoFishOptions.KeepFishingInBackground = v);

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

            if (_gameplayMenu.menuOptions != null && _gameplayMenu.menuOptions.Count > 0 && !_gameplayMenu.menuOptions.Contains(_goToAutoFishButton))
            {
                int idx = Mathf.Clamp(_goToAutoFishButton.transform.GetSiblingIndex(), 0, _gameplayMenu.menuOptions.Count);
                _gameplayMenu.menuOptions.Insert(idx, _goToAutoFishButton);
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

        private static void AddCycleOption<T>(Transform scroll, RadicalMenuOption template, string label, Func<List<T>> choicesProvider, Func<T> getter, Action<T> setter, Func<T, string> formatter)
        {
            AutoFishCycleOption opt = CreateClonedOption<AutoFishCycleOption>(scroll, template, "AutoFish_" + label, label, isOnOffToggle: false);
            opt.Configure(
                () =>
                {
                    List<T> choices = choicesProvider();
                    T current = getter();
                    int idx = choices.IndexOf(current);
                    if (idx < 0) idx = 0;
                    return formatter(choices[idx]);
                },
                step =>
                {
                    List<T> choices = choicesProvider();
                    if (choices.Count == 0)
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

        private static void AddResetOption(Transform scroll, RadicalMenuOption pushTemplate)
        {
            CreateClonedOption<AutoFishResetOption>(scroll, pushTemplate, "AutoFish_ResetToDefaults", "Reset to Defaults", isOnOffToggle: false, extraSpacing: 0.4f);
        }

        private static List<int> GetCastPowerChoices()
        {
            return new List<int>(CastPowerPercents);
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

    internal abstract class AutoFishOptionBase : RadicalMenuOption
    {
        public abstract void RefreshValueText();

        public override void OnParentMenuActivation()
        {
            base.OnParentMenuActivation();
            RefreshValueText();
        }
    }

    internal sealed class AutoFishToggleOption : AutoFishOptionBase
    {
        private Func<bool> _getter;
        private Action<bool> _setter;
        private bool _hasLast;
        private bool _lastValue;

        internal void Configure(Func<bool> getter, Action<bool> setter)
        {
            _getter = getter;
            _setter = setter;
            RefreshValueText();
        }

        public override bool IsOn()
        {
            return _getter != null && _getter();
        }

        public override void OnActivated()
        {
            base.OnActivated();
            Toggle();
        }

        public override bool OnSkimRight()
        {
            Toggle();
            return true;
        }

        public override bool OnSkimLeft()
        {
            Toggle();
            return true;
        }

        public override void OnRightClicked(bool mod1, bool mod2)
        {
            Toggle();
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (_getter == null)
                return;

            bool current = _getter();
            if (!_hasLast || _lastValue != current)
            {
                RefreshValueText();
            }
        }

        private void Toggle()
        {
            if (_getter == null || _setter == null)
                return;

            _setter(!_getter());
            RefreshValueText();
        }

        public override void RefreshValueText()
        {
            if (_getter == null || valueText == null)
                return;

            bool val = _getter();
            _lastValue = val;
            _hasLast = true;
            valueText.localize = true;
            valueText.Render(val ? "on" : "off", false, true, true);
        }
    }

    internal sealed class AutoFishCycleOption : AutoFishOptionBase
    {
        private Func<string> _displayGetter;
        private Action<int> _stepper;
        private string _lastDisplay;

        internal void Configure(Func<string> displayGetter, Action<int> stepper)
        {
            _displayGetter = displayGetter;
            _stepper = stepper;
            RefreshValueText();
        }

        public override void OnActivated()
        {
            base.OnActivated();
            Step(1);
        }

        public override bool OnSkimRight()
        {
            Step(1);
            return true;
        }

        public override bool OnSkimLeft()
        {
            Step(-1);
            return true;
        }

        public override void OnRightClicked(bool mod1, bool mod2)
        {
            Step(-1);
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (_displayGetter == null)
                return;

            string current = _displayGetter();
            if (_lastDisplay != current)
            {
                RefreshValueText();
            }
        }

        private void Step(int delta)
        {
            if (_stepper == null)
                return;

            _stepper(delta);
            RefreshValueText();
        }

        public override void RefreshValueText()
        {
            if (_displayGetter == null || valueText == null)
                return;

            string display = _displayGetter();
            _lastDisplay = display;
            valueText.localize = false;
            valueText.Render(display, false, true, true);
        }
    }

    internal sealed class AutoFishKeybindOption : AutoFishOptionBase
    {
        private static readonly KeyCode[] BindableKeys = BuildBindableKeys();
        private static AutoFishKeybindOption _activeCapture;
        private static int _inputBlockUntilFrame = -1;

        private Func<KeyCode> _getter;
        private Action<KeyCode> _setter;
        private bool _isListening;
        private int _listenStartFrame = -1;
        private int _suppressActivateUntilFrame = -1;
        private string _lastDisplay;

        internal static bool IsCapturingInput =>
            (_activeCapture != null && _activeCapture._isListening)
            || Time.frameCount <= _inputBlockUntilFrame;

        internal static void CancelActiveCapture()
        {
            if (_activeCapture != null)
            {
                _activeCapture.StopListening(suppressMenuInput: false);
            }
            _activeCapture = null;
            _inputBlockUntilFrame = -1;
        }

        internal void Configure(Func<KeyCode> getter, Action<KeyCode> setter)
        {
            _getter = getter;
            _setter = setter;
            RefreshValueText();
        }

        public override bool CanBeDeselected()
        {
            return !_isListening && base.CanBeDeselected();
        }

        public override void OnActivated()
        {
            base.OnActivated();
            if (_isListening || Time.frameCount <= _suppressActivateUntilFrame)
                return;

            StartListening();
        }

        public override bool OnSkimLeft()
        {
            return _isListening;
        }

        public override bool OnSkimRight()
        {
            return _isListening;
        }

        public override void OnRightClicked(bool mod1, bool mod2)
        {
            if (_isListening)
            {
                StopListening(suppressMenuInput: true);
                return;
            }

            if (Time.frameCount <= _suppressActivateUntilFrame)
                return;

            // Right-clicking clears the keybind to Disabled.
            if (_setter != null)
            {
                _setter(KeyCode.None);
                RefreshValueText();
            }
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            if (_isListening)
            {
                StopListening(suppressMenuInput: false);
            }
        }

        protected override void Update()
        {
            base.Update();

            if (!_isListening || Time.frameCount <= _listenStartFrame)
                return;

            if (Input.GetKeyDown(KeyCode.Escape)
                || Input.GetKeyDown(KeyCode.Mouse0)
                || Input.GetKeyDown(KeyCode.Mouse1))
            {
                StopListening(suppressMenuInput: true);
                return;
            }

            for (int i = 0; i < BindableKeys.Length; i++)
            {
                KeyCode key = BindableKeys[i];
                if (Input.GetKeyDown(key))
                {
                    if (_setter != null)
                    {
                        _setter(key);
                    }
                    StopListening(suppressMenuInput: true);
                    return;
                }
            }
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (_isListening || _getter == null)
                return;

            string current = AutoFishMenu.FormatKeyCode(_getter());
            if (_lastDisplay != current)
            {
                RefreshValueText();
            }
        }

        private void StartListening()
        {
            if (_activeCapture != null && _activeCapture != this)
            {
                _activeCapture.StopListening(suppressMenuInput: false);
            }

            _isListening = true;
            _listenStartFrame = Time.frameCount;
            _activeCapture = this;
            RefreshValueText();
        }

        private void StopListening(bool suppressMenuInput)
        {
            _isListening = false;
            if (_activeCapture == this)
            {
                _activeCapture = null;
            }

            if (suppressMenuInput)
            {
                _inputBlockUntilFrame = Time.frameCount + 2;
                _suppressActivateUntilFrame = Time.frameCount + 2;
            }

            RefreshValueText();
        }

        public override void RefreshValueText()
        {
            if (valueText == null)
                return;

            string display = _isListening
                ? "Press a key..."
                : (_getter != null ? AutoFishMenu.FormatKeyCode(_getter()) : string.Empty);

            _lastDisplay = display;
            valueText.localize = false;
            valueText.Render(display, false, true, true);
        }

        private static KeyCode[] BuildBindableKeys()
        {
            List<KeyCode> list = new List<KeyCode>();
            Array allValues = Enum.GetValues(typeof(KeyCode));
            HashSet<int> seen = new HashSet<int>();

            for (int i = 0; i < allValues.Length; i++)
            {
                KeyCode key = (KeyCode)allValues.GetValue(i);
                int code = (int)key;

                if (key == KeyCode.None || key == KeyCode.Escape || key == KeyCode.Mouse0 || key == KeyCode.Mouse1)
                    continue;

                if (!seen.Add(code))
                    continue;

                // All keyboard keys (8..319), extra mouse buttons (Mouse2..Mouse6), and generic controller buttons (JoystickButton0..19).
                bool isKeyboard = code >= (int)KeyCode.Backspace && code <= (int)KeyCode.Menu;
                bool isExtraMouse = key >= KeyCode.Mouse2 && key <= KeyCode.Mouse6;
                bool isJoystick = key >= KeyCode.JoystickButton0 && key <= KeyCode.JoystickButton19;

                if (isKeyboard || isExtraMouse || isJoystick)
                {
                    list.Add(key);
                }
            }

            return list.ToArray();
        }
    }

    internal sealed class AutoFishResetOption : AutoFishOptionBase
    {
        public override void RefreshValueText()
        {
        }

        public override void OnActivated()
        {
            base.OnActivated();

            if (Manager.menu == null || Manager.menu.centerPopUpText == null)
            {
                AutoFishOptions.ResetToDefaults();
                return;
            }

            Manager.menu.centerPopUpText.StartNewDisplaySequence(
                "Reset AutoFish settings to defaults?",
                null,
                menuInputCooldown: true,
                fadeTime: 0f,
                staticTime: 1.5f,
                useUnscaledTime: true,
                yPosition: 0f,
                textBackgroundAlpha: 1f,
                localize: false,
                TextManager.FontFace.boldMedium,
                response =>
                {
                    if (response.IsCancel)
                        return;

                    AutoFishOptions.ResetToDefaults();
                },
                options: new List<string> { "cancelDialogue", "yes" },
                minWidth: 10f,
                backgroundAlpha: 0.9f,
                pauseGame: false);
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
