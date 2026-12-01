using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nthplace
{
    // A status strip that stays low in view wherever the user looks: every
    // agent's name and state on one line, so it is plain who is working, who is
    // finished and who is waiting, without turning to find them.
    //
    //   [name]        the selected agent, where typing goes
    //   APPROVE?      amber and blinking: it is waiting on the user
    //   << or >>      which way to turn to find an agent that needs the user
    //
    // Ctrl+H hides or shows it. It only reads the agents; it changes nothing.
    public class Hud : MonoBehaviour
    {
        const float Distance = 0.9f;       // metres from the eyes
        const float Below = 16f;           // degrees under the centre of view
        const float FollowRate = 5f;       // how quickly it catches up with the head
        const float FontSize = 0.16f;
        const float Gap = 0.04f;           // between agents
        const float Padding = 0.02f;
        const float StripHeight = 0.038f;
        const float MaxWidth = 0.8f;       // the strip shrinks to stay inside this
        const float ArrowAngle = 25f;      // an agent further off to the side than this gets an arrow
        const string HiddenKey = "nthplace.hud.hidden";

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly Color Grey = new Color(0.5f, 0.5f, 0.53f);
        static readonly Color Bright = new Color(0.85f, 0.87f, 0.92f);
        static readonly Color Amber = new Color(1f, 0.71f, 0.28f);
        static readonly Color Red = new Color(1f, 0.42f, 0.42f);
        static readonly Color Green = new Color(0.37f, 0.83f, 0.55f);

        class Item
        {
            public TextMeshPro text;
            public string shown;
            public float width;
            public Color color;
            public bool urgent;
        }

        AgentField field;
        Transform head, root, strip;
        Material material;
        readonly List<Item> items = new List<Item>();
        int shownCount = -1;
        bool hidden, placed;
        Quaternion aim;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<Hud>() == null)
                agentField.gameObject.AddComponent<Hud>();
        }

        void Awake()
        {
            field = GetComponent<AgentField>();
            hidden = PlayerPrefs.GetInt(HiddenKey, 0) == 1;

            root = new GameObject("Hud").transform;
            root.SetParent(transform, false);

            // A dark strip behind the text, so it reads against the real room in Desk mode.
            material = new Material(field.panelMaterial);
            material.SetColor(BaseColor, new Color(0.05f, 0.055f, 0.07f));
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Strip";
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(root, false);
            var quadRenderer = quad.GetComponent<Renderer>();
            quadRenderer.sharedMaterial = material;
            quadRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            strip = quad.transform;

            root.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.ctrlKey.isPressed && keyboard.hKey.wasPressedThisFrame)
            {
                hidden = !hidden;
                PlayerPrefs.SetInt(HiddenKey, hidden ? 1 : 0);
                PlayerPrefs.Save();
                field.Flash(hidden ? "Status strip hidden  (Ctrl+H shows it again)" : "Status strip shown", 2f);
            }

            if (head == null)
            {
                if (Camera.main == null) return;
                head = Camera.main.transform;
            }

            int count = 0;
            foreach (AgentView view in field.Views) if (view != null) count++;
            bool show = !hidden && count > 0;
            if (root.gameObject.activeSelf != show)
            {
                root.gameObject.SetActive(show);
                placed = false; // appear in view at once rather than gliding in from where it was
            }
            if (!show) return;

            Follow();
            Refresh(count);
        }

        // Keep the strip low in view. It turns with the head a little late, so
        // it feels like part of the room rather than stuck to the eyes.
        void Follow()
        {
            Vector3 euler = head.eulerAngles;
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, euler.x) + Below, -75f, 75f);
            Quaternion target = Quaternion.Euler(pitch, euler.y, 0f);
            aim = placed ? Quaternion.Slerp(aim, target, 1f - Mathf.Exp(-FollowRate * Time.unscaledDeltaTime)) : target;
            placed = true;
            // Text faces -Z, so +Z points from the user to the strip.
            root.SetPositionAndRotation(head.position + aim * Vector3.forward * Distance, aim);
        }

        void Refresh(int count)
        {
            bool layout = count != shownCount;
            shownCount = count;
            Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            float blink = 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 6f);

            int i = 0;
            foreach (AgentView view in field.Views)
            {
                if (view == null) continue;
                while (items.Count <= i) items.Add(MakeItem());
                Item item = items[i++];
                if (!item.text.gameObject.activeSelf) item.text.gameObject.SetActive(true);

                string word;
                switch (view.State)
                {
                    case "working": item.color = Bright; word = "working"; break;
                    case "needs_approval": item.color = Amber; word = "APPROVE?"; break;
                    case "error": item.color = Red; word = "error"; break;
                    case "done": item.color = Green; word = "done"; break;
                    default: item.color = Grey; word = "idle"; break;
                }
                item.urgent = view.State == "needs_approval";

                string label = Clean(view.AgentName, 16);
                if (view.Selected) label = "[" + label + "]";
                label += " " + word;
                // Point toward an agent that needs the user and is off to one side.
                if (item.urgent || view.State == "error")
                {
                    Vector3 to = Vector3.ProjectOnPlane(view.transform.position - head.position, Vector3.up);
                    float side = Vector3.SignedAngle(forward, to, Vector3.up);
                    if (side > ArrowAngle) label += " >>";
                    else if (side < -ArrowAngle) label = "<< " + label;
                }

                if (label != item.shown)
                {
                    item.shown = label;
                    item.text.text = label;
                    item.width = item.text.GetPreferredValues(label).x;
                    layout = true;
                }
                Color color = item.color;
                if (item.urgent) color *= blink;
                color.a = 1f;
                item.text.color = color;
            }
            for (int extra = i; extra < items.Count; extra++)
                if (items[extra].text.gameObject.activeSelf) items[extra].text.gameObject.SetActive(false);

            if (layout) Layout(i);
        }

        // Lay the agents out left to right, in the order they stand in the room.
        void Layout(int count)
        {
            float total = Gap * (count - 1);
            for (int i = 0; i < count; i++) total += items[i].width;
            float x = -total / 2f;
            for (int i = 0; i < count; i++)
            {
                Item item = items[i];
                item.text.rectTransform.sizeDelta = new Vector2(item.width + 0.01f, StripHeight);
                item.text.transform.localPosition = new Vector3(x + item.width / 2f, 0f, -0.002f);
                x += item.width + Gap;
            }
            float width = total + 2f * Padding;
            strip.localScale = new Vector3(width, StripHeight, 1f);
            root.localScale = Vector3.one * Mathf.Min(1f, MaxWidth / width);
        }

        Item MakeItem()
        {
            var go = new GameObject("Agent");
            go.transform.SetParent(root, false);
            var text = go.AddComponent<TextMeshPro>();
            text.fontSize = FontSize;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.richText = false; // names are shown as-is, never parsed as markup
            text.parseCtrlCharacters = false; // a Windows path is text, not line breaks
            return new Item { text = text };
        }

        // The default font only covers basic Latin.
        static string Clean(string s, int maxLength)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) sb.Append(c >= ' ' && c <= '~' ? c : '?');
            string result = sb.ToString();
            return result.Length > maxLength ? result.Substring(0, maxLength - 3) + "..." : result;
        }

        void OnDestroy()
        {
            if (material != null) Destroy(material);
        }
    }
}
