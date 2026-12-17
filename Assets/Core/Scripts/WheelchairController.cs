using System;
using UnityEngine;
using UnityEngine.InputSystem.XR;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
    public sealed class WheelchairController : MonoBehaviour
    {
        public enum InputMode
        {
            Desktop,
            XR
        }

        [SerializeField] private InputMode inputMode;
        [SerializeField] private DesktopInput desktopInput;
        [SerializeField] private XRInput xrInput;
        [SerializeField] private TrackedPoseDriver trackedPoseDriver;

        [Header("Virtual wheelchair")]
        [SerializeField, Min(0f)] private float maxForwardSpeed = 2.2f;
        [SerializeField, Min(0f)] private float maxReverseSpeed = 1.2f;
        [SerializeField, Min(0f)] private float acceleration = 2.4f;
        [SerializeField, Min(0f)] private float deceleration = 3.2f;
        [SerializeField, Min(0f)] private float brakeDeceleration = 7f;
        [SerializeField, Min(0f)] private float turnSpeed = 105f;
        [SerializeField, Min(0f)] private float turnAcceleration = 480f;

        [Header("Wheel support telemetry")]
        [SerializeField] private Collider[] wheelSupportSurfaces = Array.Empty<Collider>();

        // Tread centers of the Wheels mesh in the wheelchair root's coordinates, in metres.
        private const float LeftWheelX = -0.3143f;
        private const float RightWheelX = 0.3170f;
        private const float FrontWheelZ = 0.2158f;
        private const float RearWheelZ = -0.2694f;
        private const float WheelProbeAbove = 0.30f;
        private const float WheelProbeBelow = 0.30f;

        private readonly RaycastHit[] groundHits = new RaycastHit[8];
        private Rigidbody body;
        private CapsuleCollider hull;
        private IWheelchairInput selectedInput;
        private InputMode appliedInputMode;
        private Vector3 previousVelocity;
        private bool hasPreviousVelocity;

        private bool drivingEnabled = true;
        private bool parkedWasKinematic;
        public bool DrivingEnabled => drivingEnabled;

        public InputMode Mode => inputMode;
        public Vector3 Velocity => body != null ? body.linearVelocity : Vector3.zero;
        public Vector3 MovementDirection => Velocity.sqrMagnitude > 0.0001f ? Velocity.normalized : Vector3.zero;
        public Vector3 AngularVelocity => body != null ? body.angularVelocity : Vector3.zero;
        public Vector3 LinearAcceleration { get; private set; }
        public bool IsBraking { get; private set; }
        public WheelchairCommand CurrentCommand { get; private set; }
        public MotionTelemetry Telemetry { get; private set; }
        public event Action<MotionTelemetry> TelemetryUpdated;

        private void OnEnable()
        {
            body = GetComponent<Rigidbody>();
            hull = GetComponent<CapsuleCollider>();
            StopBody();
            ResetTelemetry();
            SelectInput();
        }

        private void OnDisable()
        {
            selectedInput = null;
            if (desktopInput != null)
                desktopInput.enabled = false;
            if (xrInput != null)
                xrInput.enabled = false;
            if (trackedPoseDriver != null)
                trackedPoseDriver.enabled = false;

            ResetTelemetry();
        }

        public void SetDrivingEnabled(bool enabled)
        {
            if (drivingEnabled == enabled)
                return;

            if (body == null)
                body = GetComponent<Rigidbody>();

            drivingEnabled = enabled;
            if (enabled)
            {
                body.isKinematic = parkedWasKinematic;
                StopBody();
            }
            else
            {
                parkedWasKinematic = body.isKinematic;
                StopBody();
                body.isKinematic = true;
            }

            ResetTelemetry();
        }

        public void ResetDayPose(Pose pose)
        {
            StopBody();
            transform.SetPositionAndRotation(pose.position, pose.rotation);
            body.position = pose.position;
            body.rotation = pose.rotation;
            ResetTelemetry();
        }

        private void StopBody()
        {
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        private void ResetTelemetry()
        {
            previousVelocity = Vector3.zero;
            hasPreviousVelocity = false;
            LinearAcceleration = Vector3.zero;
            IsBraking = false;
            CurrentCommand = default;
            Telemetry = default;
        }

        private void SelectInput()
        {
            appliedInputMode = inputMode;
            bool useXR = inputMode == InputMode.XR;
            if (desktopInput != null)
                desktopInput.enabled = !useXR;
            if (xrInput != null)
                xrInput.enabled = useXR;
            if (trackedPoseDriver != null)
                trackedPoseDriver.enabled = useXR;

            selectedInput = useXR ? (IWheelchairInput)xrInput : desktopInput;
        }

        private void FixedUpdate()
        {
            if (appliedInputMode != inputMode)
                SelectInput();

            if (!drivingEnabled)
                return;

            float timeStep = Time.fixedDeltaTime;
            Vector3 velocity = body.linearVelocity;
            bool validSample = MotionTelemetry.IsFinite(velocity) && MotionTelemetry.IsFinite(timeStep) && timeStep > 0f;
            LinearAcceleration = validSample && hasPreviousVelocity
                ? (velocity - previousVelocity) / timeStep
                : Vector3.zero;
            if (!MotionTelemetry.IsFinite(LinearAcceleration))
                LinearAcceleration = Vector3.zero;
            previousVelocity = velocity;
            hasPreviousVelocity = validSample;

            WheelchairCommand command = selectedInput?.ReadCommand() ?? default;
            CurrentCommand = command;
            IsBraking = command.Brake;

            bool grounded = TryGetGroundNormal(out Vector3 groundNormal, out Collider groundCollider);
            // Capture yaw before applying this step's motor command, alongside the measured velocity.
            Telemetry = validSample
                ? new MotionTelemetry(body.position, velocity, LinearAcceleration, body.rotation,
                    body.angularVelocity.y, grounded, groundNormal, command.Brake, groundCollider,
                    grounded ? SampleWheelSupport(body.position, body.rotation) : null)
                : default;
            TelemetryUpdated?.Invoke(Telemetry);
            if (!validSample)
                return;

            float desiredYaw = grounded ? command.Steering * turnSpeed * Mathf.Deg2Rad : 0f;
            float yaw = Mathf.MoveTowards(body.angularVelocity.y, desiredYaw, turnAcceleration * Mathf.Deg2Rad * timeStep);
            if (Mathf.Abs(yaw - body.angularVelocity.y) > 0.0001f)
                body.angularVelocity = Vector3.up * yaw;

            if (!grounded)
                return;

            Vector3 forward = Vector3.ProjectOnPlane(body.rotation * Vector3.forward, groundNormal).normalized;
            float speedLimit = command.Throttle >= 0f ? maxForwardSpeed : maxReverseSpeed;
            float desiredSpeed = command.Brake ? 0f : command.Throttle * speedLimit;
            Vector3 desiredVelocity = forward * desiredSpeed;
            Vector3 groundVelocity = Vector3.ProjectOnPlane(velocity, groundNormal);

            // Slow to a stop before reversing and preserve vertical collision response.
            bool slowing = desiredSpeed == 0f || Vector3.Dot(groundVelocity, desiredVelocity) < 0f ||
                groundVelocity.sqrMagnitude > desiredVelocity.sqrMagnitude;
            float rate = command.Brake ? brakeDeceleration : slowing ? deceleration : acceleration;
            Vector3 step = Vector3.MoveTowards(groundVelocity, desiredVelocity, rate * timeStep) - groundVelocity;
            Vector3 gradeGravity = Vector3.ProjectOnPlane(Physics.gravity, groundNormal);
            Vector3 motorChange = step - gradeGravity * timeStep;

            if (motorChange.sqrMagnitude > 0.00000001f)
                body.AddForce(motorChange, ForceMode.VelocityChange);
        }

        private Vector2? SampleWheelSupport(Vector3 position, Quaternion rotation)
        {
            Vector3 forward = Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up).normalized;
            if (forward == Vector3.zero)
                return null;

            Vector3 right = Vector3.Cross(Vector3.up, forward);
            Vector3 front = position + forward * FrontWheelZ;
            Vector3 rear = position + forward * RearWheelZ;
            if (!TryGetWheelHeight(front + right * LeftWheelX, out float frontLeft) ||
                !TryGetWheelHeight(front + right * RightWheelX, out float frontRight) ||
                !TryGetWheelHeight(rear + right * LeftWheelX, out float rearLeft) ||
                !TryGetWheelHeight(rear + right * RightWheelX, out float rearRight))
                return null;

            // Average the two slopes along each axis to fit one plane to all four heights.
            float frontRise = ((frontLeft - rearLeft) + (frontRight - rearRight)) * 0.5f;
            float rightRise = ((frontRight - frontLeft) + (rearRight - rearLeft)) * 0.5f;
            return new Vector2(
                Mathf.Atan2(frontRise, FrontWheelZ - RearWheelZ) * Mathf.Rad2Deg,
                Mathf.Atan2(rightRise, RightWheelX - LeftWheelX) * Mathf.Rad2Deg);
        }

        private bool TryGetWheelHeight(Vector3 wheelFoot, out float height)
        {
            Ray ray = new Ray(wheelFoot + Vector3.up * WheelProbeAbove, Vector3.down);
            float nearest = WheelProbeAbove + WheelProbeBelow;
            height = float.NaN;

            foreach (Collider surface in wheelSupportSurfaces)
            {
                if (surface == null || !surface.enabled || !surface.gameObject.activeInHierarchy ||
                    surface.isTrigger || surface.attachedRigidbody != null || surface.transform.IsChildOf(transform))
                    continue;

                // Only query configured driving surfaces. Walls and props cannot obscure the ground.
                if (!surface.Raycast(ray, out RaycastHit hit, nearest) || hit.normal.y < 0.7f ||
                    !MotionTelemetry.IsFinite(hit.point.y))
                    continue;

                nearest = hit.distance;
                height = hit.point.y;
            }

            return MotionTelemetry.IsFinite(height);
        }

        private bool TryGetGroundNormal(out Vector3 normal, out Collider groundCollider)
        {
            float radius = hull.radius * 0.78f;
            float bottom = hull.center.y - hull.height * 0.5f;
            Vector3 origin = body.position + Vector3.up * (bottom + radius + 0.18f);
            int count = Physics.SphereCastNonAlloc(
                origin, radius, Vector3.down, groundHits, 0.29f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

            float nearest = float.PositiveInfinity;
            normal = Vector3.up;
            groundCollider = null;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = groundHits[i];
                if (hit.rigidbody == body || !MotionTelemetry.IsFinite(hit.normal) ||
                    !MotionTelemetry.IsFinite(hit.distance) || hit.normal.y < 0.7f || hit.distance >= nearest)
                    continue;

                nearest = hit.distance;
                normal = hit.normal;
                groundCollider = hit.collider;
            }

            return !float.IsPositiveInfinity(nearest);
        }
    }
}
