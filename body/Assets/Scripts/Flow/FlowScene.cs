using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nthplace
{
    // Triangles with a colour at each corner, shaded once as they are made: the
    // room shader then draws them with no light in the scene.
    public class FlowMesh
    {
        public readonly List<Vector3> points = new List<Vector3>();
        public readonly List<Color32> colours = new List<Color32>();
        // The light comes from above, to the left, and from the viewer's side.
        static readonly Vector3 Light = new Vector3(-0.35f, 0.8f, -0.5f).normalized;

        // `inside` is any point the face should turn its back on, so the order
        // the corners are given in does not matter.
        public void Tri(Vector3 a, Vector3 b, Vector3 c, Color colour, Vector3 inside)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
            if (Vector3.Dot(normal, (a + b + c) / 3f - inside) < 0f) normal = -normal;
            float shade = 0.4f + 0.6f * Mathf.Clamp01(0.5f + 0.5f * Vector3.Dot(normal, Light));
            Color32 seen = new Color(colour.r * shade, colour.g * shade, colour.b * shade, 1f);
            points.Add(a); points.Add(b); points.Add(c);
            colours.Add(seen); colours.Add(seen); colours.Add(seen);
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour, Vector3 inside)
        {
            Tri(a, b, c, colour, inside);
            Tri(a, c, d, colour, inside);
        }

        public void Octa(Vector3 centre, float r, Color colour)
        {
            Vector3[] tips = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            for (int x = 0; x < 2; x++)
                for (int y = 2; y < 4; y++)
                    for (int z = 4; z < 6; z++)
                        Tri(centre + tips[x] * r, centre + tips[y] * r, centre + tips[z] * r, colour, centre);
        }

        // A fault: an octahedron with a spike on every face.
        public void Spiky(Vector3 centre, float r, Color colour)
        {
            Vector3[] tips = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            for (int x = 0; x < 2; x++)
                for (int y = 2; y < 4; y++)
                    for (int z = 4; z < 6; z++)
                    {
                        Vector3 a = centre + tips[x] * r * 0.7f, b = centre + tips[y] * r * 0.7f, c = centre + tips[z] * r * 0.7f;
                        Vector3 tip = centre + (tips[x] + tips[y] + tips[z]).normalized * r * 1.5f;
                        Tri(a, b, tip, colour, centre);
                        Tri(b, c, tip, colour, centre);
                        Tri(c, a, tip, colour, centre);
                    }
        }

        public void Box(Vector3 centre, Vector3 half, Quaternion turn, Color colour)
        {
            var corner = new Vector3[8];
            for (int i = 0; i < 8; i++)
                corner[i] = centre + turn * new Vector3((i & 1) == 0 ? -half.x : half.x, (i & 2) == 0 ? -half.y : half.y, (i & 4) == 0 ? -half.z : half.z);
            int[,] faces = { { 0, 1, 3, 2 }, { 4, 5, 7, 6 }, { 0, 1, 5, 4 }, { 2, 3, 7, 6 }, { 0, 2, 6, 4 }, { 1, 3, 7, 5 } };
            for (int f = 0; f < 6; f++)
                Quad(corner[faces[f, 0]], corner[faces[f, 1]], corner[faces[f, 2]], corner[faces[f, 3]], colour, centre);
        }

        // A store: a low round pool.
        public void Disc(Vector3 centre, float r, float height, Color colour)
        {
            const int Sides = 20;
            Vector3 top = centre + Vector3.up * height / 2f, bottom = centre - Vector3.up * height / 2f;
            for (int i = 0; i < Sides; i++)
            {
                float a0 = i * Mathf.PI * 2f / Sides, a1 = (i + 1) * Mathf.PI * 2f / Sides;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * r, d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * r;
                Quad(bottom + d0, bottom + d1, top + d1, top + d0, colour, centre);
                Tri(top, top + d0, top + d1, Color.Lerp(colour, Color.white, 0.25f), centre);
                Tri(bottom, bottom + d0, bottom + d1, colour, centre);
            }
        }

        public void Ball(Vector3 centre, float r, Color colour)
        {
            const int Rings = 8, Sides = 12;
            for (int ring = 0; ring < Rings; ring++)
            {
                float v0 = ring * Mathf.PI / Rings, v1 = (ring + 1) * Mathf.PI / Rings;
                for (int side = 0; side < Sides; side++)
                {
                    float u0 = side * Mathf.PI * 2f / Sides, u1 = (side + 1) * Mathf.PI * 2f / Sides;
                    Vector3 a = centre + On(v0, u0) * r, b = centre + On(v0, u1) * r, c = centre + On(v1, u1) * r, d = centre + On(v1, u0) * r;
                    if (ring > 0) Tri(a, b, c, colour, centre);
                    if (ring < Rings - 1) Tri(a, c, d, colour, centre);
                }
            }
        }

        static Vector3 On(float v, float u) => new Vector3(Mathf.Sin(v) * Mathf.Cos(u), Mathf.Cos(v), Mathf.Sin(v) * Mathf.Sin(u));

        // A round pipe along a line of points, with an arrowhead past its end.
        public void Tube(List<Vector3> line, float radius, Color colour, float arrow)
        {
            const int Sides = 6;
            int n = line.Count;
            if (n < 2) return;
            var rings = new Vector3[n, Sides];
            Vector3 side = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                Vector3 along = (line[Mathf.Min(i + 1, n - 1)] - line[Mathf.Max(i - 1, 0)]).normalized;
                if (i == 0)
                {
                    side = Vector3.Cross(along, Vector3.forward);
                    if (side.sqrMagnitude < 0.01f) side = Vector3.Cross(along, Vector3.up);
                }
                // Carry the frame along the line so the pipe does not twist.
                side = (side - along * Vector3.Dot(side, along)).normalized;
                Vector3 other = Vector3.Cross(along, side);
                for (int s = 0; s < Sides; s++)
                {
                    float a = s * Mathf.PI * 2f / Sides;
                    rings[i, s] = line[i] + (side * Mathf.Cos(a) + other * Mathf.Sin(a)) * radius;
                }
            }
            for (int i = 0; i < n - 1; i++)
            {
                Vector3 middle = (line[i] + line[i + 1]) / 2f;
                for (int s = 0; s < Sides; s++)
                    Quad(rings[i, s], rings[i, (s + 1) % Sides], rings[i + 1, (s + 1) % Sides], rings[i + 1, s], colour, middle);
            }
            if (arrow <= 0f) return;
            Vector3 end = line[n - 1], way = (line[n - 1] - line[n - 2]).normalized, tip = end + way * arrow;
            Vector3 heart = end + way * arrow * 0.3f;
            for (int s = 0; s < Sides; s++)
            {
                Vector3 a = end + (rings[n - 1, s] - end) * 2.8f, b = end + (rings[n - 1, (s + 1) % Sides] - end) * 2.8f;
                Tri(a, b, tip, colour, heart);
                Tri(a, b, end, colour, heart);
            }
        }

        // `bend` moves every corner as the mesh is made (the map is built flat, then wrapped round the viewer).
        public Mesh ToMesh(string name, Func<Vector3, Vector3> bend = null)
        {
            var mesh = new Mesh { name = name, indexFormat = points.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            if (bend != null) for (int i = 0; i < points.Count; i++) points[i] = bend(points[i]);
            mesh.SetVertices(points);
            mesh.SetColors(colours);
            var indices = new int[points.Count];
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
            mesh.SetIndices(indices, MeshTopology.Triangles, 0, true);
            return mesh;
        }
    }

    // One map, built room-sized: the points and pipes stand on a curved wall
    // that wraps round the viewer (the user asked to stand inside it,
    // 2026-12-02), and the story is on a flat desk low in front of them, with
    // the map's name, the owners' colours and the buttons. FlowMap (the
    // headset's screen) and FlowPhoto (pictures on the PC) both build it here,
    // so a picture shows what the headset shows.
    //
    // The map is laid out flat first (x to the right in metres along the wall,
    // y up, -z toward the viewer) and then bent: `Bend` wraps the flat sheet
    // round a circle of `Radius` whose centre is the viewer. Root's own origin
    // is the middle of the wall at eye height; the viewer is at (0, 0, -Radius).
    public class FlowScene
    {
        public const float Radius = 2.2f;      // from the viewer to the wall
        public const float HalfArc = 80f;      // the wall reaches this many degrees to each side
        public const float W = 2.1f, H = 0.5f; // the desk
        public static readonly Vector3 DeskAt = new Vector3(0f, -0.7f, -0.9f);
        public const float DeskTilt = 20f;
        const float MapX = Radius * HalfArc * Mathf.Deg2Rad, MapBottom = -0.14f, MapHeight = 1.2f, MapBack = 0f, MapDepth = 0.8f;
        const float NodeRadius = 0.055f, PipeRadius = 0.009f, Arrow = 0.065f;
        const float PillHeight = 0.085f;
        const float Dimmed = 0.42f;
        static readonly int Tint = Shader.PropertyToID("_Tint");
        static readonly int Cull = Shader.PropertyToID("_Cull");

        public static readonly Color FaultColour = new Color(0.95f, 0.27f, 0.24f);
        static readonly Color PipeColour = new Color(0.56f, 0.63f, 0.74f);
        static readonly Color[] OwnerColours =
        {
            new Color(0.36f, 0.62f, 0.95f), new Color(0.33f, 0.78f, 0.62f), new Color(0.93f, 0.72f, 0.33f),
            new Color(0.72f, 0.55f, 0.93f), new Color(0.55f, 0.8f, 0.9f), new Color(0.9f, 0.55f, 0.7f),
        };

        public readonly FlowFile File;
        public readonly Transform Root;
        public int Step { get; private set; } = -1;     // -1 is the whole map
        public int Picked { get; private set; } = -1;

        readonly List<Material> nodeMaterials = new List<Material>(), linkMaterials = new List<Material>();
        readonly List<UiButton> pills = new List<UiButton>();
        readonly List<Color> pillFills = new List<Color>();
        readonly List<TextMeshPro> linkLabels = new List<TextMeshPro>();
        readonly List<List<Vector3>> lines = new List<List<Vector3>>();
        readonly List<UnityEngine.Object> made = new List<UnityEngine.Object>();
        float[] nodeLevel, nodeTarget, linkLevel, linkTarget;
        TextMeshPro counter, title, text, cite;
        Mesh dots;
        readonly List<Vector3> dotPoints = new List<Vector3>();
        readonly List<Color32> dotColours = new List<Color32>();
        readonly List<int> dotIndices = new List<int>();

        public Color OwnerColour(FlowNode node)
        {
            if (node.kind == "fault") return FaultColour;
            int at = File.Owners().IndexOf(node.owner);
            return at < 0 ? PipeColour : OwnerColours[at % OwnerColours.Length];
        }

        // Where a point of the box is on the flat sheet, before bending.
        public static Vector3 Place(Vector3 at) => new Vector3(at.x * MapX, MapBottom + at.y * MapHeight, -(MapBack + at.z * MapDepth));

        // Wraps the flat sheet round the viewer.
        public static Vector3 Bend(Vector3 flat)
        {
            float angle = flat.x / Radius, r = Radius + flat.z;
            return new Vector3(r * Mathf.Sin(angle), flat.y, r * Mathf.Cos(angle) - Radius);
        }

        // The turn that makes something at a flat place face the viewer.
        public static Quaternion Facing(Vector3 flat) => Quaternion.Euler(0f, flat.x / Radius * Mathf.Rad2Deg, 0f);

        readonly Func<string, bool> opens;

        // True when the point opens a closer map that is there to step into.
        public bool Opens(int node) => node >= 0 && node < File.nodes.Length && !string.IsNullOrEmpty(File.nodes[node].inside) && opens != null && opens(File.nodes[node].inside);

        // `onPick` is told which point's label was pressed; `buttons` are the
        // row under the story (name, then what it does); `opens` says whether
        // there is a map of that id to step into.
        public FlowScene(FlowFile file, Transform parent, Action<int> onPick, List<KeyValuePair<string, Action>> buttons, Func<string, bool> opens = null)
        {
            File = file;
            this.opens = opens;
            Root = new GameObject("Flow " + file.id).transform;
            Root.SetParent(parent, false);
            Shader shader = RoomBody.Find("Nthplace/Room", "NthplaceRoom");

            // The desk: a flat panel low in front, leaning back, for everything that is read.
            Transform desk = new GameObject("Desk").transform;
            desk.SetParent(Root, false);
            desk.localPosition = DeskAt;
            desk.localRotation = Quaternion.Euler(DeskTilt, 0f, 0f);
            Ui.Panel(desk, W, H, Ui.Accent);

            // Its top row: the map's name on the left, who owns what on the right.
            float top = H / 2f - 0.05f;
            var heading = Ui.Label(desk, new Vector3(0f, top, -0.002f), W - 0.14f, 0.07f, file.name, 0.17f, Ui.Text, TextAlignmentOptions.Left);
            heading.textWrappingMode = TextWrappingModes.NoWrap;
            List<string> owners = file.Owners();
            float legendX = W / 2f - 0.07f;
            for (int i = owners.Count - 1; i >= 0; i--)
            {
                float width = 0.02f + owners[i].Length * 0.0098f;
                legendX -= width;
                Ui.Label(desk, new Vector3(legendX + width / 2f, top, -0.002f), width, 0.04f, owners[i], 0.098f, Ui.Dim, TextAlignmentOptions.Left);
                legendX -= 0.024f;
                Ui.Quad(desk, new Vector3(legendX + 0.008f, top, -0.002f), 0.016f, 0.016f, OwnerColours[i % OwnerColours.Length], "Owner");
                legendX -= 0.035f;
            }

            // The pipes first, so every point knows where its neighbours are.
            for (int i = 0; i < file.links.Length; i++)
            {
                FlowLink link = file.links[i];
                Vector3 from = Place(file.nodes[file.NodeIndex(link.from)].At), to = Place(file.nodes[file.NodeIndex(link.to)].At);
                List<Vector3> line = Curve(from, to);
                lines.Add(line);
                var mesh = new FlowMesh();
                mesh.Tube(line, PipeRadius, link.Fault ? FaultColour : PipeColour, Arrow);
                linkMaterials.Add(Part("Link " + FlowFile.Key(link.from, link.to), mesh, shader));
                TextMeshPro label = null;
                if (!string.IsNullOrEmpty(link.label))
                {
                    Vector3 middle = line[line.Count / 2] + new Vector3(0f, 0.04f, -0.02f);
                    label = Ui.Label(Root, Bend(middle), 0.6f, 0.05f, link.label, 0.14f, Ui.Dim, TextAlignmentOptions.Center);
                    label.transform.localRotation = Facing(middle);
                    label.textWrappingMode = TextWrappingModes.NoWrap;
                }
                linkLabels.Add(label);
            }

            for (int i = 0; i < file.nodes.Length; i++)
            {
                FlowNode node = file.nodes[i];
                Vector3 at = Place(node.At);
                Color colour = OwnerColour(node);
                var mesh = new FlowMesh();
                switch (node.kind)
                {
                    case "source": mesh.Octa(at, NodeRadius * 1.15f, colour); break;
                    case "check": mesh.Box(at, Vector3.one * NodeRadius * 0.78f, Quaternion.Euler(0f, 0f, 45f), colour); break;
                    case "store": mesh.Disc(at, NodeRadius * 1.45f, NodeRadius * 0.7f, colour); break;
                    case "fault": mesh.Spiky(at, NodeRadius * 1.1f, colour); break;
                    case "outcome": mesh.Ball(at, NodeRadius, colour); break;
                    default: mesh.Box(at, Vector3.one * NodeRadius * 0.8f, Quaternion.Euler(0f, 24f, 0f), colour); break;
                }
                nodeMaterials.Add(Part("Node " + node.id, mesh, shader));

                int which = i;
                bool owned = !string.IsNullOrEmpty(node.owner);
                int longest = Mathf.Max(node.label.Length, owned ? Mathf.CeilToInt(node.owner.Length * 0.72f) : 0);
                bool deeper = Opens(i);
                if (deeper) longest = Mathf.Max(longest, node.label.Length + 2);
                float width = Mathf.Clamp(0.08f + longest * 0.018f, 0.21f, 0.68f);
                Color fill = Color.Lerp(colour, Ui.ButtonFill, 0.74f);
                // The label goes under the point, or over it when more pipes leave downward.
                float side = node.side == "above" ? 1f : node.side == "below" ? -1f : PipesToward(i, Vector3.down) > PipesToward(i, Vector3.up) ? 1f : -1f;
                Vector3 beside = at + new Vector3(0f, side * (NodeRadius * 1.5f + 0.012f + PillHeight / 2f), 0f);
                // A point that opens a closer map is marked with a plus.
                UiButton pill = Ui.Button(Root, Bend(beside), width, PillHeight, deeper ? node.label + " +" : node.label, () => onPick?.Invoke(which), 0.17f, owned ? node.owner : null, fill);
                pill.transform.localRotation = Facing(beside);
                pill.SubStyle(0.12f, Ui.Dim);
                pills.Add(pill);
                pillFills.Add(fill);
            }

            // The dots that travel along the pipes, all in one mesh made again each frame.
            dots = new Mesh { name = "Flow dots" };
            dots.MarkDynamic();
            made.Add(dots);
            var dotsObject = new GameObject("Dots");
            dotsObject.transform.SetParent(Root, false);
            dotsObject.AddComponent<MeshFilter>().sharedMesh = dots;
            dotsObject.AddComponent<MeshRenderer>().sharedMaterial = Material(shader);

            // The story, under a hairline.
            float left = -W / 2f + 0.07f, wide = W - 0.14f;
            Ui.Quad(desk, new Vector3(0f, top - 0.045f, -0.002f), wide, 0.0016f, new Color(1f, 1f, 1f, 0.16f), "Rule");
            counter = Ui.Label(desk, new Vector3(left + wide / 2f, top - 0.075f, -0.002f), wide, 0.035f, "", 0.115f, Ui.Dim, TextAlignmentOptions.Left);
            title = Ui.Label(desk, new Vector3(left + wide / 2f, top - 0.119f, -0.002f), wide, 0.05f, "", 0.19f, Ui.Text, TextAlignmentOptions.Left);
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.overflowMode = TextOverflowModes.Ellipsis;
            text = Ui.Label(desk, new Vector3(left + wide / 2f, top - 0.214f, -0.002f), wide, 0.135f, "", 0.15f, Ui.Text, TextAlignmentOptions.TopLeft);
            cite = Ui.Label(desk, new Vector3(left + wide / 2f, top - 0.305f, -0.002f), wide, 0.03f, "", 0.11f, Ui.Dim, TextAlignmentOptions.Left);
            cite.textWrappingMode = TextWrappingModes.NoWrap;
            cite.overflowMode = TextOverflowModes.Ellipsis;

            if (buttons != null && buttons.Count > 0)
            {
                const float ButtonWidth = 0.27f, ButtonHeight = 0.058f, Gap = 0.018f;
                float all = buttons.Count * ButtonWidth + (buttons.Count - 1) * Gap;
                for (int i = 0; i < buttons.Count; i++)
                {
                    float x = -all / 2f + ButtonWidth / 2f + i * (ButtonWidth + Gap);
                    Ui.Button(desk, new Vector3(x, top - 0.374f, -0.003f), ButtonWidth, ButtonHeight, buttons[i].Key, buttons[i].Value, 0.115f, null, buttons[i].Key == "Next" ? Ui.Good : (Color?)null);
                }
            }

            nodeLevel = new float[file.nodes.Length];
            nodeTarget = new float[file.nodes.Length];
            linkLevel = new float[file.links.Length];
            linkTarget = new float[file.links.Length];
            Show(-1, -1);
            Settle();
        }

        // How many of a point's pipes set off within 55 degrees of `way` (seen from the front).
        int PipesToward(int node, Vector3 way)
        {
            string id = File.nodes[node].id;
            Vector3 here = Place(File.nodes[node].At);
            int count = 0;
            foreach (FlowLink link in File.links)
            {
                if (link.from != id && link.to != id) continue;
                Vector3 to = Place(File.nodes[File.NodeIndex(link.from == id ? link.to : link.from)].At) - here;
                to.z = 0f;
                if (Vector3.Angle(to, way) < 55f) count++;
            }
            return count;
        }

        Material Material(Shader shader)
        {
            var material = new Material(shader);
            material.SetFloat(Cull, (float)CullMode.Off);
            made.Add(material);
            return material;
        }

        Material Part(string name, FlowMesh data, Shader shader)
        {
            Mesh mesh = data.ToMesh(name, Bend);
            made.Add(mesh);
            Material material = Material(shader);
            var part = new GameObject(name);
            part.transform.SetParent(Root, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return material;
        }

        // From one point to another, bowed a little so that a pair of pipes going
        // opposite ways do not lie on each other, stopping short of both.
        static List<Vector3> Curve(Vector3 from, Vector3 to)
        {
            Vector3 way = to - from;
            float length = Mathf.Max(way.magnitude, 0.001f);
            Vector3 across = Vector3.Cross(way / length, Vector3.forward);
            if (across.sqrMagnitude < 0.01f) across = Vector3.right;
            // A pipe that runs mostly sideways always bows upward, away from the labels under the points.
            if (Mathf.Abs(way.x) > Mathf.Abs(way.y) && across.y < 0f) across = -across;
            Vector3 bend = (from + to) / 2f + across.normalized * length * 0.07f + Vector3.back * length * 0.04f;
            float first = Mathf.Min(0.4f, (NodeRadius + 0.035f) / length), last = 1f - Mathf.Min(0.45f, (NodeRadius + 0.05f + Arrow) / length);
            var line = new List<Vector3>();
            const int Pieces = 24;       // enough that a long pipe follows the wall round
            for (int i = 0; i <= Pieces; i++)
            {
                float t = Mathf.Lerp(first, last, i / (float)Pieces), u = 1f - t;
                line.Add(u * u * from + 2f * u * t * bend + t * t * to);
            }
            return line;
        }

        // Lights one step of the story (-1: everything), or one point that was picked.
        public void Show(int step, int picked)
        {
            Step = Mathf.Clamp(step, -1, File.steps.Length - 1);
            Picked = picked >= 0 && picked < File.nodes.Length ? picked : -1;
            bool all = Step < 0;
            for (int i = 0; i < nodeTarget.Length; i++) nodeTarget[i] = all ? 1f : Dimmed;
            for (int i = 0; i < linkTarget.Length; i++) linkTarget[i] = all ? 1f : Dimmed;
            if (!all)
            {
                FlowStep now = File.steps[Step];
                foreach (string nodeId in now.nodes) nodeTarget[File.NodeIndex(nodeId)] = 1f;
                foreach (string key in now.links) linkTarget[File.LinkIndex(key)] = 1f;
            }
            if (Picked >= 0)
            {
                // The picked point and what goes into and out of it.
                string id = File.nodes[Picked].id;
                nodeTarget[Picked] = 1f;
                for (int i = 0; i < File.links.Length; i++)
                    if (File.links[i].from == id || File.links[i].to == id) linkTarget[i] = 1f;
            }

            if (Picked >= 0)
            {
                FlowNode node = File.nodes[Picked];
                counter.text = Ui.Clean(KindName(node.kind) + (string.IsNullOrEmpty(node.owner) ? "" : "   owner: " + node.owner));
                title.text = Ui.Clean(node.label);
                text.text = Ui.Clean(string.IsNullOrEmpty(node.note) ? "Nothing more is written about this point." : node.note);
                // What to do next comes before where the fact is from.
                if (Opens(Picked)) cite.text = "Pinch it again to step inside.";
                else if (node.files.Length > 0) cite.text = Ui.Clean((node.files.Length == 1 ? "File: " : "Files: ") + string.Join(", ", node.files));
                else cite.text = Ui.Clean(Cited(node.cite));
            }
            else if (all)
            {
                counter.text = File.steps.Length > 0 ? "The whole map   " + File.steps.Length + " steps" : "The whole map";
                title.text = Ui.Clean(File.name);
                text.text = Ui.Clean(File.summary);
                cite.text = "Press Next to walk through it. Pinch a label to read about that point; one marked + opens a closer map.";
            }
            else
            {
                FlowStep now = File.steps[Step];
                counter.text = Ui.Clean("Step " + (Step + 1) + " of " + File.steps.Length + (string.IsNullOrEmpty(now.time) ? "" : "   " + now.time));
                title.text = Ui.Clean(now.title);
                text.text = Ui.Clean(now.text);
                cite.text = Ui.Clean(Cited(now.cite));
            }
        }

        string Cited(string sourceId)
        {
            FlowSource source = File.Source(sourceId);
            return source == null ? "" : "Source: " + source.title;
        }

        static string KindName(string kind)
        {
            switch (kind)
            {
                case "source": return "Where data comes in";
                case "check": return "A check";
                case "store": return "Where data is kept";
                case "fault": return "Where it went wrong";
                case "outcome": return "What came of it";
                default: return "A step";
            }
        }

        // Jumps the lighting to where it is heading (for a picture, or on opening).
        public void Settle()
        {
            Array.Copy(nodeTarget, nodeLevel, nodeLevel.Length);
            Array.Copy(linkTarget, linkLevel, linkLevel.Length);
            Paint();
        }

        void Paint()
        {
            for (int i = 0; i < nodeLevel.Length; i++)
            {
                float level = nodeLevel[i];
                nodeMaterials[i].SetColor(Tint, new Color(level, level, level, 1f));
                pills[i].Fill = Color.Lerp(Ui.PanelBottom, pillFills[i], Mathf.InverseLerp(Dimmed, 1f, level) * 0.85f + 0.15f);
                pills[i].TextColor = Color.Lerp(Ui.Dim, Ui.Text, Mathf.InverseLerp(Dimmed, 1f, level));
                pills[i].Focused = i == Picked;
            }
            for (int i = 0; i < linkLevel.Length; i++)
            {
                float level = linkLevel[i];
                linkMaterials[i].SetColor(Tint, new Color(level, level, level, 1f));
                if (linkLabels[i] != null) linkLabels[i].color = Color.Lerp(new Color(Ui.Dim.r, Ui.Dim.g, Ui.Dim.b, 0.25f), Ui.Text, Mathf.InverseLerp(Dimmed, 1f, level));
            }
        }

        // Once a frame: ease the lighting, and move the dots along the lit pipes.
        public void Tick(float delta, float time)
        {
            for (int i = 0; i < nodeLevel.Length; i++) nodeLevel[i] = Mathf.MoveTowards(nodeLevel[i], nodeTarget[i], delta * 2.6f);
            for (int i = 0; i < linkLevel.Length; i++) linkLevel[i] = Mathf.MoveTowards(linkLevel[i], linkTarget[i], delta * 2.6f);
            Paint();

            dotPoints.Clear(); dotColours.Clear(); dotIndices.Clear();
            for (int i = 0; i < lines.Count; i++)
            {
                if (linkLevel[i] < 0.6f) continue;
                List<Vector3> line = lines[i];
                Color32 colour = File.links[i].Fault ? new Color(1f, 0.55f, 0.5f) : new Color(0.92f, 0.97f, 1f);
                const int Each = 3;
                for (int k = 0; k < Each; k++)
                {
                    float along = Mathf.Repeat(time * 0.3f + k / (float)Each + i * 0.137f, 1f) * (line.Count - 1);
                    int at = Mathf.Min((int)along, line.Count - 2);
                    Dot(Bend(Vector3.Lerp(line[at], line[at + 1], along - at)), PipeRadius * 2.1f, colour);
                }
            }
            dots.Clear();
            dots.SetVertices(dotPoints);
            dots.SetColors(dotColours);
            dots.SetTriangles(dotIndices, 0);
        }

        void Dot(Vector3 centre, float r, Color32 colour)
        {
            int first = dotPoints.Count;
            dotPoints.Add(centre + Vector3.right * r); dotPoints.Add(centre + Vector3.left * r);
            dotPoints.Add(centre + Vector3.up * r); dotPoints.Add(centre + Vector3.down * r);
            dotPoints.Add(centre + Vector3.forward * r); dotPoints.Add(centre + Vector3.back * r);
            for (int i = 0; i < 6; i++) dotColours.Add(colour);
            for (int x = 0; x < 2; x++)
                for (int y = 2; y < 4; y++)
                    for (int z = 4; z < 6; z++) { dotIndices.Add(first + x); dotIndices.Add(first + y); dotIndices.Add(first + z); }
        }

        public void Destroy()
        {
            foreach (UnityEngine.Object thing in made)
                if (thing != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(thing); else UnityEngine.Object.DestroyImmediate(thing); }
            made.Clear();
            if (Root == null) return;
            Root.gameObject.SetActive(false);
            if (Application.isPlaying) UnityEngine.Object.Destroy(Root.gameObject); else UnityEngine.Object.DestroyImmediate(Root.gameObject);
        }
    }
}
