using System.Collections.Generic;
using UnityEngine;

namespace Nthplace
{
    // The cache gauge (the user's idea): a small turning shape at the foot of each
    // terminal whose number of dimensions says how warm the agent's stored
    // conversation is. The higher the dimension, the warmer:
    //
    //   5D   just replied, or working: more than two thirds of its time left
    //   4D   between one and two thirds left
    //   3D   the last third: prompt it soon, or it goes cold
    //   2D   cold: a flat square, still and dim. The next prompt stores the whole
    //        conversation again, so give a large agent a fresh start first.
    //
    // It also turns more slowly as it cools, and stops when cold, so the gauge
    // reads at a glance without counting corners. The exact minutes are in the
    // line of text beside it (`AgentOptions.cs`). Both come from the brain's
    // "cache" message (docs/protocol.md): how long ago the agent last replied,
    // how long its conversation is kept, and how large it is.
    //
    // An agent's own shape is not used for this: there the dimension is rank
    // (lead 5D, on its own 4D, worker 3D).
    public class CacheGauge : MonoBehaviour
    {
        const string GaugeName = "Cache Gauge";
        const float Radius = 0.017f;        // metres; the line of text is 0.03 tall
        const float LineWidth = 0.0016f;
        const float Gap = 0.008f;           // between the terminal's border and the line the gauge sits on
        const float LabelHeight = 0.03f;

        class Stored { public float since; public bool replied; public int keptMinutes; }
        class Gauge { public Transform root; public LineRenderer[] lines; public int dimension; public float turn; public Material material; }

        AgentField field;
        readonly Dictionary<string, Stored> stored = new Dictionary<string, Stored>();
        readonly Dictionary<AgentView, Gauge> gauges = new Dictionary<AgentView, Gauge>();
        readonly List<AgentView> gone = new List<AgentView>();
        Shader shader;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<CacheGauge>() == null)
                agentField.gameObject.AddComponent<CacheGauge>();
        }

        void Awake()
        {
            field = GetComponent<AgentField>();
            shader = Shader.Find("Universal Render Pipeline/Unlit");
        }

        void OnEnable()
        {
            if (field != null && field.brain != null) field.brain.MessageReceived += OnMessage;
        }

        void OnDisable()
        {
            if (field != null && field.brain != null) field.brain.MessageReceived -= OnMessage;
        }

        void OnMessage(BrainMessage m)
        {
            if (m.type != "cache" || m.agent == null) return;
            // The brain's own measure of how long ago, so this headset's clock need not be right.
            stored[m.agent] = new Stored { since = Time.realtimeSinceStartup - Mathf.Max(0, m.idleSeconds), replied = m.idleSeconds >= 0, keptMinutes = Mathf.Max(1, m.keptMinutes) };
        }

        // How warm an agent's stored conversation is: 1 just replied, 0 cold. Below 0: nothing to show.
        float Warmth(AgentView view)
        {
            if (!stored.TryGetValue(view.AgentName, out Stored s) || !s.replied) return -1f;
            if (view.State == "working" || view.State == "needs_approval") return 1f;    // every step keeps it stored
            return Mathf.Clamp01(1f - (Time.realtimeSinceStartup - s.since) / (s.keptMinutes * 60f));
        }

        public static int Dimension(float warmth)
        {
            if (warmth <= 0f) return 2;
            return warmth > 2f / 3f ? 5 : warmth > 1f / 3f ? 4 : 3;
        }

        void Update()
        {
            if (shader == null || field == null) return;
            foreach (AgentView view in field.Views)
            {
                if (view == null) continue;
                float warmth = Warmth(view);
                gauges.TryGetValue(view, out Gauge gauge);
                // Hidden with the terminal, and for an agent with nothing stored yet.
                Transform panel = view.transform.Find("Panel");
                bool show = warmth >= 0f && (panel == null || panel.gameObject.activeSelf);
                if (!show)
                {
                    if (gauge != null && gauge.root.gameObject.activeSelf) gauge.root.gameObject.SetActive(false);
                    continue;
                }
                if (gauge == null)
                {
                    gauge = new Gauge { root = new GameObject(GaugeName).transform, material = new Material(shader), turn = Random.value * 10f };
                    gauge.root.SetParent(view.transform, false);
                    gauges[view] = gauge;
                }
                if (!gauge.root.gameObject.activeSelf) gauge.root.gameObject.SetActive(true);

                // At the left end of the line under the terminal, which can be stretched.
                Vector2 size = view.Size;
                gauge.root.localPosition = new Vector3(-size.x / 2f + Radius, -size.y / 2f - Gap - LabelHeight / 2f, -0.002f);

                int dimension = Dimension(warmth);
                if (dimension != gauge.dimension) Rebuild(gauge, dimension);
                // Bright and quick when warm; dim and still when cold.
                float level = dimension == 2 ? 0.32f : Mathf.Lerp(0.5f, 0.95f, warmth);
                gauge.material.SetColor("_BaseColor", new Color(level, level, level * 1.04f, 1f));
                gauge.turn += Time.unscaledDeltaTime * (dimension == 2 ? 0f : Mathf.Lerp(0.15f, 0.7f, warmth));
                Draw(gauge);
            }

            // Forget agents the last snapshot replaced.
            if (gauges.Count == 0) return;
            gone.Clear();
            foreach (AgentView view in gauges.Keys) if (view == null) gone.Add(view);
            foreach (AgentView view in gone)
            {
                if (gauges[view].material != null) Destroy(gauges[view].material);
                gauges.Remove(view);
            }
        }

        // ---- the shape: a cube of 2, 3, 4 or 5 dimensions, drawn edge by edge ----

        // Every edge of an n-cube: two corners that differ in exactly one place.
        // Worked out once for each dimension.
        static readonly int[][][] edgesOf = new int[6][][];
        public static int[][] Edges(int dimension)
        {
            if (edgesOf[dimension] == null) edgesOf[dimension] = MakeEdges(dimension);
            return edgesOf[dimension];
        }

        static int[][] MakeEdges(int dimension)
        {
            var edges = new List<int[]>();
            int corners = 1 << dimension;
            for (int a = 0; a < corners; a++)
                for (int bit = 0; bit < dimension; bit++)
                {
                    int b = a | (1 << bit);
                    if (b != a) edges.Add(new[] { a, b });
                }
            return edges.ToArray();
        }

        void Rebuild(Gauge gauge, int dimension)
        {
            if (gauge.lines != null)
                foreach (LineRenderer old in gauge.lines)
                    if (old != null) { old.gameObject.SetActive(false); Destroy(old.gameObject); }
            gauge.dimension = dimension;
            int[][] edges = Edges(dimension);
            gauge.lines = new LineRenderer[edges.Length];
            // More edges, thinner lines, so the 5D shape does not turn into a blob.
            float width = LineWidth * (dimension >= 5 ? 0.6f : dimension == 4 ? 0.8f : 1f);
            for (int i = 0; i < edges.Length; i++)
            {
                var go = new GameObject("Edge");
                go.transform.SetParent(gauge.root, false);
                var line = go.AddComponent<LineRenderer>();
                line.sharedMaterial = gauge.material;
                line.useWorldSpace = false;
                line.positionCount = 2;
                line.startWidth = line.endWidth = width;
                line.numCapVertices = 1;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
                gauge.lines[i] = line;
            }
        }

        // The planes each dimension's cube turns in, and how fast in each: no two alike,
        // so the motion never visibly repeats.
        static readonly int[][] Planes = { new[] { 0, 2 }, new[] { 1, 2 }, new[] { 0, 3 }, new[] { 1, 3 }, new[] { 2, 4 }, new[] { 0, 4 } };
        static readonly float[] Rates = { 1f, 0.62f, 0.81f, 0.47f, 0.71f, 0.39f };
        static readonly float[] point = new float[5];

        // Where one corner of the shape is, in metres from its middle, at a moment of its turning.
        public static Vector3 Corner(int corner, int dimension, float turn)
        {
            for (int i = 0; i < 5; i++) point[i] = i < dimension ? (((corner >> i) & 1) == 1 ? 1f : -1f) : 0f;
            // The flat square does not turn; it faces the user.
            if (dimension > 2)
                for (int p = 0; p < Planes.Length; p++)
                {
                    int a = Planes[p][0], b = Planes[p][1];
                    if (a >= dimension || b >= dimension) continue;
                    float angle = turn * Rates[p];
                    float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
                    float x = point[a], y = point[b];
                    point[a] = x * cos - y * sin;
                    point[b] = x * sin + y * cos;
                }
            // Each dimension above the third is folded in by distance: further is smaller.
            float scale = 1f;
            for (int i = dimension - 1; i >= 3; i--) scale *= 2.6f / (2.6f - point[i]) * 0.72f;
            // The same size on the line of text whatever the dimension.
            float fit = Radius / Mathf.Sqrt(Mathf.Min(dimension, 3));
            return new Vector3(point[0], point[1], point[2]) * (scale * fit);
        }

        void Draw(Gauge gauge)
        {
            int[][] edges = Edges(gauge.dimension);
            for (int i = 0; i < edges.Length && i < gauge.lines.Length; i++)
            {
                if (gauge.lines[i] == null) continue;
                gauge.lines[i].SetPosition(0, Corner(edges[i][0], gauge.dimension, gauge.turn));
                gauge.lines[i].SetPosition(1, Corner(edges[i][1], gauge.dimension, gauge.turn));
            }
        }
    }
}
