using TMPro;
using UnityEngine;

namespace Nthplace
{
    // An agent's menu, made from its own body. A 4D cube has eight cubic
    // cells; opening the menu folds the shape down and flies the eight cells
    // out into a row above the terminal. Each cell is one action.
    //
    // A cell's look is its state: dim when it has nothing to do, amber and
    // pulsing when it wants an answer, bright when it is the one picked out.
    //
    // This only draws. AgentSelector decides what opens it and what a cell does.
    public class ShapeMenu : MonoBehaviour
    {
        public static readonly string[] Labels = { "Approve", "Deny", "Stop", "Newest", "Bigger", "Smaller", "Auto size", "Close" };
        public const int Count = 8;

        const float Spacing = 0.105f;      // between cell centres
        const float CellSize = 0.05f;
        const float Bend = 0.35f;          // how much the ends of the row curve toward the user
        const float OpenSeconds = 0.35f;

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly Color Ready = new Color(0.62f, 0.65f, 0.7f);
        static readonly Color Dim = new Color(0.2f, 0.21f, 0.24f);
        static readonly Color Picked = new Color(0.75f, 0.86f, 1f);
        static readonly Color Amber = new Color(1f, 0.71f, 0.28f);

        // One line that runs along all twelve edges of a cube.
        static readonly int[] Path = { 0, 1, 3, 2, 0, 4, 5, 1, 5, 7, 3, 7, 6, 2, 6, 4 };

        public int Highlight { get; set; }
        public bool Closing { get; private set; }

        AgentView view;
        Vector3 origin;
        readonly Transform[] cells = new Transform[Count];
        readonly Transform[] cubes = new Transform[Count];
        readonly Material[] materials = new Material[Count];
        readonly TextMeshPro[] labels = new TextMeshPro[Count];
        readonly bool[] ready = new bool[Count];
        readonly bool[] urgent = new bool[Count];
        float open; // 0 = folded into the shape, 1 = fully out

        public static ShapeMenu Open(AgentView view, Material lineMaterial)
        {
            var go = new GameObject("Shape Menu");
            go.transform.SetParent(view.transform, false);
            var menu = go.AddComponent<ShapeMenu>();
            menu.Build(view, lineMaterial);
            return menu;
        }

        void Build(AgentView owner, Material lineMaterial)
        {
            view = owner;
            origin = owner.ShapePosition;
            for (int i = 0; i < Count; i++)
            {
                var cell = new GameObject("Cell " + Labels[i]);
                cell.transform.SetParent(transform, false);
                cells[i] = cell.transform;

                var cube = new GameObject("Cube");
                cube.transform.SetParent(cell.transform, false);
                cubes[i] = cube.transform;
                materials[i] = new Material(lineMaterial);
                var line = cube.AddComponent<LineRenderer>();
                line.sharedMaterial = materials[i];
                line.useWorldSpace = false;
                line.positionCount = Path.Length;
                line.startWidth = line.endWidth = 0.004f;
                line.numCapVertices = 2;
                line.numCornerVertices = 2;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
                for (int p = 0; p < Path.Length; p++)
                {
                    int c = Path[p];
                    line.SetPosition(p, new Vector3((c & 1) != 0 ? 1 : -1, (c & 2) != 0 ? 1 : -1, (c & 4) != 0 ? 1 : -1) * (CellSize / 2f));
                }

                var labelObject = new GameObject("Label");
                labelObject.transform.SetParent(cell.transform, false);
                labelObject.transform.localPosition = new Vector3(0f, -CellSize * 1.15f, 0f);
                var label = labelObject.AddComponent<TextMeshPro>();
                label.rectTransform.sizeDelta = new Vector2(Spacing, 0.04f);
                label.fontSize = 0.13f;
                label.alignment = TextAlignmentOptions.Top;
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.richText = false;
                label.text = (i + 1) + " " + Labels[i];
                labels[i] = label;
                ready[i] = true;
            }
            Place();
        }

        public void Close()
        {
            Closing = true;
        }

        // ready: the cell can do something now. urgent: it is waiting on the user.
        public void SetCell(int index, bool isReady, bool isUrgent = false)
        {
            ready[index] = isReady;
            urgent[index] = isUrgent;
        }

        public bool IsReady(int index)
        {
            return ready[index];
        }

        // The cell nearest the centre of view, or -1 if none is within maxAngle degrees.
        public int CellNear(Transform head, float maxAngle)
        {
            int best = -1;
            float bestAngle = maxAngle;
            for (int i = 0; i < Count; i++)
            {
                float angle = Vector3.Angle(head.forward, cells[i].position - head.position);
                if (angle < bestAngle) { bestAngle = angle; best = i; }
            }
            return best;
        }

        void Update()
        {
            open = Mathf.Clamp01(open + (Closing ? -1f : 1f) * Time.unscaledDeltaTime / OpenSeconds);
            Place();
            if (Closing && open <= 0f)
            {
                if (view != null) view.Fold = 0f;
                Destroy(gameObject);
            }
        }

        void Place()
        {
            if (view != null) view.Fold = Mathf.SmoothStep(0f, 1f, open);
            float time = Time.unscaledTime;
            for (int i = 0; i < Count; i++)
            {
                // The cells leave one after another, the middle ones first.
                float delay = Mathf.Abs(i - (Count - 1) / 2f) * 0.07f;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(open * 1.5f - delay));

                float x = (i - (Count - 1) / 2f) * Spacing;
                // Panels face -Z, so the user is on the -Z side.
                var target = origin + new Vector3(x, 0f, -Bend * x * x);
                bool picked = i == Highlight && !Closing;
                cells[i].localPosition = Vector3.Lerp(origin, target, t);
                cells[i].localScale = Vector3.one * (t * (picked ? 1.3f : 1f));
                cubes[i].localRotation = Quaternion.Euler(time * 23f + i * 40f, time * (picked ? 90f : 31f) + i * 55f, 0f);

                Color color = !ready[i] ? Dim : urgent[i] ? Amber * (0.65f + 0.35f * Mathf.Sin(time * 7f)) : Ready;
                if (picked) color = ready[i] ? (urgent[i] ? Amber : Picked) : Color.Lerp(Dim, Picked, 0.35f);
                materials[i].SetColor(BaseColor, color);
                color.a = t;
                labels[i].color = color;
            }
        }

        void OnDestroy()
        {
            foreach (Material material in materials)
                if (material != null) Destroy(material);
        }
    }
}
