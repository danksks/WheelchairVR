using System;
using System.Collections.Generic;
using UnityEngine;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(WheelchairController))]
    public sealed class GameplayEvents : MonoBehaviour
    {
        [SerializeField] private BoxCollider thresholdZone;
        [SerializeField] private BoxCollider entranceThresholdZone;
        [SerializeField] private BoxCollider storeThresholdZone;
        [SerializeField] private BoxCollider cableZone;
        [SerializeField] private BoxCollider roughSurfaceZone;
        [SerializeField] private BoxCollider cobbleZone;
        [Header("Courtyard roadworks")]
        [SerializeField] private Collider gravelSurface;
        [SerializeField] private Collider dirtSurface;
        [SerializeField] private BoxCollider[] boardZones = Array.Empty<BoxCollider>();
        [SerializeField] private BoxCollider[] dipZones = Array.Empty<BoxCollider>();
        private readonly HashSet<BoxCollider> latchedRoadFeatures = new HashSet<BoxCollider>();

        private WheelchairController wheelchair;
        private Rigidbody chairBody;
        private Vector3 previousPosition;
        private bool hasPreviousPosition;
        private bool thresholdLatched;
        private bool entranceThresholdLatched;
        private bool storeThresholdLatched;
        private bool cableLatched;
        private bool rough;
        private bool cobbles;
        private bool gravel;
        private bool dirt;
        private bool movingForEvent;
        private bool accelerated;
        private bool braking;
        private int turn;
        private int grade;

        public bool IsOnRoughSurface => rough || cobbles || gravel || dirt;
        public bool IsOnGravel => gravel;
        public bool IsOnDirt => dirt;
        public bool IsOnCobbles => cobbles;
        public bool IsOnPatchedSurface => rough;
        public float RoughSurfaceIntensity => dirt ? .28f : gravel ? .44f : .65f;
        public float LastCollisionImpact { get; private set; }
        public bool RouteCompleted { get; private set; }
        public event Action<MotionEvent, MotionTelemetry> Occurred;

        private void OnEnable()
        {
            wheelchair = GetComponent<WheelchairController>();
            chairBody = GetComponent<Rigidbody>();
            wheelchair.TelemetryUpdated += Observe;
        }

        private void OnDisable()
        {
            wheelchair.TelemetryUpdated -= Observe;
            ResetSession();
        }

        public void ResetSession()
        {
            hasPreviousPosition = thresholdLatched = entranceThresholdLatched = false;
            storeThresholdLatched = cableLatched = rough = cobbles = gravel = dirt = false;
            latchedRoadFeatures.Clear();
            movingForEvent = accelerated = braking = RouteCompleted = false;
            turn = grade = 0;
            LastCollisionImpact = 0f;
        }

        public void ResetRouteCompletion() => RouteCompleted = false;

        public void ReportDoorOpened() => ReportInteraction(MotionEvent.DoorOpened);

        public void ReportInteraction(MotionEvent kind)
        {
            if (!isActiveAndEnabled)
                return;
            if (kind == MotionEvent.ShoppingCompleted)
            {
                if (RouteCompleted)
                    return;
                RouteCompleted = true;
            }
            Occurred?.Invoke(kind, wheelchair.Telemetry);
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision.relativeVelocity.sqrMagnitude < 0.16f)
                return;

            for (int i = 0; i < collision.contactCount; i++)
            {
                if (Mathf.Abs(collision.GetContact(i).normal.y) >= 0.4f)
                    continue;

                float impact = chairBody != null ? collision.impulse.magnitude / chairBody.mass : 0f;
                LastCollisionImpact = MotionTelemetry.FiniteOrZero(impact);
                ReportInteraction(MotionEvent.ObstacleHit);
                break;
            }
        }

        private void Observe(MotionTelemetry telemetry)
        {
            if (!telemetry.HasSample)
            {
                hasPreviousPosition = false;
                return;
            }

            Vector3 position = telemetry.WorldPosition;
            Vector3 displacement = position - previousPosition;
            displacement.y = 0f;
            bool moving = hasPreviousPosition && telemetry.IsGrounded && telemetry.PlanarSpeed >= .08f &&
                displacement.sqrMagnitude > .00000025f;

            ObserveCrossing(thresholdZone, ref thresholdLatched, telemetry, moving, MotionEvent.ThresholdCrossed);
            ObserveCrossing(entranceThresholdZone, ref entranceThresholdLatched, telemetry, moving, MotionEvent.ThresholdCrossed);
            ObserveCrossing(storeThresholdZone, ref storeThresholdLatched, telemetry, moving, MotionEvent.ThresholdCrossed);
            ObserveCrossing(cableZone, ref cableLatched, telemetry, moving, MotionEvent.CableCrossed);
            ObserveSurface(Contains(roughSurfaceZone, position), ref rough, telemetry, moving,
                MotionEvent.RoughSurfaceEntered, MotionEvent.RoughSurfaceExited);
            ObserveSurface(Contains(cobbleZone, position), ref cobbles, telemetry, moving,
                MotionEvent.CobblesEntered, MotionEvent.CobblesExited);
            ObserveSurface(gravelSurface != null && telemetry.GroundCollider == gravelSurface, ref gravel, telemetry, moving,
                MotionEvent.GravelEntered, MotionEvent.GravelExited);
            ObserveSurface(dirtSurface != null && telemetry.GroundCollider == dirtSurface, ref dirt, telemetry, moving,
                MotionEvent.DirtEntered, MotionEvent.DirtExited);
            ObserveRoadFeatures(boardZones, telemetry, moving && gravel, MotionEvent.ThresholdCrossed);
            ObserveRoadFeatures(dipZones, telemetry, moving && gravel, MotionEvent.RoadDipCrossed);
            ObserveDriving(telemetry, moving);

            previousPosition = position;
            hasPreviousPosition = true;
        }

        private void ObserveDriving(MotionTelemetry telemetry, bool moving)
        {
            if (moving && telemetry.PlanarSpeed >= .20f && !movingForEvent)
            {
                movingForEvent = true;
                Occurred?.Invoke(MotionEvent.MovementStarted, telemetry);
            }
            else if (telemetry.PlanarSpeed < .08f)
            {
                movingForEvent = false;
            }

            bool acceleration = moving && telemetry.LongitudinalAcceleration > (accelerated ? .57f : 1.18f);
            if (acceleration && !accelerated)
                Occurred?.Invoke(MotionEvent.StrongAcceleration, telemetry);
            accelerated = acceleration;

            bool brake = moving && telemetry.IsBraking && Mathf.Abs(telemetry.LongitudinalAcceleration) > 1.4f;
            if (brake && !braking)
                Occurred?.Invoke(MotionEvent.Braking, telemetry);
            braking = brake;

            int newTurn = Mathf.Abs(telemetry.YawRate) > (turn == 0 ? .43f : .23f) ?
                (telemetry.YawRate > 0f ? 1 : -1) : 0;
            if (newTurn != turn && newTurn != 0 && telemetry.IsGrounded)
                Occurred?.Invoke(newTurn > 0 ? MotionEvent.TurningRight : MotionEvent.TurningLeft, telemetry);
            turn = newTurn;

            float longitudinal = telemetry.LongitudinalSlope;
            int newGrade = moving && Mathf.Abs(longitudinal) > (grade == 0 ? 2.4f : 1.5f) ?
                (longitudinal * telemetry.ForwardSpeed > 0f ? 1 : -1) : 0;
            if (newGrade != grade && newGrade != 0)
                Occurred?.Invoke(newGrade > 0 ? MotionEvent.Ascending : MotionEvent.Descending, telemetry);
            if (moving || !telemetry.IsGrounded)
                grade = newGrade;
        }

        private void ObserveCrossing(BoxCollider zone, ref bool latched, MotionTelemetry telemetry, bool moving, MotionEvent kind)
        {
            if (!Contains(zone, telemetry.WorldPosition))
            {
                latched = false;
                return;
            }

            if (moving && !latched && CrossesCentre(zone, previousPosition, telemetry.WorldPosition))
            {
                latched = true;
                Occurred?.Invoke(kind, telemetry);
            }
        }

        private void ObserveRoadFeatures(BoxCollider[] zones, MotionTelemetry telemetry, bool moving, MotionEvent kind)
        {
            foreach (BoxCollider zone in zones)
            {
                if (!Contains(zone, telemetry.WorldPosition))
                    latchedRoadFeatures.Remove(zone);
                else if (moving && CrossesCentre(zone, previousPosition, telemetry.WorldPosition) && latchedRoadFeatures.Add(zone))
                    Occurred?.Invoke(kind, telemetry);
            }
        }

        private void ObserveSurface(bool inside, ref bool wasInside, MotionTelemetry telemetry, bool moving,
            MotionEvent entered, MotionEvent exited)
        {
            if (inside == wasInside || inside && !moving)
                return;

            wasInside = inside;
            Occurred?.Invoke(inside ? entered : exited, telemetry);
        }

        private static bool Contains(BoxCollider zone, Vector3 position)
        {
            if (zone == null || !zone.enabled || !zone.gameObject.activeInHierarchy)
                return false;

            Vector3 localPosition = zone.transform.InverseTransformPoint(position);
            return new Bounds(zone.center, zone.size).Contains(localPosition);
        }

        private static bool CrossesCentre(BoxCollider zone, Vector3 previous, Vector3 current)
        {
            float before = zone.transform.InverseTransformPoint(previous).z - zone.center.z;
            float after = zone.transform.InverseTransformPoint(current).z - zone.center.z;
            return (before < 0f && after >= 0f) || (before > 0f && after <= 0f);
        }
    }
}
