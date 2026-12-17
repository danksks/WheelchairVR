using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR.Input;
using SelectExitEventArgs = UnityEngine.XR.Interaction.Toolkit.SelectExitEventArgs;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    public sealed class WheelchairXRHand : MonoBehaviour
    {
        private static readonly int Grip = Animator.StringToHash("Grip");
        private static readonly int Trigger = Animator.StringToHash("Trigger");
        private const InputTrackingState RequiredTracking =
            InputTrackingState.Position | InputTrackingState.Rotation;

        [SerializeField] private TrackedPoseDriver poseDriver;
        [SerializeField] private XRDirectInteractor interactor;
        [SerializeField] private Animator handModel;
        [SerializeField] private InputActionReference isTracked;
        [SerializeField] private XRSimpleInteractable joystick;
        [SerializeField] private Transform joystickGrip;

        [SerializeField, Range(0f, 1f)] private float joystickGripAmount = .70f;

        private AdaptiveAudio audio;
        private Vector3 freePosition;
        private Quaternion freeRotation;
        private HapticImpulsePlayer scanPulsePlayer;
        private InputActionReference scanHapticAction;
        private float scanPulseEndsAt;

        private bool gameplayEnabled = true;
        private XRInputButtonReader.InputSourceMode originalGripSource;

        internal event System.Action JoystickReleased;

        public bool HasTracking =>
            isTracked.action.activeControl?.device is XRController &&
            isTracked.action.IsPressed() &&
            ((InputTrackingState)poseDriver.trackingStateInput.action.ReadValue<int>() & RequiredTracking) == RequiredTracking;

        public void SetGameplayEnabled(bool enabled)
        {
            gameplayEnabled = enabled;
            if (!enabled)
            {
                StopScanPulse();
                interactor.enabled = false;
            }
        }

        internal void PulseScan()
        {
            if (Application.isEditor || !Application.isFocused || !gameplayEnabled || !HasTracking)
                return;

            var actionMap = isTracked.action.actionMap;
            if (scanPulsePlayer == null)
            {
                var hapticAction = actionMap.FindAction("Haptic Device");
                if (hapticAction == null)
                    return;

                scanHapticAction = InputActionReference.Create(hapticAction);
                scanPulsePlayer = gameObject.AddComponent<HapticImpulsePlayer>();
                scanPulsePlayer.hapticOutput.inputActionReference = scanHapticAction;
                scanPulsePlayer.hapticOutput.inputSourceMode = XRInputHapticImpulseProvider.InputSourceMode.InputActionReference;
            }

            const float duration = .06f;
            if (scanPulsePlayer.SendHapticImpulse(.28f, duration))
                scanPulseEndsAt = Time.unscaledTime + duration;
        }

        private void StopScanPulse()
        {
            if (Time.unscaledTime < scanPulseEndsAt && scanHapticAction != null)
                OpenXRInput.StopHaptics(scanHapticAction);

            scanPulseEndsAt = 0f;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
                StopScanPulse();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
                StopScanPulse();
        }

        private void OnApplicationQuit() => StopScanPulse();

        private void OnDestroy()
        {
            if (scanHapticAction != null)
                Destroy(scanHapticAction);
        }

        internal void UseSimulatedGrip(bool simulated)
        {
            if (simulated)
            {
                originalGripSource = interactor.selectInput.inputSourceMode;
                interactor.selectInput.inputSourceMode = XRInputButtonReader.InputSourceMode.ManualValue;
                interactor.selectInput.QueueManualState(false, 0f, false, false);
            }
            else
                interactor.selectInput.inputSourceMode = originalGripSource;
        }

        internal void SetSimulatedGrip(bool held) =>
            interactor.selectInput.QueueManualState(held, held ? 1f : 0f);

        public bool HoldsJoystick => isActiveAndEnabled && HasTracking && interactor.isActiveAndEnabled &&
            joystick != null && interactor.IsSelecting(joystick) && interactor.selectInput.ReadIsPerformed();

        private void OnEnable()
        {
            audio = GetComponentInParent<AdaptiveAudio>();
            freePosition = handModel.transform.localPosition;
            freeRotation = handModel.transform.localRotation;
            interactor.selectExited.AddListener(OnSelectExited);
            poseDriver.enabled = true;
        }

        private void OnSelectExited(SelectExitEventArgs args)
        {
            if (ReferenceEquals(args.interactableObject, joystick))
                JoystickReleased?.Invoke();
        }

        private void Update()
        {
            bool tracked = HasTracking;
            if (!tracked)
                StopScanPulse();
            // Unregistering the interactor cancels its selection in XRI.
            interactor.enabled = tracked && gameplayEnabled;
            handModel.gameObject.SetActive(tracked);
        }

        private void LateUpdate()
        {
            if (!HasTracking)
            {
                RestoreFreePose();
                return;
            }

            bool holding = HoldsJoystick;
            if (holding && handModel.transform.parent != joystickGrip)
            {
                handModel.transform.SetParent(joystickGrip, false);
                handModel.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                audio?.PlayJoystickGrip();
            }
            else if (!holding)
            {
                RestoreFreePose();
            }

            handModel.SetFloat(Grip, holding ? joystickGripAmount : interactor.selectInput.ReadValue());
            handModel.SetFloat(Trigger, interactor.activateInput.ReadValue());
        }

        private void OnDisable()
        {
            StopScanPulse();
            if (interactor != null)
            {
                interactor.enabled = false;
                interactor.selectExited.RemoveListener(OnSelectExited);
            }
            if (poseDriver != null)
                poseDriver.enabled = false;
            if (handModel != null)
            {
                RestoreFreePose();
                handModel.gameObject.SetActive(false);
            }
        }

        private void RestoreFreePose()
        {
            Transform model = handModel.transform;
            if (model.parent == transform)
                return;

            model.SetParent(transform, false);
            model.SetLocalPositionAndRotation(freePosition, freeRotation);
        }
    }
}
