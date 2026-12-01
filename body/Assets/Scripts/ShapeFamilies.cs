using System.Collections.Generic;
using UnityEngine;

namespace Nthplace
{
    public enum ShapeFamily { Cube, Cross, Simplex, TwentyFour, Hopf }

    // The corners and lines of each shape family. Tesseract turns and draws them.
    //
    // Every corner of a shape is the same distance from the centre, and that
    // distance depends only on the number of dimensions. Turning never changes
    // it, so it alone limits how far the shadow can reach (Tesseract.Reach):
    //
    //   3D  sqrt(3): shadow at most 0.87 radii
    //   4D  2:       shadow at most 1.5 * 2 / sqrt(5) = 1.342 radii
    //   5D  1.82:    shadow at most 1.331 radii
    public static class ShapeFamilies
    {
        public const int Count = 5;
        const int FibresPerLatitude = 6;
        const int FibrePoints = 48;
        static readonly float[] Latitudes = { Mathf.PI * 0.25f, Mathf.PI * 0.5f, Mathf.PI * 0.75f };
        static readonly string[] Names = { "Cube", "Cross", "Simplex", "24-cell", "Hopf" };

        public struct Mesh
        {
            public float[][] corners;
            public int[][] lines;    // each line is the corners it passes through
            public bool closed;      // the last corner of a line joins back to its first
            public float width;      // of the usual line width
        }

        public static string Name(ShapeFamily family) => Names[(int)family];

        // The 24-cell and the Hopf fibres only exist in four dimensions.
        public static bool Fits(ShapeFamily family, int dimension)
        {
            return dimension == 4 || (family != ShapeFamily.TwentyFour && family != ShapeFamily.Hopf);
        }

        // The family an agent has until the user picks one. FNV-1a, so the same
        // name gets the same shape on every run (string.GetHashCode does not).
        public static ShapeFamily Default(string agentName)
        {
            uint hash = 2166136261u;
            unchecked
            {
                foreach (char c in agentName) hash = (hash ^ c) * 16777619u;
            }
            return (ShapeFamily)(int)(hash % Count);
        }

        // A family that does not fit the dimension is drawn as a cube.
        public static Mesh Make(ShapeFamily family, int dimension)
        {
            if (!Fits(family, dimension)) family = ShapeFamily.Cube;
            Mesh mesh;
            switch (family)
            {
                case ShapeFamily.Cross: mesh = Cross(dimension); break;
                case ShapeFamily.Simplex: mesh = Simplex(dimension); break;
                case ShapeFamily.TwentyFour: mesh = TwentyFour(); break;
                case ShapeFamily.Hopf: mesh = Hopf(); break;
                default: mesh = Cube(dimension); break;
            }

            // Put every corner at the distance the dimension allows.
            float distance = dimension == 3 ? Mathf.Sqrt(3f) : dimension == 4 ? 2f : 1.82f;
            foreach (float[] corner in mesh.corners)
            {
                float square = 0f;
                foreach (float value in corner) square += value * value;
                float scale = distance / Mathf.Sqrt(square);
                for (int axis = 0; axis < corner.Length; axis++) corner[axis] *= scale;
            }

            // More lines are drawn thinner, so a busy shape is not a solid knot.
            if (mesh.width == 0f) mesh.width = mesh.lines.Length > 64 ? 0.6f : 1f;
            return mesh;
        }

        // 2^n corners, each coordinate +1 or -1. Two share an edge when they
        // differ in exactly one coordinate.
        static Mesh Cube(int n)
        {
            var corners = new float[1 << n][];
            for (int i = 0; i < corners.Length; i++)
            {
                corners[i] = new float[n];
                for (int axis = 0; axis < n; axis++) corners[i][axis] = (i & (1 << axis)) != 0 ? 1f : -1f;
            }
            var lines = new List<int[]>();
            for (int i = 0; i < corners.Length; i++)
                for (int bit = 1; bit < corners.Length; bit <<= 1)
                    if ((i & bit) == 0) lines.Add(new[] { i, i | bit });
            return new Mesh { corners = corners, lines = lines.ToArray() };
        }

        // 2n corners, one each way along every axis. Every pair is joined except
        // opposite ones (corners 2k and 2k + 1).
        static Mesh Cross(int n)
        {
            var corners = new float[2 * n][];
            for (int i = 0; i < corners.Length; i++)
            {
                corners[i] = new float[n];
                corners[i][i / 2] = i % 2 == 0 ? 1f : -1f;
            }
            var lines = new List<int[]>();
            for (int i = 0; i < corners.Length; i++)
                for (int j = i + 1; j < corners.Length; j++)
                    if (i / 2 != j / 2) lines.Add(new[] { i, j });
            return new Mesh { corners = corners, lines = lines.ToArray() };
        }

        // n + 1 corners, all equally far apart, around the centre. As unit
        // vectors, every two of them have the dot product -1/n; the coordinates
        // are solved one axis at a time.
        static Mesh Simplex(int n)
        {
            var corners = new float[n + 1][];
            for (int i = 0; i <= n; i++) corners[i] = new float[n];
            for (int axis = 0; axis < n; axis++)
            {
                float rest = 1f;
                for (int k = 0; k < axis; k++) rest -= corners[axis][k] * corners[axis][k];
                corners[axis][axis] = Mathf.Sqrt(rest);
                for (int j = axis + 1; j <= n; j++)
                {
                    float dot = -1f / n;
                    for (int k = 0; k < axis; k++) dot -= corners[axis][k] * corners[j][k];
                    corners[j][axis] = dot / corners[axis][axis];
                }
            }
            var lines = new List<int[]>();
            for (int i = 0; i <= n; i++)
                for (int j = i + 1; j <= n; j++) lines.Add(new[] { i, j });
            return new Mesh { corners = corners, lines = lines.ToArray() };
        }

        // The 24-cell: every arrangement of (+-1, +-1, 0, 0). Corners sqrt(2)
        // apart share an edge.
        static Mesh TwentyFour()
        {
            var corners = new List<float[]>();
            for (int a = 0; a < 4; a++)
                for (int b = a + 1; b < 4; b++)
                    for (int signs = 0; signs < 4; signs++)
                    {
                        var corner = new float[4];
                        corner[a] = (signs & 1) != 0 ? 1f : -1f;
                        corner[b] = (signs & 2) != 0 ? 1f : -1f;
                        corners.Add(corner);
                    }
            var lines = new List<int[]>();
            for (int i = 0; i < corners.Count; i++)
                for (int j = i + 1; j < corners.Count; j++)
                {
                    float square = 0f;
                    for (int axis = 0; axis < 4; axis++)
                    {
                        float d = corners[i][axis] - corners[j][axis];
                        square += d * d;
                    }
                    if (Mathf.Abs(square - 2f) < 0.01f) lines.Add(new[] { i, j });
                }
            return new Mesh { corners = corners.ToArray(), lines = lines.ToArray() };
        }

        // Fibres of the Hopf fibration: linked circles on the 3-sphere, a few
        // over each of three latitudes of the base sphere. One line per circle.
        static Mesh Hopf()
        {
            var corners = new float[Latitudes.Length * FibresPerLatitude * FibrePoints][];
            var lines = new int[Latitudes.Length * FibresPerLatitude][];
            int next = 0;
            for (int fibre = 0; fibre < lines.Length; fibre++)
            {
                float half = Latitudes[fibre / FibresPerLatitude] * 0.5f;
                float phi = (fibre % FibresPerLatitude) * Mathf.PI * 2f / FibresPerLatitude;
                lines[fibre] = new int[FibrePoints];
                for (int i = 0; i < FibrePoints; i++)
                {
                    float t = i * Mathf.PI * 2f / FibrePoints;
                    corners[next] = new[]
                    {
                        Mathf.Cos(half) * Mathf.Cos(t), Mathf.Cos(half) * Mathf.Sin(t),
                        Mathf.Sin(half) * Mathf.Cos(t + phi), Mathf.Sin(half) * Mathf.Sin(t + phi),
                    };
                    lines[fibre][i] = next++;
                }
            }
            return new Mesh { corners = corners, lines = lines, closed = true, width = 0.45f };
        }
    }
}
