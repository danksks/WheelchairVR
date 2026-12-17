using System;
using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using Futurift;
using Futurift.DataSenders;
using Futurift.Options;
using UnityEngine;

namespace WheelchairVR
{
    [DefaultExecutionOrder(110)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MotionFeedbackController))]
    public sealed class FuturiftMotionFeedback : MonoBehaviour, IMotionFeedback
    {
        private const int SendIntervalMs = 50;
        private const double SendInterval = SendIntervalMs / 1000d;
        private const double SampleTimeout = 0.25;
        private const double QuitNeutralTimeout = 2.0;
        private const float SdkPitchMin = -15f;
        private const float SdkPitchMax = 21f;
        private const float SdkRollMin = -18f;
        private const float SdkRollMax = 18f;
        private const float DefaultCommandRate = MotionCommandLimiter.Rate;
        private const float DefaultCommandAcceleration = MotionCommandLimiter.Acceleration;
        internal const string EmulatorArgument = "-futurift-emulator";

        [Header("UDP connection (50 ms)")]
        [SerializeField] private string ipAddress = "127.0.0.1";
        [SerializeField, Range(1, 65535)] private int udpPort = 6065;
        [Header("Game motion")]
        [Tooltip("Scales the game's motion effects on both axes.")]
        [SerializeField, Range(0f, 1f)] private float intensity = 1f;
        [Tooltip("Pitch amplitude of the game's cues in degrees.")]
        [SerializeField, Range(0f, -SdkPitchMin)] private float pitchDegrees = 2f;
        [Tooltip("Roll amplitude of the game's cues in degrees.")]
        [SerializeField, Range(0f, SdkRollMax)] private float rollDegrees = 3f;

        [Header("Game command smoothing (LAB)")]
        [Tooltip("Game command slew in degrees per second.")]
        [SerializeField, Min(0f)] private float maxRateDegPerSec = DefaultCommandRate;
        [Tooltip("Game command acceleration in degrees per second squared.")]
        [SerializeField, Min(0f)] private float maxAccelerationDegPerSec2 = DefaultCommandAcceleration;

        [Header("Desktop emulator axis directions")]
        [SerializeField] private bool invertPitch = true;
        [SerializeField] private bool invertRoll;

        [SerializeField, HideInInspector] private bool useLaboratoryProfile;

        private MotionFeedbackController motion;
        private GameSession session;
        private XRInput xrInput;
        private FutuRiftController encoder;
        private MotionIntent lastIntent;
        private float pitch, roll;
        private Vector2 commandSpeed;
        private double nextPacketAt, lastPacketAt, lastSampleAt, nextSerialCheckAt;
        private bool hasMotionSample;
        private bool waitingForInitialTracking;
        private bool menuRecoveryPending;
        private bool suspended;
        private bool quitAfterNeutral;
        private double quitDeadline;

        public string Status { get; private set; } = "Futurift: Simulation";
        internal bool IsSending => encoder != null;
        internal int PacketCount { get; private set; }
        internal float Intensity { get => intensity; set => intensity = Mathf.Clamp01(value); }
        internal float Pitch => pitch;
        internal float Roll => roll;

        public void SetBuildProfile(bool laboratory) => useLaboratoryProfile = laboratory;

        private bool IsLaboratoryPlayer => useLaboratoryProfile && Application.isPlaying && !Application.isEditor &&
            Application.platform == RuntimePlatform.WindowsPlayer;
        private bool HasLaboratoryControl => !suspended && Application.isFocused && xrInput?.HasTrackedControl == true;

        private void OnEnable()
        {
            motion = GetComponent<MotionFeedbackController>();
            session = GetComponent<GameSession>();
            xrInput = GetComponent<XRInput>();
            suspended = false;
            if (IsLaboratoryPlayer)
            {
                Application.wantsToQuit += WantsToQuit;
                RequestLaboratoryConnection("application startup");
            }
            motion.SetSessionOutput(this);
        }

        private void OnDisable()
        {
            Application.wantsToQuit -= WantsToQuit;
            motion?.SetSessionOutput(null);
            CloseSender("adapter disabled");
        }

        private void OnApplicationQuit() => CloseSender("application quit");

        private void OnApplicationFocus(bool focused)
        {
            if (!focused && encoder != null && !waitingForInitialTracking)
                StopForControlLoss("Futurift: UDP stopped after loss of focus.", session?.State, Time.realtimeSinceStartupAsDouble);
        }

        private void OnApplicationPause(bool paused)
        {
            suspended = paused;
            if (paused)
                StopWithStatus("Futurift: UDP stopped after application suspension.");
        }

        public void BeginSession()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (useLaboratoryProfile)
            {
                ResetMotionSample(now);
                if (IsLaboratoryPlayer && encoder == null)
                    RequestLaboratoryConnection("explicit session start or resume");
                return;
            }

            CloseSender("desktop session restarted");
            PacketCount = 0;
            Status = "Futurift: Simulation";
            if (!isActiveAndEnabled || !Application.isPlaying || Application.isEditor)
                return;

            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "-bhaptics-only") >= 0 || Array.IndexOf(args, EmulatorArgument) < 0)
                return;

            if (!TryReadEndpoint(out IPEndPoint endpoint))
            {
                Status = "Futurift: Desktop requires an IPv4 loopback endpoint.";
                return;
            }

            if (CheckEmulatorIsolation(now))
                OpenSender(endpoint, now, "desktop emulator session");
        }

        private void RequestLaboratoryConnection(string reason)
        {
            menuRecoveryPending = false;
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "-bhaptics-only") >= 0)
                return;
            if (Array.IndexOf(args, EmulatorArgument) >= 0)
            {
                Status = "Futurift: use the Desktop Player for the emulator.";
                return;
            }

            if (!TryReadEndpoint(out IPEndPoint endpoint))
            {
                Status = "Futurift: invalid IPv4 UDP endpoint.";
                Debug.LogWarning(Status);
                return;
            }

            OpenSender(endpoint, Time.realtimeSinceStartupAsDouble, reason);
        }

        private bool WantsToQuit()
        {
            if (encoder == null || !HasLaboratoryControl || (pitch == 0f && roll == 0f) ||
                Time.realtimeSinceStartupAsDouble - lastPacketAt > SampleTimeout)
            {
                quitAfterNeutral = false;
                CloseSender("application quit");
                return true;
            }

            if (!quitAfterNeutral)
            {
                quitAfterNeutral = true;
                quitDeadline = Time.realtimeSinceStartupAsDouble + QuitNeutralTimeout;
                ResetMotionSample(Time.realtimeSinceStartupAsDouble);
            }
            return false;
        }

        private bool TryReadEndpoint(out IPEndPoint endpoint)
        {
            endpoint = null;
            if (!IPAddress.TryParse(ipAddress, out IPAddress address) || address.AddressFamily != AddressFamily.InterNetwork ||
                udpPort < 1 || udpPort > 65535 || (!useLaboratoryProfile && !IPAddress.IsLoopback(address)))
                return false;

            byte firstOctet = address.GetAddressBytes()[0];
            if (firstOctet == 0 || firstOctet >= 224)
                return false;

            endpoint = new IPEndPoint(address, udpPort);
            return true;
        }

        private void OpenSender(IPEndPoint endpoint, double now, string reason)
        {
            var udp = new UdpOptions { ip = endpoint.Address.ToString(), port = endpoint.Port };
            var output = new UdpPortSender(udp);
            try
            {
                output.Start();
                encoder = new FutuRiftController(output);
                nextPacketAt = now + SendInterval;
                lastPacketAt = now;
                PacketCount = 0;
                ResetMotionSample(now);
                waitingForInitialTracking = useLaboratoryProfile;
                Status = waitingForInitialTracking ? "Futurift: UDP open, waiting for OpenXR tracking." : "Futurift: UDP ready";
                Debug.Log($"Futurift: UDP opened to {endpoint} ({reason}).");
            }
            catch (SocketException e)
            {
                output.Stop();
                Status = "Futurift: UDP open failed (" + e.SocketErrorCode + ").";
                Debug.LogWarning($"{Status} Endpoint {endpoint}, reason: {reason}.");
            }
        }

        public void Write(MotionIntent intent)
        {
            if (encoder == null || waitingForInitialTracking || quitAfterNeutral || !motion.Telemetry.HasSample)
                return;

            hasMotionSample = true;
            lastSampleAt = Time.realtimeSinceStartupAsDouble;
            if (useLaboratoryProfile)
            {
                lastIntent = intent;
                return;
            }

            Vector2 limits = CommandLimits();
            var target = new Vector2(intent.Pitch * limits.x * (invertPitch ? -1f : 1f),
                intent.Roll * limits.y * (invertRoll ? -1f : 1f));
            var angles = MotionCommandLimiter.Step(new Vector2(pitch, roll), target * Mathf.Clamp01(intensity),
                limits, ref commandSpeed, Time.fixedDeltaTime);
            pitch = angles.x;
            roll = angles.y;
        }

        private void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (useLaboratoryProfile)
            {
                if (IsLaboratoryPlayer)
                    UpdateLaboratory(now, HasLaboratoryControl, session?.State, motion.IsSessionActive);
                return;
            }

            if (encoder == null || (now >= nextSerialCheckAt && !CheckEmulatorIsolation(now)))
                return;
            if (now - lastSampleAt > SampleTimeout)
            {
                StopWithStatus("Futurift: UDP stopped after loss of fresh telemetry.");
                return;
            }
            if (!hasMotionSample || now < nextPacketAt)
                return;

            nextPacketAt = now - nextPacketAt >= SendInterval ? now + SendInterval : nextPacketAt + SendInterval;
            SendPose(now, "Futurift: UDP sent");
        }

        private void UpdateLaboratory(double now, bool hasControl, DaySessionState? state, bool motionActive)
        {
            if (encoder == null)
            {
                if (menuRecoveryPending && hasControl && state == DaySessionState.MainMenu)
                    RequestLaboratoryConnection("main menu control restored");
                return;
            }
            if (waitingForInitialTracking)
            {
                if (!hasControl)
                    return;
                waitingForInitialTracking = false;
                lastPacketAt = now;
                nextPacketAt = now + SendInterval;
                ResetMotionSample(now);
            }

            if (!hasControl)
            {
                StopForControlLoss("Futurift: UDP stopped after loss of XR tracking.", state, now);
                return;
            }
            if (now - lastPacketAt > SampleTimeout)
            {
                StopWithStatus("Futurift: UDP stopped after a gameplay update timeout.");
                return;
            }

            bool gameplay = state == DaySessionState.Running && !quitAfterNeutral;
            if (gameplay && (!motionActive || now - lastSampleAt > SampleTimeout))
            {
                StopWithStatus("Futurift: UDP stopped after loss of fresh telemetry.");
                return;
            }
            if (quitAfterNeutral && now >= quitDeadline)
            {
                StopWithStatus("Futurift: shutdown neutral timeout.");
                return;
            }
            if (now < nextPacketAt)
                return;

            // The first pose is neutral. During a day, drive only from fresh motion samples.
            bool useMotionSample = gameplay && hasMotionSample && PacketCount > 0;
            if (PacketCount > 0)
            {
                float dt = (float)Math.Min(SendInterval, now - lastPacketAt);
                MotionIntent intent = useMotionSample ? lastIntent : default;
                Vector2 angles = MoveLaboratoryCommand(new Vector2(pitch, roll), intent, ref commandSpeed, dt);
                pitch = angles.x;
                roll = angles.y;
            }

            nextPacketAt = now + SendInterval;
            bool neutral = pitch == 0f && roll == 0f;
            string commandState = useMotionSample ? "gameplay" : neutral ? "neutral command" : "returning to neutral";
            if (SendPose(now, "Futurift: LAB UDP " + commandState + " (no receiver ACK).") && quitAfterNeutral && neutral)
                FinishQuit();
        }

        private bool SendPose(double now, string status)
        {
            try
            {
                // Both axes use the same sample and the same socket. The SDK timer stays stopped.
                encoder.SendPose(pitch, roll);
                lastPacketAt = now;
                PacketCount++;
                if (useLaboratoryProfile && Status != status)
                    Debug.Log(status);
                Status = status;
                return true;
            }
            catch (SocketException e)
            {
                StopWithStatus("Futurift: UDP send failed (" + e.SocketErrorCode + ").");
                return false;
            }
        }

        private void StopForControlLoss(string status, DaySessionState? state, double now)
        {
            // Only a previously neutral main menu may recover automatically. UDP carries no E-stop reset.
            bool canRecover = useLaboratoryProfile && state == DaySessionState.MainMenu &&
                !quitAfterNeutral && !suspended && pitch == 0f && roll == 0f && now - lastPacketAt <= SampleTimeout;
            StopWithStatus(status);
            menuRecoveryPending = canRecover;
        }

        private void StopWithStatus(string status)
        {
            CloseSender(status);
            Status = status;
            if (quitAfterNeutral)
                FinishQuit();
        }

        private bool CheckEmulatorIsolation(double now)
        {
            nextSerialCheckAt = now + 1;
            try
            {
                if (SerialPort.GetPortNames().Length == 0)
                    return true;

                StopWithStatus("Futurift: emulator blocked (COM port detected).");
            }
            catch (Exception)
            {
                StopWithStatus("Futurift: emulator blocked (COM ports could not be checked).");
            }

            return false;
        }

        private Vector2 CommandLimits() => new Vector2(
            Mathf.Clamp(FiniteAmplitude(pitchDegrees), 0f, Mathf.Min(-SdkPitchMin, SdkPitchMax)),
            Mathf.Clamp(FiniteAmplitude(rollDegrees), 0f, Mathf.Min(-SdkRollMin, SdkRollMax)));

        private static float FiniteAmplitude(float degrees) =>
            float.IsNaN(degrees) || float.IsInfinity(degrees) ? 0f : degrees;

        private Vector2 MoveLaboratoryCommand(Vector2 angles, MotionIntent intent, ref Vector2 speed, float dt)
        {
            Vector2 limits = CommandLimits();
            Vector2 target = MotionCommandLimiter.LaboratoryTarget(intent, limits, intensity);
            float rate = maxRateDegPerSec > 0f && !float.IsInfinity(maxRateDegPerSec)
                ? maxRateDegPerSec : DefaultCommandRate;
            float acceleration = maxAccelerationDegPerSec2 > 0f && !float.IsInfinity(maxAccelerationDegPerSec2)
                ? maxAccelerationDegPerSec2 : DefaultCommandAcceleration;
            return MotionCommandLimiter.Step(angles, target, limits, ref speed, dt, rate, acceleration);
        }

        public void EndSession()
        {
            if (useLaboratoryProfile)
                ResetMotionSample(Time.realtimeSinceStartupAsDouble);
            else
                CloseSender("desktop session ended");
        }

        private void ResetMotionSample(double now)
        {
            hasMotionSample = false;
            lastIntent = default;
            lastSampleAt = now;
        }

        private void CloseSender(string reason)
        {
            waitingForInitialTracking = false;
            menuRecoveryPending = false;
            var previous = encoder;
            encoder = null;
            pitch = roll = 0f;
            commandSpeed = Vector2.zero;
            if (previous != null)
            {
                previous.Stop();
                Status = "Futurift: UDP stopped";
                Debug.Log($"Futurift: UDP closed. Reason: {reason}");
            }
        }

        private void FinishQuit()
        {
            quitAfterNeutral = false;
            CloseSender("application quit after neutral");
            Application.Quit();
        }
    }
}
