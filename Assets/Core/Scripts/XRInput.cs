using UnityEngine;
using UnityEngine.InputSystem;
using Unity.XR.CoreUtils;
using UnityEngine.XR;
using UnityEngine.XR.Management;
#if UNITY_EDITOR
using System.Collections;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
#endif

namespace WheelchairVR
{
    // Sample after XRI and the hands have updated tracking and selection.
    [DefaultExecutionOrder(30)]
    [DisallowMultipleComponent]
    public sealed class XRInput : MonoBehaviour, IWheelchairInput
    {
        [SerializeField] private InputActionReference thumbstick;
        [SerializeField, Range(0f, 0.95f)] private float deadZone = 0.12f;
        [SerializeField] private WheelchairXRHand leftHand;
        [SerializeField] private WheelchairXRHand rightHand;

#if UNITY_EDITOR
        [Header("Editor XR Simulation")]
        [SerializeField] private bool useEditorSimulator;
        [SerializeField] private GameObject simulatorPrefab;
        [System.NonSerialized] private XRInteractionSimulator simulator;
        [System.NonSerialized] private Transform simulatedTrackingSpace;
        private (Transform device, Vector3 position, Quaternion rotation, int siblingIndex)[] originalPoses;
        private bool leftGrip;
        private bool rightGrip;
#endif
        [System.NonSerialized] private InputAction ownedStick;

        private bool gameplayEnabled = true;
        private WheelchairCommand command;
        private bool applicationPaused;
        private Camera trackingCamera;
        private XRInputSubsystem diagnosticSubsystem;
        private bool originChanged;
        private bool loggedHeadPose;
        private Vector3 lastLoggedHead;
        private float nextShiftLogAt;

        internal bool NeedsJoystickRegrab { get; private set; }
        public WheelchairXRHand RightHand => rightHand;
        public static bool IsDisplayRunning => XRGeneralSettings.Instance?.Manager?.activeLoader
            ?.GetLoadedSubsystem<XRDisplaySubsystem>()?.running == true;

        public bool HasTrackedControl => isActiveAndEnabled && IsDisplayRunning && rightHand?.HasTracking == true &&
            InputDevices.GetDeviceAtXRNode(XRNode.Head).TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool tracked) && tracked;
        public bool IsSimulated
        {
            get
            {
#if UNITY_EDITOR
                return simulator != null;
#else
                return false;
#endif
            }
        }

        internal bool UsesSimulatorControls
        {
            get
            {
#if UNITY_EDITOR
                // The virtual devices are recreated when a new day starts.
                return useEditorSimulator && !IsDisplayRunning;
#else
                return false;
#endif
            }
        }

        public void SetGameplayEnabled(bool enabled)
        {
            if (gameplayEnabled && !enabled)
                NeedsJoystickRegrab = rightHand.HoldsJoystick;
            if (!enabled)
                ClearCommand();

            gameplayEnabled = enabled;
            leftHand.SetGameplayEnabled(enabled);
            rightHand.SetGameplayEnabled(enabled);
#if UNITY_EDITOR
            if (!enabled && simulator != null)
                ClearSimulatedGrips();
#endif
        }

        public void ResetSimulatorPose()
        {
#if UNITY_EDITOR
            if (simulator != null && isActiveAndEnabled)
                StartCoroutine(RestartSimulator());
#endif
        }

        private void OnEnable()
        {
            if (!Application.isPlaying || !TryGetComponent(out WheelchairController controller) ||
                controller.Mode != WheelchairController.InputMode.XR ||
                thumbstick == null || leftHand == null || rightHand == null)
                return;

#if UNITY_EDITOR
            if (useEditorSimulator)
            {
                var xr = XRGeneralSettings.Instance;
                if (xr != null && (xr.InitManagerOnStart || xr.Manager?.activeLoader != null))
                {
                    Debug.LogWarning("XR Simulation requires Initialize XR on Startup to be disabled.", this);
                    return;
                }

                if (simulator == null && (simulatorPrefab == null || !TryStartSimulator()))
                {
                    Debug.LogWarning("XR Simulation requires the XRI simulator prefab and a camera and controllers under the same XR tracking space.", this);
                    return;
                }
            }
#endif
            // The XRI InputActionManager owns the original action and its enable state.
            ownedStick = thumbstick.action.Clone();
            ownedStick.Enable();
            trackingCamera = GetComponentInChildren<Camera>();
            NeedsJoystickRegrab = applicationPaused = false;
            rightHand.JoystickReleased += ClearCommand;
            leftHand.enabled = true;
            rightHand.enabled = true;
#if UNITY_EDITOR
            if (simulator != null)
                StartCoroutine(StartSimulatedTracking(simulator));
#endif
        }

        private void OnDisable()
        {
            if (leftHand != null)
                leftHand.enabled = false;
            if (rightHand != null)
            {
                rightHand.JoystickReleased -= ClearCommand;
                rightHand.enabled = false;
            }

            ClearCommand();
            SetDiagnosticSubsystem(null);
            trackingCamera = null;
            NeedsJoystickRegrab = false;
            ownedStick?.Dispose();
            ownedStick = null;
#if UNITY_EDITOR
            StopAllCoroutines();
            StopSimulator();
#endif
        }

#if UNITY_EDITOR
        private IEnumerator RestartSimulator()
        {
            StopSimulator();
            // The package releases its singleton devices at end of frame.
            yield return null;
            if (isActiveAndEnabled && TryStartSimulator())
                StartCoroutine(StartSimulatedTracking(simulator));
        }

        private void StopSimulator()
        {
            if (simulator != null)
            {
                ClearSimulatedGrips();
                leftHand.UseSimulatedGrip(false);
                rightHand.UseSimulatedGrip(false);
                simulator.gameObject.SetActive(false);
                Destroy(simulator.gameObject);
                simulator = null;
            }

            if (simulatedTrackingSpace != null)
            {
                Transform trackingParent = simulatedTrackingSpace.parent;
                foreach (var pose in originalPoses)
                {
                    pose.device.SetParent(trackingParent, false);
                    pose.device.SetLocalPositionAndRotation(pose.position, pose.rotation);
                    pose.device.SetSiblingIndex(pose.siblingIndex);
                }

                Destroy(simulatedTrackingSpace.gameObject);
                simulatedTrackingSpace = null;
                originalPoses = null;
            }
        }

        private bool TryStartSimulator()
        {
            Transform head = GetComponentInChildren<Camera>()?.transform;
            Transform left = leftHand.transform;
            Transform right = rightHand.transform;
            if (head == null || head.parent == null || left.parent != head.parent || right.parent != head.parent ||
                !simulatorPrefab.TryGetComponent<XRInteractionSimulator>(out var prefab))
                return false;

            Transform trackingParent = head.parent;
            var devices = new[] { head, left, right };
            System.Array.Sort(devices, (a, b) => a.GetSiblingIndex().CompareTo(b.GetSiblingIndex()));
            originalPoses = new (Transform, Vector3, Quaternion, int)[devices.Length];
            for (int i = 0; i < devices.Length; i++)
            {
                var device = devices[i];
                originalPoses[i] = (device, device.localPosition, device.localRotation, device.GetSiblingIndex());
            }

            // The stock simulator writes tracking-local poses. Keep its seated frame under the chair's XR Origin.
            simulatedTrackingSpace = new GameObject("Seated Simulator Tracking Space").transform;
            simulatedTrackingSpace.SetParent(trackingParent, false);
            var tilt = Quaternion.Euler(25f, 0f, 0f);
            var seat = new Vector3(0f, 0f, -.11f);
            simulatedTrackingSpace.SetLocalPositionAndRotation(seat, tilt);
            head.SetParent(simulatedTrackingSpace, false);
            head.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

            // Keep the simulator's hand rest positions relative to the chair and its joystick.
            // The final arguments are the XRI controller defaults in tracking space.
            SetSimulatedHandRestPose(left, new Vector3(-.23f, .90f, .165f), new Vector3(-.10f, -.05f, .30f));
            SetSimulatedHandRestPose(right, new Vector3(.183f, .918f, .162f), new Vector3(.10f, -.05f, .30f));

            simulator = Instantiate(prefab);
            simulator.cameraTransform = head;
            simulator.leftControllerTransform = left;
            simulator.rightControllerTransform = right;
            simulator.usePointAndClick = false;
            simulator.gripInput.inputSourceMode = XRInputButtonReader.InputSourceMode.Unused;
            simulator.axis2DInput.inputSourceMode = XRInputValueReader.InputSourceMode.Unused;
            simulator.togglePrimary2DAxisTargetInput.inputSourceMode = XRInputButtonReader.InputSourceMode.Unused;
            simulator.toggleSecondary2DAxisTargetInput.inputSourceMode = XRInputButtonReader.InputSourceMode.Unused;
            simulator.cycleQuickActionInput.inputSourceMode = XRInputButtonReader.InputSourceMode.Unused;
            simulator.togglePerformQuickActionInput.inputSourceMode = XRInputButtonReader.InputSourceMode.Unused;
            leftHand.UseSimulatedGrip(true);
            rightHand.UseSimulatedGrip(true);
            simulator.bodyTranslateMultiplier = 2f;
#pragma warning disable CS0618 // XRI 3.6.1 exposes target selection through this setter.
            simulator.targetedDeviceInput = TargetedDevices.RightDevice;
#pragma warning restore CS0618
            return true;
        }

        internal void ToggleSimulatorGrips(bool toggleLeft, bool toggleRight)
        {
            if (simulator == null || !gameplayEnabled)
                return;

            if (toggleLeft)
                leftHand.SetSimulatedGrip(leftGrip = !leftGrip);
            if (toggleRight)
                rightHand.SetSimulatedGrip(rightGrip = !rightGrip);
        }

        internal static Vector2 SimulatedStick(bool forward, bool left, bool back, bool right)
        {
            float x = (right ? 1f : 0f) - (left ? 1f : 0f);
            float y = (forward ? 1f : 0f) - (back ? 1f : 0f);
            return Vector2.ClampMagnitude(new Vector2(x, y), 1f);
        }

        private void ClearSimulatedGrips()
        {
            leftGrip = rightGrip = false;
            leftHand.SetSimulatedGrip(false);
            rightHand.SetSimulatedGrip(false);
        }

        private IEnumerator StartSimulatedTracking(XRInteractionSimulator activeSimulator)
        {
            // Publish a tracking transition after the pose readers bind or Game View regains focus.
            SetSimulatedTracking(activeSimulator, false);
            yield return null;
            yield return null;
            if (activeSimulator != null && activeSimulator == simulator && Application.isFocused)
                SetSimulatedTracking(activeSimulator, true);
        }

        private static void SetSimulatedTracking(XRInteractionSimulator activeSimulator, bool tracked)
        {
            activeSimulator.hmdIsTracked = activeSimulator.leftControllerIsTracked = activeSimulator.rightControllerIsTracked = tracked;
            var state = tracked ? InputTrackingState.Position | InputTrackingState.Rotation : InputTrackingState.None;
            activeSimulator.hmdTrackingState = activeSimulator.leftControllerTrackingState =
                activeSimulator.rightControllerTrackingState = state;
        }

        private void SetSimulatedHandRestPose(Transform hand, Vector3 restPosition, Vector3 simulatedDefault)
        {
            var offset = new GameObject(hand.name + " Rest Offset").transform;
            offset.SetParent(simulatedTrackingSpace, false);
            var worldRestPosition = transform.TransformPoint(restPosition);
            offset.localPosition = simulatedTrackingSpace.InverseTransformPoint(worldRestPosition) - simulatedDefault;
            hand.SetParent(offset, false);
            hand.SetLocalPositionAndRotation(simulatedDefault, Quaternion.identity);
        }
#endif

        private void Update()
        {
#if UNITY_EDITOR
            var keyboard = Keyboard.current;
            if (simulator != null && Application.isFocused && keyboard != null)
                ToggleSimulatorGrips(keyboard.fKey.wasPressedThisFrame, keyboard.gKey.wasPressedThisFrame);
#endif
            command = SampleCommand();
        }

        public WheelchairCommand ReadCommand() => command;

        private WheelchairCommand SampleCommand()
        {
            if (!gameplayEnabled || applicationPaused || !Application.isFocused || ownedStick == null || !rightHand.HoldsJoystick ||
                (!IsSimulated && !HasTrackedControl))
                return default;

            NeedsJoystickRegrab = false;
#if UNITY_EDITOR
            if (simulator != null)
            {
                var keyboard = Keyboard.current;
                if (keyboard == null)
                    return default;

                Vector2 stick = SimulatedStick(keyboard.iKey.isPressed, keyboard.jKey.isPressed,
                    keyboard.kKey.isPressed, keyboard.lKey.isPressed);
                return WheelchairCommand.FromStick(stick, deadZone);
            }
#endif
            return WheelchairCommand.FromStick(ownedStick.ReadValue<Vector2>(), deadZone);
        }

        private void ClearCommand() => command = default;

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
                ClearCommand();
#if UNITY_EDITOR
            if (simulator == null)
                return;

            if (focused)
                StartCoroutine(StartSimulatedTracking(simulator));
            else
            {
                ClearSimulatedGrips();
                SetSimulatedTracking(simulator, false);
            }
#endif
        }

        private void OnApplicationPause(bool paused)
        {
            applicationPaused = paused;
            if (paused)
                ClearCommand();
        }

        private void LateUpdate()
        {
            if (Application.isEditor || trackingCamera == null)
                return;

            var subsystem = XRGeneralSettings.Instance?.Manager?.activeLoader?.GetLoadedSubsystem<XRInputSubsystem>();
            SetDiagnosticSubsystem(subsystem);
            if (!TryReadHeadPose(out Vector3 raw, out Vector3 local))
                return;

            if (!loggedHeadPose || originChanged)
            {
                string reason = originChanged ? "tracking origin updated (runtime)" : "first tracked head pose";
                LogHeadPose(reason, raw, local);
                loggedHeadPose = true;
                originChanged = false;
                lastLoggedHead = local;
                nextShiftLogAt = Time.unscaledTime + 2f;
            }
            else if (Time.unscaledTime >= nextShiftLogAt && (local - lastLoggedHead).sqrMagnitude >= .12f * .12f)
            {
                LogHeadPose($"head moved by {(local - lastLoggedHead).ToString("F3")} m in chair space", raw, local);
                lastLoggedHead = local;
                nextShiftLogAt = Time.unscaledTime + 2f;
            }
        }

        internal bool TryCenterSeat()
        {
            if (!IsDisplayRunning || trackingCamera == null || !Application.isFocused)
                return false;

            var subsystem = XRGeneralSettings.Instance?.Manager?.activeLoader?.GetLoadedSubsystem<XRInputSubsystem>();
            SetDiagnosticSubsystem(subsystem);
            var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            const InputTrackingState required = InputTrackingState.Position | InputTrackingState.Rotation;
            var cameraPose = trackingCamera.transform;
            var origin = trackingCamera.GetComponentInParent<XROrigin>();
            // Align from the current tracked pose already applied by TrackedPoseDriver.
            if (origin == null || origin.Camera != trackingCamera || !TryReadHeadPose(out Vector3 raw, out Vector3 before) ||
                !head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trackingState, out InputTrackingState state) ||
                (state & required) != required ||
                !head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.centerEyeRotation, out Quaternion rotation) ||
                !MotionTelemetry.IsFinite(raw) || !MotionTelemetry.IsFinite(before) ||
                !MotionTelemetry.IsFinite(new Vector3(rotation.x, rotation.y, rotation.z)) ||
                !MotionTelemetry.IsFinite(rotation.w) ||
                (cameraPose.localPosition - raw).sqrMagnitude > .01f * .01f ||
                Quaternion.Angle(cameraPose.localRotation, rotation) > 2f)
                return false;

            LogHeadPose("seat centering before", raw, before);
            if (!AlignSeat(origin, transform))
                return false;

            lastLoggedHead = transform.InverseTransformPoint(cameraPose.position);
            nextShiftLogAt = Time.unscaledTime + 2f;
            LogHeadPose("seat centering after", raw, lastLoggedHead);
            return true;
        }

        internal static bool AlignSeat(XROrigin origin, Transform chair)
        {
            var head = origin.Camera.transform;
            if (Vector3.ProjectOnPlane(head.forward, chair.up).sqrMagnitude < .01f)
                return false;

            Vector3 eyeTarget = chair.TransformPoint(new Vector3(0f, 1.17f, .065f));
            return origin.MatchOriginUpCameraForward(chair.up, chair.forward) &&
                origin.MoveCameraToWorldLocation(eyeTarget);
        }

        internal void LogDayStartHeadPose()
        {
            if (Application.isEditor || trackingCamera == null)
                return;

            if (TryReadHeadPose(out Vector3 raw, out Vector3 local))
                LogHeadPose("day start, chair reset", raw, local);
            else
                Debug.Log($"XR seat t={Time.realtimeSinceStartupAsDouble:F2}s: day start, chair reset, HMD pose unavailable.", this);
        }

        private void SetDiagnosticSubsystem(XRInputSubsystem next)
        {
            if (diagnosticSubsystem == next)
                return;

            if (diagnosticSubsystem != null)
                diagnosticSubsystem.trackingOriginUpdated -= OnTrackingOriginUpdated;

            diagnosticSubsystem = next;
            loggedHeadPose = originChanged = false;
            if (diagnosticSubsystem != null)
                diagnosticSubsystem.trackingOriginUpdated += OnTrackingOriginUpdated;
        }

        private void OnTrackingOriginUpdated(XRInputSubsystem _) => originChanged = true;

        private bool TryReadHeadPose(out Vector3 raw, out Vector3 local)
        {
            raw = local = default;
            if (diagnosticSubsystem?.running != true || !Application.isFocused)
                return false;

            var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (!head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool tracked) || !tracked)
                return false;

            if (!head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.centerEyePosition, out raw) &&
                !head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.devicePosition, out raw))
                return false;

            local = transform.InverseTransformPoint(trackingCamera.transform.position);
            return true;
        }

        private void LogHeadPose(string reason, Vector3 raw, Vector3 local)
        {
            Quaternion localRotation = Quaternion.Inverse(transform.rotation) * trackingCamera.transform.rotation;
            float yaw = Mathf.DeltaAngle(0f, localRotation.eulerAngles.y);
            Debug.Log($"XR seat t={Time.realtimeSinceStartupAsDouble:F2}s: {reason}; " +
                $"origin={diagnosticSubsystem.GetTrackingOriginMode()}, eyeTracking={raw.ToString("F3")} m, " +
                $"eyeChair={local.ToString("F3")} m, eyeRotationChair={localRotation.ToString("F4")}, eyeYawChair={yaw:F1} deg.", this);
        }
    }
}
