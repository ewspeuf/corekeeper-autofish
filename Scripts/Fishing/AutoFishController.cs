using System;
using PlayerEquipment;
using PlayerState;
using Unity.Entities;
using Unity.NetCode;
using UnityEngine;

namespace SimpleAutoFish
{
    internal static class AutoFishController
    {
        private const float PULL_UP_RECAST_THRESHOLD = 0.25f;
        private const float TENSION_PAUSE_THRESHOLD = 0.88f;
        private const float TENSION_RESUME_THRESHOLD = 0.65f;

        // Per-SendClientInputSystem.OnUpdate frame flags read by PlayerInput patches and Finalizer.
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
        private static float _lastManualCastRatio = AutoFishOptions.DEFAULT_CAST_POWER;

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
            _lastManualCastRatio = AutoFishOptions.DefaultCastPower;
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
            // so fishing works even when UI/health bar/inventory/map/unfocused window causes
            // SendClientInputSystem.OnUpdate to skip reading normal gameplay input.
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

            // When inventory/map blocks SendClientInputSystem, SendClientInputSystem never clears
            // ClientInputHistoryCD.secondInteractBlockedUntilRelease. Clear stale latches on release.
            if (!VirtualDown && em.HasComponent<ClientInputHistoryCD>(playerEntity))
            {
                ClientInputHistoryCD history = em.GetComponentData<ClientInputHistoryCD>(playerEntity);
                if (history.secondInteractBlockedUntilRelease
                    && (pc.inputModule == null || !pc.inputModule.IsButtonCurrentlyDown(PlayerInput.InputType.SECOND_INTERACT)))
                {
                    history.secondInteractBlockedUntilRelease = false;
                    em.SetComponentData(playerEntity, history);
                }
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

            // Only check EquipmentSlotCD.secondInteractBlockedUntilRelease (checked & cleared by EquipmentUpdateSystem
            // upon SecondInteract_Released). Do NOT check ClientInputHistoryCD.secondInteractBlockedUntilRelease,
            // because SendClientInputSystem leaves that latched whenever Inventory (TAB) or Map is open.
            bool secondInteractBlocked = false;
            bool isFishingRodSlot = true;
            if (em.HasComponent<EquipmentSlotCD>(playerEntity))
            {
                EquipmentSlotCD slotCD = em.GetComponentData<EquipmentSlotCD>(playerEntity);
                secondInteractBlocked = slotCD.secondInteractBlockedUntilRelease;
                isFishingRodSlot = slotCD.slotType == EquipmentSlotType.FishingRodSlot;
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
                        _lastManualCastRatio = Mathf.Clamp(castRatio, AutoFishOptions.MIN_CAST_POWER, AutoFishOptions.MAX_CAST_POWER);
                    }
                    return;
                }

                if (playerTryingToMove)
                {
                    _isAutoCasting = false;
                    return;
                }

                float targetRatio = AutoFishOptions.MatchManualCastDistance
                    ? Mathf.Clamp(_lastManualCastRatio, AutoFishOptions.MIN_CAST_POWER, AutoFishOptions.MAX_CAST_POWER)
                    : Mathf.Clamp(AutoFishOptions.DefaultCastPower, AutoFishOptions.MIN_CAST_POWER, AutoFishOptions.MAX_CAST_POWER);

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

                bool canAutoRecast = AutoFishOptions.AutoRecast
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
}
