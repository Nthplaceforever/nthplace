using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEditor;

namespace Nthplace.EditorTools
{
    // Takes pictures of a room on the PC, with no headset: four views from where
    // the user sits (ahead, right, behind, left), side by side in one PNG. It is
    // for checking a recipe's look when the headset is not to hand.
    //
    // It builds the room with the same code the headset uses (the sky, the
    // ground and layers, the lit shader with its point lights, the particles at
    // one moment), so shapes, colours, haze and light are the headset's. It is
    // still a flat picture through an ordinary camera: it cannot show scale,
    // depth, movement, sound or the frame rate, and soft clouds (the Nebula sky)
    // are left out because they are made over many frames.
    //
    // Command line (editor closed):
    //   Unity.exe -batchmode -projectPath body -buildTarget Android
    //     -executeMethod Nthplace.EditorTools.RoomPhoto.Run -logFile body/Logs/room-photo.log
    // It photographs every recipe in Assets/Resources/Rooms and docs/room-examples,
    // or only the files named in the environment variable ROOM_PHOTO (separated
    // by ;). Pictures go to body/Logs/photos/<id>.png. Do not pass -nographics.
    public static class RoomPhoto
    {
        const int Width = 960, Height = 720;        // each view
        const float EyeHeight = 1.2f;               // the layout is made for a seated eye at this height
        const float Time_ = 7.3f;                   // the moment the particles and lights are caught at

        [MenuItem("Nthplace/Photograph the rooms")]
        public static void Run()
        {
            int failed = 0;
            try
            {
                string project = Path.GetDirectoryName(Application.dataPath);
                string outFolder = Path.Combine(project, "Logs", "photos");
                Directory.CreateDirectory(outFolder);
                var files = new List<string>();
                string asked = Environment.GetEnvironmentVariable("ROOM_PHOTO");
                if (!string.IsNullOrEmpty(asked)) files.AddRange(asked.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
                else
                {
                    files.AddRange(Directory.GetFiles(Path.Combine(Application.dataPath, "Resources", "Rooms"), "*.json"));
                    string examples = Path.Combine(Path.GetDirectoryName(project), "docs", "room-examples");
                    if (Directory.Exists(examples)) files.AddRange(Directory.GetFiles(examples, "*.json"));
                }
                foreach (string file in files)
                {
                    RoomRecipe recipe = RoomRecipe.Read(File.ReadAllText(file), out string error);
                    if (recipe == null) { Debug.LogError("[Nthplace] room photo: " + file + " refused: " + error); failed++; continue; }
                    string picture = Path.Combine(outFolder, recipe.id + ".png");
                    try
                    {
                        File.WriteAllBytes(picture, Photograph(recipe));
                        Debug.Log("[Nthplace] room photo: " + picture);
                    }
                    catch (Exception e) { Debug.LogError("[Nthplace] room photo: " + recipe.id + " failed: " + e); failed++; }
                }
            }
            catch (Exception e) { Debug.LogError("[Nthplace] room photo failed: " + e); failed++; }
            if (Application.isBatchMode) EditorApplication.Exit(failed == 0 ? 0 : 1);
        }

        static byte[] Photograph(RoomRecipe recipe)
        {
            var things = new List<UnityEngine.Object>();
            var root = new GameObject("Room Photo");
            things.Add(root);
            try
            {
                // The camera, where the user's eyes are.
                var cameraObject = new GameObject("Photo Camera");
                cameraObject.transform.SetParent(root.transform, false);
                cameraObject.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
                var camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = recipe.Background;
                camera.fieldOfView = 80f;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 100f;
                camera.allowHDR = false;
                camera.enabled = false;

                // The sky: built by the headset's own code, which needs to be told the camera.
                var mode = root.AddComponent<ModeSwitch>();
                mode.viewCamera = camera;
                RoomVista.Immediate = true;     // paint a nebula now, not over the next frames
                RoomSky sky = RoomSky.Build(recipe, mode, false);
                if (sky != null)
                {
                    sky.transform.SetParent(root.transform, true);
                    sky.transform.position = camera.transform.position;
                    foreach (MeshRenderer part in sky.GetComponentsInChildren<MeshRenderer>(true)) part.enabled = true;
                }

                // The ground and the layers.
                Shader plain = RoomBody.Find("Nthplace/Room", "NthplaceRoom"), lit = RoomBody.Find("Nthplace/RoomLit", "NthplaceRoomLit");
                if (recipe.ground.type != "none")
                    Part(root.transform, "Ground", RoomFloor.Make(recipe), recipe.ground.type == "grid", false, plain, lit, things);
                foreach (RoomLayer layer in recipe.geometry)
                {
                    List<RoomMeshData> meshes = RoomBody.Layer(recipe, layer, out _);
                    foreach (RoomMeshData mesh in meshes)
                        Part(root.transform, layer.name, mesh, layer.shape == "card" || layer.shape == "blade", layer.Adds, plain, lit, things);
                }

                // The point lights, as the headset hands them to the lit shader.
                var places = new Vector4[RoomRecipe.MostPoints];
                var colours = new Vector4[RoomRecipe.MostPoints];
                for (int i = 0; i < places.Length; i++)
                {
                    places[i] = new Vector4(0f, -1000f, 0f, 1f);
                    if (i >= recipe.lights.points.Length) continue;
                    RoomPoint point = recipe.lights.points[i];
                    Vector3 place = RoomRead.Point(point.position, Vector3.zero);
                    Color colour = recipe.grade.Apply(RoomRead.Colour(point.color, Color.white));
                    places[i] = new Vector4(place.x, place.y, place.z, point.range);
                    colours[i] = new Vector4(colour.r, colour.g, colour.b, 0f) * point.intensity;
                }
                Shader.SetGlobalVectorArray("_RoomLightPos", places);
                Shader.SetGlobalVectorArray("_RoomLightCol", colours);

                // Four views into one picture: ahead, right, behind, left.
                var sheet = new Texture2D(Width * 4, Height, TextureFormat.RGB24, false);
                things.Add(sheet);
                var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                things.Add(target);
                camera.targetTexture = target;
                for (int view = 0; view < 4; view++)
                {
                    camera.transform.localRotation = Quaternion.Euler(-4f, view * 90f, 0f);
                    // The particles face the camera, so they are made again for each view.
                    var specks = new List<UnityEngine.Object>();
                    for (int i = 0; i < recipe.particles.Length; i++)
                        Specks(root.transform, recipe, i, camera.transform, plain, specks);
                    camera.Render();
                    RenderTexture.active = target;
                    sheet.ReadPixels(new Rect(0, 0, Width, Height), view * Width, 0);
                    RenderTexture.active = null;
                    foreach (UnityEngine.Object speck in specks) UnityEngine.Object.DestroyImmediate(speck);
                }
                sheet.Apply();
                camera.targetTexture = null;
                return sheet.EncodeToPNG();
            }
            finally
            {
                things.Reverse();
                foreach (UnityEngine.Object thing in things) if (thing != null) UnityEngine.Object.DestroyImmediate(thing);
            }
        }

        static void Part(Transform parent, string name, RoomMeshData data, bool bothSides, bool adds, Shader plain, Shader lit, List<UnityEngine.Object> things)
        {
            if (data.points.Count == 0) return;
            var mesh = new Mesh { name = name, indexFormat = data.points.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(data.points);
            mesh.SetColors(data.colours);
            if (data.Lit) { mesh.SetNormals(data.normals); mesh.SetUVs(0, data.albedo); }
            var indices = new int[data.points.Count];
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
            mesh.SetIndices(indices, MeshTopology.Triangles, 0, true);
            var material = new Material(data.Lit ? lit : plain);
            material.SetFloat("_Cull", (float)(bothSides ? CullMode.Off : CullMode.Back));
            if (adds)
            {
                material.SetFloat("_SrcBlend", (float)BlendMode.One);
                material.SetFloat("_DstBlend", (float)BlendMode.One);
                material.SetFloat("_ZWrite", 0f);
                material.renderQueue = 2800;
            }
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            part.AddComponent<MeshRenderer>().sharedMaterial = material;
            things.Add(mesh);
            things.Add(material);
        }

        // One emitter's particles at one moment, as the headset draws them: a small
        // diamond each, bright in the middle, facing the camera.
        static void Specks(Transform parent, RoomRecipe recipe, int index, Transform view, Shader shader, List<UnityEngine.Object> made)
        {
            RoomEmitter emitter = recipe.particles[index];
            var places = new List<Vector3>();
            var levels = new List<float>();
            RoomParticles.Sample(recipe, index, Time_, places, levels);
            Color colour = recipe.grade.Apply(emitter.Colour);
            Vector3 right = view.right * (emitter.size / 2f), up = view.up * (emitter.size / 2f);
            var points = new List<Vector3>();
            var colours = new List<Color32>();
            var triangles = new List<int>();
            for (int i = 0; i < places.Count; i++)
            {
                Vector3 p = places[i];
                float level = levels[i];
                if (p.x * p.x + p.z * p.z < recipe.keepClear * recipe.keepClear && p.y > -0.5f && p.y < 3.5f) level = 0f;
                int first = points.Count;
                points.Add(p); points.Add(p + right); points.Add(p + up); points.Add(p - right); points.Add(p - up);
                colours.Add(new Color(colour.r * level, colour.g * level, colour.b * level, 1f));
                for (int corner = 0; corner < 4; corner++) colours.Add(new Color32(0, 0, 0, 255));
                for (int corner = 0; corner < 4; corner++) { triangles.Add(first); triangles.Add(first + 1 + corner); triangles.Add(first + 1 + (corner + 1) % 4); }
            }
            var mesh = new Mesh { name = "Specks", indexFormat = points.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(points);
            mesh.SetColors(colours);
            mesh.SetTriangles(triangles, 0);
            var material = new Material(shader);
            material.SetFloat("_SrcBlend", (float)BlendMode.One);
            material.SetFloat("_DstBlend", (float)BlendMode.One);
            material.SetFloat("_ZWrite", 0f);
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.renderQueue = 2801;
            var part = new GameObject("Specks " + emitter.kind);
            part.transform.SetParent(parent, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            part.AddComponent<MeshRenderer>().sharedMaterial = material;
            made.Add(part);
            made.Add(mesh);
            made.Add(material);
        }
    }
}
