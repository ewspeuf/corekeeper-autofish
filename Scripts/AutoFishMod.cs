using System;
using HarmonyLib;
using PlayerEquipment;
using PlayerState;
using PugMod;
using Unity.Entities;
using Unity.NetCode;
using UnityEngine;

namespace SimpleAutoFish
{
    public class AutoFishMod : IMod
    {
        public const string MOD_NAME = "SimpleAutoFish";
        public const string MOD_VERSION = "1.3.1.2-1.0";

        private static IConfigEntry<bool> _cfgEnabledByDefault;
        private static IConfigEntry<string> _cfgToggleKey;
        private static IConfigEntry<bool> _cfgAutoRecast;
        private static IConfigEntry<bool> _cfgMatchManualCastDistance;
        private static IConfigEntry<float> _cfgDefaultCastPower;
        private static IConfigEntry<bool> _cfgShowChatMessages;
        private static IConfigEntry<bool> _cfgKeepFishingInBackground;

        private static KeyCode _toggleKey = KeyCode.F8;
        private static PugMod.MemberInfo _chatRenderTextMember;
        private static PugMod.MemberInfo _chatTextInputActiveMember;
        private static bool _chatMembersSearched;

        internal static bool Enabled = true;
        internal static bool AutoRecast = true;
        internal static bool MatchManualCastDistance = true;
        internal static float DefaultCastPower = 0.55f;
        internal static bool ShowChatMessages = true;
        internal static bool KeepFishingInBackground = true;

        public void EarlyInit()
        {
            Debug.Log($"[{MOD_NAME}] v{MOD_VERSION} loading...");
            LoadConfig();
        }

        public void Init()
        {
            AutoFishController.ResetAll();
            if (KeepFishingInBackground)
            {
                Application.runInBackground = true;
            }
            Debug.Log($"[{MOD_NAME}] Ready. Enabled={Enabled}, ToggleKey={_toggleKey}, AutoRecast={AutoRecast}, Background={KeepFishingInBackground}");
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

            if (_toggleKey == KeyCode.None || !Input.GetKeyDown(_toggleKey))
                return;

            if (Manager.main == null || Manager.main.player == null)
                return;

            if (Manager.menu != null && (Manager.menu.IsAnyMenuActive() || Manager.menu.isConsoleActive))
                return;

            if (IsChatTyping())
                return;

            Enabled = !Enabled;
            if (!Enabled)
            {
                AutoFishController.ResetSession();
            }

            string status = Enabled ? "ON" : "OFF";
            Debug.Log($"[{MOD_NAME}] AutoFish {status}");
            ShowStatusMessage($"[AutoFish] {status}");
        }

        private static void LoadConfig()
        {
            try
            {
                _cfgEnabledByDefault = API.Config.Register(
                    MOD_NAME,
                    "General",
                    "Start with AutoFish enabled when the game launches.",
                    "EnabledByDefault",
                    true);

                _cfgToggleKey = API.Config.Register(
                    MOD_NAME,
                    "General",
                    "Unity KeyCode used to toggle AutoFish on/off (e.g. F8, F9, K).",
                    "ToggleKey",
                    "F8");

                _cfgAutoRecast = API.Config.Register(
                    MOD_NAME,
                    "General",
                    "Automatically recast the fishing rod after catching a fish or item.",
                    "AutoRecast",
                    true);

                _cfgMatchManualCastDistance = API.Config.Register(
                    MOD_NAME,
                    "Casting",
                    "Reuse the throw power from your last manual cast when auto-recasting.",
                    "MatchManualCastDistance",
                    true);

                _cfgDefaultCastPower = API.Config.Register(
                    MOD_NAME,
                    "Casting",
                    "Fallback cast power ratio (0.15 to 0.95) when MatchManualCastDistance is off.",
                    "DefaultCastPower",
                    0.55f);

                _cfgShowChatMessages = API.Config.Register(
                    MOD_NAME,
                    "General",
                    "Show a local chat notification when toggling AutoFish.",
                    "ShowChatMessages",
                    true);

                _cfgKeepFishingInBackground = API.Config.Register(
                    MOD_NAME,
                    "General",
                    "Keep the game running and prevent auto-pausing on focus loss while fishing.",
                    "KeepFishingInBackground",
                    true);

                Enabled = _cfgEnabledByDefault.Value;
                AutoRecast = _cfgAutoRecast.Value;
                MatchManualCastDistance = _cfgMatchManualCastDistance.Value;
                DefaultCastPower = Mathf.Clamp(_cfgDefaultCastPower.Value, 0.15f, 0.95f);
                ShowChatMessages = _cfgShowChatMessages.Value;
                KeepFishingInBackground = _cfgKeepFishingInBackground.Value;

                if (!Enum.TryParse(_cfgToggleKey.Value, true, out _toggleKey))
                {
                    Debug.LogWarning($"[{MOD_NAME}] Invalid ToggleKey '{_cfgToggleKey.Value}', falling back to F8.");
                    _toggleKey = KeyCode.F8;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{MOD_NAME}] Failed to load config, using defaults: {ex.Message}");
                Enabled = true;
                AutoRecast = true;
                MatchManualCastDistance = true;
                DefaultCastPower = 0.55f;
                ShowChatMessages = true;
                KeepFishingInBackground = true;
                _toggleKey = KeyCode.F8;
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
}
