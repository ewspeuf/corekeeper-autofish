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
            if (KeepFishingInBackground)
            {
                Application.runInBackground = true;
            }
            Debug.Log($"[{MOD_NAME}] Ready. Enabled={Enabled}, ToggleKey={ToggleKey}, AutoRecast={AutoRecast}, Background={KeepFishingInBackground}");
        }

        public void Shutdown()
        {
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
}
