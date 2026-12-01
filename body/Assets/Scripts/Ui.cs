using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Nthplace
{
    // A small kit for things the user can point at: buttons, labels and flat
    // panels, drawn the same way everywhere.
    //
    // Pointing is done with a finger, or with the head when no finger points
    // (Pointer): the button aimed at is "hot" and lights up, with a dot showing
    // exactly where the aim is. A pinch (or a controller trigger, Ctrl+Space, or
    // Enter with nothing typed) presses it. AgentSelector owns those inputs and
    // calls TryClick first, so a button always wins over the agent behind it.
    //
    // Owners that also take the keyboard mark one button as Focused; a focused
    // button looks the same as a hot one.
    public class UiButton : MonoBehaviour
    {
        public Action OnClick;
        public float Width, Height;
        public bool Focused;
        public bool Interactable = true;
        public Color Fill = Ui.ButtonFill;
        public Color TextColor = Ui.Text;

        TextMeshPro label, sub;
        Material fill;
        Transform shape;
        float pressedAt = -10f;
        float glow;      // 0 = at rest, 1 = aimed at; eased so the highlight glides instead of snapping
        bool built;

        public bool Hot => Ui.Hot == this;
        public string Label => label != null ? label.text : "";

        public void Build(float width, float height, string text, string subText, float fontSize)
        {
            Width = width;
            Height = height;
            // Small buttons are pills; large ones are tiles with rounded corners.
            fill = Ui.Rounded(transform, Vector3.zero, width, height, Fill, height <= 0.05f ? 1f : 0.02f, 0.0012f, Ui.BorderSoft, 2995, out shape);
            built = true;
            bool two = !string.IsNullOrEmpty(subText);
            label = Ui.Label(transform, new Vector3(0f, two ? height * 0.17f : 0f, -0.0015f), width - 0.012f, height, text, fontSize, TextColor, TextAlignmentOptions.Center);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            if (two)
            {
                sub = Ui.Label(transform, new Vector3(0f, -height * 0.24f, -0.0015f), width - 0.012f, height, subText, fontSize * 0.62f, Ui.Dim, TextAlignmentOptions.Center);
                sub.textWrappingMode = TextWrappingModes.NoWrap;
                sub.overflowMode = TextOverflowModes.Ellipsis;
            }
        }

        public void Set(string text, string subText = null)
        {
            if (label != null && label.text != text) label.text = Ui.Clean(text);
            if (sub != null && subText != null && sub.text != subText) sub.text = Ui.Clean(subText);
        }

        // Lets the second line run over several lines, for a large tile.
        public void WrapSub()
        {
            if (sub == null) return;
            sub.textWrappingMode = TextWrappingModes.Normal;
            sub.overflowMode = TextOverflowModes.Truncate;
            sub.alignment = TextAlignmentOptions.Top;
            sub.rectTransform.sizeDelta = new Vector2(Width - 0.03f, Height * 0.5f);
            sub.transform.localPosition = new Vector3(0f, -Height * 0.24f, -0.0015f);
            if (label != null) label.transform.localPosition = new Vector3(0f, Height * 0.24f, -0.0015f);
        }

        // A larger or brighter second line, for a row that is read rather than glanced at.
        public void SubStyle(float fontSize, Color color)
        {
            if (sub == null) return;
            sub.fontSize = fontSize * Ui.FontScale;
            sub.color = color;
        }

        public void Align(TextAlignmentOptions alignment)
        {
            if (label != null) label.alignment = alignment;
            if (sub != null) sub.alignment = alignment;
        }

        public void Click()
        {
            if (!Interactable) return;
            pressedAt = Time.unscaledTime;
            OnClick?.Invoke();
        }

        void OnEnable() { Ui.Buttons.Add(this); }
        void OnDisable() { Ui.Buttons.Remove(this); if (Ui.Hot == this) Ui.Hot = null; }

        void LateUpdate()
        {
            if (!built || fill == null) return;
            bool lit = Interactable && (Hot || Focused);
            glow = Mathf.MoveTowards(glow, lit ? 1f : 0f, Time.unscaledDeltaTime * 9f);
            float ease = glow * glow * (3f - 2f * glow);
            float press = Mathf.Clamp01(1f - (Time.unscaledTime - pressedAt) / 0.3f);

            // Aimed at: the whole button brightens, its edge lights, and it comes forward a little.
            Color rest = Interactable ? Fill : Color.Lerp(Fill, Ui.PanelBottom, 0.6f);
            Color top = Color.Lerp(rest, Color.white, 0.07f + 0.13f * ease + 0.3f * press);
            Color bottom = Color.Lerp(rest, Color.black, 0.12f - 0.08f * ease);
            fill.SetColor(Ui.BaseColor, top);
            fill.SetColor(Ui.BottomColor, bottom);
            fill.SetColor(Ui.BorderColor, Color.Lerp(Ui.BorderSoft, Ui.BorderLit, ease));
            if (shape != null) shape.localScale = new Vector3(Width, Height, 1f) * (1f + 0.035f * ease - 0.03f * press);
            if (label != null) label.color = Interactable ? TextColor : Ui.Dim;
        }

        void OnDestroy()
        {
            if (fill != null) Destroy(fill);
        }
    }

    // A flat area that stops the pointer: a button behind it cannot be pressed.
    public class UiBlocker : MonoBehaviour
    {
        public float Width, Height;
        void OnEnable() { Ui.Blockers.Add(this); }
        void OnDisable() { Ui.Blockers.Remove(this); }
    }

    public class Ui : MonoBehaviour
    {
        public static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        public static readonly int BottomColor = Shader.PropertyToID("_BottomColor");
        public static readonly int BorderColor = Shader.PropertyToID("_BorderColor");
        static readonly int SizeId = Shader.PropertyToID("_Size");
        static readonly int RadiusId = Shader.PropertyToID("_Radius");
        static readonly int BorderId = Shader.PropertyToID("_Border");
        static readonly int FlatId = Shader.PropertyToID("_Flat");

        // The look: neutral dark greys with soft edges, white text, and colour
        // kept for meaning (go, stop, needs you). Panels are a shade lighter at
        // the top than the bottom, which reads as a surface rather than a hole.
        public static readonly Color Accent = new Color(0.9f, 0.94f, 1f);
        public static readonly Color Text = new Color(0.95f, 0.96f, 0.98f);
        public static readonly Color Dim = new Color(0.62f, 0.65f, 0.71f);
        public static readonly Color Frame = new Color(0.3f, 0.32f, 0.37f);
        public static readonly Color PanelFill = new Color(0.115f, 0.123f, 0.14f, 0.97f);
        public static readonly Color PanelBottom = new Color(0.075f, 0.08f, 0.093f, 0.97f);
        public static readonly Color Inset = new Color(0.05f, 0.054f, 0.064f, 1f);        // a well to type in
        public static readonly Color ButtonFill = new Color(0.2f, 0.212f, 0.24f);
        public static readonly Color Selected = new Color(0.27f, 0.34f, 0.5f);          // the chosen one of a set
        public static readonly Color TerminalFill = new Color(0.062f, 0.067f, 0.08f, 0.97f);
        public static readonly Color TerminalBottom = new Color(0.04f, 0.043f, 0.052f, 0.97f);
        public static readonly Color Good = new Color(0.1f, 0.44f, 0.29f);
        public static readonly Color Bad = new Color(0.62f, 0.17f, 0.19f);
        public static readonly Color Warm = new Color(0.7f, 0.44f, 0.08f);
        public static readonly Color BorderSoft = new Color(1f, 1f, 1f, 0.1f);
        public static readonly Color BorderLit = new Color(1f, 1f, 1f, 0.75f);

        public const float FontScale = 1.4f;

        public static readonly List<UiButton> Buttons = new List<UiButton>();
        public static readonly List<UiBlocker> Blockers = new List<UiBlocker>();
        public static UiButton Hot;

        static Ui instance;
        static Material panelMaterial;
        static Shader shader;       // Resources/NthplaceUi: rounded, bordered, graded
        static bool shaderLooked;
        Transform head;
        Transform dot;
        AudioSource audioSource;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField == null || instance != null) return;
            panelMaterial = agentField.panelMaterial;
            var go = new GameObject("Ui");
            instance = go.AddComponent<Ui>();
        }

        // Called by anything that builds interface before Boot has run.
        public static void Ready(AgentField field)
        {
            if (panelMaterial == null && field != null) panelMaterial = field.panelMaterial;
        }

        void Awake()
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.spatialBlend = 0f;
            audioSource.playOnAwake = false;
            var dotObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dotObject.name = "Pointer";
            Destroy(dotObject.GetComponent<Collider>());
            dotObject.transform.SetParent(transform, false);
            dotObject.transform.localScale = Vector3.one * 0.007f;
            var dotRenderer = dotObject.GetComponent<Renderer>();
            dotRenderer.sharedMaterial = new Material(panelMaterial);
            dotRenderer.sharedMaterial.SetColor(BaseColor, Color.white);
            dotRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            dot = dotObject.transform;
            dotObject.SetActive(false);
        }

        // --- building blocks ---------------------------------------------------

        // A material for a surface drawn by someone else's quad (an agent's
        // terminal). `flat` gives one colour with no gradient, for a piece
        // whose colour is changed later through _BaseColor alone.
        public static Material Surface(Color top, Color bottom, float radius, float border, Color borderColor, int queue, bool flat)
        {
            if (!shaderLooked)
            {
                shaderLooked = true;
                shader = Resources.Load<Shader>("NthplaceUi");
            }
            if (shader == null) { var plain = new Material(panelMaterial); plain.SetColor(BaseColor, top); return plain; }
            var material = new Material(shader);
            material.SetColor(BaseColor, top);
            material.SetColor(BottomColor, bottom);
            material.SetColor(BorderColor, borderColor);
            material.SetFloat(RadiusId, radius);
            material.SetFloat(BorderId, border);
            material.SetFloat(FlatId, flat ? 1f : 0f);
            material.renderQueue = queue;
            return material;
        }

        // One rounded, bordered piece of interface. `queue` orders pieces that
        // sit on each other: 2990 for a panel, 2995 for what lies on it; text
        // (3000) is always drawn last.
        public static Material Rounded(Transform parent, Vector3 position, float width, float height, Color color, float radius, float border, Color borderColor, int queue, out Transform shape, string shapeName = "Shape")
        {
            if (!shaderLooked)
            {
                shaderLooked = true;
                shader = Resources.Load<Shader>("NthplaceUi");
                if (shader == null) Debug.LogWarning("[Nthplace] The interface shader is missing; drawing plain rectangles.");
            }
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = shapeName;
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(parent, false);
            quad.transform.localPosition = position;
            quad.transform.localScale = new Vector3(width, height, 1f);
            shape = quad.transform;
            Material material;
            if (shader != null)
            {
                material = new Material(shader);
                material.SetVector(SizeId, new Vector4(width, height, 0f, 0f));
                material.SetFloat(RadiusId, radius);
                material.SetFloat(BorderId, border);
                material.SetColor(BottomColor, Color.Lerp(color, Color.black, 0.12f));
                material.SetColor(BorderColor, borderColor);
                material.renderQueue = queue;
            }
            else material = new Material(panelMaterial);
            material.SetColor(BaseColor, color);
            var quadRenderer = quad.GetComponent<Renderer>();
            quadRenderer.sharedMaterial = material;
            quadRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            quadRenderer.receiveShadows = false;
            return material;
        }

        // A plain filled area with slightly rounded corners and no border.
        public static Material Quad(Transform parent, Vector3 position, float width, float height, Color color, string quadName = "Quad")
        {
            if (shader != null || !shaderLooked)
                return Rounded(parent, position, width, height, color, Mathf.Min(0.008f, 0.2f * Mathf.Min(width, height)), 0f, BorderSoft, 2993, out _, quadName);
            return FlatQuad(parent, position, width, height, color, quadName);
        }

        static Material FlatQuad(Transform parent, Vector3 position, float width, float height, Color color, string quadName)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = quadName;
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(parent, false);
            quad.transform.localPosition = position;
            quad.transform.localScale = new Vector3(width, height, 1f);
            var material = new Material(panelMaterial);
            material.SetColor(BaseColor, color);
            var quadRenderer = quad.GetComponent<Renderer>();
            quadRenderer.sharedMaterial = material;
            quadRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            quadRenderer.receiveShadows = false;
            return material;
        }

        public static TextMeshPro Label(Transform parent, Vector3 position, float width, float height, string text, float fontSize, Color color, TextAlignmentOptions alignment)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var label = go.AddComponent<TextMeshPro>();
            label.rectTransform.sizeDelta = new Vector2(width, height);
            label.fontSize = fontSize * FontScale;
            label.alignment = alignment;
            label.color = color;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Truncate;
            label.richText = false;
            label.parseCtrlCharacters = false; // "C:\new" is a path, not a line break
            label.text = Clean(text);
            return label;
        }

        public static UiButton Button(Transform parent, Vector3 position, float width, float height, string text, Action onClick, float fontSize = 0.13f, string subText = null, Color? fill = null)
        {
            var go = new GameObject("Button " + text);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var button = go.AddComponent<UiButton>();
            if (fill.HasValue) button.Fill = fill.Value;
            button.Build(width, height, text, subText, fontSize);
            button.OnClick = onClick;
            return button;
        }

        // A background with a thin frame that also stops the pointer.
        public static void Panel(Transform parent, float width, float height, Color frameColor)
        {
            // One surface: rounded corners, a hair of light along the edge, a
            // shade lighter at the top. (`frameColor` is kept for older callers.)
            Material surface = Rounded(parent, Vector3.zero, width, height, PanelFill, 0.03f, 0.0014f, new Color(1f, 1f, 1f, 0.14f), 2990, out _, "Background");
            surface.SetColor(BottomColor, PanelBottom);
            var blocker = parent.gameObject.AddComponent<UiBlocker>();
            blocker.Width = width;
            blocker.Height = height;
        }

        // The default font only covers basic Latin.
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c == '\r') continue;
                if (c == '\t') { sb.Append("  "); continue; }
                sb.Append(c == '\n' || (c >= ' ' && c <= '~') ? c : '?');
            }
            return sb.ToString();
        }

        public static void Sound(AudioClip clip, float volume = 0.5f)
        {
            if (instance != null && clip != null) instance.audioSource.PlayOneShot(clip, volume);
        }

        // --- pointing ------------------------------------------------------------

        // Presses the hot button, if there is one. True when something was pressed.
        public static bool TryClick()
        {
            if (Hot == null || !Hot.Interactable) return false;
            Sound(Sounds.Select, 0.45f);
            Hot.Click();
            return true;
        }

        // Where the ray meets a flat rectangle, in the rectangle's own units
        // from its centre. False if it misses the plane.
        static bool Meet(Transform rect, Vector3 origin, Vector3 direction, out Vector2 local, out float distance)
        {
            local = Vector2.zero;
            distance = 0f;
            Vector3 normal = rect.forward;
            float facing = Vector3.Dot(direction, normal);
            if (Mathf.Abs(facing) < 0.0001f) return false;
            distance = Vector3.Dot(rect.position - origin, normal) / facing;
            if (distance <= 0.05f) return false;
            Vector3 point = rect.InverseTransformPoint(origin + direction * distance);
            local = new Vector2(point.x, point.y);
            return true;
        }

        void LateUpdate()
        {
            if (head == null)
            {
                if (Camera.main == null) return;
                head = Camera.main.transform;
            }
            Vector3 origin = Pointer.Origin, direction = Pointer.Direction;

            UiButton best = null;
            float bestDistance = float.MaxValue, bestOffset = float.MaxValue;
            foreach (UiButton button in Buttons)
            {
                if (button == null || !button.Interactable) continue;
                if (!Meet(button.transform, origin, direction, out Vector2 local, out float distance)) continue;
                // The button already hot is a little larger, so the highlight does not flicker.
                float slack = button == Hot ? 0.3f : 0.04f;
                float halfWidth = button.Width * 0.5f + button.Height * slack, halfHeight = button.Height * (0.5f + slack);
                if (Mathf.Abs(local.x) > halfWidth || Mathf.Abs(local.y) > halfHeight) continue;
                float offset = Mathf.Max(Mathf.Abs(local.x) / halfWidth, Mathf.Abs(local.y) / halfHeight);
                bool nearer = distance < bestDistance - 0.02f;
                bool same = Mathf.Abs(distance - bestDistance) <= 0.02f;
                if (best == null || nearer || (same && offset < bestOffset)) { best = button; bestDistance = distance; bestOffset = offset; }
            }
            if (best != null)
            {
                foreach (UiBlocker blocker in Blockers)
                {
                    if (blocker == null || best.transform.IsChildOf(blocker.transform)) continue;
                    if (!Meet(blocker.transform, origin, direction, out Vector2 local, out float distance)) continue;
                    if (distance < bestDistance - 0.01f && Mathf.Abs(local.x) <= blocker.Width * 0.5f && Mathf.Abs(local.y) <= blocker.Height * 0.5f) { best = null; break; }
                }
            }

            if (best != Hot)
            {
                Hot = best;
                if (Hot != null) Sound(Sounds.Hover, 0.2f);
            }
            // With a finger aiming, the dot also marks the highlighted agent.
            float reach = Hot != null ? bestDistance : Pointer.AgentReach;
            if (dot.gameObject.activeSelf != (reach > 0f)) dot.gameObject.SetActive(reach > 0f);
            if (reach > 0f) dot.position = origin + direction * (reach - 0.004f);
        }
    }
}
