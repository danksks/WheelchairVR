using UnityEngine;

namespace WheelchairVR
{
    /// <summary>A sample of the solved physics state at the start of a fixed step.</summary>
    public readonly struct MotionTelemetry
    {
        public Vector3 WorldPosition { get; }
        public Vector3 WorldVelocity { get; } // m/s
        public float ForwardSpeed { get; } // local +Z, m/s
        public float PlanarSpeed { get; } // local XZ, m/s
        public float LongitudinalAcceleration { get; } // local +Z, m/s²
        public float LateralAcceleration { get; } // local +X, m/s²
        public float YawRate { get; } // right turn is positive, rad/s
        public bool HasSample { get; }
        public bool IsGrounded { get; }
        public Collider GroundCollider { get; }
        public float LongitudinalSlope { get; } // rise toward local +Z, degrees
        public float LateralSlope { get; } // rise toward local +X, degrees
        /// <summary>Pitch toward +Z and roll toward +X, in degrees. Null if wheel support is unavailable.</summary>
        public Vector2? WheelSupportAngles { get; }
        public bool IsBraking { get; }

        public MotionTelemetry(Vector3 position, Vector3 velocity, Vector3 acceleration, Quaternion rotation,
            float yawRate, bool grounded, Vector3 groundNormal, bool braking, Collider groundCollider = null,
            Vector2? wheelSupportAngles = null) : this()
        {
            if (!IsFinite(position) || !IsFinite(velocity))
                return;

            if (!IsFinite(rotation.x) || !IsFinite(rotation.y) ||
                !IsFinite(rotation.z) || !IsFinite(rotation.w) || Quaternion.Dot(rotation, rotation) < 0.0001f)
                return;

            Quaternion toLocal = Quaternion.Inverse(rotation);
            Vector3 localVelocity = toLocal * velocity;
            Vector3 localAcceleration = IsFinite(acceleration) ? toLocal * acceleration : Vector3.zero;
            HasSample = true;
            WorldPosition = position;
            WorldVelocity = velocity;
            ForwardSpeed = FiniteOrZero(localVelocity.z);
            PlanarSpeed = FiniteOrZero(new Vector2(localVelocity.x, localVelocity.z).magnitude);
            LongitudinalAcceleration = FiniteOrZero(localAcceleration.z);
            LateralAcceleration = FiniteOrZero(localAcceleration.x);
            YawRate = FiniteOrZero(yawRate);
            IsBraking = braking;

            Vector3 localNormal = toLocal * groundNormal;
            if (!grounded || !IsFinite(localNormal) || localNormal.y <= 0.1f)
                return;

            IsGrounded = true;
            GroundCollider = groundCollider;
            if (wheelSupportAngles is Vector2 angles && IsFinite(angles.x) && IsFinite(angles.y))
                WheelSupportAngles = angles;
            LongitudinalSlope = Mathf.Atan2(-localNormal.z, localNormal.y) * Mathf.Rad2Deg;
            LateralSlope = Mathf.Atan2(-localNormal.x, localNormal.y) * Mathf.Rad2Deg;
        }

        internal static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        internal static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        internal static float FiniteOrZero(float value) => IsFinite(value) ? value : 0f;
    }
}
