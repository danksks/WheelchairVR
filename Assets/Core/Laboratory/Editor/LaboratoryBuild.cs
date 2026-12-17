using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Bhaptics.SDK2;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;

namespace WheelchairVR
{
    internal sealed class LaboratoryBuild : IProcessSceneWithReport
    {
        private const string SampleScene = "Assets/Scenes/SampleScene.unity";
        private static bool building;
        private static bool buildingLaboratory;

        public int callbackOrder => 0;

        [MenuItem("Wheelchair VR/Build Desktop")]
        private static void Desktop() => Build(false, NewOutputFolder("Builds/Desktop"));

        [MenuItem("Wheelchair VR/Build LAB-004")]
        public static void BuildLaboratoryRelease()
        {
            string release = NewOutputFolder("Builds/LAB-004");
            SessionState.SetString("WheelchairVR.Build.LAB-004.Path", release);
            Build(true, release);
            Build(false, Path.Combine(release, "Desktop"));
            Debug.Log("[BUILD] Complete LAB-004 package at " + release);
        }

        private static string NewOutputFolder(string path)
        {
            string candidate = path;
            for (int i = 2; Directory.Exists(candidate) || File.Exists(candidate); i++)
                candidate = path + "-" + i;
            return candidate;
        }

        [MenuItem("Wheelchair VR/Test bHaptics in Simulation")]
        private static void EnableHapticsSimulationPanel()
        {
            var chair = UnityEngine.Object.FindAnyObjectByType<WheelchairController>();
            if (chair != null && !chair.TryGetComponent<LaboratoryControls>(out _))
                chair.gameObject.AddComponent<LaboratoryControls>();
        }

        [MenuItem("Wheelchair VR/Test bHaptics in Simulation", true)]
        private static bool CanEnableHapticsSimulationPanel() => EditorApplication.isPlaying;

        private static void Build(bool laboratory, string directory)
        {
            var scene = SceneManager.GetActiveScene();
            var xrSettings = XRGeneralSettings.Instance;
            if (building || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                scene.path != SampleScene || scene.isDirty || xrSettings == null || xrSettings.Manager == null ||
                EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Open the saved SampleScene in Windows x64 Edit Mode before building.");

            var sdkSettings = BhapticsSettings.Instance;
            if (!string.IsNullOrEmpty(sdkSettings.AppId) || !string.IsNullOrEmpty(sdkSettings.ApiKey) ||
                !string.IsNullOrEmpty(sdkSettings.DefaultDeploy))
                throw new InvalidOperationException("Remove legacy bHaptics credentials and deployment from the SDK settings asset.");

            string defines = PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Standalone);
            if (defines.Split(';').Contains("WHEELCHAIR_BHAPTICS_DEPLOY_CHECKS"))
                throw new InvalidOperationException("Disable bHaptics Editor deployment checks before building.");

            string variant = laboratory ? "LAB-004" : "Desktop";
            string reportKey = "WheelchairVR.Build." + variant;
            bool previousXrStartup = xrSettings.InitManagerOnStart;
            string previousProductName = PlayerSettings.productName;
            XRManagerSettings manager = xrSettings.Manager;
            var previousLoaderPaths = manager.activeLoaders.Select(AssetDatabase.GetAssetPath).ToArray();
            var previousPreloadedAssets = PlayerSettings.GetPreloadedAssets();
            if (laboratory && !manager.activeLoaders.Any(loader => loader != null && loader.GetType().Name == "OpenXRLoader"))
                throw new InvalidOperationException("LAB-004 requires the existing OpenXR loader.");

            try
            {
                building = true;
                buildingLaboratory = laboratory;
                xrSettings.InitManagerOnStart = laboratory;
                // Removing the loader also removes the native XR pre-init boot entry from Desktop.
                if (!laboratory && !manager.TrySetLoaders(new List<XRLoader>()))
                    throw new InvalidOperationException("Could not remove the Desktop build XR loader.");
                EditorUtility.SetDirty(manager);
                EditorUtility.SetDirty(xrSettings);
                AssetDatabase.SaveAssetIfDirty(xrSettings);
                PlayerSettings.productName = "WheelchairVR";

                if (Directory.Exists(directory) || File.Exists(directory))
                    throw new InvalidOperationException("Build output already exists: " + directory);
                Directory.CreateDirectory(directory);
                string output = Path.Combine(directory, "WheelchairVR.exe");
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { SampleScene },
                    locationPathName = output,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.Development | BuildOptions.StrictMode
                });

                var summary = report.summary;
                if (summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException(variant + " Player build failed: " + summary.result);
                if (laboratory)
                    File.Copy("Docs/LAB_README.txt", Path.Combine(directory, "LAB_README.txt"));
                string status = $"{summary.result} | {summary.platform} | {summary.options} | " +
                    $"errors={summary.totalErrors} | warnings={summary.totalWarnings} | bytes={summary.totalSize} | " +
                    $"seconds={summary.totalTime.TotalSeconds:F1} | files={report.GetFiles().Length}";
                SessionState.SetString(reportKey, status);
                Debug.Log("[BUILD] " + variant + " " + status);
            }
            catch (Exception exception)
            {
                SessionState.SetString(reportKey, "Failed | " + exception.GetType().Name);
                throw;
            }
            finally
            {
                building = false;
                buildingLaboratory = false;
                PlayerSettings.productName = previousProductName;
                PlayerSettings.SetPreloadedAssets(previousPreloadedAssets);
                var restoredSettings = XRGeneralSettings.Instance;
                restoredSettings.InitManagerOnStart = previousXrStartup;
                if (!laboratory)
                {
                    // The build can unload the previously unreferenced loader objects.
                    var loaders = previousLoaderPaths.Select(AssetDatabase.LoadAssetAtPath<XRLoader>).ToList();
                    if (!restoredSettings.Manager.TrySetLoaders(loaders))
                    {
                        SessionState.SetString(reportKey, "Failed | Could not restore Editor XR loaders.");
                        throw new InvalidOperationException("Could not restore Editor XR loaders.");
                    }
                }

                EditorUtility.SetDirty(restoredSettings.Manager);
                EditorUtility.SetDirty(restoredSettings);
                AssetDatabase.SaveAssetIfDirty(restoredSettings);
            }
        }

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (building && report != null && scene.path == SampleScene)
                ConfigureScene(scene, buildingLaboratory);
        }

        private static void ConfigureScene(Scene scene, bool laboratory)
        {
            var objects = scene.GetRootGameObjects();
            var chair = objects.Select(root => root.GetComponent<WheelchairController>()).Single(c => c != null);
            var sdk = objects.Select(root => root.GetComponent<BhapticsSDK2>()).Single(s => s != null);
            var sdkSettings = new SerializedObject(sdk);
            if (sdk.gameObject.activeSelf || sdkSettings.FindProperty("autoRunBhapticsPlayer").boolValue)
                throw new BuildFailedException("Expected inactive bHaptics root with Player auto-launch disabled.");
            sdk.enabled = false;

            var chairSettings = new SerializedObject(chair);
            chairSettings.FindProperty("inputMode").enumValueIndex = (int)(laboratory
                ? WheelchairController.InputMode.XR : WheelchairController.InputMode.Desktop);
            ((Behaviour)chairSettings.FindProperty("desktopInput").objectReferenceValue).enabled = !laboratory;
            ((Behaviour)chairSettings.FindProperty("xrInput").objectReferenceValue).enabled = laboratory;
            ((Behaviour)chairSettings.FindProperty("trackedPoseDriver").objectReferenceValue).enabled = laboratory;
            chairSettings.ApplyModifiedPropertiesWithoutUndo();

            if (chair.GetComponent<AdaptiveAudio>() == null || chair.GetComponent<GameSession>() == null)
                throw new BuildFailedException("Expected AdaptiveAudio and GameSession on the Wheelchair.");

            var futurift = chair.GetComponent<FuturiftMotionFeedback>();
            if (futurift == null || !futurift.enabled)
                throw new BuildFailedException("Expected FuturiftMotionFeedback on the Wheelchair.");
            futurift.SetBuildProfile(laboratory);

            if (!chair.TryGetComponent<LaboratoryControls>(out var operatorControls))
                operatorControls = chair.gameObject.AddComponent<LaboratoryControls>();
            var controls = new SerializedObject(operatorControls);
            controls.FindProperty("laboratoryBuild").boolValue = laboratory;
            if (!laboratory)
                chair.gameObject.AddComponent<DesktopBuildVerification>();
            controls.ApplyModifiedPropertiesWithoutUndo();

            Debug.Log("[BUILD] SampleScene settings: " + chair.Mode + " input, XR auto-start " +
                XRGeneralSettings.Instance.InitManagerOnStart + ", legacy bHaptics SDK inactive, direct Player connection " + laboratory + ".");
        }
    }
}
