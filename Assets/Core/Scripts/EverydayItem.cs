using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace WheelchairVR
{
    public enum EverydayItemKind { Mug, Book, Bag, Letter, Waste, Bread, Milk, Apples, Basket, WastePaper, WasteCarton, TaskNote }

    [DisallowMultipleComponent]
    public sealed class EverydayItem : XRGrabInteractable
    {
        [SerializeField] private EverydayRoute route;
        [SerializeField] private EverydayItemKind kind;
        [SerializeField] private string displayName;
        [SerializeField] private Transform home;
        [SerializeField] private BoxCollider shape;
        [SerializeField] private Collider[] solidColliders;
        [SerializeField] private Transform leftHandAttach;
        [SerializeField] private Transform alternateLeftHandAttach;

        private Rigidbody itemBody;
        private Collider[] chairColliders;
        private CarryContainer container;
        private CarryContainer ownContainer;
        private Pose homePose;
        private Transform anchor;
        private Pose anchorPose;
        private bool pendingDrop;
        private bool placeOnDrop;
        private bool gameplayFrozen;
        private bool resumeDynamic;
        private Vector3 frozenVelocity;
        private Vector3 frozenAngularVelocity;
        [System.NonSerialized] private bool grabInitialized;

        public EverydayItemKind Kind => kind;
        public string DisplayName => displayName;
        public Transform RestingPlace => anchor;
        public CarryContainer Container => container;
        internal Pose AnchoredPose => anchorPose;
        internal Vector3 PlacementCenter => transform.TransformPoint(shape.center);

        protected override void Awake() => InitializeGrab();

        protected override void OnEnable()
        {
            // With scene reload disabled, the managed XRI state can be recreated without another Awake.
            InitializeGrab();
            base.OnEnable();
        }

        private void InitializeGrab()
        {
            if (grabInitialized)
                return;

            base.Awake();
            EnsureBody();
            grabInitialized = true;
        }

        private void EnsureBody()
        {
            if (itemBody != null)
                return;

            itemBody = GetComponent<Rigidbody>();
            TryGetComponent(out ownContainer);
            chairColliders = route != null ? route.GetComponents<Collider>() : System.Array.Empty<Collider>();
            homePose = new Pose(home.InverseTransformPoint(transform.position),
                Quaternion.Inverse(home.rotation) * transform.rotation);
        }

        internal Bounds GetPlacementBounds(Quaternion rotation)
        {
            Vector3 half = Vector3.Scale(shape.size, transform.lossyScale) * .5f;
            Vector3 x = rotation * new Vector3(half.x, 0f, 0f);
            Vector3 y = rotation * new Vector3(0f, half.y, 0f);
            Vector3 z = rotation * new Vector3(0f, 0f, half.z);
            Vector3 extents = new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y),
                Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
            return new Bounds(rotation * Vector3.Scale(shape.center, transform.lossyScale), extents * 2f);
        }

        public void RestAt(Transform place) => AttachAt(place, Pose.identity);

        internal void AttachAt(Transform place, Pose pose)
        {
            EnsureBody();
            pendingDrop = false;
            resumeDynamic = false;
            itemBody.isKinematic = true;
            SetSolid(false);
            anchor = place;
            anchorPose = pose;
            transform.SetParent(place, true);
            FollowAnchor();
        }

        internal void RestInside(CarryContainer owner, Pose pose)
        {
            container = owner;
            AttachAt(owner.transform, pose);
        }

        private void LateUpdate()
        {
            if (anchor != null)
                FollowAnchor();
        }

        private void FollowAnchor()
        {
            // PhysX owns the Rigidbody world pose even when its Transform has a moving parent.
            Vector3 position = anchor.TransformPoint(anchorPose.position);
            Quaternion rotation = anchor.rotation * anchorPose.rotation;
            if (transform.position != position || transform.rotation != rotation)
                transform.SetPositionAndRotation(position, rotation);

            SyncBody(position, rotation);
        }

        private void SyncBody(Vector3 position, Quaternion rotation)
        {
            if (itemBody.position != position)
                itemBody.position = position;
            if (itemBody.rotation != rotation)
                itemBody.rotation = rotation;
        }

        public void ResetItem()
        {
            EnsureBody();
            if (isSelected)
                interactionManager.CancelInteractableSelection((IXRSelectInteractable)this);
            LeaveSupport();
            AttachAt(home, homePose);
        }

        internal void RecoverAt(Transform spot)
        {
            if (isSelected)
                interactionManager.CancelInteractableSelection((IXRSelectInteractable)this);
            LeaveSupport();
            RestAt(spot);
        }

        internal void TakeWithDesktopHand(Transform hand)
        {
            LeaveSupport();
            RestAt(hand);
        }

        internal void SetGameplayFrozen(bool frozen)
        {
            if (gameplayFrozen == frozen)
                return;

            var body = GetComponent<Rigidbody>();
            gameplayFrozen = frozen;
            if (frozen && !body.isKinematic)
            {
                frozenVelocity = body.linearVelocity;
                frozenAngularVelocity = body.angularVelocity;
                resumeDynamic = true;
                body.isKinematic = true;
            }
            else if (!frozen && resumeDynamic)
            {
                resumeDynamic = false;
                body.isKinematic = false;
                body.linearVelocity = frozenVelocity;
                body.angularVelocity = frozenAngularVelocity;
            }
        }

        internal void ReleaseToWorld()
        {
            anchor = null;
            transform.SetParent(null, true);
            SyncBody(transform.position, transform.rotation);
            itemBody.useGravity = true;
            if (gameplayFrozen)
            {
                resumeDynamic = true;
                frozenVelocity = frozenAngularVelocity = Vector3.zero;
                itemBody.isKinematic = true;
            }
            else
            {
                itemBody.isKinematic = false;
                itemBody.linearVelocity = Vector3.zero;
                itemBody.angularVelocity = Vector3.zero;
            }
            SetSolid(true);
        }

        private void LeaveSupport()
        {
            if (container != null)
            {
                CarryContainer previous = container;
                container = null;
                previous.Remove(this);
            }

            route?.NotifyRemoved(this);
            anchor = null;
            SetSolid(false);
        }

        private void SetSolid(bool solid)
        {
            foreach (Collider collisionShape in solidColliders)
            {
                collisionShape.enabled = solid;
                if (solid)
                {
                    foreach (Collider chairCollider in chairColliders)
                        Physics.IgnoreCollision(collisionShape, chairCollider, true);
                }
            }
        }

        public override Transform GetAttachTransform(IXRInteractor interactor)
        {
            if (leftHandAttach != null && interactor is XRBaseInteractor { handedness: InteractorHandedness.Left })
            {
                if (alternateLeftHandAttach != null && ownContainer != null && ownContainer.IsAlternateHandle(attachTransform))
                    return alternateLeftHandAttach;
                return leftHandAttach;
            }

            return base.GetAttachTransform(interactor);
        }

        protected override void OnSelectEntering(SelectEnterEventArgs args)
        {
            if (!isSelected)
            {
                LeaveSupport();
                pendingDrop = false;
                if (ownContainer != null)
                    ownContainer.SelectHandle(this, args.interactorObject.GetAttachTransform(this).position);
            }

            base.OnSelectEntering(args);
        }

        protected override void OnSelectEntered(SelectEnterEventArgs args)
        {
            base.OnSelectEntered(args);
            if (interactorsSelecting.Count == 1)
                route?.NotifyPickedUp(this);
        }

        protected override void OnSelectExited(SelectExitEventArgs args)
        {
            base.OnSelectExited(args);
            if (!isSelected)
            {
                pendingDrop = true;
                placeOnDrop = !args.isCanceled;
            }
        }

        protected override void Detach()
        {
            base.Detach();
            if (!pendingDrop || isSelected)
                return;

            pendingDrop = false;
            if (route == null || !route.GameplayEnabled)
                ReleaseToWorld();
            else if (placeOnDrop)
                route.PlaceFromHand(this);
            else
                route.DropItem(this);
        }
    }
}
