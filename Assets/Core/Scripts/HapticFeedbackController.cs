using System;
using System.Collections.Generic;
using UnityEngine;

namespace WheelchairVR
{
    [DefaultExecutionOrder(90)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(GameplayEvents))]
    public sealed class HapticFeedbackController : MonoBehaviour
    {
        private const string Acceleration = "acceleration";
        private const string Braking = "braking";
        private const string Threshold = "threshold";
        private const string RoughSurface = "rough_surface";
        private const string Collision = "collision";
        private const string TrashDisposed = "trash_disposed";
        private const string ProductScanned = "product_scanned";

        public static IReadOnlyList<string> EventIds { get; } = Array.AsReadOnly(new[]
        {
            Acceleration, Braking, Threshold, RoughSurface, Collision, TrashDisposed, ProductScanned
        });

        private readonly SimulatedHapticFeedback simulation = new SimulatedHapticFeedback();
        private GameplayEvents gameplayEvents;
        private WheelchairController wheelchair;
        private IHapticFeedback output;
        private bool braking;
        private bool roughPlaying;
        private float nextRumbleAt;
        private float nextCollisionAt;

        public bool IsSessionActive => output != null;
        public string LastRequestedEffect => output?.LastRequestedEffect;
        public bool IsSdkSession => output != null && !ReferenceEquals(output, simulation);

        private void OnEnable()
        {
            gameplayEvents = GetComponent<GameplayEvents>();
            wheelchair = GetComponent<WheelchairController>();
            gameplayEvents.Occurred += HandleEvent;
            if (!TryGetComponent<GameSession>(out _))
                BeginSimulationSession();
        }

        private void OnDisable()
        {
            gameplayEvents.Occurred -= HandleEvent;
            EndSession();
        }

        public void BeginSimulationSession()
        {
            EndSession();
            if (isActiveAndEnabled && (!TryGetComponent<GameSession>(out var session) || session.IsRunning))
                output = simulation;
        }

        // The opt-in laboratory or Visualizer entry point owns and verifies the SDK.
        public bool BeginSdkSession(IHapticFeedback sdkOutput)
        {
            if (sdkOutput == null)
                throw new ArgumentNullException(nameof(sdkOutput));

            if (!Application.isPlaying || !isActiveAndEnabled ||
                (TryGetComponent<GameSession>(out var session) && !session.IsRunning))
                return false;

            EndSession();
            output = sdkOutput;
            return true;
        }

        public void EndSession()
        {
            IHapticFeedback previous = output;
            output = null;
            braking = roughPlaying = false;
            nextRumbleAt = nextCollisionAt = 0f;
            previous?.Stop();
        }

        public bool TestEffect(int index)
        {
            if (output == null || index < 0 || index >= EventIds.Count)
                return false;

            output.Play(EventIds[index], .65f);
            return true;
        }

        public void StopTestEffects()
        {
            output?.Stop();
            roughPlaying = false;
        }

        private void FixedUpdate()
        {
            if (output != null && wheelchair != null)
                UpdateMotion(wheelchair.Telemetry, gameplayEvents.IsOnRoughSurface, Time.unscaledTime, gameplayEvents.RoughSurfaceIntensity);
        }

        internal void UpdateMotion(MotionTelemetry telemetry, bool onRoughSurface, float now, float roughIntensity = .65f)
        {
            if (output == null)
                return;

            float deceleration = telemetry.HasSample && telemetry.IsGrounded && Mathf.Abs(telemetry.ForwardSpeed) > .14f
                ? -telemetry.LongitudinalAcceleration * Mathf.Sign(telemetry.ForwardSpeed) : 0f;
            bool slowing = deceleration >= (braking ? .28f : .52f);
            if (slowing && !braking)
                output.Play(Braking, Intensity(deceleration, .52f, 3.2f));
            braking = slowing;

            bool rumble = telemetry.HasSample && telemetry.IsGrounded && onRoughSurface && telemetry.PlanarSpeed >= .08f;
            if (!rumble)
            {
                if (roughPlaying)
                    output.StopEffect(RoughSurface);
                roughPlaying = false;
            }
            else if (now >= nextRumbleAt)
            {
                output.Play(RoughSurface, roughIntensity);
                roughPlaying = true;
                nextRumbleAt = now + 1f;
            }
        }

        private void HandleEvent(MotionEvent motionEvent, MotionTelemetry telemetry)
        {
            if (output == null)
                return;

            switch (motionEvent)
            {
                case MotionEvent.MovementStarted:
                    output.Play(Acceleration, Intensity(Mathf.Abs(telemetry.LongitudinalAcceleration), .25f, 2.8f));
                    break;
                case MotionEvent.ThresholdCrossed:
                    output.Play(Threshold);
                    break;
                case MotionEvent.ObstacleHit:
                    float now = Time.unscaledTime;
                    if (now >= nextCollisionAt)
                    {
                        nextCollisionAt = now + .18f;
                        output.Play(Collision, Intensity(gameplayEvents.LastCollisionImpact, .25f, 1.6f));
                    }
                    break;
                case MotionEvent.TrashDisposed:
                    output.Play(TrashDisposed);
                    break;
                case MotionEvent.ProductScanned:
                    output.Play(ProductScanned);
                    break;
            }
        }

        private static float Intensity(float strength, float low, float high) =>
            Mathf.Lerp(.25f, 1f, Mathf.InverseLerp(low, high, MotionTelemetry.FiniteOrZero(strength)));
    }
}
