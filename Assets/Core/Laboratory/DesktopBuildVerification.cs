using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.XR;
using UnityEngine.XR.Management;

namespace WheelchairVR
{
    public sealed class DesktopBuildVerification : MonoBehaviour
    {
        private double deadline;
        private Keyboard keyboard;
        private Key pressed;
        private bool steer;
        private int thresholdEvents;
        private bool thresholdHaptic;
        private InputSettings.BackgroundBehavior previousBackgroundBehavior;

        private IEnumerator Start()
        {
            if (Application.isEditor || !Debug.isDebugBuild)
                yield break;

            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "-verify-futurift-emulator") >= 0)
            {
                GetComponent<GameSession>()?.StartDay();
                yield return VerifyEmulator();
                yield break;
            }

            if (Array.IndexOf(args, "-verify-wheelchair") < 0)
                yield break;

            GetComponent<GameSession>()?.StartDay();

            var chair = GetComponent<WheelchairController>();
            var motion = GetComponent<MotionFeedbackController>();
            var haptics = GetComponent<HapticFeedbackController>();
            var gameplay = GetComponent<GameplayEvents>();
            if (chair.Mode != WheelchairController.InputMode.Desktop || !CheckSimulation(haptics) ||
                XRGeneralSettings.Instance?.InitManagerOnStart == true ||
                XRGeneralSettings.Instance?.Manager?.activeLoader != null || !CheckSettings() || GetComponent<FuturiftMotionFeedback>().IsSending)
            {
                Fail("Desktop startup or settings validation");
                yield break;
            }

            Debug.Log("[VERIFY] PASS missing, malformed and valid bHaptics settings.");
            gameplay.Occurred += CountEvent;
            // Automated runs may start with the Player window out of focus.
            StartKeyboard();
            var apartmentDoor = GameObject.Find("Environment/Apartment")?.GetComponentInChildren<RouteDoor>();
            if (apartmentDoor != null)
            {
                // Start the standalone threshold smoke test at the apartment door.
                var leaf = apartmentDoor.GetComponent<BoxCollider>();
                var chairBody = chair.GetComponent<Rigidbody>();
                chairBody.position = apartmentDoor.transform.TransformPoint(new Vector3(leaf.center.x, -0.005f, -1.12f));
                chairBody.rotation = apartmentDoor.transform.rotation;
                keyboard.MakeCurrent();
                pressed = Key.E;
                yield return new WaitForSecondsRealtime(1.55f);
                pressed = Key.W;
            }

            deadline = Time.realtimeSinceStartupAsDouble + 16;

            float peakSpeed = 0f;
            float peakPitch = 0f;
            while (!thresholdHaptic && Time.realtimeSinceStartupAsDouble < deadline)
            {
                peakSpeed = Mathf.Max(peakSpeed, motion.Telemetry.PlanarSpeed);
                peakPitch = Mathf.Max(peakPitch, Mathf.Abs(motion.Intent.Pitch));
                yield return null;
            }

            if (!thresholdHaptic || thresholdEvents != 1 || peakSpeed < 1f ||
                peakPitch < 0.1f || !CheckSimulation(haptics))
            {
                Fail("Desktop motion/threshold: effect=" + haptics.LastRequestedEffect + " crossings=" +
                    thresholdEvents + " speed=" + peakSpeed.ToString("F3") + " pitch=" + peakPitch.ToString("F3"));
                yield break;
            }

            pressed = Key.Space;
            deadline = Time.realtimeSinceStartupAsDouble + 1.2;
            bool braking = false;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                braking |= motion.Telemetry.IsBraking;
                yield return null;
            }

            if (!braking || motion.Telemetry.PlanarSpeed > 0.15f || thresholdEvents != 1 || !CheckSimulation(haptics))
            {
                Fail("Desktop brake or repeated threshold");
                yield break;
            }

            gameplay.Occurred -= CountEvent;
            Debug.Log($"[VERIFY] PASS Desktop speed={peakSpeed:F3} pitch={peakPitch:F3} " +
                "thresholdEvents=1 haptic=threshold stopped=true simulation=true.");
            Debug.Log("[VERIFY] Requesting normal Player shutdown.");
            Application.Quit(0);
        }

        private static bool CheckSimulation(HapticFeedbackController haptics) =>
            !XRSettings.isDeviceActive && !haptics.IsSdkSession && !Bhaptics.SDK2.BhapticsSDK2.IsInitialized;

        private static bool CheckSettings()
        {
            string missingPath = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"), "LaboratorySettings.json");
            var missing = LaboratorySettings.Load(missingPath);
            var malformed = LaboratorySettings.Parse("{\"bhaptics\":");
            var incomplete = LaboratorySettings.Parse("{\"bhaptics\":{}}");
            return missing.HapticsIssue != null && malformed.HapticsIssue != null && incomplete.HapticsIssue != null;
        }

        private IEnumerator VerifyEmulator()
        {
            var chair = GetComponent<WheelchairController>();
            var haptics = GetComponent<HapticFeedbackController>();
            var session = GetComponent<GameSession>();
            var output = GetComponent<FuturiftMotionFeedback>();
            if (!session.IsRunning || chair.Mode != WheelchairController.InputMode.Desktop ||
                !CheckSimulation(haptics) || XRGeneralSettings.Instance?.Manager?.activeLoader != null || !output.IsSending)
            {
                Fail("Futurift verification requires isolated Desktop UDP: " + output.Status);
                yield break;
            }

            yield return new WaitForSecondsRealtime(0.35f);
            StartKeyboard();
            float pitchPeak = 0f;
            deadline = Time.realtimeSinceStartupAsDouble + 1.0;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                pitchPeak = Mathf.Max(pitchPeak, Mathf.Abs(output.Pitch));
                yield return null;
            }

            steer = true;
            float rollPeak = 0f;
            deadline = Time.realtimeSinceStartupAsDouble + 1.15;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                rollPeak = Mathf.Max(rollPeak, Mathf.Abs(output.Roll));
                yield return null;
            }
            session.Pause();
            int firstCount = output.PacketCount;
            yield return new WaitForSecondsRealtime(0.75f);
            if (session.State != DaySessionState.Paused || output.IsSending || firstCount < 8 ||
                output.PacketCount != firstCount || pitchPeak < 0.1f || rollPeak < 0.1f)
            {
                Fail($"Futurift axes or pause: pitch={pitchPeak:F3} roll={rollPeak:F3} packets={firstCount}.");
                yield break;
            }

            session.Resume();
            yield return new WaitForSecondsRealtime(0.65f);
            if (!session.IsRunning || output.PacketCount < 3)
            {
                Fail("Futurift resume.");
                yield break;
            }

            float timeScale = Time.timeScale;
            Time.timeScale = 0f;
            yield return new WaitForSecondsRealtime(0.45f);
            Time.timeScale = timeScale;
            int timeoutCount = output.PacketCount;
            if (output.IsSending || !output.Status.Contains("fresh telemetry"))
            {
                Fail("Futurift telemetry timeout.");
                yield break;
            }

            yield return new WaitForSecondsRealtime(0.28f);
            if (output.PacketCount != timeoutCount)
            {
                Fail("Futurift restarted without a session transition.");
                yield break;
            }

            session.Pause();
            session.AbandonDay();
            if (session.State != DaySessionState.MainMenu || output.IsSending)
            {
                Fail("Futurift end day.");
                yield break;
            }

            output.Intensity = 0f;
            session.StartDay();
            yield return new WaitForSecondsRealtime(0.65f);
            int neutralCount = output.PacketCount;
            bool neutral = output.Pitch == 0f && output.Roll == 0f;
            output.Intensity = 0.5f;
            bool scaled = false;
            deadline = Time.realtimeSinceStartupAsDouble + 1.2;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                scaled |= Mathf.Abs(output.Roll) > 0.035f && Mathf.Abs(output.Roll) <= 1.5f;
                yield return null;
            }

            if (!output.IsSending || neutralCount < 3 || !neutral || !scaled ||
                output.PacketCount <= neutralCount || !CheckSimulation(haptics))
            {
                Fail("Futurift new day or intensity.");
                yield break;
            }

            Debug.Log($"[VERIFY] PASS Futurift UDP first={firstCount} timeout={timeoutCount} newDay={output.PacketCount} " +
                "pitch=true roll=true pause=true resume=true timeout=true menu=true intensity=true.");
            Application.Quit(0);
        }

        private void StartKeyboard()
        {
            previousBackgroundBehavior = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            keyboard = InputSystem.AddDevice<Keyboard>();
            pressed = Key.W;
            InputSystem.onBeforeUpdate += QueueKey;
        }

        private void QueueKey() => InputSystem.QueueStateEvent(keyboard, steer
            ? new KeyboardState(pressed, Key.D)
            : new KeyboardState(pressed));

        private void CountEvent(MotionEvent kind, MotionTelemetry telemetry)
        {
            if (kind == MotionEvent.ThresholdCrossed)
            {
                thresholdEvents++;
                thresholdHaptic |= GetComponent<HapticFeedbackController>().LastRequestedEffect == "threshold";
            }
        }

        private void OnDisable()
        {
            if (keyboard != null)
            {
                InputSystem.onBeforeUpdate -= QueueKey;
                InputSystem.RemoveDevice(keyboard);
                InputSystem.settings.backgroundBehavior = previousBackgroundBehavior;
                keyboard = null;
                GetComponent<GameplayEvents>().Occurred -= CountEvent;
            }
        }

        private static void Fail(string reason)
        {
            Debug.LogError("[VERIFY] FAIL " + reason);
            Application.Quit(1);
        }
    }
}
