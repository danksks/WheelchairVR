using UnityEngine;

namespace WheelchairVR
{
    // Read after WheelchairController has sampled the solved state and gameplay observers have dispatched events.
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(WheelchairController), typeof(GameplayEvents), typeof(SimulatedMotionFeedback))]
    public sealed class MotionFeedbackController : MonoBehaviour
    {
        private readonly MotionFeedbackModel model = new MotionFeedbackModel();
        private WheelchairController wheelchair;
        private GameplayEvents gameplayEvents;
        private SimulatedMotionFeedback simulation;
        private IMotionFeedback sessionOutput;
        private bool sessionActive;

        public bool IsSessionActive => sessionActive;
        public MotionTelemetry Telemetry => wheelchair != null ? wheelchair.Telemetry : default;
        public MotionIntent Intent => simulation != null ? simulation.LastIntent : default;
        public MotionEvent? LastEvent { get; private set; }
        public bool IsOnRoughSurface => gameplayEvents != null && gameplayEvents.IsOnRoughSurface;
        public bool IsDesktop => wheelchair != null && wheelchair.Mode == WheelchairController.InputMode.Desktop;

        private void OnEnable()
        {
            wheelchair = GetComponent<WheelchairController>();
            gameplayEvents = GetComponent<GameplayEvents>();
            simulation = GetComponent<SimulatedMotionFeedback>();
            gameplayEvents.Occurred += HandleEvent;
            if (!TryGetComponent<GameSession>(out _))
                BeginSession();
        }

        private void OnDisable()
        {
            gameplayEvents.Occurred -= HandleEvent;
            EndSession();
        }

        public void SetSessionOutput(IMotionFeedback nextOutput)
        {
            if (ReferenceEquals(sessionOutput, nextOutput) || ReferenceEquals(simulation, nextOutput))
                return;

            sessionOutput?.EndSession();
            sessionOutput = nextOutput;
            if (sessionActive)
                sessionOutput?.BeginSession();
        }

        public void BeginSession()
        {
            if (!isActiveAndEnabled || sessionActive)
                return;

            model.Reset();
            LastEvent = null;
            simulation.BeginSession();
            sessionOutput?.BeginSession();
            sessionActive = true;
        }

        public void EndSession()
        {
            sessionActive = false;
            LastEvent = null;
            model.Reset();
            simulation?.EndSession();
            sessionOutput?.EndSession();
        }

        private void FixedUpdate()
        {
            if (!sessionActive)
                return;

            if (!wheelchair.isActiveAndEnabled || !simulation.IsSessionActive)
            {
                EndSession();
                return;
            }

            MotionIntent intent = model.Step(Telemetry, Time.fixedDeltaTime);
            simulation.Write(intent);
            sessionOutput?.Write(intent);
        }

        private void HandleEvent(MotionEvent motionEvent, MotionTelemetry telemetry)
        {
            if (!sessionActive)
                return;

            LastEvent = motionEvent;
            if (motionEvent == MotionEvent.ObstacleHit)
                model.ApplyImpact(telemetry, gameplayEvents.LastCollisionImpact);
        }
    }
}
