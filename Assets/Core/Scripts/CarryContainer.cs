using System.Collections.Generic;
using UnityEngine;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(EverydayItem))]
    public sealed class CarryContainer : MonoBehaviour
    {
        [SerializeField] private Bounds interior;
        [SerializeField] private bool hangable;
        [SerializeField] private Transform primaryHandle;
        [SerializeField] private Transform alternateHandle;

        private readonly List<EverydayItem> contents = new();
        private const float EdgeClearance = .004f;
        private const float ReleaseTolerance = .035f;

        public bool Hangable => hangable;
        public int Count => contents.Count;
        internal Vector3 OpeningCenter => transform.TransformPoint(new Vector3(interior.center.x, interior.max.y, interior.center.z));

        internal void SelectHandle(EverydayItem item, Vector3 handPosition)
        {
            if (alternateHandle == null)
                return;

            item.attachTransform = (handPosition - alternateHandle.position).sqrMagnitude <
                (handPosition - primaryHandle.position).sqrMagnitude ? alternateHandle : primaryHandle;
        }

        internal bool IsAlternateHandle(Transform handle) => handle == alternateHandle;

        internal Transform FindHandleNear(Vector3 target, float radius)
        {
            float primary = primaryHandle == null ? float.PositiveInfinity :
                (primaryHandle.position - target).sqrMagnitude;
            float alternate = alternateHandle == null ? float.PositiveInfinity :
                (alternateHandle.position - target).sqrMagnitude;
            float limit = radius * radius;
            if (primary <= alternate && primary <= limit)
                return primaryHandle;
            return alternate <= limit ? alternateHandle : null;
        }

        internal bool TryGetPlacement(EverydayItem item, out Pose pose, out float score) =>
            TryGetPlacement(item, item.PlacementCenter, out pose, out score);

        internal bool TryGetPlacement(EverydayItem item, Vector3 releaseCenter, out Pose pose, out float score)
        {
            pose = default;
            score = float.PositiveInfinity;
            if (item.Container != null || item.TryGetComponent<CarryContainer>(out _))
                return false;

            Vector3 release = transform.InverseTransformPoint(releaseCenter);
            float entryTolerance = ReleaseTolerance;
            if (item.Kind == EverydayItemKind.Bread)
            {
                Quaternion relative = Quaternion.Inverse(transform.rotation) * item.transform.rotation;
                entryTolerance += Mathf.Min(.11f, item.GetPlacementBounds(relative).extents.y);
            }
            Vector3 min = interior.min;
            Vector3 max = interior.max;
            if (release.x < min.x - ReleaseTolerance || release.x > max.x + ReleaseTolerance ||
                release.z < min.z - ReleaseTolerance || release.z > max.z + ReleaseTolerance ||
                release.y < min.y - ReleaseTolerance || release.y > max.y + entryTolerance)
                return false;

            // Keep the release heading, but let gravity settle the item flat inside the container.
            Vector3 heading = transform.InverseTransformDirection(item.transform.forward);
            heading.y = 0f;
            Quaternion rotation = heading.sqrMagnitude > .01f ? Quaternion.LookRotation(heading) : Quaternion.identity;
            float yaw = Mathf.Round(rotation.eulerAngles.y / 90f) * 90f;
            Quaternion aligned = Quaternion.Euler(0f, yaw, 0f);
            Quaternion across = Quaternion.Euler(0f, yaw + 90f, 0f);
            bool placed = TrySetGroceryOnFloor(item, aligned, out pose) ||
                TryGetPose(item, release, rotation, out pose) ||
                TryGetPose(item, release, aligned, out pose) ||
                TryGetPose(item, release, across, out pose);
            if (!placed && item.Kind == EverydayItemKind.Bread)
            {
                // In a fuller bag, a loaf can fit on its end beside the other groceries.
                Quaternion onEnd = Quaternion.AngleAxis(90f, Vector3.forward);
                placed = TryGetPose(item, release, aligned * onEnd, out pose) ||
                    TryGetPose(item, release, across * onEnd, out pose);
            }

            if (placed)
                score = (release - interior.center).sqrMagnitude;
            return placed;
        }

        private bool TrySetGroceryOnFloor(EverydayItem item, Quaternion heading, out Pose pose)
        {
            pose = default;
            bool bread = item.Kind == EverydayItemKind.Bread;
            bool milk = item.Kind == EverydayItemKind.Milk;
            if (!bread && !milk && item.Kind != EverydayItemKind.Apples)
                return false;

            // Keep the side opposite the loaf free for a standing carton and an apple.
            if (bread)
                heading = Quaternion.Euler(0f, Mathf.Round(heading.eulerAngles.y / 180f) * 180f, 0f);
            Bounds bounds = item.GetPlacementBounds(heading);
            if (!FitsFloor(bounds))
                return false;

            Vector3 pad = bounds.extents + Vector3.one * EdgeClearance;
            var center = new Vector3(
                bread ? interior.min.x + pad.x : interior.max.x - pad.x,
                0f,
                bread ? interior.center.z : milk ? interior.min.z + pad.z : interior.max.z - pad.z);
            float floor = FindSupport(center, bounds.extents, contents.Count);
            if (floor > interior.min.y + EdgeClearance + .0001f)
                return false;

            center.y = floor + bounds.extents.y;
            pose = new Pose(center - bounds.center, heading);
            return true;
        }

        private bool TryGetPose(EverydayItem item, Vector3 release, Quaternion rotation, out Pose pose)
        {
            pose = default;
            Bounds bounds = item.GetPlacementBounds(rotation);
            if (!FitsFloor(bounds))
                return false;

            Vector3 extents = bounds.extents;
            Vector3 low = interior.min + extents + Vector3.one * EdgeClearance;
            Vector3 high = interior.max - extents - Vector3.one * EdgeClearance;
            Vector3 center = new Vector3(Mathf.Clamp(release.x, low.x, high.x), 0f, Mathf.Clamp(release.z, low.z, high.z));
            float floor = FindSupport(center, extents, contents.Count);
            bool grocery = item.Kind is EverydayItemKind.Bread or EverydayItemKind.Milk or EverydayItemKind.Apples;
            if (grocery && floor > interior.min.y + EdgeClearance + .0001f)
                FindLowerPlacement(release, low, high, extents, ref center, ref floor);
            if (floor >= interior.max.y)
                return false;

            center.y = floor + extents.y;
            pose = new Pose(center - bounds.center, rotation);
            return true;
        }

        private void FindLowerPlacement(Vector3 release, Vector3 low, Vector3 high, Vector3 extents,
            ref Vector3 center, ref float floor)
        {
            float bestDistance = (release - center).sqrMagnitude;
            for (int x = 0; x < 3; x++)
            for (int z = 0; z < 3; z++)
            {
                var point = new Vector3(Mathf.Lerp(low.x, high.x, x * .5f), 0f, Mathf.Lerp(low.z, high.z, z * .5f));
                float support = FindSupport(point, extents, contents.Count);
                float distance = (release - point).sqrMagnitude;
                if (support > floor || (support == floor && distance >= bestDistance))
                    continue;

                center = point;
                floor = support;
                bestDistance = distance;
            }
        }

        private bool FitsFloor(Bounds bounds) =>
            bounds.size.x + EdgeClearance * 2f <= interior.size.x &&
            bounds.size.z + EdgeClearance * 2f <= interior.size.z;

        internal void Store(EverydayItem item, Pose pose)
        {
            contents.Add(item);
            item.RestInside(this, pose);
        }

        internal void Remove(EverydayItem item)
        {
            int removed = contents.IndexOf(item);
            if (removed < 0)
                return;

            contents.RemoveAt(removed);
            for (int i = removed; i < contents.Count; i++)
            {
                EverydayItem remaining = contents[i];
                Pose pose = remaining.AnchoredPose;
                Quaternion rotation = pose.rotation;
                Bounds bounds = remaining.GetPlacementBounds(rotation);
                Vector3 center = pose.position + bounds.center;
                center.y = FindSupport(center, bounds.extents, i) + bounds.extents.y;
                remaining.RestInside(this, new Pose(center - bounds.center, rotation));
            }
        }

        private float FindSupport(Vector3 center, Vector3 extents, int count)
        {
            float floor = interior.min.y + EdgeClearance;
            for (int i = 0; i < count; i++)
            {
                EverydayItem other = contents[i];
                Pose pose = other.AnchoredPose;
                Bounds bounds = other.GetPlacementBounds(pose.rotation);
                bounds.center += pose.position;
                if (Mathf.Abs(center.x - bounds.center.x) < extents.x + bounds.extents.x &&
                    Mathf.Abs(center.z - bounds.center.z) < extents.z + bounds.extents.z)
                    floor = Mathf.Max(floor, bounds.max.y + EdgeClearance);
            }
            return floor;
        }
    }
}
