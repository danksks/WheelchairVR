using System;
using UnityEngine;

namespace WheelchairVR
{
    /// <summary>Limits a pair of angle commands with per-axis dynamics and a shared ellipse.</summary>
    public static class MotionCommandLimiter
    {
        public const float Rate = 6f;
        public const float Acceleration = 18f;
        public const float Interval = .05f;

        public static Vector2 LaboratoryTarget(MotionIntent intent, Vector2 limits, float intensity)
        {
            // Recover some of the inertial pitch lost when the reference angles are scaled to LAB.
            float terrainPitch = intent.Pitch - intent.LongitudinalInertia;
            float inertiaBoost = Mathf.Clamp01(1f - Mathf.Abs(terrainPitch) / .35f);
            var target = new Vector2((intent.Pitch + inertiaBoost * intent.LongitudinalInertia) * limits.x,
                intent.Roll * limits.y);
            return target * Mathf.Clamp01(MotionTelemetry.FiniteOrZero(intensity));
        }

        // Start at neutral with zero speed, and use the same limits for the lifetime of the command state.
        public static Vector2 Step(Vector2 angles, Vector2 target, Vector2 limits, ref Vector2 speed, float dt,
            float rate = Rate, float acceleration = Acceleration)
        {
            if (!MotionTelemetry.IsFinite(dt) || dt <= 0f)
                return angles;

            target = new Vector2(MotionTelemetry.FiniteOrZero(target.x), MotionTelemetry.FiniteOrZero(target.y));
            target = FitToEllipse(target, limits);
            float maxSpeedChange = acceleration * dt;
            if (target.x == 0f && target.y == 0f)
            {
                Vector2 settleSpeed = -angles / dt;
                if (MaxAbs(settleSpeed) <= Mathf.Min(rate, maxSpeedChange) &&
                    MaxAbs(settleSpeed - speed) <= maxSpeedChange)
                {
                    speed = settleSpeed;
                    return Vector2.zero;
                }
            }

            Vector2 distance = target - angles;
            var nextSpeed = new Vector2(
                Mathf.MoveTowards(speed.x, ApproachSpeed(distance.x, rate, acceleration, maxSpeedChange), maxSpeedChange),
                Mathf.MoveTowards(speed.y, ApproachSpeed(distance.y, rate, acceleration, maxSpeedChange), maxSpeedChange));

            if (!CanBrake(angles, nextSpeed, limits, dt, acceleration))
            {
                // Aim along the chord to the target when the axes' individual paths leave the ellipse.
                float remaining = MaxAbs(distance);
                Vector2 alongChord = remaining > 0f
                    ? distance * (ApproachSpeed(remaining, rate, acceleration, maxSpeedChange) / remaining)
                    : Vector2.zero;
                Vector2 change = alongChord - speed;
                float changeSize = MaxAbs(change);
                nextSpeed = changeSize > maxSpeedChange ? speed + change * (maxSpeedChange / changeSize) : alongChord;

                if (!CanBrake(angles, nextSpeed, limits, dt, acceleration))
                    nextSpeed = LimitWithBraking(angles, speed, nextSpeed, limits, dt, acceleration, maxSpeedChange);
            }

            speed = nextSpeed;
            return angles + speed * dt;
        }

        private static Vector2 LimitWithBraking(Vector2 angles, Vector2 speed, Vector2 requested, Vector2 limits,
            float dt, float acceleration, float maxSpeedChange)
        {
            float largestSpeed = MaxAbs(speed);
            Vector2 brake = largestSpeed > maxSpeedChange
                ? speed * (1f - maxSpeedChange / largestSpeed)
                : Vector2.zero;
            // Proportional braking follows the reserved straight path and satisfies both acceleration limits.
            // Every blend from brake to requested also satisfies the speed and acceleration limits.
            float safe = 0f;
            float high = 1f;
            for (int i = 0; i < 16; i++)
            {
                float fraction = (safe + high) * .5f;
                Vector2 blended = Vector2.LerpUnclamped(brake, requested, fraction);
                if (CanBrake(angles, blended, limits, dt, acceleration))
                    safe = fraction;
                else
                    high = fraction;
            }

            return Vector2.LerpUnclamped(brake, requested, safe);
        }

        private static bool CanBrake(Vector2 angles, Vector2 nextSpeed, Vector2 limits, float dt, float acceleration)
        {
            Vector2 next = angles + nextSpeed * dt;
            double stoppingTimeFactor = MaxAbs(nextSpeed) / (2.0 * acceleration);
            // The ellipse is convex: with both endpoints inside, the straight braking path is inside as well.
            return EllipseRadiusSquared(next.x, next.y, limits) <= 1.0 &&
                EllipseRadiusSquared(next.x + nextSpeed.x * stoppingTimeFactor,
                    next.y + nextSpeed.y * stoppingTimeFactor, limits) <= 1.0;
        }

        private static Vector2 FitToEllipse(Vector2 target, Vector2 limits)
        {
            if (limits.x == 0f)
                target.x = 0f;
            if (limits.y == 0f)
                target.y = 0f;

            double radiusSquared = EllipseRadiusSquared(target.x, target.y, limits);
            return radiusSquared <= 1.0 ? target : target * (float)(1.0 / Math.Sqrt(radiusSquared));
        }

        private static double EllipseRadiusSquared(double x, double y, Vector2 limits)
        {
            double pitch = limits.x > 0f ? x / limits.x : x == 0 ? 0 : double.PositiveInfinity;
            double roll = limits.y > 0f ? y / limits.y : y == 0 ? 0 : double.PositiveInfinity;
            return pitch * pitch + roll * roll;
        }

        private static float ApproachSpeed(float distance, float rate, float acceleration, float maxSpeedChange)
        {
            double brakingLimit = Math.Sqrt(maxSpeedChange * (double)maxSpeedChange +
                2.0 * acceleration * Math.Abs(distance)) - maxSpeedChange;
            return (float)(Math.Sign(distance) * Math.Min(rate, brakingLimit));
        }

        private static float MaxAbs(Vector2 value) => Mathf.Max(Mathf.Abs(value.x), Mathf.Abs(value.y));
    }
}
