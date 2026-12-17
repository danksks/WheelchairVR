using System;
using UnityEngine;

namespace WheelchairVR
{
    public enum DaySessionState { MainMenu, Running, Paused, Controls, Recovery, Success }

    [DefaultExecutionOrder(-50)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(WheelchairController), typeof(EverydayRoute))]
    public sealed class GameSession : MonoBehaviour
    {
        [SerializeField, Min(.1f)] private float successSeconds = 3f;

        private WheelchairController chair;
        private EverydayRoute route;
        private XRInput xr;
        private MotionFeedbackController motion;
        private HapticFeedbackController haptics;
        private GameplayEvents gameplay;
        private RouteDoor[] doors;
        private Pose initialPose;
        private bool seatCentered;
        internal bool WaitingForSeatTracking { get; private set; }
        private float successUntil;

        public DaySessionState State { get; private set; }
        public bool IsRunning => State == DaySessionState.Running;
        public event Action StateChanged;

        private void OnEnable()
        {
            chair = GetComponent<WheelchairController>();
            route = GetComponent<EverydayRoute>();
            xr = GetComponent<XRInput>();
            motion = GetComponent<MotionFeedbackController>();
            haptics = GetComponent<HapticFeedbackController>();
            gameplay = GetComponent<GameplayEvents>();
            doors = FindObjectsByType<RouteDoor>();
            initialPose = new Pose(transform.position, transform.rotation);
            seatCentered = WaitingForSeatTracking = false;
            route.DayCompletedSuccessfully += CompleteDay;
            SetState(DaySessionState.MainMenu);
        }

        private void OnDisable()
        {
            if (route != null)
                route.DayCompletedSuccessfully -= CompleteDay;
            StopFeedback();
        }

        private void OnApplicationQuit() => StopFeedback();

        private void OnApplicationFocus(bool focused)
        {
            if (!focused && !Application.isEditor)
                Pause();
        }

        private void Update() => AdvanceSuccess(Time.unscaledTime);

        internal void AdvanceSuccess(float unscaledTime)
        {
            if (State == DaySessionState.Success && unscaledTime >= successUntil)
                SetState(DaySessionState.MainMenu);
        }

        public void StartDay()
        {
            if (State != DaySessionState.MainMenu)
                return;

            chair.ResetDayPose(initialPose);
            if (!seatCentered && chair.Mode == WheelchairController.InputMode.XR && !xr.UsesSimulatorControls)
            {
                seatCentered = xr.TryCenterSeat();
                WaitingForSeatTracking = !seatCentered;
                if (WaitingForSeatTracking)
                    return;
            }

            xr.ResetSimulatorPose();
            gameplay.ResetSession();
            route.ResetProgress();
            foreach (RouteDoor door in doors)
                door.ResetDoor();

            Physics.SyncTransforms();
            xr.LogDayStartHeadPose();
            SetState(DaySessionState.Running);
        }

        public void TogglePause()
        {
            if (IsRunning)
                Pause();
            else if (State == DaySessionState.Paused)
                Resume();
            else if (State == DaySessionState.Controls || State == DaySessionState.Recovery)
                BackToPause();
        }

        public void Pause()
        {
            if (IsRunning)
                SetState(DaySessionState.Paused);
        }

        public void Resume()
        {
            if (State == DaySessionState.Paused)
                SetState(DaySessionState.Running);
        }

        public void ShowControls()
        {
            if (State == DaySessionState.Paused)
                SetState(DaySessionState.Controls);
        }

        public void ShowRecovery()
        {
            if (State == DaySessionState.Paused)
                SetState(DaySessionState.Recovery);
        }

        public void BackToPause()
        {
            if (State == DaySessionState.Controls || State == DaySessionState.Recovery)
                SetState(DaySessionState.Paused);
        }

        public void AbandonDay()
        {
            if (State == DaySessionState.Paused)
                SetState(DaySessionState.MainMenu);
        }

        public void Quit()
        {
            if (State != DaySessionState.MainMenu)
                return;

            StopFeedback();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void CompleteDay()
        {
            if (!IsRunning)
                return;

            successUntil = Time.unscaledTime + successSeconds;
            SetState(DaySessionState.Success);
        }

        private void SetState(DaySessionState next)
        {
            State = next;
            bool playing = IsRunning;
            if (!playing)
                StopFeedback();

            route.SetGameplayEnabled(playing);
            xr.SetGameplayEnabled(playing);
            chair.SetDrivingEnabled(playing);
            foreach (RouteDoor door in doors)
                door.GameplayEnabled = playing;
            if (playing)
            {
                motion.BeginSession();
                haptics.BeginSimulationSession();
            }

            StateChanged?.Invoke();
        }

        private void StopFeedback()
        {
            if (motion != null)
                motion.EndSession();
            if (haptics != null)
                haptics.EndSession();
        }
    }
}
