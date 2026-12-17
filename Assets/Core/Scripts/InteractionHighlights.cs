using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    public sealed class InteractionHighlights : MonoBehaviour
    {
        [SerializeField] private Shader outlineShader;

        private static readonly int ColorProperty = Shader.PropertyToID("_LineColor");
        private static readonly int ClipCenter = Shader.PropertyToID("_ClipCenter");
        private static readonly int ClipSize = Shader.PropertyToID("_ClipSize");
        private static readonly int MeshCenter = Shader.PropertyToID("_MeshCenter");
        private static readonly Color ItemColor = new(.60f, .77f, .71f);
        private static readonly Color TargetColor = new(.98f, .84f, .53f);
        private const float ViewDistance = 2.85f;

        private sealed class Outline
        {
            public XRBaseInteractable Item;
            public Transform Handle;
            public MeshRenderer Source;
            public MeshRenderer Shell;
            public MaterialPropertyBlock Properties;
            public bool Focused;
            public bool Visible;
        }

        private readonly List<Outline> outlines = new();
        private EverydayRoute route;
        private Material outlineMaterial;
        private Material markerMaterial;
        private LineRenderer marker;

        internal void Initialize(EverydayRoute currentRoute, Shader markerShader)
        {
            if (outlineMaterial != null || outlineShader == null)
                return;

            route = currentRoute;
            outlineMaterial = new Material(outlineShader) { name = "Interaction outline (shared)" };
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            foreach (XRBaseInteractable target in root.GetComponentsInChildren<XRBaseInteractable>(true))
            {
                if (target is RouteDoor)
                {
                    // Door meshes have built-in handles. Keep only the outline inside each handle's grip volume.
                    foreach (var renderer in target.GetComponentsInChildren<MeshRenderer>(true))
                    foreach (var collider in target.colliders)
                        if (collider is BoxCollider handle)
                            AddOutline(target, renderer, handle);
                    continue;
                }

                var renderers = target.GetComponentsInChildren<MeshRenderer>(true);
                if (renderers.Length == 0 && target.transform.parent != null &&
                    target.transform.parent.TryGetComponent(out MeshRenderer lever))
                    AddOutline(target, lever);

                foreach (var renderer in renderers)
                    if (renderer.GetComponentInParent<XRBaseInteractable>(true) == target)
                        AddOutline(target, renderer);
            }

            if (markerShader == null)
                return;

            markerMaterial = new Material(markerShader) { name = "Placement outline (shared)" };
            markerMaterial.SetColor("_BaseColor", TargetColor);
            var markerObject = new GameObject("Placement outline");
            markerObject.transform.SetParent(transform, false);
            marker = markerObject.AddComponent<LineRenderer>();
            marker.sharedMaterial = markerMaterial;
            marker.widthMultiplier = .005f;
            marker.loop = true;
            marker.useWorldSpace = true;
            marker.positionCount = 4;
            marker.shadowCastingMode = ShadowCastingMode.Off;
            marker.receiveShadows = false;
            marker.enabled = false;
        }

        private void AddOutline(XRBaseInteractable target, MeshRenderer source, BoxCollider handle = null)
        {
            if (!source.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null ||
                source.TryGetComponent<TMPro.TMP_Text>(out _))
                return;

            var shellObject = new GameObject("Interaction outline") { layer = source.gameObject.layer };
            shellObject.transform.SetParent(source.transform, false);
            shellObject.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var shell = shellObject.AddComponent<MeshRenderer>();
            var materials = new Material[filter.sharedMesh.subMeshCount];
            System.Array.Fill(materials, outlineMaterial);
            shell.sharedMaterials = materials;
            shell.shadowCastingMode = ShadowCastingMode.Off;
            shell.receiveShadows = false;
            shell.lightProbeUsage = LightProbeUsage.Off;
            shell.reflectionProbeUsage = ReflectionProbeUsage.Off;
            shell.enabled = false;

            var properties = new MaterialPropertyBlock();
            properties.SetColor(ColorProperty, ItemColor);
            properties.SetVector(MeshCenter, filter.sharedMesh.bounds.center);
            if (handle != null)
            {
                Transform meshSpace = source.transform;
                Transform grip = handle.transform;
                Vector3 center = meshSpace.InverseTransformPoint(grip.TransformPoint(handle.center));
                Vector3 half = handle.size * .5f;
                Vector3 x = meshSpace.InverseTransformVector(grip.TransformVector(Vector3.right * half.x));
                Vector3 y = meshSpace.InverseTransformVector(grip.TransformVector(Vector3.up * half.y));
                Vector3 z = meshSpace.InverseTransformVector(grip.TransformVector(Vector3.forward * half.z));
                var extents = new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                    Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
                properties.SetVector(ClipCenter, center);
                properties.SetVector(ClipSize, extents);
                properties.SetVector(MeshCenter, center);
            }
            shell.SetPropertyBlock(properties);
            outlines.Add(new Outline { Item = target, Handle = handle != null ? handle.transform : null,
                Source = source, Shell = shell, Properties = properties });
        }

        internal void Refresh(Vector3 head, Transform target)
        {
            bool targetHasOutline = false;
            foreach (Outline outline in outlines)
            {
                if (outline.Shell == null || outline.Item == null || outline.Source == null)
                    continue;

                Transform anchor = outline.Handle != null ? outline.Handle : outline.Item.transform;
                bool focused = anchor == target;
                targetHasOutline |= focused;
                bool held = outline.Item is EverydayItem item && route.IsHolding(item);
                bool visible = outline.Item.isActiveAndEnabled && outline.Source.enabled && !held &&
                    (anchor.position - head).sqrMagnitude <= ViewDistance * ViewDistance;
                if (outline.Visible != visible)
                {
                    outline.Visible = visible;
                    outline.Shell.enabled = visible;
                }
                if (outline.Focused == focused)
                    continue;
                outline.Focused = focused;
                outline.Properties.SetColor(ColorProperty, focused ? TargetColor : ItemColor);
                outline.Shell.SetPropertyBlock(outline.Properties);
            }

            if (marker == null)
                return;

            marker.enabled = target != null && !targetHasOutline && (target.position - head).sqrMagnitude <= 16f;
            if (!marker.enabled)
                return;

            Vector3 center = Vector3.up * .016f;
            Vector2 half = new(.115f, .085f);
            if (target.TryGetComponent(out BoxCollider zone))
            {
                center = zone.center;
                center.y -= zone.size.y * .5f - .014f;
                half = new Vector2(Mathf.Clamp(zone.size.x * .5f, .075f, .36f),
                    Mathf.Clamp(zone.size.z * .5f, .075f, .30f));
            }

            marker.SetPosition(0, target.TransformPoint(center + new Vector3(-half.x, 0f, -half.y)));
            marker.SetPosition(1, target.TransformPoint(center + new Vector3(-half.x, 0f, half.y)));
            marker.SetPosition(2, target.TransformPoint(center + new Vector3(half.x, 0f, half.y)));
            marker.SetPosition(3, target.TransformPoint(center + new Vector3(half.x, 0f, -half.y)));
        }

        internal void Hide()
        {
            foreach (Outline outline in outlines)
            {
                if (outline.Shell != null)
                    outline.Shell.enabled = false;
                outline.Visible = false;
            }
            if (marker != null)
                marker.enabled = false;
        }

        private void OnDisable()
        {
            Hide();
            foreach (Outline outline in outlines)
                if (outline.Shell != null)
                    Destroy(outline.Shell.gameObject);
            outlines.Clear();
            if (marker != null)
                Destroy(marker.gameObject);
            Destroy(markerMaterial);
            Destroy(outlineMaterial);
            marker = null;
            outlineMaterial = markerMaterial = null;
        }
    }
}
