using UnityEngine;

namespace Nthplace
{
    // The agent's body: a shape of three, four or five dimensions, turning in
    // its own space and drawn as its 3D shadow in thin lines.
    //
    // The number of dimensions shows rank. An agent on its own is 4D, a team's
    // lead is 5D and its workers are 3D. The family (ShapeFamilies) says which
    // shape of that dimension it is, such as a cube: in 4D that is a tesseract,
    // with 16 corners and 32 edges. Each agent starts with a family picked from
    // its name, and the user's choice is remembered.
    public class Tesseract : MonoBehaviour
    {
        public float radius = 0.1f;
        public float lineWidth = 0.005f;
        public float speed = 0.3f;      // how fast it turns
        public float pulse = 0f;        // 0 = steady, above 0 = brightness pulses per second
        public Color color = new Color(0.45f, 0.45f, 0.47f);

        const string FamilyKey = "nthplace.family.";

        // The furthest the shadow ever gets from the centre along up/down or
        // left/right, before any scaling. ShapeFamilies keeps every shape inside it.
        public float Reach => radius * 1.34f + lineWidth;

        public int Dimension { get; private set; } = 4;
        // The family chosen for this agent. One that only exists in 4D is drawn
        // as a cube while the dimension is 3 or 5.
        public ShapeFamily Family { get; private set; } = ShapeFamily.Cube;
        public ShapeFamily Shown => ShapeFamilies.Fits(Family, Dimension) ? Family : ShapeFamily.Cube;

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        // Which pairs of axes it turns in, and how fast relative to each other.
        // The speeds share no common factor, so the motion never visibly repeats.
        static readonly int[][][] Planes =
        {
            null, null, null,
            new[] { new[] { 0, 2 }, new[] { 1, 2 }, new[] { 0, 1 } },                                              // 3D
            new[] { new[] { 0, 3 }, new[] { 1, 2 }, new[] { 2, 3 } },                                              // 4D
            new[] { new[] { 0, 3 }, new[] { 1, 2 }, new[] { 2, 3 }, new[] { 3, 4 }, new[] { 0, 4 }, new[] { 1, 4 } }, // 5D
        };
        static readonly float[] Rates = { 1f, 0.618f, 0.37f, 0.53f, 0.29f, 0.44f };

        float[][] corners;      // every corner of the shape
        float[] point;          // one corner while it is being turned
        Vector3[] projected;
        Vector3[] path;         // one closed line's points, for shapes that have them
        int[][] paths;          // the corners each line passes through
        bool closed;
        LineRenderer[] lines;
        readonly float[] sines = new float[6], cosines = new float[6];
        Material material;
        string agentName;
        float turn;

        public void Build(Material lineMaterial)
        {
            material = new Material(lineMaterial);
            turn = Random.value * 10f; // so neighbours do not move in step
            AgentView view = GetComponentInParent<AgentView>();
            agentName = view != null ? view.AgentName : null;
            if (agentName != null) Family = Load(agentName);
            Rebuild();
        }

        // Changes how many dimensions the shape has (3, 4 or 5).
        public void SetDimension(int dimension)
        {
            dimension = Mathf.Clamp(dimension, 3, 5);
            if (dimension == Dimension) return;
            Dimension = dimension;
            if (material != null) Rebuild();
        }

        // Changes the family and remembers it for this agent.
        public void SetFamily(ShapeFamily family)
        {
            if (family == Family) return;
            ShapeFamily before = Shown;
            Family = family;
            if (agentName != null) Save(agentName, family);
            if (material != null && Shown != before) Rebuild();
        }

        // The family after the one on show, passing over any that would only be
        // drawn as a cube at this dimension.
        public ShapeFamily NextFamily()
        {
            int next = (int)Shown;
            do next = (next + 1) % ShapeFamilies.Count;
            while (!ShapeFamilies.Fits((ShapeFamily)next, Dimension));
            return (ShapeFamily)next;
        }

        static ShapeFamily Load(string agent)
        {
            int saved = PlayerPrefs.GetInt(FamilyKey + agent, -1);
            return saved >= 0 && saved < ShapeFamilies.Count ? (ShapeFamily)saved : ShapeFamilies.Default(agent);
        }

        static void Save(string agent, ShapeFamily family)
        {
            if (family == ShapeFamilies.Default(agent)) PlayerPrefs.DeleteKey(FamilyKey + agent);
            else PlayerPrefs.SetInt(FamilyKey + agent, (int)family);
            PlayerPrefs.Save();
        }

        void Rebuild()
        {
            if (lines != null)
                foreach (LineRenderer old in lines)
                    if (old != null)
                    {
                        old.gameObject.SetActive(false); // Destroy waits for the end of the frame
                        Destroy(old.gameObject);
                    }

            ShapeFamilies.Mesh mesh = ShapeFamilies.Make(Family, Dimension);
            corners = mesh.corners;
            paths = mesh.lines;
            closed = mesh.closed;
            point = new float[Dimension];
            projected = new Vector3[corners.Length];
            path = closed ? new Vector3[paths[0].Length] : null; // all closed lines are one length

            float width = lineWidth * mesh.width;
            lines = new LineRenderer[paths.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                var go = new GameObject("Edge");
                go.transform.SetParent(transform, false);
                var line = go.AddComponent<LineRenderer>();
                line.sharedMaterial = material;
                line.useWorldSpace = false;
                line.positionCount = paths[i].Length;
                line.loop = closed;
                line.startWidth = line.endWidth = width;
                line.numCapVertices = closed ? 0 : 2;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
                lines[i] = line;
            }
            Draw(); // so new lines never show unplaced for a frame
        }

        void Update()
        {
            if (lines == null) return;
            turn += Time.deltaTime * speed;
            Draw();

            float brightness = pulse > 0f ? 0.55f + 0.45f * Mathf.Sin(Time.time * pulse * Mathf.PI * 2f) : 1f;
            material.SetColor(BaseColor, color * brightness);
        }

        // Turns every corner, casts its shadow and moves the lines to match.
        void Draw()
        {
            int n = Dimension;
            int[][] planes = Planes[n];
            for (int p = 0; p < planes.Length; p++)
            {
                float angle = turn * Rates[p];
                sines[p] = Mathf.Sin(angle);
                cosines[p] = Mathf.Cos(angle);
            }

            for (int i = 0; i < corners.Length; i++)
            {
                for (int axis = 0; axis < n; axis++) point[axis] = corners[i][axis];

                // Turn it in each of its planes.
                for (int p = 0; p < planes.Length; p++)
                {
                    int a = planes[p][0], b = planes[p][1];
                    float u = point[a], v = point[b];
                    point[a] = u * cosines[p] - v * sines[p];
                    point[b] = u * sines[p] + v * cosines[p];
                }

                // Cast the shadow: each dimension above the third pulls the
                // point toward or away from the centre, as depth does in a photo.
                float scale = radius * 0.5f;
                for (int axis = n - 1; axis >= 3; axis--) scale *= 3f / (3f - point[axis]);
                projected[i] = new Vector3(point[0], point[1], point[2]) * scale;
            }

            for (int i = 0; i < lines.Length; i++)
            {
                int[] through = paths[i];
                if (closed)
                {
                    for (int k = 0; k < through.Length; k++) path[k] = projected[through[k]];
                    lines[i].SetPositions(path);
                }
                else
                {
                    lines[i].SetPosition(0, projected[through[0]]);
                    lines[i].SetPosition(1, projected[through[1]]);
                }
            }
        }

        void OnDestroy()
        {
            if (material != null) Destroy(material);
        }
    }
}
