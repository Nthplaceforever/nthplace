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
        public bool bothSides;                                          // lit from both sides (card, blade, ribbon)
        // The shapes given as data may also have, for each point:
        public List<Color> colours;                                     // its own colour (a mesh's, a terrain's by height, a tube's along it), or null
        public List<Vector3> smooth;                                    // a normal shared with its neighbours, or null for flat faces

        public int Triangles => normals.Count;

        // `seed` and `keepClear` are only used by a terrain: its noise, and the
        // clearing it leaves round the user.
        public static RoomShape Make(RoomLayer layer, int seed = 0, float keepClear = 0f)
        {
            var shape = new RoomShape();
            Vector3 h = layer.Size * 0.5f;
            int n = layer.segments;
            float t = layer.thickness;
            switch (layer.shape)
            {
                case "mesh": shape.OwnMesh(layer); break;
                case "tube": shape.Sweep(layer); break;
                case "terrain": shape.Land(layer, seed, keepClear); break;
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

        // ---- the shapes given as data ----

        // One triangle with a normal and a colour at each corner, turned so that
        // it faces `outward`. The lists for corners must already exist.
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Color ca, Color cb, Color cc, Vector3 outward)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a);
            if (normal.sqrMagnitude < 1e-14f) normal = outward.sqrMagnitude > 1e-12f ? outward : Vector3.up;
            else if (Vector3.Dot(normal, outward) < 0f)
            {
                Vector3 swap = b; b = c; c = swap;
                swap = nb; nb = nc; nc = swap;
                Color other = cb; cb = cc; cc = other;
                normal = -normal;
            }
            points.Add(a); points.Add(b); points.Add(c);
            normals.Add(normal.normalized);
            tones.Add(1f);
            if (smooth != null) { smooth.Add(na); smooth.Add(nb); smooth.Add(nc); }
            if (colours != null) { colours.Add(ca); colours.Add(cb); colours.Add(cc); }
        }

        // The recipe's own points and triangles. Each face is turned to look away
        // from the middle of the mesh, whichever way round its corners were given.
        void OwnMesh(RoomLayer layer)
        {
            float[] v = layer.mesh.vertices;
            int[] tri = layer.mesh.triangles;
            float[] c = layer.mesh.colors;
            if (v == null || tri == null) return;
            int n = v.Length / 3;
            Vector3 s = layer.Size, middle = Vector3.zero;
            var p = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                p[i] = Vector3.Scale(new Vector3(v[3 * i], v[3 * i + 1], v[3 * i + 2]), s);
                middle += p[i];
            }
            if (n > 0) middle /= n;
            bool coloured = c != null && c.Length == v.Length;
            if (coloured) colours = new List<Color>(tri.Length);
            if (layer.mesh.smooth) smooth = new List<Vector3>(tri.Length);

            // Turn each face first, so the shared normals agree with the faces.
            var order = (int[])tri.Clone();
            var faceNormals = new Vector3[tri.Length / 3];
            var sums = new Vector3[n];
            for (int f = 0; f < faceNormals.Length; f++)
            {
                int a = order[3 * f], b = order[3 * f + 1], d = order[3 * f + 2];
                Vector3 normal = Vector3.Cross(p[b] - p[a], p[d] - p[a]);
                Vector3 away = (p[a] + p[b] + p[d]) / 3f - middle;
                if (Vector3.Dot(normal, away) < -1e-6f * normal.magnitude * away.magnitude)
                {
                    order[3 * f + 1] = d; order[3 * f + 2] = b;
                    normal = -normal;
                }
                faceNormals[f] = normal;
                sums[order[3 * f]] += normal; sums[order[3 * f + 1]] += normal; sums[order[3 * f + 2]] += normal;
            }
            Vector3 N(int i) => sums[i].sqrMagnitude > 1e-14f ? sums[i].normalized : Vector3.up;
            Color C(int i) => coloured ? new Color(c[3 * i], c[3 * i + 1], c[3 * i + 2], 1f) : Color.white;
            for (int f = 0; f < faceNormals.Length; f++)
            {
                int a = order[3 * f], b = order[3 * f + 1], d = order[3 * f + 2];
                Face(p[a], p[b], p[d], N(a), N(b), N(d), C(a), C(b), C(d), faceNormals[f]);
            }
        }

        // Points along a path, smoothed between them (centripetal Catmull-Rom),
        // `steps` to each span. The brain makes the same points (rooms.ts tubeCurve).
        public static List<Vector3> TubeCurve(float[] path, bool closed, int steps)
        {
            var output = new List<Vector3>();
            int n = path == null ? 0 : path.Length / 3;
            if (n < 2 || steps < 1) return output;
            Vector3 At(int i) => new Vector3(path[3 * i], path[3 * i + 1], path[3 * i + 2]);
            Vector3 Get(int i)
            {
                if (closed) return At((i % n + n) % n);
                if (i < 0) return 2f * At(0) - At(1);
                if (i >= n) return 2f * At(n - 1) - At(n - 2);
                return At(i);
            }
            int spans = closed ? n : n - 1;
            for (int s = 0; s < spans; s++)
            {
                Vector3 p0 = Get(s - 1), p1 = Get(s), p2 = Get(s + 1), p3 = Get(s + 2);
                int last = !closed && s == spans - 1 ? steps : steps - 1;
                for (int k = 0; k <= last; k++) output.Add(CatmullRom(p0, p1, p2, p3, k / (float)steps));
            }
            return output;
        }

        static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float u)
        {
            float Gap(Vector3 a, Vector3 b) => Mathf.Max(1e-4f, Mathf.Sqrt((b - a).magnitude));
            float t1 = Gap(p0, p1), t2 = t1 + Gap(p1, p2), t3 = t2 + Gap(p2, p3);
            float t = t1 + (t2 - t1) * u;
            Vector3 Mix(Vector3 a, Vector3 b, float ta, float tb) => (tb - t) / (tb - ta) * a + (t - ta) / (tb - ta) * b;
            Vector3 a1 = Mix(p0, p1, 0f, t1), a2 = Mix(p1, p2, t1, t2), a3 = Mix(p2, p3, t2, t3);
            Vector3 b1 = Mix(a1, a2, 0f, t2), b2 = Mix(a2, a3, t1, t3);
            return Mix(b1, b2, t1, t2);
        }

        // A path swept as a round tube (with closed ends) or a flat ribbon. Its
        // colour runs from `color` at the start to `color2` at the end.
        void Sweep(RoomLayer layer)
        {
            RoomTube tube = layer.tube;
            List<Vector3> c = TubeCurve(tube.path, tube.closed, tube.steps);
            int m = c.Count;
            if (m < 2) return;
            Vector3 s = layer.Size;
            for (int i = 0; i < m; i++) c[i] = Vector3.Scale(c[i], s);
            bool closed = tube.closed;

            // Which way the path runs at each point, and a frame carried along it
            // without twisting (parallel transport).
            var along = new Vector3[m];
            for (int i = 0; i < m; i++)
            {
                Vector3 before = closed ? c[(i - 1 + m) % m] : c[Mathf.Max(0, i - 1)];
                Vector3 after = closed ? c[(i + 1) % m] : c[Mathf.Min(m - 1, i + 1)];
                Vector3 d = after - before;
                along[i] = d.sqrMagnitude > 1e-12f ? d.normalized : (i > 0 ? along[i - 1] : Vector3.forward);
            }
            Vector3 Across(Vector3 tangent)
            {
                Vector3 x = Vector3.Cross(Vector3.up, tangent);
                if (x.sqrMagnitude < 1e-6f) x = Vector3.Cross(Vector3.right, tangent);
                return x.normalized;
            }
            var side = new Vector3[m];
            side[0] = Across(along[0]);
            for (int i = 1; i < m; i++)
            {
                Vector3 x = side[i - 1] - Vector3.Dot(side[i - 1], along[i]) * along[i];
                side[i] = x.sqrMagnitude > 1e-8f ? x.normalized : Across(along[i]);
            }
            if (closed)
            {
                // Spread whatever twist is left where the loop joins over its whole length.
                Vector3 end = side[m - 1] - Vector3.Dot(side[m - 1], along[0]) * along[0];
                float twist = Vector3.SignedAngle(side[0], end, along[0]);
                for (int i = 1; i < m; i++) side[i] = Quaternion.AngleAxis(-twist * i / m, along[i]) * side[i];
            }
            var up = new Vector3[m];
            for (int i = 0; i < m; i++) up[i] = Vector3.Cross(along[i], side[i]).normalized;

            Color first = RoomRead.Colour(layer.color, RoomLayer.DefaultColour), second = RoomRead.Colour(layer.color2, first);
            var tint = new Color[m];
            var reach = new float[m];
            float thick = tube.ribbon ? tube.width / 2f : tube.radius;
            for (int i = 0; i < m; i++)
            {
                float u = closed ? i / (float)m : i / (float)(m - 1);
                tint[i] = Color.Lerp(first, second, u);
                reach[i] = thick * (1f - tube.taper * u);
            }
            colours = new List<Color>();
            smooth = new List<Vector3>();
            int spans = closed ? m : m - 1;
            if (tube.ribbon)
            {
                bothSides = true;
                for (int i = 0; i < spans; i++)
                {
                    int j = (i + 1) % m;
                    Vector3 li = c[i] - side[i] * reach[i], ri = c[i] + side[i] * reach[i];
                    Vector3 lj = c[j] - side[j] * reach[j], rj = c[j] + side[j] * reach[j];
                    Face(li, ri, rj, up[i], up[i], up[j], tint[i], tint[i], tint[j], up[i] + up[j]);
                    Face(li, rj, lj, up[i], up[j], up[j], tint[i], tint[j], tint[j], up[i] + up[j]);
                }
                return;
            }
            int sides = layer.segments;
            Vector3 Out(int i, int k)
            {
                float angle = k % sides * 2f * Mathf.PI / sides;
                return Mathf.Cos(angle) * side[i] + Mathf.Sin(angle) * up[i];
            }
            for (int i = 0; i < spans; i++)
            {
                int j = (i + 1) % m;
                for (int k = 0; k < sides; k++)
                {
                    Vector3 na = Out(i, k), nb = Out(i, k + 1), nc = Out(j, k + 1), nd = Out(j, k);
                    Vector3 a = c[i] + na * reach[i], b = c[i] + nb * reach[i], cc = c[j] + nc * reach[j], d = c[j] + nd * reach[j];
                    Face(a, b, cc, na, nb, nc, tint[i], tint[i], tint[j], na + nb + nc + nd);
                    Face(a, cc, d, na, nc, nd, tint[i], tint[j], tint[j], na + nb + nc + nd);
                }
            }
            if (closed) return;
            // The two ends, closed with a flat cap each.
            foreach (int i in new[] { 0, m - 1 })
            {
                Vector3 outward = i == 0 ? -along[0] : along[m - 1];
                for (int k = 0; k < sides; k++)
                    Face(c[i], c[i] + Out(i, k) * reach[i], c[i] + Out(i, k + 1) * reach[i], outward, outward, outward, tint[i], tint[i], tint[i], outward);
            }
        }

        // Land: a disc of noise, `resolution` rings out from the middle and four
        // times as many spokes, the rings closer together near the middle, where
        // the user sees it from close by. Its base is at y = 0 and its highest
        // point at size.y. Near the user it settles to the floor, so the column
        // they sit in stays clear (a terrain is never left out, like the ground).
        void Land(RoomLayer layer, int seed, float keepClear)
        {
            RoomTerrain land = layer.terrain;
            Vector3 s = layer.Size;
            int rings = land.resolution, spokes = 4 * rings;
            int count = 1 + rings * spokes;
            int V(int ring, int spoke) => ring == 0 ? 0 : 1 + (ring - 1) * spokes + spoke % spokes;
            uint key = RoomNoise.Key(seed, layer.name);
            Vector3 home = RoomRead.Point(layer.layout.center, Vector3.zero);

            var p = new Vector3[count];
            var raw = new float[count];
            var out_ = new float[count];        // 0 in the middle, 1 at the rim
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < count; i++)
            {
                float r = 0f, angle = 0f;
                if (i > 0)
                {
                    int ring = (i - 1) / spokes + 1, spoke = (i - 1) % spokes;
                    r = Mathf.Pow(ring / (float)rings, 1.4f);
                    angle = spoke * 2f * Mathf.PI / spokes;
                }
                p[i] = new Vector3(s.x / 2f * r * Mathf.Cos(angle), 0f, s.z / 2f * r * Mathf.Sin(angle));
                out_[i] = r;
                raw[i] = RoomNoise.Hills(p[i].x / land.scale, p[i].z / land.scale, land.octaves, key);
                low = Mathf.Min(low, raw[i]);
                high = Mathf.Max(high, raw[i]);
            }
            for (int i = 0; i < count; i++)
            {
                float h = high > low ? (raw[i] - low) / (high - low) : 0f;
                h = Mathf.Lerp(h, 1f - Mathf.Abs(2f * h - 1f), land.ridges);
                h = Mathf.Lerp(h, RoomNoise.Smooth(0.2f, 1f, out_[i]) * (0.55f + 0.45f * h), land.bowl);
                if (land.terraces > 0)
                {
                    float x = h * land.terraces, step = Mathf.Floor(x);
                    h = (step + RoomNoise.Smooth(0.7f, 1f, x - step)) / land.terraces;
                }
                if (keepClear > 0f)
                {
                    // As if this copy stood at the layout's centre, unturned: exact for one copy.
                    float distance = new Vector2(home.x + p[i].x, home.z + p[i].z).magnitude;
                    h *= RoomNoise.Smooth(keepClear + 0.5f, keepClear + 4f, distance);
                }
                p[i].y = h * s.y;
            }

            // Faces, and from them a smooth normal at each point.
            var faces = new List<int>(3 * spokes * (2 * rings - 1));
            for (int k = 0; k < spokes; k++) { faces.Add(0); faces.Add(V(1, k)); faces.Add(V(1, k + 1)); }
            for (int ring = 1; ring < rings; ring++)
                for (int k = 0; k < spokes; k++)
                {
                    faces.Add(V(ring, k)); faces.Add(V(ring, k + 1)); faces.Add(V(ring + 1, k + 1));
                    faces.Add(V(ring, k)); faces.Add(V(ring + 1, k + 1)); faces.Add(V(ring + 1, k));
                }
            var sums = new Vector3[count];
            for (int f = 0; f < faces.Count; f += 3)
            {
                Vector3 normal = Vector3.Cross(p[faces[f + 1]] - p[faces[f]], p[faces[f + 2]] - p[faces[f]]);
                if (normal.y < 0f) normal = -normal;
                sums[faces[f]] += normal; sums[faces[f + 1]] += normal; sums[faces[f + 2]] += normal;
            }

            // Colour by height, and the cliff colour where it is steep.
            Color first = RoomRead.Colour(layer.color, RoomLayer.DefaultColour), second = RoomRead.Colour(layer.color2, first);
            bool cliffs = land.cliffColor != null && land.cliffColor.Length == 3;
            Color cliff = RoomRead.Colour(land.cliffColor, first);
            var shade = new Color[count];
            var nrm = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                nrm[i] = sums[i].sqrMagnitude > 1e-14f ? sums[i].normalized : Vector3.up;
                float height = s.y > 0f ? p[i].y / s.y : 0f;
                Color colour = land.colors.Length > 0 ? ByHeight(land.colors, height) : Color.Lerp(first, second, height);
                if (cliffs) colour = Color.Lerp(colour, cliff, RoomNoise.Smooth(0.3f, 0.6f, 1f - nrm[i].y));
                shade[i] = colour;
            }
            colours = new List<Color>(faces.Count);
            smooth = new List<Vector3>(faces.Count);
            for (int f = 0; f < faces.Count; f += 3)
            {
                int a = faces[f], b = faces[f + 1], d = faces[f + 2];
                Face(p[a], p[b], p[d], nrm[a], nrm[b], nrm[d], shade[a], shade[b], shade[d], Vector3.up);
            }
        }

        static Color ByHeight(RoomStop[] stops, float height)
        {
            if (height <= stops[0].at) return RoomRead.Colour(stops[0].color, Color.grey);
            for (int i = 1; i < stops.Length; i++)
                if (height <= stops[i].at)
                    return Color.Lerp(RoomRead.Colour(stops[i - 1].color, Color.grey), RoomRead.Colour(stops[i].color, Color.grey),
                        (height - stops[i - 1].at) / (stops[i].at - stops[i - 1].at));
            return RoomRead.Colour(stops[stops.Length - 1].color, Color.grey);
        }

        // ---- the pattern ----

        // How far each point is between the pattern's two colours (0 to 1), or
        // null when the layer has none. Stripes, checks and rings are worked out
        // once per face, so their edges are crisp; noise and the gradient per
        // point, so they are smooth. Either way it is as fine as the triangles.
        public float[] Pattern(RoomLayer layer, int seed)
        {
            RoomPattern pattern = layer.pattern;
            if (pattern == null || pattern.type == "none" || string.IsNullOrEmpty(pattern.type)) return null;
            int axis = pattern.axis == "x" ? 0 : pattern.axis == "z" ? 2 : 1;
            float scale = Mathf.Max(0.05f, pattern.scale);
            var values = new float[points.Count];
            uint key = RoomNoise.Key(seed, layer.name + "/pattern");
            float lowest = float.MaxValue, highest = float.MinValue;
            foreach (Vector3 point in points) { lowest = Mathf.Min(lowest, point[axis]); highest = Mathf.Max(highest, point[axis]); }
            // On a terrain every point is worked out on its own: its long thin
            // triangles would give crisp bands saw teeth.
            bool perPoint = layer.shape == "terrain";
            for (int t = 0; t < normals.Count; t++)
            {
                Vector3 centre = (points[3 * t] + points[3 * t + 1] + points[3 * t + 2]) / 3f / scale;
                for (int k = 0; k < 3; k++)
                {
                    Vector3 q = points[3 * t + k] / scale;
                    Vector3 middle = perPoint ? q : centre;
                    float value;
                    switch (pattern.type)
                    {
                        case "stripes": value = Mathf.Repeat(middle[axis], 1f) < 0.5f ? 0f : 1f; break;
                        case "checker": value = ((Mathf.FloorToInt(middle.x) + Mathf.FloorToInt(middle.y) + Mathf.FloorToInt(middle.z)) & 1) == 0 ? 0f : 1f; break;
                        case "rings":
                        {
                            float across = axis == 0 ? new Vector2(middle.y, middle.z).magnitude : axis == 1 ? new Vector2(middle.x, middle.z).magnitude : new Vector2(middle.x, middle.y).magnitude;
                            value = Mathf.Repeat(across, 1f) < 0.5f ? 0f : 1f;
                            break;
                        }
                        case "noise": value = RoomNoise.Smooth(0.3f, 0.7f, RoomNoise.Cloud(q, key)); break;
                        default: value = highest > lowest ? (points[3 * t + k][axis] - lowest) / (highest - lowest) : 0f; break;
                    }
                    values[3 * t + k] = value;
                }
            }
            return values;
        }
    }

    // Noise for terrain and patterns, made from whole-number arithmetic only, so
    // the same recipe gives the same land on the headset as on the PC.
    public static class RoomNoise
    {
        public static uint Key(int seed, string name)
        {
            unchecked
            {
                uint hash = 2166136261;
                foreach (char c in name) hash = (hash ^ c) * 16777619;
                return Mix((int)hash, seed, 7, 0x9e3779b9u);
            }
        }

        static uint Mix(int x, int y, int z, uint key)
        {
            unchecked
            {
                uint h = key ^ ((uint)x * 0x8da6b343u) ^ ((uint)y * 0xd8163841u) ^ ((uint)z * 0xcb1ab31fu);
                h ^= h >> 16; h *= 0x7feb352du;
                h ^= h >> 15; h *= 0x846ca68bu;
                h ^= h >> 16;
                return h;
            }
        }

        // The usual smoothstep: 0 below `from`, 1 above `to`, smooth between.
        public static float Smooth(float from, float to, float x)
        {
            float t = Mathf.Clamp01((x - from) / (to - from));
            return t * t * (3f - 2f * t);
        }

        static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

        static float Slope(int ix, int iz, float fx, float fz, uint key)
        {
            float angle = (Mix(ix, iz, 0, key) & 1023u) * (2f * Mathf.PI / 1024f);
            return Mathf.Cos(angle) * fx + Mathf.Sin(angle) * fz;
        }

        // Gradient noise on a plane, about -0.7 to 0.7.
        static float Plane(float x, float z, uint key)
        {
            int ix = Mathf.FloorToInt(x), iz = Mathf.FloorToInt(z);
            float fx = x - ix, fz = z - iz, u = Fade(fx), w = Fade(fz);
            float a = Slope(ix, iz, fx, fz, key), b = Slope(ix + 1, iz, fx - 1f, fz, key);
            float c = Slope(ix, iz + 1, fx, fz - 1f, key), d = Slope(ix + 1, iz + 1, fx - 1f, fz - 1f, key);
            return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), w);
        }

        // Hills: octaves of plane noise, each half the size and half the height.
        public static float Hills(float x, float z, int octaves, uint key)
        {
            float sum = 0f, amplitude = 1f;
            for (int o = 0; o < octaves; o++)
            {
                sum += amplitude * Plane(x, z, key + (uint)o * 1013u);
                x *= 2f; z *= 2f; amplitude *= 0.5f;
            }
            return sum;
        }

        static float Value(int x, int y, int z, uint key) => (Mix(x, y, z, key) & 0xffffu) / 65535f;

        // Soft value noise in space, three octaves, 0 to 1.
        public static float Cloud(Vector3 q, uint key)
        {
            float sum = 0f, amplitude = 1f, total = 0f;
            for (int o = 0; o < 3; o++)
            {
                int ix = Mathf.FloorToInt(q.x), iy = Mathf.FloorToInt(q.y), iz = Mathf.FloorToInt(q.z);
                float fx = Fade(q.x - ix), fy = Fade(q.y - iy), fz = Fade(q.z - iz);
                uint k = key + (uint)o * 7919u;
                float x00 = Mathf.Lerp(Value(ix, iy, iz, k), Value(ix + 1, iy, iz, k), fx);
                float x10 = Mathf.Lerp(Value(ix, iy + 1, iz, k), Value(ix + 1, iy + 1, iz, k), fx);
                float x01 = Mathf.Lerp(Value(ix, iy, iz + 1, k), Value(ix + 1, iy, iz + 1, k), fx);
                float x11 = Mathf.Lerp(Value(ix, iy + 1, iz + 1, k), Value(ix + 1, iy + 1, iz + 1, k), fx);
                sum += amplitude * Mathf.Lerp(Mathf.Lerp(x00, x10, fy), Mathf.Lerp(x01, x11, fy), fz);
                total += amplitude;
                q *= 2f; amplitude *= 0.5f;
            }
            return sum / total;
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
            // A mesh, tube or terrain stands where its own [0, 0, 0] is put; the named shapes stand on their base.
            bool standing = !layer.IsData;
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
                        Add(centre + out_ * layout.radius, layout.faceCenter ? Quaternion.Euler(0f, bearing + 180f, 0f) : Quaternion.identity, standing);
                    }
                    break;
                case "scatter":
                    for (int i = 0; i < layout.number; i++)
                    {
                        // Even over the area between the two radii.
                        float distance = Mathf.Sqrt(Mathf.Lerp(layout.innerRadius * layout.innerRadius, layout.radius * layout.radius, Next()));
                        Vector3 out_ = Quaternion.Euler(0f, Next() * 360f, 0f) * Vector3.forward;
                        Add(centre + out_ * distance, Quaternion.identity, standing);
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
                bool bothSides = layer.BothSides;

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
            RoomShape shape = RoomShape.Make(layer, recipe.seed, recipe.keepClear);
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
            if (layer.IsData)
            {
                // Measured from the data, about the copy's own [0, 0, 0].
                Vector3 extent = layer.Extent;
                footprint = new Vector2(extent.x, extent.z);
                tall = extent.y;
            }
            bool terrain = layer.shape == "terrain";
            // A mesh or tube that stands still (or only turns about the upright
            // line through the user) is tested triangle by triangle against the
            // column, not by a box round it: a river may curve round the user.
            bool exact = layer.IsData && !terrain && Unmoved(layer);
            Vector3 mirrorAt = RoomRead.Point(layer.mirror.at, Vector3.zero);
            Vector3 layoutCentre = RoomRead.Point(layer.layout.center, Vector3.zero);
            int images = layer.Images;
            int corners = shape.points.Count;
            var colours = new Color[corners];
            var plain = new Color[corners];     // each corner's own colour, before any light: what a point light lights
            var placed = new Vector3[corners];
            float[] patterned = shape.Pattern(layer, recipe.seed);
            bool ownFirst = layer.pattern.color != null && layer.pattern.color.Length == 3, ownSecond = layer.pattern.color2 != null && layer.pattern.color2.Length == 3;
            Color patternFirst = RoomRead.Colour(layer.pattern.color, Color.white), patternSecond = RoomRead.Colour(layer.pattern.color2, Color.white);
            leftOut = 0;

            foreach (RoomCopy copy in copies)
            {
                // The colour of each corner of this copy, lit once; reflections reuse it, dimmer.
                Color own = Color.Lerp(first, second, copy.mix);
                for (int i = 0; i < corners; i++)
                {
                    int t = i / 3;
                    Color colour = (shape.colours != null ? shape.colours[i] : own) * shape.tones[t];
                    if (patterned != null)
                    {
                        Color one = ownFirst ? patternFirst : colour;
                        Color two = ownSecond ? patternSecond : one * 0.45f;
                        colour = Color.Lerp(one, two, patterned[i]);
                    }
                    plain[i] = recipe.grade.Apply(colour);
                    if (shaded)
                    {
                        float facing = Vector3.Dot(copy.rotation * (shape.smooth != null ? shape.smooth[i] : shape.normals[t]), toSun);
                        facing = shape.bothSides ? Mathf.Abs(facing) : Mathf.Max(0f, facing);
                        colour = new Color(colour.r * (ambient.r + sun.r * facing), colour.g * (ambient.g + sun.g * facing), colour.b * (ambient.b + sun.b * facing));
                    }
                    colours[i] = recipe.grade.Apply(colour);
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
                    if (!terrain && !exact && InClearSpace(recipe.keepClear, layer, copy, centre, Reflect(new Vector3(0f, centre.y, 0f)), footprint, tall, layoutCentre))
                    {
                        leftOut++;
                        continue;
                    }
                    for (int i = 0; i < corners; i++)
                    {
                        Vector3 p = Reflect(copy.position + copy.rotation * (shape.points[i] * copy.scale));
                        // A terrain settles to the floor inside the column (it was already
                        // shaped to; this makes sure, whatever its copies and mirrors did).
                        if (terrain && p.x * p.x + p.z * p.z < (recipe.keepClear + 0.5f) * (recipe.keepClear + 0.5f)) p.y = Mathf.Min(p.y, 0f);
                        placed[i] = p;
                    }
                    if (exact && Intrudes(placed, recipe.keepClear))
                    {
                        leftOut++;
                        continue;
                    }

                    float dim = Mathf.Pow(layer.mirror.dim, reflections);
                    bool turned = reflections % 2 == 1;     // a reflection turns a triangle inside out
                    RoomMeshData mesh = meshes[split ? (centre.x >= 0f ? 1 : 0) + (centre.z >= 0f ? 2 : 0) : 0];
                    for (int t = 0; t < shape.Triangles; t++)
                    {
                        int ia = 3 * t, ib = 3 * t + 1, ic = 3 * t + 2;
                        if (turned) { int swap = ib; ib = ic; ic = swap; }
                        Vector3 a = placed[ia], b = placed[ib], c = placed[ic];
                        // One large data shape is split by where each triangle is, so the parts behind the head are not drawn.
                        if (split && layer.IsData)
                        {
                            Vector3 middle = (a + b + c) / 3f;
                            mesh = meshes[(middle.x >= 0f ? 1 : 0) + (middle.z >= 0f ? 2 : 0)];
                        }
                        mesh.Add(a, haze.At(reflections == 0 ? colours[ia] : colours[ia] * dim, a, layer.Adds));
                        mesh.Add(b, haze.At(reflections == 0 ? colours[ib] : colours[ib] * dim, b, layer.Adds));
                        mesh.Add(c, haze.At(reflections == 0 ? colours[ic] : colours[ic] * dim, c, layer.Adds));
                        if (!lit) continue;
                        // For the point lights: which way the surface looks, and its own
                        // colour, less whatever the haze has taken at each corner.
                        foreach (int i in new[] { ia, ib, ic })
                        {
                            Vector3 normal = copy.rotation * (shape.smooth != null ? shape.smooth[i] : shape.normals[t]);
                            normal = new Vector3(normal.x * flip.x, normal.y * flip.y, normal.z * flip.z);
                            Color lightable = reflections == 0 ? plain[i] : plain[i] * dim;
                            mesh.AddLit(normal, lightable * (1f - haze.Fade(placed[i])));
                        }
                    }
                }
            }
            return meshes;
        }

        // True if a layer never moves, or only turns about an upright line through
        // the user: then how near each triangle comes to the user never changes.
        static bool Unmoved(RoomLayer layer)
        {
            Vector3 centre = RoomRead.Point(layer.layout.center, Vector3.zero);
            foreach (RoomMotion motion in layer.motion)
            {
                if (motion.type == "drift") return false;
                if (motion.type == "rotate" && (Mathf.Abs(RoomRead.Point(motion.axis, Vector3.up).normalized.y) < 0.999f || new Vector2(centre.x, centre.z).magnitude > 1e-3f)) return false;
            }
            return true;
        }

        // True if any triangle comes inside the column the user sits in.
        static bool Intrudes(Vector3[] placed, float keepClear)
        {
            for (int i = 0; i + 2 < placed.Length; i += 3)
            {
                Vector3 a = placed[i], b = placed[i + 1], c = placed[i + 2];
                if (Mathf.Max(a.y, Mathf.Max(b.y, c.y)) <= -0.5f || Mathf.Min(a.y, Mathf.Min(b.y, c.y)) >= 3.5f) continue;
                if (Nearest(new Vector2(a.x, a.z), new Vector2(b.x, b.z), new Vector2(c.x, c.z)) < keepClear) return true;
            }
            return false;
        }

        // How near a triangle, seen from above, comes to the user's place.
        static float Nearest(Vector2 a, Vector2 b, Vector2 c)
        {
            float Side(Vector2 p, Vector2 q) => (q.x - p.x) * (0f - p.y) - (q.y - p.y) * (0f - p.x);
            float s1 = Side(a, b), s2 = Side(b, c), s3 = Side(c, a);
            if ((s1 >= 0f && s2 >= 0f && s3 >= 0f) || (s1 <= 0f && s2 <= 0f && s3 <= 0f)) return 0f;
            float Edge(Vector2 p, Vector2 q)
            {
                Vector2 d = q - p;
                float t = d.sqrMagnitude > 1e-12f ? Mathf.Clamp01(Vector2.Dot(-p, d) / d.sqrMagnitude) : 0f;
                return (p + d * t).magnitude;
            }
            return Mathf.Min(Edge(a, b), Mathf.Min(Edge(b, c), Edge(c, a)));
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
