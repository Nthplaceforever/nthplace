using System.IO;
using UnityEditor;
using UnityEngine;

namespace Nthplace.EditorTools
{
    // Draws the cache gauge's four shapes (5D, 4D, 3D, 2D) to a picture on the PC,
    // from the same corner and edge code the headset uses, so their look can be
    // checked with no headset. It is a flat drawing: lines are one thickness and
    // nothing turns.
    //
    // Command line (editor closed):
    //   Unity.exe -batchmode -projectPath body -buildTarget Android
    //     -executeMethod Nthplace.EditorTools.GaugePhoto.Run -logFile body/Logs/gauge-photo.log
    // The picture goes to body/Logs/photos/cache-gauge.png.
    public static class GaugePhoto
    {
        const int Cell = 260, Height = 260;

        [MenuItem("Nthplace/Draw the cache gauge")]
        public static void Run()
        {
            int[] dimensions = { 5, 4, 3, 2 };
            float[] levels = { 0.95f, 0.78f, 0.6f, 0.32f };
            var picture = new Texture2D(Cell * dimensions.Length, Height, TextureFormat.RGB24, false);
            var pixels = new Color[picture.width * picture.height];
            var back = new Color(0.03f, 0.035f, 0.045f);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = back;

            for (int d = 0; d < dimensions.Length; d++)
            {
                int dimension = dimensions[d];
                var colour = new Color(levels[d], levels[d], levels[d] * 1.04f);
                // The headset's gauge is 0.017 m to a corner; here that is most of a cell.
                float scale = Cell * 0.36f / 0.017f;
                var middle = new Vector2(d * Cell + Cell / 2f, Height / 2f);
                foreach (int[] edge in CacheGauge.Edges(dimension))
                {
                    Vector3 a = CacheGauge.Corner(edge[0], dimension, 2.3f), b = CacheGauge.Corner(edge[1], dimension, 2.3f);
                    Line(pixels, picture.width, picture.height, middle + new Vector2(a.x, a.y) * scale, middle + new Vector2(b.x, b.y) * scale, colour);
                }
            }
            picture.SetPixels(pixels);
            picture.Apply();
            string folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Logs", "photos");
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "cache-gauge.png");
            File.WriteAllBytes(file, picture.EncodeToPNG());
            Debug.Log("[Nthplace] gauge photo: " + file);
            Object.DestroyImmediate(picture);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        // A line two pixels thick.
        static void Line(Color[] pixels, int width, int height, Vector2 from, Vector2 to, Color colour)
        {
            int steps = Mathf.CeilToInt((to - from).magnitude * 2f) + 1;
            for (int i = 0; i <= steps; i++)
            {
                Vector2 p = Vector2.Lerp(from, to, i / (float)steps);
                for (int dx = 0; dx <= 1; dx++)
                    for (int dy = 0; dy <= 1; dy++)
                    {
                        int x = Mathf.RoundToInt(p.x) + dx, y = Mathf.RoundToInt(p.y) + dy;
                        if (x >= 0 && y >= 0 && x < width && y < height) pixels[y * width + x] = colour;
                    }
            }
        }
    }
}
