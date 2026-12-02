using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEditor;

namespace Nthplace.EditorTools
{
    // Takes pictures of the Delta-flow maps on the PC, with no headset. Each map
    // is built by the headset's own code (FlowScene) and photographed from where
    // four places: from behind and above the user, to see the whole wall and
    // where things lie on it (whole, and one step from the middle of the story);
    // from the user's eyes looking straight ahead (eyes); and from the user's
    // eyes looking down at the desk with one point picked (desk).
    //
    // It also reads every map with the headset's reader, so a map the headset
    // would refuse fails here first.
    //
    // Command line (editor closed):
    //   Unity.exe -batchmode -projectPath body -buildTarget Android
    //     -executeMethod Nthplace.EditorTools.FlowPhoto.Run -logFile body/Logs/flow-photo.log
    // Pictures go to body/Logs/photos/flow-<id>-<view>.png. Do not pass -nographics.
    public static class FlowPhoto
    {

        [MenuItem("Nthplace/Photograph the flow maps")]
        public static void Run()
        {
            int failed = 0;
            try
            {
                string project = Path.GetDirectoryName(Application.dataPath);
                string outFolder = Path.Combine(project, "Logs", "photos");
                Directory.CreateDirectory(outFolder);
                foreach (string file in Directory.GetFiles(Path.Combine(Application.dataPath, "Resources", "Flows"), "*.json"))
                {
                    FlowFile map = FlowFile.Read(File.ReadAllText(file), out string error);
                    if (map == null) { Debug.LogError("[Nthplace] flow photo: " + file + " refused: " + error); failed++; continue; }
                    try
                    {
                        int middle = Mathf.Min(map.steps.Length - 1, 5);
                        Shoot(map, -1, -1, "wide", Path.Combine(outFolder, "flow-" + map.id + "-whole.png"));
                        if (middle >= 0) Shoot(map, middle, -1, "wide", Path.Combine(outFolder, "flow-" + map.id + "-step.png"));
                        Shoot(map, -1, -1, "eyes", Path.Combine(outFolder, "flow-" + map.id + "-eyes.png"));
                        Shoot(map, middle, Mathf.Min(map.nodes.Length - 1, 8), "desk", Path.Combine(outFolder, "flow-" + map.id + "-desk.png"));
                        Debug.Log("[Nthplace] flow photo: " + map.id + " done, " + map.nodes.Length + " nodes, " + map.links.Length + " links, " + map.steps.Length + " steps");
                    }
                    catch (Exception e) { Debug.LogError("[Nthplace] flow photo: " + map.id + " failed: " + e); failed++; }
                }
            }
            catch (Exception e) { Debug.LogError("[Nthplace] flow photo failed: " + e); failed++; }
            if (Application.isBatchMode) EditorApplication.Exit(failed == 0 ? 0 : 1);
        }

        // `view` is where the camera stands: "wide", "eyes" or "desk" (above).
        static void Shoot(FlowFile map, int step, int picked, string view, string picture)
        {
            int Width = view == "wide" ? 2600 : 1800, Height = view == "wide" ? 1100 : 1350;
            var things = new List<UnityEngine.Object>();
            var root = new GameObject("Flow Photo");
            things.Add(root);
            try
            {
                // The eyes are at the origin; the wall's middle is straight ahead, as FlowMap places it.
                var board = new GameObject("Board").transform;
                board.SetParent(root.transform, false);
                board.localPosition = new Vector3(0f, 0.05f, FlowScene.Radius);
                var buttons = new List<KeyValuePair<string, Action>>();
                foreach (string name in new[] { "Back", "Next", "Whole map", "Another map", "Close" })
                    buttons.Add(new KeyValuePair<string, Action>(name, null));
                // Every point that names a closer map is drawn as one that opens.
                var scene = new FlowScene(map, board, null, buttons, id => true);
                scene.Show(step, picked);
                scene.Settle();
                scene.Tick(0f, 3.7f);
                // Nothing runs LateUpdate here, so paint the buttons as they would be at rest.
                foreach (UiButton button in root.GetComponentsInChildren<UiButton>(true)) Rest(button);
                foreach (TextMeshPro label in root.GetComponentsInChildren<TextMeshPro>(true)) label.ForceMeshUpdate(true, true);

                var cameraObject = new GameObject("Photo Camera");
                cameraObject.transform.SetParent(root.transform, false);
                if (view == "wide")
                {
                    cameraObject.transform.localPosition = new Vector3(0f, 1.1f, -2.3f);
                    cameraObject.transform.LookAt(root.transform.TransformPoint(new Vector3(0f, 0.2f, FlowScene.Radius)));
                }
                else cameraObject.transform.localRotation = Quaternion.Euler(view == "desk" ? 27f : -4f, 0f, 0f);
                var camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.012f, 0.014f, 0.02f);
                camera.fieldOfView = view == "wide" ? 52f : view == "desk" ? 60f : 85f;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 50f;
                camera.allowHDR = false;
                camera.enabled = false;

                var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                things.Add(target);
                var sheet = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                things.Add(sheet);
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                sheet.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                RenderTexture.active = null;
                sheet.Apply();
                camera.targetTexture = null;
                File.WriteAllBytes(picture, sheet.EncodeToPNG());
                scene.Destroy();
            }
            finally
            {
                things.Reverse();
                foreach (UnityEngine.Object thing in things) if (thing != null) UnityEngine.Object.DestroyImmediate(thing);
            }
        }

        static void Rest(UiButton button)
        {
            foreach (Renderer part in button.GetComponentsInChildren<Renderer>(true))
            {
                if (part.GetComponent<TextMeshPro>() != null || part.sharedMaterial == null || !part.sharedMaterial.HasProperty(Ui.BaseColor)) continue;
                part.sharedMaterial.SetColor(Ui.BaseColor, Color.Lerp(button.Fill, Color.white, button.Focused ? 0.2f : 0.07f));
                part.sharedMaterial.SetColor(Ui.BottomColor, Color.Lerp(button.Fill, Color.black, 0.12f));
                if (button.Focused) part.sharedMaterial.SetColor(Ui.BorderColor, Ui.BorderLit);
            }
            foreach (TextMeshPro label in button.GetComponentsInChildren<TextMeshPro>(true))
                if (label.transform.localPosition.y >= 0f) label.color = button.TextColor;
        }
    }
}
