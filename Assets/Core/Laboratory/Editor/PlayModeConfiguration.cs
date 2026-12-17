using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;

namespace WheelchairVR
{
    internal static class PlayModeConfiguration
    {
        private const string Prefix = "Wheelchair VR/Play Mode Configuration/";
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";
        private const string SimulatorPath =
            "Assets/Samples/XR Interaction Toolkit/3.6.1/XR Interaction Simulator/XR Interaction Simulator.prefab";

        private enum Mode { Desktop, Simulator, RealVr }

        [MenuItem(Prefix + "Desktop", false, 1)]
        private static void Desktop() => Configure(Mode.Desktop);
        [MenuItem(Prefix + "XR Simulator", false, 2)]
        private static void Simulator() => Configure(Mode.Simulator);
        [MenuItem(Prefix + "Real VR", false, 3)]
        private static void RealVr() => Configure(Mode.RealVr);

        [MenuItem(Prefix + "Desktop", true)]
        private static bool DesktopChecked() => Validate("Desktop", Mode.Desktop);
        [MenuItem(Prefix + "XR Simulator", true)]
        private static bool SimulatorChecked() => Validate("XR Simulator", Mode.Simulator);
        [MenuItem(Prefix + "Real VR", true)]
        private static bool RealVrChecked() => Validate("Real VR", Mode.RealVr);

        private static WheelchairController FindChair()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                SceneManager.GetActiveScene().path != ScenePath || XRGeneralSettings.Instance == null)
                return null;

            return Object.FindAnyObjectByType<WheelchairController>();
        }

        private static bool Validate(string label, Mode expected)
        {
            var chair = FindChair();
            bool matches = false;
            if (chair != null)
            {
                var xr = new SerializedObject(chair.GetComponent<XRInput>());
                bool simulate = xr.FindProperty("useEditorSimulator").boolValue;
                bool initialize = XRGeneralSettings.Instance.InitManagerOnStart;
                bool usesXr = chair.Mode == WheelchairController.InputMode.XR;
                matches = usesXr == (expected != Mode.Desktop) && simulate == (expected == Mode.Simulator) &&
                    initialize == (expected == Mode.RealVr);
            }
            Menu.SetChecked(Prefix + label, matches);
            return chair != null;
        }

        private static void Configure(Mode mode)
        {
            var chair = FindChair();
            if (chair == null)
                return;

            var xrSettings = XRGeneralSettings.Instance;
            var input = chair.GetComponent<XRInput>();
            var simulator = AssetDatabase.LoadAssetAtPath<GameObject>(SimulatorPath);
            if (mode == Mode.Simulator && simulator == null)
            {
                Debug.LogError("The installed XRI Simulator prefab is missing.");
                return;
            }
            if (mode == Mode.Simulator && xrSettings.Manager.activeLoader != null)
            {
                Debug.LogError("An XR loader is still active. Exit XR before selecting the simulator.");
                return;
            }

            var settings = new SerializedObject(chair);
            var xr = new SerializedObject(input);
            bool usesXr = mode != Mode.Desktop;
            settings.FindProperty("inputMode").enumValueIndex = usesXr ? 1 : 0;
            xr.FindProperty("useEditorSimulator").boolValue = mode == Mode.Simulator;
            if (simulator != null)
                xr.FindProperty("simulatorPrefab").objectReferenceValue = simulator;
            ((Behaviour)settings.FindProperty("desktopInput").objectReferenceValue).enabled = !usesXr;
            ((Behaviour)settings.FindProperty("trackedPoseDriver").objectReferenceValue).enabled = usesXr;
            // Keep the source disabled until the controller selects it in Play Mode.
            input.enabled = false;
            xr.ApplyModifiedPropertiesWithoutUndo();
            settings.ApplyModifiedPropertiesWithoutUndo();
            xrSettings.InitManagerOnStart = mode == Mode.RealVr;
            EditorUtility.SetDirty(xrSettings);
            AssetDatabase.SaveAssetIfDirty(xrSettings);
            EditorSceneManager.MarkSceneDirty(chair.gameObject.scene);
            EditorSceneManager.SaveScene(chair.gameObject.scene);
            Debug.Log("Play Mode configuration: " + (mode == Mode.RealVr ? "Real VR" : mode == Mode.Simulator ? "XR Simulator" : "Desktop"));
        }
    }
}
