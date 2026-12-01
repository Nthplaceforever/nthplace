using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Nthplace
{
    // The measuring tool for rooms (docs/rooms-plan.md, section 1.13 and phase 0
    // of section 6; how to run it: docs/rooms-bench.md). It adds one kind of load
    // at a time in front of the headset, in steps that roughly double, so the
    // step at which the frame rate drops can be read from the log. Off until
    // asked, and it removes everything it made when switched off.
    //
    //   Insert       twice within 2 seconds: on. Then once:       adb keyevent 124
    //                next kind of load
    //   Home         one level up                                 adb keyevent 122
    //   Scroll Lock  one level down (0 = nothing added)           adb keyevent 116
    //   Pause/Break  off                                          adb keyevent 121
    //
    // Twice, so that a stray press on a real keyboard shows nothing. Also "Room
    // bench: on or off" in the command list, which needs no second press. While
    // on it holds the frame-rate readout on and writes, once a second:
    //
    //   [Nthplace] bench type=tris level=3 value=60000 tris=60000 draws=4 parts=0 lights=0
    //
    // tris, draws, parts and lights are what the bench itself added; today's
    // interface and sky are on top of that.
    //
    // The load is placed where the head faces when the bench is switched on or
    // the kind is changed, 4 m or more away, and stays there.
    public class RoomBench : MonoBehaviour
    {
        enum Load { Tris, LitTris, Draws, Particles, ParticleSize, Glow, Lights, Worst }

        // Names as logged, and the levels of each. `value` in the log is the entry
        // here; for lit triangles it is what was really built, which is the same.
        static readonly string[] Names = { "tris", "littris", "draws", "particles", "partsize", "glow", "lights", "worst" };
        static readonly float[][] Levels =
        {
            new float[] { 15000, 30000, 60000, 120000, 240000, 480000, 960000, 1920000 },  // unlit triangles
            new float[] { 6000, 12000, 24000, 48000, 96000, 192000, 384000, 768000 },      // lit triangles
            new float[] { 25, 50, 100, 200, 400, 800, 1600, 3200 },                        // draw calls
            new float[] { 250, 500, 1000, 2000, 4000, 8000, 16000, 32000 },                // particles
            new float[] { 0.0375f, 0.053f, 0.075f, 0.106f, 0.15f, 0.21f, 0.3f, 0.42f, 0.6f, 0.85f }, // particle size, metres
            new float[] { 0.5f, 1, 2, 4, 8, 16, 32, 64 },                                  // glow cover
            new float[] { 0, 1, 2, 4, 8, 16, 24, 32 },                                     // point lights (32 is URP's mobile limit)
            new float[] { 0 },                                                             // worst legal recipe: value is its budget points
        };

        const int PartCountForSize = 1500;       // the plan's particle cap
        const float PartSizeForCount = 0.015f;   // small, so that the count test is not a fill test
        const int LightLayerTris = 19800;        // about the plan's lit cap, under the point lights

        // The worst legal recipe: 100 points (plan 1.12). A first guess at the
        // costliest mix; change it once the other kinds have been measured.
        // The sky already on screen (Nebula skin) is counted, not built.
        const float SkyPoints = 16f;             // about 8,000 stars (8) + clouds (5) + 3 draws
        const int WorstLitTris = 19800;          // 29.7 points
        const int WorstExtraDraws = 12;          // plus 4 lit chunks, 1 glow, 1 particles: 18 points
        const int WorstParts = 1000;             // 20 points
        const float WorstPartCover = 0.05f;      // the cap
        const int WorstLights = 2;               // 16 points
        const float WorstGlowCover = 2.5f;       // the cap

        // Where things go, in metres from the head. All beyond the plan's keepClear of 3.5.
        const float WallDistance = 5f;
        const float WallWidth = 6f;              // about 62 degrees across
        const float WallHeight = 4.5f;           // about 48 degrees up and down
        const float LayerGap = 0.6f;
        const float GlowDistance = 4.2f;
        const float GlowPerSheet = 0.5f;         // cover of one sheet: width x height / distance squared
        const float PartDistance = 4.5f;
        static readonly Vector3 PartRegion = new Vector3(3f, 2.4f, 0.8f);

        const float LabelDistance = 0.9f;
        const float LabelPitch = 23.5f;          // degrees down: just under the frame-rate readout
        const float FollowRate = 5f;
        const int Cells = 8;                     // brightness steps in the particle picture
        const int CellPixels = 32;
        const float SecondPress = 2f;            // seconds in which Insert must come again to switch on

        static RoomBench instance;

        AgentField field;
        Transform head;
        Material unlitAsset, addAsset, litAsset;

        bool on;
        int type, level;                         // level 0 = nothing added, 1.. = Levels
        float value, sinceLog;
        float firstPress = -10f;                 // when Insert was pressed once while off
        int tris, draws, parts, lights;

        Transform anchor;                        // where the loads hang
        GameObject content;
        readonly List<Object> made = new List<Object>();

        // Particles, rewritten every frame.
        Mesh partMesh;
        Vector3[] partHome, partVelocity, partVertices;
        Vector2[] partUv;
        float[] partPhase, partRate;
        float partSize, partTime;

        Transform labelRoot;
        TextMeshPro label;
        Quaternion aim;
        bool placed;

        InputAction nextKey, upKey, downKey, offKey;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<RoomBench>() == null)
                agentField.gameObject.AddComponent<RoomBench>();
        }

        // For the command list.
        public static void Toggle()
        {
            if (instance == null) return;
            if (instance.on) instance.Off();
            else instance.Next();
        }

        void Awake()
        {
            instance = this;
            field = GetComponent<AgentField>();
            nextKey = Listen("<Keyboard>/insert", Insert);
            upKey = Listen("<Keyboard>/home", () => Step(1));
            downKey = Listen("<Keyboard>/scrollLock", () => Step(-1));
            offKey = Listen("<Keyboard>/pause", Off);
        }

        // Told of the key by the input system, so nothing is polled while off.
        InputAction Listen(string binding, System.Action act)
        {
            var action = new InputAction("Room bench " + binding, InputActionType.Button, binding);
            action.performed += _ =>
            {
                // Ctrl+Home belongs to Hands.
                if (Keyboard.current != null && Keyboard.current.ctrlKey.isPressed) return;
                act();
            };
            action.Enable();
            return action;
        }

        // The Insert key. Off, it takes two presses close together.
        void Insert()
        {
            if (!on && Time.unscaledTime - firstPress > SecondPress)
            {
                firstPress = Time.unscaledTime;
                Debug.Log("[Nthplace] bench: press Insert again to switch on");
                return;
            }
            firstPress = -10f;
            Next();
        }

        void Next()
        {
            if (!on)
            {
                if (!SwitchOn()) return;
                type = 0;
            }
            else type = (type + 1) % Names.Length;
            level = 1;
            Anchor();
            Build();
        }

        void Step(int by)
        {
            if (!on) return;
            int to = Mathf.Clamp(level + by, 0, Levels[type].Length);
            if (to == level) { field.Flash(by > 0 ? "Room bench: highest level" : "Room bench: lowest level", 2f); return; }
            level = to;
            Build();
        }

        bool SwitchOn()
        {
            if (Camera.main == null) return false;
            head = Camera.main.transform;
            unlitAsset = Resources.Load<Material>("Rooms/RoomBenchUnlit");
            addAsset = Resources.Load<Material>("Rooms/RoomBenchAdd");
            litAsset = Resources.Load<Material>("Rooms/RoomBenchLit");
            if (!Usable(unlitAsset, "RoomBenchUnlit") | !Usable(addAsset, "RoomBenchAdd") | !Usable(litAsset, "RoomBenchLit"))
            {
                field.Flash("Room bench: a material is missing or cannot draw. See the log.", 6f);
                return false;
            }

            on = true;
            anchor = new GameObject("Room Bench").transform;
            labelRoot = new GameObject("Room Bench Label").transform;
            label = Ui.Label(labelRoot, Vector3.zero, 0.7f, 0.03f, "", 0.11f, Ui.Text, TextAlignmentOptions.Center);
            label.parseCtrlCharacters = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            labelRoot.gameObject.SetActive(false);   // until it has been put in view
            placed = false;
            FrameRate.Hold(true);
            return true;
        }

        static bool Usable(Material material, string materialName)
        {
            if (material == null || material.shader == null || !material.shader.isSupported)
            {
                Debug.LogError("[Nthplace] bench: " + materialName + " is missing or its shader cannot draw here.");
                return false;
            }
            Debug.Log("[Nthplace] bench material " + materialName + " shader=" + material.shader.name + " keywords=" + string.Join(",", material.shaderKeywords));
            return true;
        }

        void Off()
        {
            if (!on) return;
            on = false;
            Clear();
            if (anchor != null) Destroy(anchor.gameObject);
            if (labelRoot != null) Destroy(labelRoot.gameObject);
            anchor = labelRoot = null;
            label = null;
            FrameRate.Hold(false);
            Debug.Log("[Nthplace] bench off");
        }

        void Anchor()
        {
            // The head's own tilt too: a headset lying on a desk still sees the load.
            anchor.SetPositionAndRotation(head.position, head.rotation);
        }

        void Clear()
        {
            if (content != null) { content.SetActive(false); Destroy(content); }
            content = null;
            foreach (Object thing in made) if (thing != null) Destroy(thing);
            made.Clear();
            partMesh = null;
            partHome = partVelocity = partVertices = null;
            partUv = null;
            partPhase = partRate = null;
            tris = draws = parts = lights = 0;
        }

        void Build()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Clear();
            content = new GameObject("Load");
            content.transform.SetParent(anchor, false);
            Random.State before = Random.state;
            Random.InitState(4477);              // the same picture every run

            Load load = (Load)type;
            value = level == 0 ? 0f : Levels[type][level - 1];
            if (level > 0)
                switch (load)
                {
                    case Load.Tris:
                        Boxes((int)value / 12, Own(unlitAsset, new Color(0.11f, 0.13f, 0.19f)), 4, 0.55f);
                        break;
                    case Load.LitTris:
                        Boxes((int)value / 12, Own(litAsset, new Color(0.35f, 0.37f, 0.42f)), 4, 0.55f);
                        break;
                    case Load.Draws:
                        Singles((int)value, WallDistance - 0.2f);
                        break;
                    case Load.Particles:
                        Particles((int)value, PartSizeForCount);
                        break;
                    case Load.ParticleSize:
                        Particles(PartCountForSize, value);
                        break;
                    case Load.Glow:
                        Glow(value);
                        break;
                    case Load.Lights:
                        // One layer of large boxes, so that most of the wall is lit pixels.
                        Boxes(LightLayerTris / 12, Own(litAsset, new Color(0.35f, 0.37f, 0.42f)), 1, 0.9f);
                        PointLights((int)value);
                        break;
                    case Load.Worst:
                        Boxes(WorstLitTris / 12, Own(litAsset, new Color(0.35f, 0.37f, 0.42f)), 1, 0.9f);
                        Singles(WorstExtraDraws, WallDistance - 0.5f);
                        Particles(WorstParts, PartDistance * Mathf.Sqrt(WorstPartCover / WorstParts));
                        Glow(WorstGlowCover);
                        PointLights(WorstLights);
                        value = Points();
                        break;
                }

            Random.state = before;
            sinceLog = 0f;
            Describe();
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "[Nthplace] bench built type={0} level={1} ms={2:0.0} desk={3}",
                Names[type], level, watch.Elapsed.TotalMilliseconds, Desk() ? 1 : 0));
        }

        // The plan's budget for what the worst recipe really built.
        float Points()
        {
            int particleTris = parts * 2;
            int geometry = tris - particleTris;
            return SkyPoints + geometry / 2000f + WorstLitTris / 1000f + draws + parts / 50f + lights * 8f;
        }

        static bool Desk()
        {
            var mode = FindFirstObjectByType<ModeSwitch>();
            return mode != null && mode.Desk;
        }

        // --- the loads ---------------------------------------------------------

        // A copy of a material asset, so the shader variant the build kept is used.
        Material Own(Material asset, Color color)
        {
            var material = new Material(asset);
            material.SetColor(Ui.BaseColor, color);
            made.Add(material);
            return material;
        }

        MeshRenderer Show(Mesh mesh, Material material, string partName)
        {
            var go = new GameObject(partName);
            go.transform.SetParent(content.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var shown = go.AddComponent<MeshRenderer>();
            shown.sharedMaterial = material;
            shown.shadowCastingMode = ShadowCastingMode.Off;
            shown.receiveShadows = false;
            shown.lightProbeUsage = LightProbeUsage.Off;
            shown.reflectionProbeUsage = ReflectionProbeUsage.Off;
            draws++;
            return shown;
        }

        static readonly Vector3[] Faces = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };

        // Boxes in a grid across the view, merged into one mesh, or four when over
        // 10,000 triangles, as the plan's builder will do.
        void Boxes(int count, Material material, int layers, float fill)
        {
            int perLayer = Mathf.CeilToInt(count / (float)layers);
            int columns = Mathf.CeilToInt(Mathf.Sqrt(perLayer * WallWidth / WallHeight));
            int rows = Mathf.CeilToInt(perLayer / (float)columns);
            float stepX = WallWidth / columns, stepY = WallHeight / rows;
            float size = fill * Mathf.Min(stepX, stepY);
            int chunks = count * 12 > 10000 ? 4 : 1;

            for (int c = 0; c < chunks; c++)
            {
                int first = (int)((long)count * c / chunks), end = (int)((long)count * (c + 1) / chunks);
                var vertices = new Vector3[(end - first) * 24];
                var normals = new Vector3[vertices.Length];
                var indices = new int[(end - first) * 36];
                int v = 0, t = 0;
                for (int i = first; i < end; i++)
                {
                    // Layers take turns, so every layer is spread over the whole wall.
                    int layer = i % layers, at = i / layers;
                    float shift = layer / (float)layers;   // so a layer is not hidden by the one in front
                    var centre = new Vector3(
                        -WallWidth * 0.5f + (at % columns + 0.25f + 0.5f * shift) * stepX,
                        -WallHeight * 0.5f + (at / columns + 0.25f + 0.5f * shift) * stepY,
                        WallDistance + layer * LayerGap);
                    // Turned a little, so three faces show and light has something to do.
                    Quaternion turn = Quaternion.Euler(Random.Range(10f, 35f), Random.Range(20f, 70f), 0f);
                    foreach (Vector3 face in Faces)
                    {
                        Vector3 side = new Vector3(face.y, face.z, face.x);
                        Vector3 other = Vector3.Cross(face, side);
                        Vector3 normal = turn * face, a = turn * side * (size * 0.5f), b = turn * other * (size * 0.5f);
                        Vector3 middle = centre + normal * (size * 0.5f);
                        vertices[v] = middle - a - b;
                        vertices[v + 1] = middle + a - b;
                        vertices[v + 2] = middle + a + b;
                        vertices[v + 3] = middle - a + b;
                        for (int k = 0; k < 4; k++) normals[v + k] = normal;
                        // Unity's front faces are clockwise.
                        indices[t++] = v; indices[t++] = v + 1; indices[t++] = v + 2;
                        indices[t++] = v; indices[t++] = v + 2; indices[t++] = v + 3;
                        v += 4;
                    }
                }
                var mesh = new Mesh { name = "Bench Boxes", indexFormat = IndexFormat.UInt32 };
                mesh.vertices = vertices;
                mesh.normals = normals;
                mesh.triangles = indices;
                mesh.UploadMeshData(true);
                made.Add(mesh);
                Show(mesh, material, "Boxes");
                tris += (end - first) * 12;
            }
        }

        // Small squares, each its own renderer and material with its own property
        // block, so that nothing (the SRP batcher included) can draw two together.
        void Singles(int count, float distance)
        {
            var mesh = new Mesh { name = "Bench Square" };
            mesh.vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f), new Vector3(0.5f, -0.5f) };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            made.Add(mesh);

            int columns = Mathf.CeilToInt(Mathf.Sqrt(count * WallWidth / WallHeight));
            int rows = Mathf.CeilToInt(count / (float)columns);
            // Smaller than the wall, which they would otherwise cover.
            float width = WallWidth * 0.8f, height = WallHeight * 0.8f;
            float stepX = width / columns, stepY = height / rows;
            float size = Mathf.Min(0.12f, 0.5f * Mathf.Min(stepX, stepY));
            var block = new MaterialPropertyBlock();
            for (int i = 0; i < count; i++)
            {
                var color = new Color(0.1f + 0.1f * Random.value, 0.14f, 0.2f);
                MeshRenderer one = Show(mesh, Own(unlitAsset, color), "Single");
                block.SetColor(Ui.BaseColor, color);
                one.SetPropertyBlock(block);
                one.transform.localPosition = new Vector3(
                    -width * 0.5f + (i % columns + 0.5f) * stepX, -height * 0.5f + (i / columns + 0.5f) * stepY, distance);
                one.transform.localScale = Vector3.one * size;
                tris += 2;
            }
        }

        // Sheets of faint added light, one in front of another, in one mesh. Each
        // covers GlowPerSheet of the view as the plan counts it.
        void Glow(float cover)
        {
            int sheets = Mathf.Max(1, Mathf.CeilToInt(cover / GlowPerSheet - 0.001f));
            float each = cover / sheets;
            var vertices = new Vector3[sheets * 4];
            var uv = new Vector2[vertices.Length];
            var indices = new int[sheets * 6];
            for (int i = 0; i < sheets; i++)
            {
                float distance = GlowDistance - i * 0.002f;
                float half = 0.5f * distance * Mathf.Sqrt(each);
                int v = i * 4;
                vertices[v] = new Vector3(-half, -half, distance);
                vertices[v + 1] = new Vector3(-half, half, distance);
                vertices[v + 2] = new Vector3(half, half, distance);
                vertices[v + 3] = new Vector3(half, -half, distance);
                int t = i * 6;
                indices[t] = v; indices[t + 1] = v + 1; indices[t + 2] = v + 2;
                indices[t + 3] = v; indices[t + 4] = v + 2; indices[t + 5] = v + 3;
            }
            var mesh = new Mesh { name = "Bench Glow", vertices = vertices, uv = uv, triangles = indices };
            made.Add(mesh);
            // Faint: 128 sheets must not turn the view white.
            Show(mesh, Own(addAsset, new Color(0.3f, 0.45f, 1f, 0.012f)), "Glow");
            tris += sheets * 2;
        }

        // The plan's particles: soft dots that add light, one mesh, moved by our
        // own code. URP Unlit ignores vertex colours, so twinkle picks one of a
        // few brightnesses in the picture through the texture coordinates.
        void Particles(int count, float size)
        {
            Texture2D dots = Dots();
            made.Add(dots);
            Material material = Own(addAsset, new Color(1f, 0.45f, 0.1f, 1f));
            material.SetTexture("_BaseMap", dots);

            partSize = size;
            partTime = 0f;
            partHome = new Vector3[count];
            partVelocity = new Vector3[count];
            partPhase = new float[count];
            partRate = new float[count];
            partVertices = new Vector3[count * 4];
            partUv = new Vector2[count * 4];
            var indices = new int[count * 6];
            for (int i = 0; i < count; i++)
            {
                partHome[i] = new Vector3(Random.value * PartRegion.x, Random.value * PartRegion.y, Random.value * PartRegion.z);
                partVelocity[i] = new Vector3(0f, Random.Range(0.3f, 0.7f), 0f);
                partPhase[i] = Random.value * Mathf.PI * 2f;
                partRate[i] = Random.Range(0.5f, 2.5f);      // changes a second: under the plan's three
                int v = i * 4, t = i * 6;
                indices[t] = v; indices[t + 1] = v + 1; indices[t + 2] = v + 2;
                indices[t + 3] = v; indices[t + 4] = v + 2; indices[t + 5] = v + 3;
            }
            partMesh = new Mesh { name = "Bench Particles", indexFormat = IndexFormat.UInt32 };
            partMesh.MarkDynamic();
            parts = count;
            MoveParticles(0f);
            partMesh.triangles = indices;
            partMesh.bounds = new Bounds(new Vector3(0f, 0f, PartDistance), PartRegion + Vector3.one * 2f);
            made.Add(partMesh);
            Show(partMesh, material, "Particles");
            tris += count * 2;
        }

        void MoveParticles(float seconds)
        {
            if (partMesh == null) return;
            partTime += seconds;
            // Facing the head, in the load's own directions.
            Quaternion into = Quaternion.Inverse(anchor.rotation) * head.rotation;
            Vector3 right = into * Vector3.right * (partSize * 0.5f), up = into * Vector3.up * (partSize * 0.5f);
            Vector3 corner = new Vector3(-PartRegion.x * 0.5f, -PartRegion.y * 0.5f, PartDistance - PartRegion.z * 0.5f);
            for (int i = 0; i < partHome.Length; i++)
            {
                float swing = partTime * partRate[i] + partPhase[i];
                Vector3 at = corner + partHome[i];
                at.y = corner.y + Mathf.Repeat(partHome[i].y + partVelocity[i].y * partTime, PartRegion.y);
                at.x += 0.1f * Mathf.Sin(partTime * 0.9f + partPhase[i]);
                at.z += 0.1f * Mathf.Cos(partTime * 0.7f + partPhase[i]);
                float bright = 0.75f + 0.25f * Mathf.Sin(swing * Mathf.PI * 2f);
                int cell = Mathf.Min(Cells - 1, (int)(bright * Cells));
                float left = cell / (float)Cells, end = (cell + 1) / (float)Cells;
                int v = i * 4;
                partVertices[v] = at - right - up;
                partVertices[v + 1] = at - right + up;
                partVertices[v + 2] = at + right + up;
                partVertices[v + 3] = at + right - up;
                partUv[v] = new Vector2(left, 0f);
                partUv[v + 1] = new Vector2(left, 1f);
                partUv[v + 2] = new Vector2(end, 1f);
                partUv[v + 3] = new Vector2(end, 0f);
            }
            partMesh.SetVertices(partVertices);
            partMesh.SetUVs(0, partUv);
        }

        // A row of soft dots, dim to bright.
        static Texture2D Dots()
        {
            var texture = new Texture2D(Cells * CellPixels, CellPixels, TextureFormat.RGBA32, false) { name = "Bench Dots", wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[Cells * CellPixels * CellPixels];
            for (int y = 0; y < CellPixels; y++)
                for (int x = 0; x < Cells * CellPixels; x++)
                {
                    float dx = (x % CellPixels + 0.5f) / CellPixels * 2f - 1f, dy = (y + 0.5f) / CellPixels * 2f - 1f;
                    float soft = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    float bright = (x / CellPixels + 1f) / Cells;
                    pixels[y * Cells * CellPixels + x] = new Color32(255, 255, 255, (byte)(255f * soft * soft * bright));
                }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        // Point lights just in front of the wall, each reaching all of it (the
        // plan's longest range). No shadows.
        void PointLights(int count)
        {
            if (count <= 0) return;
            int columns = Mathf.CeilToInt(Mathf.Sqrt(count * WallWidth / WallHeight));
            int rows = Mathf.CeilToInt(count / (float)columns);
            for (int i = 0; i < count; i++)
            {
                var go = new GameObject("Point Light");
                go.transform.SetParent(content.transform, false);
                go.transform.localPosition = new Vector3(
                    -WallWidth * 0.5f + (i % columns + 0.5f) * WallWidth / columns,
                    -WallHeight * 0.5f + (i / columns + 0.5f) * WallHeight / rows,
                    WallDistance - 1.2f);
                var point = go.AddComponent<Light>();
                point.type = LightType.Point;
                point.shadows = LightShadows.None;
                point.range = 15f;
                point.intensity = 3f / Mathf.Sqrt(count);
                point.color = Color.HSVToRGB(i * 0.618f % 1f, 0.5f, 1f);
                lights++;
            }
        }

        // --- every frame -------------------------------------------------------

        void OnApplicationPause(bool paused)
        {
            if (!paused) sinceLog = 0f;
        }

        void LateUpdate()
        {
            if (!on || head == null) return;
            MoveParticles(Time.deltaTime);
            Follow();
            sinceLog += Time.unscaledDeltaTime;
            if (sinceLog < 1f) return;
            sinceLog = 0f;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[Nthplace] bench type={0} level={1} value={2:0.####} tris={3} draws={4} parts={5} lights={6}",
                Names[type], level, value, tris, draws, parts, lights));
        }

        void Describe()
        {
            label.text = string.Format(CultureInfo.InvariantCulture, "bench {0}   level {1}/{2}   value {3:0.####}{4}",
                Names[type], level, Levels[type].Length, value, Desk() ? "   (Desk mode: measure in the Void)" : "");
        }

        // Low in view, under the frame-rate readout.
        void Follow()
        {
            Vector3 euler = head.eulerAngles;
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, euler.x) + LabelPitch, -75f, 80f);
            Quaternion target = Quaternion.Euler(pitch, euler.y, 0f);
            aim = placed ? Quaternion.Slerp(aim, target, 1f - Mathf.Exp(-FollowRate * Time.unscaledDeltaTime)) : target;
            placed = true;
            labelRoot.SetPositionAndRotation(head.position + aim * Vector3.forward * LabelDistance, aim);
            if (!labelRoot.gameObject.activeSelf) labelRoot.gameObject.SetActive(true);
        }

        void OnDestroy()
        {
            Off();
            nextKey?.Dispose();
            upKey?.Dispose();
            downKey?.Dispose();
            offKey?.Dispose();
            if (instance == this) instance = null;
        }
    }
}
