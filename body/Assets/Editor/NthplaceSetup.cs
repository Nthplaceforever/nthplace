using System;
using System.IO;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

namespace Nthplace.EditorTools
{
    // One-time project setup, kept as code so it can be re-run and reviewed.
    // Menu: Nthplace > Set Up Project. Command line: -executeMethod Nthplace.EditorTools.NthplaceSetup.Run
    public static class NthplaceSetup
    {
        public const string VoidScenePath = "Assets/Scenes/Void.unity";
        const string OpenXRLoader = "UnityEngine.XR.OpenXR.OpenXRLoader";

        // OpenXR features to switch on, by class name: Quest controllers and hand tracking.
        static readonly string[] Features =
        {
            "OculusTouchControllerProfile",
            "HandInteractionProfile",
            "HandTracking",
            "MetaHandTrackingAim",
            "ARSessionFeature",   // Meta Quest: Session (needed by passthrough)
            "ARCameraFeature",    // Meta Quest: Camera (Passthrough)
            // Hidden helper the Meta features cannot work without. The editor is meant
            // to switch it on by itself, but did not when features were enabled from
            // code; without it passthrough reports "not supported" and turns itself off.
            "OpenXRLifeCycleFeature",
            // Passthrough reaches the headset as a separate picture layer behind ours.
            // This feature is what submits extra layers; without it the room is black.
            "OpenXRCompositionLayersFeature",
            // Only exist for the native Quest (Android) build:
            "MetaQuestFeature",                     // Meta Quest Support
            "MetaQuestTouchPlusControllerProfile",  // Quest 3 controllers
        };

        [MenuItem("Nthplace/Set Up Project")]
        public static void Run()
        {
            try
            {
                // The user works in other windows while the headset shows the scene,
                // so the app must keep running when it does not have focus.
                PlayerSettings.runInBackground = true;
                PlayerSettings.productName = "Nthplace";
                EnableUrp();
                ImportTextResources();
                EnableOpenXR(BuildTargetGroup.Standalone);
                BuildVoidScene();
                AssetDatabase.SaveAssets();
                Debug.Log("[Nthplace] Setup finished.");
            }
            catch (Exception e)
            {
                Debug.LogError("[Nthplace] Setup failed: " + e);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        // The built-in render pipeline drew nothing at all in the headset on Unity 6.6
        // (clear colour only), so the project uses URP. The settings assets in
        // Assets/Settings are copied from Unity's own URP template.
        const string UrpAssetPath = "Assets/Settings/PC_RPAsset.asset";
        const string UrpGlobalSettingsPath = "Assets/Settings/UniversalRenderPipelineGlobalSettings.asset";

        public static bool UrpIsOn => GraphicsSettings.defaultRenderPipeline != null;

        static void EnableUrp()
        {
            var pipeline = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(UrpAssetPath);
            if (pipeline == null) throw new Exception("URP asset not found at " + UrpAssetPath);
            var global = AssetDatabase.LoadAssetAtPath<RenderPipelineGlobalSettings>(UrpGlobalSettingsPath);
            if (global != null)
                EditorGraphicsSettings.SetRenderPipelineGlobalSettingsAsset<UnityEngine.Rendering.Universal.UniversalRenderPipeline>(global);

            // Thin lines and small text need anti-aliasing; HDR is not used.
            if (pipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp)
            {
                urp.msaaSampleCount = 4;
                urp.supportsHDR = false;
                EditorUtility.SetDirty(urp);
            }

            // Passthrough shows through wherever the picture is transparent. Post-
            // processing and extra renderer features (the template ships with
            // ambient occlusion) force an intermediate image that loses that.
            var rendererData = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRendererData>("Assets/Settings/PC_Renderer.asset");
            if (rendererData != null)
            {
                foreach (var feature in rendererData.rendererFeatures.ToArray())
                    if (feature != null) AssetDatabase.RemoveObjectFromAsset(feature);
                var serialized = new SerializedObject(rendererData);
                serialized.FindProperty("m_RendererFeatures").ClearArray();
                serialized.FindProperty("m_RendererFeatureMap").ClearArray();
                serialized.FindProperty("postProcessData").objectReferenceValue = null;
                serialized.FindProperty("m_IntermediateTextureMode").intValue = 0; // Auto
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(rendererData);
            }

            GraphicsSettings.defaultRenderPipeline = pipeline;
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = pipeline;
            }
            QualitySettings.SetQualityLevel(current, false);
            Debug.Log("[Nthplace] URP is on: " + pipeline.name);
        }

        // Builds the app that runs on the Quest itself (no Link). Menu, or from the
        // command line: -buildTarget Android -executeMethod Nthplace.EditorTools.NthplaceSetup.BuildQuest
        public const string QuestApkPath = "Builds/Nthplace.apk";

        [MenuItem("Nthplace/Build for Quest (native)")]
        public static void BuildQuest()
        {
            try
            {
                if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
                    throw new Exception("Android Build Support is not installed for this editor");

                var android = UnityEditor.Build.NamedBuildTarget.Android;
                PlayerSettings.SetApplicationIdentifier(android, "com.nthplace.app");
                PlayerSettings.productName = "Nthplace";
                PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)32; // Quest 3 system software
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { UnityEngine.Rendering.GraphicsDeviceType.Vulkan });
                // The app talks to the brain over a socket.
                PlayerSettings.Android.forceInternetPermission = true;

                EnableUrp();
                EnableOpenXR(BuildTargetGroup.Android);
                AssetDatabase.SaveAssets();

                Directory.CreateDirectory(Path.GetDirectoryName(QuestApkPath));
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { VoidScenePath },
                    locationPathName = QuestApkPath,
                    target = BuildTarget.Android,
                    targetGroup = BuildTargetGroup.Android,
                    options = BuildOptions.None,
                });
                var summary = report.summary;
                Debug.Log($"[Nthplace] Quest build {summary.result}: {summary.totalErrors} errors, {summary.totalSize / (1024 * 1024)} MB, {summary.totalTime.TotalSeconds:F0} s -> {QuestApkPath}");
                if (summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                    throw new Exception("build " + summary.result);
            }
            catch (Exception e)
            {
                Debug.LogError("[Nthplace] Quest build failed: " + e);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        // TextMeshPro needs its default font and settings imported once per project.
        static void ImportTextResources()
        {
            if (AssetDatabase.IsValidFolder("Assets/TextMesh Pro")) return;
            AssetDatabase.ImportPackage("Packages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage", false);
            AssetDatabase.Refresh();
            Debug.Log("[Nthplace] Imported TextMeshPro essentials.");
        }

        static void EnableOpenXR(BuildTargetGroup group)
        {
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
            {
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                Directory.CreateDirectory("Assets/XR");
                AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, perTarget, true);
            }
            if (!perTarget.HasSettingsForBuildTarget(group)) perTarget.CreateDefaultSettingsForBuildTarget(group);
            if (!perTarget.HasManagerSettingsForBuildTarget(group)) perTarget.CreateDefaultManagerSettingsForBuildTarget(group);

            var manager = perTarget.ManagerSettingsForBuildTarget(group);
            bool alreadyOn = false;
            foreach (var loader in manager.activeLoaders)
                if (loader != null && loader.GetType().FullName == OpenXRLoader) alreadyOn = true;
            if (!alreadyOn && !XRPackageMetadataStore.AssignLoader(manager, OpenXRLoader, group))
                throw new Exception("could not assign the OpenXR loader");
            perTarget.SettingsForBuildTarget(group).InitManagerOnStart = true;
            EditorUtility.SetDirty(perTarget);
            EditorUtility.SetDirty(manager);

            FeatureHelpers.RefreshFeatures(group);
            var openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (openxr == null) throw new Exception("OpenXR settings were not created");
            foreach (var feature in openxr.GetFeatures())
            {
                if (feature == null || Array.IndexOf(Features, feature.GetType().Name) < 0) continue;
                feature.enabled = true;
                EditorUtility.SetDirty(feature);
                Debug.Log("[Nthplace] OpenXR feature on (" + group + "): " + feature.GetType().Name);
            }
            EditorUtility.SetDirty(openxr);
        }

        static void BuildVoidScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.22f, 0.22f, 0.25f);

            // Head-tracked camera. Floor-level origin, so real height is kept.
            var rig = new GameObject("XR Origin");
            var origin = rig.AddComponent<XROrigin>();
            var offset = new GameObject("Camera Offset");
            offset.transform.SetParent(rig.transform, false);
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.SetParent(offset.transform, false);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.012f, 0.014f, 0.022f);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 100f;
            camGo.AddComponent<AudioListener>();
            var driver = camGo.AddComponent<TrackedPoseDriver>();
            driver.positionInput = new InputActionProperty(new InputAction("Head Position", InputActionType.Value, "<XRHMD>/centerEyePosition", expectedControlType: "Vector3"));
            driver.rotationInput = new InputActionProperty(new InputAction("Head Rotation", InputActionType.Value, "<XRHMD>/centerEyeRotation", expectedControlType: "Quaternion"));
            driver.ignoreTrackingState = true;
            origin.Camera = cam;
            origin.CameraFloorOffsetObject = offset;
            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
            origin.CameraYOffset = 1.2f; // seated eye height, used when no headset is running

            var lightGo = new GameObject("Key Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 0.9f;
            light.color = new Color(0.9f, 0.93f, 1f);
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // Everything placed around the user hangs under Content, which
            // Recenter moves in front of the user's gaze. The agents themselves
            // are created at run time from what the brain reports.
            var content = new GameObject("Content");
            var app = new GameObject("Nthplace");
            var brain = app.AddComponent<Nthplace.BrainClient>();
            var field = app.AddComponent<Nthplace.AgentField>();
            field.brain = brain;
            field.content = content.transform;
            field.lineMaterial = MakeMaterial("Assets/Materials/Line.mat", Color.white, "Universal Render Pipeline/Unlit");
            field.panelMaterial = MakeMaterial("Assets/Materials/Panel.mat", new Color(0.035f, 0.04f, 0.055f), "Universal Render Pipeline/Unlit");
            app.AddComponent<Nthplace.Recenter>().content = content.transform;
            var selector = app.AddComponent<Nthplace.AgentSelector>();
            selector.brain = brain;
            selector.field = field;
            app.AddComponent<Nthplace.Sharpness>();

            // Desk mode: passthrough. The AR session and camera manager come from
            // AR Foundation; Unity's Meta OpenXR package feeds them over Link.
            new GameObject("AR Session").AddComponent<ARSession>();
            var passthrough = camGo.AddComponent<ARCameraManager>();
            passthrough.enabled = false;
            var mode = app.AddComponent<Nthplace.ModeSwitch>();
            mode.viewCamera = cam;
            mode.passthrough = passthrough;
            mode.field = field;
            mode.voidOnly = new GameObject[0];
            mode.voidColor = cam.backgroundColor;

            Directory.CreateDirectory(Path.GetDirectoryName(VoidScenePath));
            if (!EditorSceneManager.SaveScene(scene, VoidScenePath)) throw new Exception("could not save the Void scene");
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(VoidScenePath, true) };
        }

        static Material MakeMaterial(string path, Color color, string shaderName = "Universal Render Pipeline/Lit")
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find(shaderName);
            if (shader == null) throw new Exception("shader not found: " + shaderName);
            if (material == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0.15f);
            EditorUtility.SetDirty(material);
            return material;
        }
    }

    // Pressing Play always starts in the Void scene, whatever scene is open.
    [InitializeOnLoad]
    static class PlayFromVoid
    {
        static PlayFromVoid()
        {
            EditorApplication.delayCall += () =>
            {
                // Finish setup by itself the first time the editor sees a project
                // that has not been switched to URP yet.
                if (!NthplaceSetup.UrpIsOn && !EditorApplication.isPlayingOrWillChangePlaymode && !Application.isBatchMode)
                    NthplaceSetup.Run();

                var scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(NthplaceSetup.VoidScenePath);
                if (scene != null) EditorSceneManager.playModeStartScene = scene;
            };
        }
    }
}
