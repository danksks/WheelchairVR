using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(HapticFeedbackController), typeof(MotionDebugPanel))]
    public sealed class LaboratoryControls : MonoBehaviour
    {
        [SerializeField] private bool laboratoryBuild;

        private FuturiftMotionFeedback futurift;
        private HapticFeedbackController haptics;
        private MotionDebugPanel panel;
        private XRInput xrInput;
        private GameSession session;
        private BhapticsFeedback vest;
        private bool suspended;
        private int testIndex;

        private bool CanPlay() => !suspended && Application.isFocused && session?.IsRunning == true &&
            xrInput?.HasTrackedControl == true;

        private void OnEnable()
        {
            haptics = GetComponent<HapticFeedbackController>();
            panel = GetComponent<MotionDebugPanel>();
            futurift = GetComponent<FuturiftMotionFeedback>();
            xrInput = GetComponent<XRInput>();
            session = GetComponent<GameSession>();
            suspended = false;
            if (Application.isPlaying && !Application.isEditor && laboratoryBuild &&
                Application.platform == RuntimePlatform.WindowsPlayer &&
                Array.IndexOf(Environment.GetCommandLineArgs(), FuturiftMotionFeedback.EmulatorArgument) < 0)
            {
                var player = new Uri("ws://127.0.0.1:15881/v2/feedbacks?app_id=" +
                    Uri.EscapeDataString(Application.identifier) + "&app_name=" + Uri.EscapeDataString(Application.productName));
                vest = new BhapticsFeedback(player, CanPlay);
                vest.Tick(Time.unscaledTime);
            }
        }

        private void Update()
        {
            if (vest != null)
            {
                bool allowGameplay = CanPlay();
                if (allowGameplay && !haptics.IsSdkSession)
                    haptics.BeginSdkSession(vest);
                else if (!allowGameplay && haptics.IsSdkSession)
                    haptics.BeginSimulationSession();
                vest.Tick(Time.unscaledTime);
            }

            var keyboard = Keyboard.current;
            if (keyboard != null && Application.isFocused)
            {
                if (keyboard.f10Key.wasPressedThisFrame && !Application.isEditor)
                    Application.Quit();
                if (Application.isEditor)
                {
                    if (keyboard.f9Key.wasPressedThisFrame)
                        testIndex = (testIndex + 1) % HapticFeedbackController.EventIds.Count;
                    if (keyboard.f6Key.wasPressedThisFrame)
                        haptics.TestEffect(testIndex);
                    if (keyboard.f8Key.wasPressedThisFrame)
                        haptics.StopTestEffects();
                }
            }

            string input = laboratoryBuild ? (XRInput.IsDisplayRunning ? "XR / OpenXR active" : "XR / OpenXR inactive") :
                Application.isEditor ? "Editor" : "Desktop";
            string motion = futurift != null ? futurift.Status : "Futurift unavailable";
            if (futurift?.IsSending == true)
                motion += $"    Pitch {futurift.Pitch:F2}°    Roll {futurift.Roll:F2}°";
            string feedback = vest?.Status ?? "Simulation";
            if (vest?.LastRequestedEffect is string last)
                feedback += "  |  " + last;
            panel.SetOperatorStatus(input, motion, feedback,
                Application.isEditor ? $"F9 Next effect   F6 Test (Simulation)   F8 Stop   {HapticFeedbackController.EventIds[testIndex]}"
                    : laboratoryBuild ? "LAB feedback starts automatically" : "F10 Exit");
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
                StopGameplay();
        }

        private void OnApplicationPause(bool paused)
        {
            suspended = paused;
            if (paused)
                StopGameplay();
        }

        private void StopGameplay()
        {
            if (vest != null && haptics.IsSdkSession)
                haptics.BeginSimulationSession();
        }

        private void OnApplicationQuit() => CloseVest();
        private void OnDisable() => CloseVest();

        private void CloseVest()
        {
            StopGameplay();
            vest?.Dispose();
            vest = null;
        }
    }
}
