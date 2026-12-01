using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nthplace
{
    // The shapes a geometry layer can be made of, each in its own space, centred
    // on the origin and filling `size`. A shape is a list of triangles; every
    // triangle has its own three points, its own normal and a tone (1, or less
    // for a part that is darker, like a tree's trunk).
    //
    // The number of triangles of each shape is part of the format: the caps are
    // counted from `RoomLayer.TrianglesEach`, and `RoomSkyCheck` checks that
    // what is made here agrees with it.
    public class RoomShape
    {
        public readonly List<Vector3> points = new List<Vector3>();     // three for each triangle
        public readonly List<Vector3> normals = new List<Vector3>();    // one for each triangle
        public readonly List<float> tones = new List<float>();          // one for each triangle
        public bool bothSides;                                          // seen from both sides (card, blade)

        public int Triangles => normals.Count;

        public static RoomShape Make(RoomLayer layer)
        {
            var shape = new RoomShape();
            Vector3 h = layer.Size * 0.5f;
            int n = layer.segments;
            float t = layer.thickness;
            switch (layer.shape)
            {
                case "box": shape.Box(Vector3.zero, h, 1f); break;
                case "frame":
                    // The twelve edges of the box, each a thin bar.
                    for (int a = -1; a <= 1; a += 2)
                        for (int b = -1; b <= 1; b += 2)
                        {
                            shape.Box(new Vector3(0f, a * h.y, b * h.z), new Vector3(h.x + t / 2f, t / 2f, t / 2f), 1f);
                            shape.Box(new Vector3(a * h.x, 0f, b * h.z), new Vector3(t / 2f, h.y + t / 2f, t / 2f), 1f);
                            shape.Box(new Vector3(a * h.x, b * h.y, 0f), new Vector3(t / 2f, t / 2f, h.z + t / 2f), 1f);
                        }
                    break;
                case "cylinder":
                    shape.Tube(n, -h.y, h.y, h.x, h.z, h.x, h.z, 1f);
                    shape.Fan(n, new Vector3(0f, h.y, 0f), h.y, h.x, h.z, Vector3.zero, 1f);
                    shape.Fan(n, new Vector3(0f, -h.y, 0f), -h.y, h.x, h.z, Vector3.zero, 1f);
                    break;
                case "cone":
                    shape.Fan(n, new Vector3(0f, h.y, 0f), -h.y, h.x, h.z, Vector3.zero, 1f);
                    shape.Fan(n, new Vector3(0f, -h.y, 0f), -h.y, h.x, h.z, Vector3.zero, 1f);
                    break;
                case "ball":
                {
                    int stacks = RoomLayer.BallStacks(n);
                    for (int stack = 0; stack < stacks; stack++)
                    {
                        float low = Mathf.PI * (stack / (float)stacks - 0.5f), high = Mathf.PI * ((stack + 1) / (float)stacks - 0.5f);
                        shape.Tube(n, h.y * Mathf.Sin(low), h.y * Mathf.Sin(high),
                            h.x * Mathf.Cos(low), h.z * Mathf.Cos(low), h.x * Mathf.Cos(high), h.z * Mathf.Cos(high), 1f);
                    }
                    break;
                }
                case "crystal":
                {
                    var top = new Vector3(0f, h.y, 0f);
                    var around = new[] { new Vector3(h.x, 0f, 0f), new Vector3(0f, 0f, h.z), new Vector3(-h.x, 0f, 0f), new Vector3(0f, 0f, -h.z) };
                    for (int i = 0; i < 4; i++)
                    {
                        shape.Triangle(top, around[i], around[(i + 1) % 4], Vector3.zero, 1f);
                        shape.Triangle(-top, around[i], around[(i + 1) % 4], Vector3.zero, 1f);
                    }
                    break;
                }
                case "ring":
                    // An upright hoop, facing along z, with a four-sided tube.
                    for (int i = 0; i < n; i++)
                    {
                        Vector3[] a = HoopSection(i, n, h, t), b = HoopSection(i + 1, n, h, t);
                        Vector3 inside = (a[0] + a[1] + a[2] + a[3] + b[0] + b[1] + b[2] + b[3]) / 8f;
                        for (int side = 0; side < 4; side++)
                            shape.Quad(a[side], a[(side + 1) % 4], b[(side + 1) % 4], b[side], inside, 1f);
                    }
                    break;
                case "card":
                    shape.bothSides = true;
                    shape.Quad(new Vector3(-h.x, -h.y, 0f), new Vector3(-h.x, h.y, 0f), new Vector3(h.x, h.y, 0f), new Vector3(h.x, -h.y, 0f), new Vector3(0f, 0f, 1f), 1f);
                    break;
                case "blade":
                    shape.bothSides = true;
                    shape.Triangle(new Vector3(-h.x, -h.y, 0f), new Vector3(0f, h.y, 0f), new Vector3(h.x, -h.y, 0f), new Vector3(0f, 0f, 1f), 1f);
                    break;
                case "tree":
                {
                    // A trunk and two cones, eight sides each: 16 + 16 + 16 triangles.
                    const int sides = 8;
                    float foot = -h.y, height = h.y * 2f;
                    shape.Tube(sides, foot, foot + 0.3f * height, 0.16f * h.x, 0.16f * h.z, 0.12f * h.x, 0.12f * h.z, 0.45f);
                    var lowBase = new Vector3(0f, foot + 0.2f * height, 0f);
                    shape.Fan(sides, new Vector3(0f, foot + 0.72f * height, 0f), lowBase.y, h.x, h.z, lowBase + Vector3.up * 0.1f * height, 1f);
                    shape.Fan(sides, lowBase, lowBase.y, h.x, h.z, lowBase + Vector3.up * 0.1f * height, 0.7f);
                    var highBase = new Vector3(0f, foot + 0.5f * height, 0f);
                    shape.Fan(sides, new Vector3(0f, h.y, 0f), highBase.y, 0.7f * h.x, 0.7f * h.z, highBase + Vector3.up * 0.1f * height, 1f);
                    shape.Fan(sides, highBase, highBase.y, 0.7f * h.x, 0.7f * h.z, highBase + Vector3.up * 0.1f * height, 0.7f);
                    break;
                }
            }
            return shape;
        }

        // The four corners of the hoop's tube where it is cut at step i of n.
        static Vector3[] HoopSection(int i, int n, Vector3 h, float t)
        {
            float angle = i % n * 2f * Mathf.PI / n;
            var outward = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            var centre = new Vector3(h.x * outward.x, h.y * outward.y, 0f);
            Vector3 across = outward * (t / 2f), deep = Vector3.forward * (t / 2f);
            return new[] { centre - across - deep, centre + across - deep, centre + across + deep, centre - across + deep };
        }

        // One triangle, turned so that it faces away from `inside`. A triangle
        // with no area (at the pole of a ball) is kept, so counts stay simple.
        void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 inside, float tone)
        {
            Vector3 centre = (a + b + c) / 3f;
            Vector3 normal = Vector3.Cross(b - a, c - a);
            Vector3 away = centre - inside;
            if (normal.sqrMagnitude < 1e-12f) normal = away.sqrMagnitude > 1e-12f ? away : Vector3.up;
            else if (Vector3.Dot(normal, away) < 0f)
            {
                Vector3 swap = b; b = c; c = swap;
                normal = -normal;
            }
            points.Add(a); points.Add(b); points.Add(c);
            normals.Add(normal.normalized);
            tones.Add(tone);
        }

        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 inside, float tone)
        {
            Triangle(a, b, c, inside, tone);
            Triangle(a, c, d, inside, tone);
        }

        void Box(Vector3 centre, Vector3 half, float tone)
        {
            Vector3 P(int x, int y, int z) => centre + new Vector3(x * half.x, y * half.y, z * half.z);
            for (int side = -1; side <= 1; side += 2)
            {
                Quad(P(side, -1, -1), P(side, 1, -1), P(side, 1, 1), P(side, -1, 1), centre, tone);
                Quad(P(-1, side, -1), P(1, side, -1), P(1, side, 1), P(-1, side, 1), centre, tone);
                Quad(P(-1, -1, side), P(1, -1, side), P(1, 1, side), P(-1, 1, side), centre, tone);
            }
        }

        // The wall between two rings about the y axis: 2 x sides triangles.
        void Tube(int sides, float lowY, float highY, float lowX, float lowZ, float highX, float highZ, float tone)
        {
            var inside = new Vector3(0f, (lowY + highY) / 2f, 0f);
            for (int i = 0; i < sides; i++)
            {
                float a = i * 2f * Mathf.PI / sides, b = (i + 1) % sides * 2f * Mathf.PI / sides;
                Quad(new Vector3(lowX * Mathf.Cos(a), lowY, lowZ * Mathf.Sin(a)), new Vector3(lowX * Mathf.Cos(b), lowY, lowZ * Mathf.Sin(b)),
                    new Vector3(highX * Mathf.Cos(b), highY, highZ * Mathf.Sin(b)), new Vector3(highX * Mathf.Cos(a), highY, highZ * Mathf.Sin(a)), inside, tone);
            }
        }

        // From a point to a ring about the y axis: `sides` triangles. A cap when
        // the point is in the ring's plane, the side of a cone when it is not.
        void Fan(int sides, Vector3 tip, float ringY, float ringX, float ringZ, Vector3 inside, float tone)
        {
            for (int i = 0; i < sides; i++)
            {
                float a = i * 2f * Mathf.PI / sides, b = (i + 1) % sides * 2f * Mathf.PI / sides;
                Triangle(tip, new Vector3(ringX * Mathf.Cos(a), ringY, ringZ * Mathf.Sin(a)), new Vector3(ringX * Mathf.Cos(b), ringY, ringZ * Mathf.Sin(b)), inside, tone);
            }
        }
    }

    // Where the copies of a layer go.
    public struct RoomCopy
    {
        public Vector3 position;
        public Quaternion rotation;
        public float scale;
        public float mix;       // between the layer's two colours

        // Placed by the layout, then changed by the jitter. The random numbers
        // come from the room's seed and the layer's name, always in the same
        // order, so a layer looks the same every time and does not change when
        // another layer does.
        public static List<RoomCopy> Place(RoomLayer layer, int seed)
        {
            RoomLayout layout = layer.layout;
            RoomJitter jitter = layer.jitter;
            var random = new System.Random(seed ^ Hash(layer.name));
            float Next() => (float)random.NextDouble();
            Vector3 centre = RoomRead.Point(layout.center, Vector3.zero);
            Vector3 step = RoomRead.Point(layout.spacing, new Vector3(2f, 2f, 2f));
            Vector3 shake = RoomRead.Point(jitter.position, Vector3.zero);
            float height = layer.Size.y;
            var copies = new List<RoomCopy>(layer.PlainCopies);

            void Add(Vector3 position, Quaternion rotation, bool onItsBase)
            {
                position += new Vector3((Next() * 2f - 1f) * shake.x, (Next() * 2f - 1f) * shake.y, (Next() * 2f - 1f) * shake.z);
                rotation = Quaternion.Euler(0f, (Next() * 2f - 1f) * jitter.yawDeg, 0f) * rotation;
                float tilt = Next() * jitter.tiltDeg, towards = Next() * 360f;
                rotation = Quaternion.AngleAxis(tilt, Quaternion.Euler(0f, towards, 0f) * Vector3.right) * rotation;
                float scale = Mathf.Lerp(jitter.scaleMin, jitter.scaleMax, Next());
                if (onItsBase) position.y += height * scale / 2f;
                copies.Add(new RoomCopy { position = position, rotation = rotation, scale = scale, mix = Next() });
            }

            switch (layout.type)
            {
                case "grid":
                    for (int x = 0; x < layout.count[0]; x++)
                        for (int y = 0; y < layout.count[1]; y++)
                            for (int z = 0; z < layout.count[2]; z++)
                                Add(centre + new Vector3((x - (layout.count[0] - 1) / 2f) * step.x, (y - (layout.count[1] - 1) / 2f) * step.y,
                                    (z - (layout.count[2] - 1) / 2f) * step.z), Quaternion.identity, false);
                    break;
                case "ring":
                    for (int i = 0; i < layout.number; i++)
                    {
                        // All the way round: evenly. An arc: from one end to the other.
                        float along = layout.arcDeg >= 360f ? i / (float)layout.number - 0.5f
                            : layout.number == 1 ? 0f : i / (float)(layout.number - 1) - 0.5f;
                        float bearing = layout.bearingDeg + along * layout.arcDeg;
                        Vector3 out_ = Quaternion.Euler(0f, bearing, 0f) * Vector3.forward;
                        Add(centre + out_ * layout.radius, layout.faceCenter ? Quaternion.Euler(0f, bearing + 180f, 0f) : Quaternion.identity, true);
                    }
                    break;
                case "scatter":
                    for (int i = 0; i < layout.number; i++)
                    {
                        // Even over the area between the two radii.
                        float distance = Mathf.Sqrt(Mathf.Lerp(layout.innerRadius * layout.innerRadius, layout.radius * layout.radius, Next()));
                        Vector3 out_ = Quaternion.Euler(0f, Next() * 360f, 0f) * Vector3.forward;
                        Add(centre + out_ * distance, Quaternion.identity, true);
                    }
                    break;
                default:
                    Add(centre, Quaternion.identity, false);
                    break;
            }
            return copies;
        }

        // The same number for the same name on every device (FNV-1a).
        static int Hash(string text)
        {
            unchecked
            {
                uint hash = 2166136261;
                foreach (char c in text) hash = (hash ^ c) * 16777619;
                return (int)hash;
            }
        }
    }

    // The solid part of a room: its ground and its geometry layers, built from
    // the recipe (docs/rooms-plan.md 1.5 to 1.8 and 1.10).
    //
    // Each layer is one shape, copied by its layout and merged into one mesh (a
    // large layer into four, by quarter, so the ones behind the head are not
    // drawn). The sun, the ambient light, the haze and the dimming of
    // reflections are worked out here, once, and stored as each vertex's colour,
    // so a room costs nothing per frame beyond drawing it. Nothing is ever put
    // inside the column the user sits in (`keepClear`), nor anywhere a moving
    // layer could carry it there; the ground is the one exception.
    //
    // Two things do change while the room shows. A layer with `motion` moves as
    // a whole (drift, rotate) or dims as a whole (pulse, flicker: only ever
    // dimmer, never brighter than built). And up to two point lights reach the
    // layers whose shading is `lit`: their place and strength are handed to the
    // shader each frame, which adds their light vertex by vertex. There are no
    // lights in the scene itself.
    //
    // It sits where the agents' layout sits: the centre is the user's place, the
    // floor is the floor the agents stand over, ahead is where they are. In Desk
    // mode it is off: anything drawn there would cover the real room.
    public class RoomBody : MonoBehaviour
    {
        const int AddQueue = 2800;      // glow: after everything solid, before terminals and menus (3000 on)

        static readonly int TintId = Shader.PropertyToID("_Tint");
        static readonly int LightPlaces = Shader.PropertyToID("_RoomLightPos");
        static readonly int LightColours = Shader.PropertyToID("_RoomLightCol");

        // True once every layer is built.
        public bool Ready { get; private set; }

        // Hidden while the room it replaces is still showing.
        public bool Hidden;

        // Switched off by the guard when the room runs too slowly.
        public bool MotionOn = true, LightsOn = true;
        public bool HasMotion { get; private set; }
        public bool HasLights => recipe != null && recipe.lights.points.Length > 0;

        // What was built, for the log and the report.
        public int Triangles { get; private set; }
        public int DrawCalls { get; private set; }
        public int LeftOut { get; private set; }        // copies not made because they would be inside keepClear
        public float BuildMs { get; private set; }

        class Moving
        {
            public RoomLayer layer;
            public Transform pivot;                     // at the layout's centre; the meshes hang under it
            public Vector3 home;
            public readonly List<Material> materials = new List<Material>();
        }

        RoomRecipe recipe;
        ModeSwitch mode;
        Shader shader, litShader;
        readonly List<Renderer> parts = new List<Renderer>();
        readonly List<UnityEngine.Object> made = new List<UnityEngine.Object>();
        readonly List<Moving> moving = new List<Moving>();
        readonly Vector4[] lightPlaces = new Vector4[RoomRecipe.MostPoints], lightColours = new Vector4[RoomRecipe.MostPoints];
        bool shown;
        float clock;

        // Null when the recipe has no ground and no geometry.
        public static RoomBody Build(RoomRecipe recipe, ModeSwitch mode, bool hidden)
        {
            if (recipe.ground.type == "none" && recipe.geometry.Length == 0) return null;
            Shader shader = Find("Nthplace/Room", "NthplaceRoom"), lit = Find("Nthplace/RoomLit", "NthplaceRoomLit");
            var body = new GameObject("Room Body (" + recipe.id + ")").AddComponent<RoomBody>();
            body.recipe = recipe;
            body.mode = mode;
            body.shader = shader;
            body.litShader = lit;
            body.Hidden = hidden;
            body.Follow();
            body.StartCoroutine(body.Make());
            return body;
        }

        public static Shader Find(string name, string file)
        {
            Shader found = Shader.Find(name);
            if (found == null) found = Resources.Load<Shader>(file);
            if (found == null) throw new InvalidOperationException("the shader " + name + " is missing");
            return found;
        }

        IEnumerator Make()
        {
            float spent = 0f, started = Time.realtimeSinceStartup;
            if (recipe.ground.type != "none")
            {
                Add("Ground", RoomFloor.Make(recipe), recipe.ground.type == "grid", false, transform, null);
                spent += Time.realtimeSinceStartup - started;
                yield return null;
            }
            foreach (RoomLayer layer in recipe.geometry)
            {
                started = Time.realtimeSinceStartup;
                List<RoomMeshData> meshes = Layer(recipe, layer, out int leftOut);
                LeftOut += leftOut;
                bool bothSides = layer.shape == "card" || layer.shape == "blade";

                // A layer that moves or dims hangs under a pivot at its layout's centre.
                Transform parent = transform;
                Moving mover = null;
                if (layer.motion.Length > 0)
                {
                    mover = new Moving { layer = layer, home = RoomRead.Point(layer.layout.center, Vector3.zero) };
                    mover.pivot = new GameObject(layer.name + " (moving)").transform;
                    mover.pivot.SetParent(transform, false);
                    mover.pivot.localPosition = mover.home;
                    var under = new GameObject("Meshes").transform;
                    under.SetParent(mover.pivot, false);
                    under.localPosition = -mover.home;
                    parent = under;
                    moving.Add(mover);
                    HasMotion = true;
                }
                for (int i = 0; i < meshes.Count; i++)
                    Add(layer.name + (meshes.Count > 1 ? " " + i : ""), meshes[i], bothSides, layer.Adds, parent, mover);
                spent += Time.realtimeSinceStartup - started;
                // One layer a frame at most, so no frame is held for long.
                yield return null;
            }
            BuildMs = spent * 1000f;
            Ready = true;
        }

        void Add(string name, RoomMeshData data, bool bothSides, bool adds, Transform parent, Moving mover)
        {
            if (data.points.Count == 0) return;
            var mesh = new Mesh { name = name };
            if (data.points.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(data.points);
            mesh.SetColors(data.colours);
            if (data.Lit)
            {
                mesh.SetNormals(data.normals);
                mesh.SetUVs(0, data.albedo);
            }
            var indices = new int[data.points.Count];
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
            mesh.SetIndices(indices, MeshTopology.Triangles, 0, true);
            mesh.UploadMeshData(true);

            var material = new Material(data.Lit ? litShader : shader);
            material.SetFloat("_Cull", (float)(bothSides ? CullMode.Off : CullMode.Back));
            if (adds)
            {
                material.SetFloat("_SrcBlend", (float)BlendMode.One);
                material.SetFloat("_DstBlend", (float)BlendMode.One);
                material.SetFloat("_ZWrite", 0f);
                material.renderQueue = AddQueue;
            }
            made.Add(mesh);
            made.Add(material);
            if (mover != null) mover.materials.Add(material);

            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.enabled = false;
            parts.Add(renderer);
            Triangles += data.points.Count / 3;
            DrawCalls++;
        }

        void Follow()
        {
            if (mode != null && mode.field != null && mode.field.content != null)
            {
                Transform content = mode.field.content;
                transform.SetPositionAndRotation(content.position, Quaternion.Euler(0f, content.eulerAngles.y, 0f));
            }
        }

        void LateUpdate()
        {
            Follow();
            bool show = Ready && !Hidden && mode != null && !mode.Desk;
            if (show != shown)
            {
                shown = show;
                foreach (Renderer part in parts) part.enabled = show;
            }
            if (!show) return;

            // The room's own clock: a headset that slept does not jump the room ahead.
            clock += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            if (MotionOn) foreach (Moving mover in moving) Move(mover, clock);
            Light(clock);
        }

        // Where a layer is and how bright, at a time. Brightness only ever goes
        // down from what was built, so the limits on brightness still hold.
        static void Move(Moving mover, float time)
        {
            Vector3 place = mover.home;
            Quaternion turn = Quaternion.identity;
            float level = 1f;
            foreach (RoomMotion motion in mover.layer.motion)
            {
                Vector3 axis = RoomRead.Point(motion.axis, Vector3.up).normalized;
                switch (motion.type)
                {
                    case "drift": place += axis * Mathf.Repeat(time * motion.speed + motion.phase * motion.amount, motion.amount); break;
                    case "rotate": turn = Quaternion.AngleAxis(time * motion.speed + motion.phase * 360f, axis) * turn; break;
                    case "pulse": level *= 1f - motion.amount * (0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * (time * motion.speed + motion.phase))); break;
                    case "flicker": level *= 1f - motion.amount * Mathf.Clamp01(Mathf.PerlinNoise(time * motion.speed + motion.phase * 17f, 0.37f)); break;
                }
            }
            mover.pivot.localPosition = place;
            mover.pivot.localRotation = turn;
            var tint = new Color(level, level, level, 1f);
            foreach (Material material in mover.materials) material.SetColor(TintId, tint);
        }

        // Tells the lit shader where the point lights are and how strong, now.
        void Light(float time)
        {
            RoomPoint[] points = recipe.lights.points;
            if (points.Length == 0 || litShader == null) return;
            for (int i = 0; i < lightPlaces.Length; i++)
            {
                if (i >= points.Length || !LightsOn)
                {
                    lightPlaces[i] = new Vector4(0f, -1000f, 0f, 1f);
                    lightColours[i] = Vector4.zero;
                    continue;
                }
                RoomPoint point = points[i];
                Vector3 place = transform.TransformPoint(RoomRead.Point(point.position, Vector3.zero));
                float level = point.intensity;
                if (point.flicker > 0f && MotionOn) level *= 1f - point.flicker * Mathf.Clamp01(Mathf.PerlinNoise(time * point.speed + i * 7.3f, 0.71f));
                Color colour = recipe.grade.Apply(RoomRead.Colour(point.color, Color.white));
                lightPlaces[i] = new Vector4(place.x, place.y, place.z, point.range);
                lightColours[i] = new Vector4(colour.r * level, colour.g * level, colour.b * level, 0f);
            }
            Shader.SetGlobalVectorArray(LightPlaces, lightPlaces);
            Shader.SetGlobalVectorArray(LightColours, lightColours);
        }

        void OnDestroy()
        {
            foreach (UnityEngine.Object thing in made) Destroy(thing);
        }

        // ---- building a layer ----

        // The colour a point in the room ends up, after haze.
        public struct Haze
        {
            public float amount, start, end;
            public Color colour;

            public Haze(RoomRecipe recipe)
            {
                amount = recipe.haze.amount;
                start = recipe.haze.start;
                end = recipe.haze.end;
                colour = recipe.grade.Apply(RoomRead.Colour(recipe.haze.color, RoomRead.Colour(recipe.background, RoomRecipe.DefaultBackground)));
            }

            // How much of a thing at this point the haze has taken: 0 none, 1 all.
            public float Fade(Vector3 point) =>
                amount <= 0f ? 0f : amount * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, point.magnitude));

            // A glowing thing fades to nothing; a solid thing fades to the haze's colour.
            public Color32 At(Color colour, Vector3 point, bool adds)
            {
                float fade = Fade(point);
                if (fade > 0f) colour = adds ? colour * (1f - fade) : Color.Lerp(colour, this.colour, fade);
                return new Color32(Byte(colour.r), Byte(colour.g), Byte(colour.b), 255);
            }

            static byte Byte(float value) => (byte)Mathf.Clamp(Mathf.RoundToInt(value * 255f), 0, 255);
        }

        // One layer's triangles: one mesh, or four (by quarter of the room) when it is large.
        public static List<RoomMeshData> Layer(RoomRecipe recipe, RoomLayer layer, out int leftOut)
        {
            RoomShape shape = RoomShape.Make(layer);
            List<RoomCopy> copies = RoomCopy.Place(layer, recipe.seed);
            bool split = layer.Triangles > RoomRecipe.SplitAbove;
            bool lit = layer.shading == "lit" && !layer.Adds;
            var meshes = new List<RoomMeshData>();
            for (int i = 0; i < (split ? 4 : 1); i++) meshes.Add(new RoomMeshData(layer.Triangles * 3 / (split ? 3 : 1), lit));

            Color first = RoomRead.Colour(layer.color, RoomLayer.DefaultColour);
            Color second = RoomRead.Colour(layer.color2, first);
            bool shaded = layer.shading != "flat" && !layer.Adds;
            Color ambient = RoomRead.Colour(recipe.lights.ambient, RoomLights.DefaultAmbient);
            Color sun = RoomRead.Colour(recipe.lights.sun.color, RoomLights.DefaultSun) * recipe.lights.sun.intensity;
            Vector3 toSun = Quaternion.Euler(-recipe.lights.sun.elevationDeg, recipe.lights.sun.bearingDeg, 0f) * Vector3.forward;
            var haze = new Haze(recipe);

            Vector3 size = layer.Size;
            // Half the shape's width and depth (a frame's bars and a hoop's tube stick out a little), and half its height.
            float extra = layer.shape == "frame" || layer.shape == "ring" ? layer.thickness / 2f : 0f;
            var footprint = new Vector2(size.x / 2f + extra, (layer.shape == "ring" || layer.shape == "card" || layer.shape == "blade" ? 0f : size.z / 2f) + extra);
            float tall = size.y / 2f + extra;
            Vector3 mirrorAt = RoomRead.Point(layer.mirror.at, Vector3.zero);
            Vector3 layoutCentre = RoomRead.Point(layer.layout.center, Vector3.zero);
            int images = layer.Images;
            var colours = new Color[shape.Triangles];
            var plain = new Color[shape.Triangles];     // each face's own colour, before any light: what a point light lights
            leftOut = 0;

            foreach (RoomCopy copy in copies)
            {
                // The colour of each face of this copy, lit once; reflections reuse it, dimmer.
                Color own = Color.Lerp(first, second, copy.mix);
                for (int t = 0; t < colours.Length; t++)
                {
                    Color colour = own * shape.tones[t];
                    plain[t] = recipe.grade.Apply(colour);
                    if (shaded)
                    {
                        float facing = Vector3.Dot(copy.rotation * shape.normals[t], toSun);
                        facing = shape.bothSides ? Mathf.Abs(facing) : Mathf.Max(0f, facing);
                        colour = new Color(colour.r * (ambient.r + sun.r * facing), colour.g * (ambient.g + sun.g * facing), colour.b * (ambient.b + sun.b * facing));
                    }
                    colours[t] = recipe.grade.Apply(colour);
                }

                for (int image = 0; image < images; image++)
                {
                    // Which axes this image is reflected in, and how often.
                    Vector3 flip = Vector3.one;
                    int reflections = 0;
                    for (int a = 0; a < layer.mirror.axes.Length; a++)
                    {
                        if ((image & (1 << a)) == 0) continue;
                        reflections++;
                        char axis = layer.mirror.axes[a];
                        if (axis == 'x') flip.x = -1f; else if (axis == 'y') flip.y = -1f; else flip.z = -1f;
                    }
                    Vector3 Reflect(Vector3 p) => new Vector3(
                        flip.x < 0f ? 2f * mirrorAt.x - p.x : p.x, flip.y < 0f ? 2f * mirrorAt.y - p.y : p.y, flip.z < 0f ? 2f * mirrorAt.z - p.z : p.z);

                    // Nothing inside the column the user sits in, now or as the layer moves.
                    Vector3 centre = Reflect(copy.position);
                    if (InClearSpace(recipe.keepClear, layer, copy, centre, Reflect(new Vector3(0f, centre.y, 0f)), footprint, tall, layoutCentre))
                    {
                        leftOut++;
                        continue;
                    }

                    RoomMeshData mesh = meshes[split ? (centre.x >= 0f ? 1 : 0) + (centre.z >= 0f ? 2 : 0) : 0];
                    float dim = Mathf.Pow(layer.mirror.dim, reflections);
                    bool turned = reflections % 2 == 1;     // a reflection turns a triangle inside out
                    for (int t = 0; t < colours.Length; t++)
                    {
                        Color colour = reflections == 0 ? colours[t] : colours[t] * dim;
                        Vector3 a = Reflect(copy.position + copy.rotation * (shape.points[t * 3] * copy.scale));
                        Vector3 b = Reflect(copy.position + copy.rotation * (shape.points[t * 3 + 1] * copy.scale));
                        Vector3 c = Reflect(copy.position + copy.rotation * (shape.points[t * 3 + 2] * copy.scale));
                        if (turned) { Vector3 swap = b; b = c; c = swap; }
                        mesh.Add(a, haze.At(colour, a, layer.Adds));
                        mesh.Add(b, haze.At(colour, b, layer.Adds));
                        mesh.Add(c, haze.At(colour, c, layer.Adds));
                        if (!lit) continue;
                        // For the point lights: which way the face looks, and its own
                        // colour, less whatever the haze has taken at each corner.
                        Vector3 normal = copy.rotation * shape.normals[t];
                        normal = new Vector3(normal.x * flip.x, normal.y * flip.y, normal.z * flip.z);
                        Color lightable = reflections == 0 ? plain[t] : plain[t] * dim;
                        mesh.AddLit(normal, lightable * (1f - haze.Fade(a)));
                        mesh.AddLit(normal, lightable * (1f - haze.Fade(b)));
                        mesh.AddLit(normal, lightable * (1f - haze.Fade(c)));
                    }
                }
            }
            return meshes;
        }

        // True if a copy is inside the column the user sits in, or could be carried
        // into it by the layer's motion. `centre` is where the copy is (reflected,
        // if it is a reflection) and `middle` the column's middle at that height,
        // reflected the same way, so the copy's own footprint can be used.
        static bool InClearSpace(float keepClear, RoomLayer layer, RoomCopy copy, Vector3 centre, Vector3 middle, Vector2 footprint, float tall, Vector3 layoutCentre)
        {
            float reachUp = tall * copy.scale;
            float low = centre.y - reachUp, high = centre.y + reachUp;
            float clear = keepClear;
            bool turning = false;
            foreach (RoomMotion motion in layer.motion)
            {
                Vector3 axis = RoomRead.Point(motion.axis, Vector3.up).normalized;
                if (motion.type == "drift")
                {
                    // It slides up to `amount` along the axis: keep that much more clear.
                    clear += motion.amount * new Vector2(axis.x, axis.z).magnitude;
                    if (axis.y > 0f) high += motion.amount * axis.y; else low += motion.amount * axis.y;
                }
                else if (motion.type == "rotate") turning = true;
            }
            if (turning)
            {
                // It can be anywhere on a ball about the layout's centre. (A turn
                // about the upright line through the user keeps its distance, but
                // then the ball test below says the same.)
                float diagonal = footprint.magnitude * copy.scale;
                float arm = (centre - layoutCentre).magnitude;
                float nearest = Mathf.Abs(new Vector2(layoutCentre.x, layoutCentre.z).magnitude - new Vector2(centre.x - layoutCentre.x, centre.z - layoutCentre.z).magnitude);
                bool upright = true;
                foreach (RoomMotion motion in layer.motion)
                    if (motion.type == "rotate" && Mathf.Abs(RoomRead.Point(motion.axis, Vector3.up).normalized.y) < 0.999f) upright = false;
                if (!upright)
                {
                    nearest = Mathf.Max(0f, new Vector2(layoutCentre.x, layoutCentre.z).magnitude - arm);
                    low = layoutCentre.y - arm - reachUp;
                    high = layoutCentre.y + arm + reachUp;
                }
                return high > -0.5f && low < 3.5f && nearest - diagonal < clear;
            }
            if (!(high > -0.5f && low < 3.5f)) return false;
            // Standing still (or only sliding): how far the column's middle is from
            // the copy's footprint, a rectangle on the floor, in the copy's own space.
            Vector3 local = Quaternion.Inverse(copy.rotation) * (middle - copy.position);
            float dx = Mathf.Max(0f, Mathf.Abs(local.x) - footprint.x * copy.scale);
            float dz = Mathf.Max(0f, Mathf.Abs(local.z) - footprint.y * copy.scale);
            return dx * dx + dz * dz < clear * clear;
        }
    }

    // Triangles on their way to becoming a mesh: three points each, a colour
    // each. A lit layer also has, for each point, which way its face looks and
    // the colour a point light would light.
    public class RoomMeshData
    {
        public readonly List<Vector3> points;
        public readonly List<Color32> colours;
        public readonly List<Vector3> normals;      // null unless lit
        public readonly List<Vector4> albedo;       // null unless lit

        public bool Lit => normals != null;

        public RoomMeshData(int capacity, bool lit = false)
        {
            points = new List<Vector3>(capacity);
            colours = new List<Color32>(capacity);
            if (!lit) return;
            normals = new List<Vector3>(capacity);
            albedo = new List<Vector4>(capacity);
        }

        public void Add(Vector3 point, Color32 colour)
        {
            points.Add(point);
            colours.Add(colour);
        }

        public void AddLit(Vector3 normal, Color lightable)
        {
            normals.Add(normal);
            albedo.Add(new Vector4(lightable.r, lightable.g, lightable.b, 0f));
        }
    }
}
