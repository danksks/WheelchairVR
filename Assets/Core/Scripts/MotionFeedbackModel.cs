using UnityEngine;

namespace WheelchairVR
{
    public readonly struct MotionIntent
    {
        public const float ReferencePitchDegrees = 5f;
        public const float ReferenceRollDegrees = 4f;

        public float Pitch { get; }
        public float Roll { get; }
        internal float LongitudinalInertia { get; }
        public Vector2 Degrees => new Vector2(Pitch * ReferencePitchDegrees, Roll * ReferenceRollDegrees);

        public MotionIntent(float pitch, float roll) : this(pitch, roll, 0f) { }

        internal MotionIntent(float pitch, float roll, float longitudinalInertia)
        {
            Pitch = Mathf.Clamp(MotionTelemetry.FiniteOrZero(pitch), -1f, 1f);
            Roll = Mathf.Clamp(MotionTelemetry.FiniteOrZero(roll), -1f, 1f);
            LongitudinalInertia = longitudinalInertia;
        }
    }

    public enum MotionEvent
    {
        ThresholdCrossed,
        RoughSurfaceEntered,
        RoughSurfaceExited,
        DoorOpened,
        ObstacleHit,
        MovementStarted,
        StrongAcceleration,
        Braking,
        TurningLeft,
        TurningRight,
        Ascending,
        Descending,
        CableCrossed,
        CobblesEntered,
        CobblesExited,
        ItemPickedUp,
        ItemPlaced,
        TaskCompleted,
        MailboxOpened,
        ShoppingCompleted,
        TrashDisposed,
        ProductScanned,
        CheckoutPaid,
        DoorClosed,
        GravelEntered,
        GravelExited,
        DirtEntered,
        DirtExited,
        RoadDipCrossed
    }

    public sealed class MotionFeedbackModel
    {
        private const float TerrainResponseTime = .085f;
        private const float UnsupportedFadeTime = .18f;
        private const float AccelerationResponseTime = .09f;
        private const float AccelerationReleaseTime = .24f;
        private const float ImpactDecayTime = .15f;

        private Vector2 terrain;
        private Vector2 inertia;
        private float impactPitch;
        private MotionIntent current;

        public void ApplyImpact(MotionTelemetry telemetry, float speedChange)
        {
            if (!telemetry.IsGrounded || Mathf.Abs(telemetry.ForwardSpeed) < .15f)
                return;

            float loss = Mathf.Min(Mathf.Abs(telemetry.ForwardSpeed), MotionTelemetry.FiniteOrZero(speedChange));
            if (loss > 0f)
                impactPitch = -Mathf.Sign(telemetry.ForwardSpeed) * Mathf.Min(.9f, .85f * loss);
        }

        public MotionIntent Step(MotionTelemetry telemetry, float deltaTime)
        {
            if (!MotionTelemetry.IsFinite(deltaTime) || deltaTime <= 0f)
                return current;

            float dt = Mathf.Min(deltaTime, .25f);
            Vector2? support = telemetry.WheelSupportAngles;
            Vector2 ground = support ?? Vector2.zero;
            // Each wheel sample describes the chair attitude, including when stopped on a slope.
            Vector2 terrainTarget = new Vector2(.37f * ground.x, .46f * ground.y);
            terrain = Follow(terrain, terrainTarget, dt, support.HasValue ? TerrainResponseTime : UnsupportedFadeTime);

            Vector2 inertialTarget = Vector2.zero;
            if (telemetry.IsGrounded)
            {
                float acceleration = telemetry.LongitudinalAcceleration;
                bool braking = telemetry.IsBraking || acceleration * telemetry.ForwardSpeed < 0f;
                float pitchLimit = braking ? 2.4f : 1.8f;
                float pitch = Mathf.Clamp(acceleration * (braking ? .58f : .76f), -pitchLimit, pitchLimit);
                // The collision cue extends a deceleration in the same direction.
                if (Mathf.Abs(impactPitch) > Mathf.Abs(pitch) && impactPitch * pitch >= 0f)
                    pitch = impactPitch;

                float turnAcceleration = telemetry.ForwardSpeed * Mathf.Clamp(telemetry.YawRate, -4f, 4f);
                float lateral = .75f * telemetry.LateralAcceleration + .25f * turnAcceleration;
                inertialTarget = new Vector2(pitch, Mathf.Clamp(1.25f * lateral, -2f, 2f));
                impactPitch *= Mathf.Exp(-dt / ImpactDecayTime);
                if (Mathf.Abs(impactPitch) < .001f)
                    impactPitch = 0f;
            }
            else
            {
                impactPitch = 0f;
            }

            inertia.x = Follow(inertia.x, inertialTarget.x, dt,
                Mathf.Abs(inertialTarget.x) < Mathf.Abs(inertia.x) && inertia.x * inertialTarget.x >= 0f
                    ? AccelerationReleaseTime : AccelerationResponseTime);
            inertia.y = Follow(inertia.y, inertialTarget.y, dt, AccelerationResponseTime);

            Vector2 degrees = terrain + inertia;
            var normalized = new Vector2(degrees.x / MotionIntent.ReferencePitchDegrees,
                degrees.y / MotionIntent.ReferenceRollDegrees);
            Vector2 combined = Vector2.ClampMagnitude(normalized, 1f);
            float inertiaPitch = inertia.x / MotionIntent.ReferencePitchDegrees / Mathf.Max(1f, normalized.magnitude);
            current = new MotionIntent(combined.x, combined.y, inertiaPitch);
            return current;
        }

        public void Reset()
        {
            terrain = inertia = Vector2.zero;
            impactPitch = 0f;
            current = default;
        }

        private static Vector2 Follow(Vector2 current, Vector2 target, float dt, float responseTime) =>
            new Vector2(Follow(current.x, target.x, dt, responseTime), Follow(current.y, target.y, dt, responseTime));

        private static float Follow(float current, float target, float dt, float responseTime)
        {
            float value = Mathf.Lerp(current, target, 1f - Mathf.Exp(-dt / responseTime));
            return target == 0f && Mathf.Abs(value) < .001f ? 0f : value;
        }
    }
}
