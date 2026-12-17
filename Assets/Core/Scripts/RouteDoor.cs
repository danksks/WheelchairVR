using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    public sealed class RouteDoor : XRSimpleInteractable
    {
        [SerializeField] private BoxCollider leaf;
        [SerializeField] private Transform frontHandle;
        [SerializeField] private Transform backHandle;
        [SerializeField] private WheelchairController wheelchair;
        [SerializeField] private GameplayEvents gameplayEvents;
        [SerializeField] private float openAngle = -105f;
        [SerializeField, Min(1f)] private float degreesPerSecond = 90f;
        [SerializeField, Min(0f)] private float desktopReach = 1.65f;

        private Quaternion closedRotation;
        private bool hasClosedRotation;
        private CapsuleCollider hull;
        private Rigidbody wheelchairBody;
        private IXRSelectInteractor hand;
        private float angle;
        private float targetAngle;
        private float grabOffset;
        private bool opened;
        internal bool GameplayEnabled { get; set; } = true;

        protected override void Awake()
        {
            base.Awake();
            closedRotation = transform.localRotation;
            hasClosedRotation = true;
            if (wheelchair != null)
            {
                hull = wheelchair.GetComponent<CapsuleCollider>();
                wheelchairBody = wheelchair.GetComponent<Rigidbody>();
            }
        }

        public bool IsOpen => Mathf.Abs(angle) >= 45f;
        internal Transform FrontHandle => frontHandle;

        protected override void OnEnable()
        {
            ResetDoor();
            base.OnEnable();
        }

        public void ResetDoor()
        {
            if (isSelected)
                interactionManager.CancelInteractableSelection((IXRSelectInteractable)this);
            angle = targetAngle = 0f;
            opened = false;
            hand = null;
            if (hasClosedRotation)
                transform.localRotation = closedRotation;
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            hand = null;
        }

        protected override void OnSelectEntered(SelectEnterEventArgs args)
        {
            base.OnSelectEntered(args);
            hand = args.interactorObject;
            if (!TryReadHandAngle(out float handAngle))
                handAngle = angle;
            grabOffset = Mathf.DeltaAngle(handAngle, angle);
        }

        protected override void OnSelectExited(SelectExitEventArgs args)
        {
            base.OnSelectExited(args);
            if (hand != args.interactorObject)
                return;

            hand = null;
            targetAngle = angle;
        }

        private void Update()
        {
            if (!GameplayEnabled)
                return;

            if (hand != null)
            {
                if (TryReadHandAngle(out float handAngle))
                    targetAngle = Mathf.Clamp(Mathf.DeltaAngle(0f, handAngle + grabOffset),
                        Mathf.Min(openAngle, 0f), Mathf.Max(openAngle, 0f));
                return;
            }

            if (wheelchair != null && wheelchair.Mode == WheelchairController.InputMode.Desktop &&
                Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame &&
                (CanReach(frontHandle) || CanReach(backHandle)))
                targetAngle = Mathf.Approximately(targetAngle, 0f) ? openAngle : 0f;
        }

        private bool CanReach(Transform handle)
        {
            if (handle == null)
                return false;

            Vector3 shoulder = wheelchair.transform.position + Vector3.up;
            Vector3 towardHandle = handle.position - shoulder;
            return towardHandle.sqrMagnitude <= desktopReach * desktopReach &&
                (!Physics.Raycast(shoulder, towardHandle.normalized, out RaycastHit hit,
                    towardHandle.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                    hit.collider == leaf || hit.collider == hull);
        }

        private bool TryReadHandAngle(out float handAngle)
        {
            Vector3 world = hand.GetAttachTransform(this).position - transform.position;
            Vector3 local = Quaternion.Inverse(transform.parent == null
                ? closedRotation
                : transform.parent.rotation * closedRotation) * world;
            handAngle = Mathf.Atan2(-local.z, local.x) * Mathf.Rad2Deg;
            return local.x * local.x + local.z * local.z > 0.04f;
        }

        private void FixedUpdate()
        {
            if (!GameplayEnabled)
                return;

            float next = Mathf.MoveTowards(angle, targetAngle,
                Mathf.Min(2f, degreesPerSecond * Time.fixedDeltaTime));
            if (Mathf.Approximately(next, angle))
                return;

            Quaternion rotation = Quaternion.AngleAxis(next, Vector3.up);
            Quaternion spin = Quaternion.AngleAxis(next - angle, transform.up);
            Vector3 leafPosition = transform.position + spin * (leaf.transform.position - transform.position);

            // The door stays still if the next step would push the wheelchair.
            if (hull != null && hull.enabled && Physics.ComputePenetration(
                leaf, leafPosition, spin * leaf.transform.rotation,
                hull, wheelchairBody.position, wheelchairBody.rotation, out _, out _))
                return;

            angle = next;
            transform.localRotation = closedRotation * rotation;
            if (!opened && Mathf.Abs(angle) >= 24f)
            {
                opened = true;
                gameplayEvents.ReportDoorOpened();
            }
            else if (opened && Mathf.Abs(angle) <= 6f)
            {
                opened = false;
                gameplayEvents.ReportInteraction(MotionEvent.DoorClosed);
            }
        }
    }
}
