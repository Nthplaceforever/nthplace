using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

namespace Nthplace
{
    // Shows what an agent is asking permission for, in full, on its own
    // terminal: the command it wants to run, or the file and the text it wants
    // to write. Without this the headset shows only a one-line title, and the
    // user would be approving things they cannot see.
    //
    // It is a separate component that watches the agents rather than part of
    // AgentView, so it can be changed without touching the terminal itself.
    public class ApprovalCards : MonoBehaviour
    {
        // The card covers the terminal's output area and leaves the name and
        // state line visible above it. These are how much smaller than the
        // terminal it is (see AgentView), so it follows a stretched terminal.
        const float WidthInset = 0.008f;
        const float HeightInset = 0.060f;
        const float CentreY = -0.026f;
        const float Margin = 0.012f;
        const float TitleHeight = 0.04f;
        const float FooterHeight = 0.035f;

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly Color Background = new Color(0.13f, 0.09f, 0.025f);
        static readonly Color Amber = new Color(1f, 0.71f, 0.28f);
        static readonly Color Text = new Color(0.9f, 0.88f, 0.82f);

        class Card
        {
            public GameObject root;
            public Transform background;
            public TextMeshPro title, body, footer;
            public string shown;
            public Vector2 size; // the terminal size it was last laid out for
        }

        AgentField field;
        Material material;
        readonly Dictionary<AgentView, Card> cards = new Dictionary<AgentView, Card>();
        readonly List<AgentView> gone = new List<AgentView>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<ApprovalCards>() == null)
                agentField.gameObject.AddComponent<ApprovalCards>();
        }

        void Awake()
        {
            field = GetComponent<AgentField>();
            material = new Material(field.panelMaterial);
            material.SetColor(BaseColor, Background);
        }

        void LateUpdate()
        {
            foreach (AgentView view in field.Views)
            {
                if (view == null) continue;
                Approval[] approvals = view.Approvals;
                bool pending = approvals != null && approvals.Length > 0;
                cards.TryGetValue(view, out Card card);
                if (!pending)
                {
                    if (card != null && card.root.activeSelf) card.root.SetActive(false);
                    continue;
                }
                if (card == null) cards[view] = card = Build(view.transform);
                if (card.size != view.Size) Layout(card, view.Size);
                string key = approvals[0].id + "/" + approvals.Length;
                if (card.shown != key)
                {
                    card.shown = key;
                    card.title.text = "Approve?  " + Clean(approvals[0].title, 70);
                    card.body.text = Describe(approvals[0]);
                    card.footer.text = "Ctrl+Y  allow        Ctrl+N  deny" + (approvals.Length > 1 ? "        +" + (approvals.Length - 1) + " more waiting" : "");
                }
                if (!card.root.activeSelf) card.root.SetActive(true);
            }

            // Terminals are destroyed when the scene is rebuilt; drop their cards.
            foreach (AgentView view in cards.Keys) if (view == null) gone.Add(view);
            foreach (AgentView view in gone) cards.Remove(view);
            gone.Clear();
        }

        Card Build(Transform terminal)
        {
            var card = new Card { root = new GameObject("Approval Card") };
            card.root.transform.SetParent(terminal, false);
            // In front of the terminal's own text. Everything faces -Z.
            card.root.transform.localPosition = new Vector3(0f, CentreY, -0.006f);

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Background";
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(card.root.transform, false);
            card.background = quad.transform;
            var quadRenderer = quad.GetComponent<Renderer>();
            quadRenderer.sharedMaterial = material;
            quadRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            card.title = MakeText(card.root.transform, "Title", 0.19f, TextAlignmentOptions.MidlineLeft, Amber);
            card.title.textWrappingMode = TextWrappingModes.NoWrap;
            card.title.overflowMode = TextOverflowModes.Ellipsis;
            card.footer = MakeText(card.root.transform, "Keys", 0.15f, TextAlignmentOptions.MidlineLeft, Amber);
            card.footer.textWrappingMode = TextWrappingModes.NoWrap;
            card.footer.overflowMode = TextOverflowModes.Ellipsis;
            card.body = MakeText(card.root.transform, "Details", 0.135f, TextAlignmentOptions.TopLeft, Text);
            card.body.overflowMode = TextOverflowModes.Truncate;
            return card;
        }

        // Fits the card to a terminal of the given size.
        static void Layout(Card card, Vector2 terminal)
        {
            card.size = terminal;
            float width = terminal.x - WidthInset, height = terminal.y - HeightInset;
            card.background.localScale = new Vector3(width, height, 1f);

            float inner = width - 2f * Margin;
            float top = height / 2f - Margin;
            float bottom = -height / 2f + Margin;
            Place(card.title, inner, TitleHeight, top - TitleHeight / 2f);
            Place(card.footer, inner, FooterHeight, bottom + FooterHeight / 2f);
            float bodyHeight = Mathf.Max(0.01f, height - 2f * Margin - TitleHeight - FooterHeight - 0.008f);
            Place(card.body, inner, bodyHeight, top - TitleHeight - 0.004f - bodyHeight / 2f);
        }

        static void Place(TextMeshPro text, float width, float height, float y)
        {
            text.rectTransform.sizeDelta = new Vector2(width, height);
            text.transform.localPosition = new Vector3(0f, y, -0.002f);
        }

        static TextMeshPro MakeText(Transform parent, string name, float fontSize, TextAlignmentOptions alignment, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMeshPro>();
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = color;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.richText = false; // shown exactly as the agent sent it
            text.parseCtrlCharacters = false; // a Windows path is text, not line breaks
            return text;
        }

        // Turns the request into plain lines: what will run, or what will be written where.
        public static string Describe(Approval approval)
        {
            string input = approval.input ?? "";
            var sb = new StringBuilder();
            string command = Field(input, "command");
            string path = Field(input, "file_path") ?? Field(input, "path") ?? Field(input, "notebook_path");
            if (command != null)
            {
                sb.Append("Run this command:\n").Append(command);
                string why = Field(input, "description");
                if (!string.IsNullOrEmpty(why)) sb.Append("\n\nIt says: ").Append(why);
            }
            else if (path != null)
            {
                string content = Field(input, "content");
                string before = Field(input, "old_string");
                string after = Field(input, "new_string");
                if (before != null || after != null)
                    sb.Append("Change this file:\n").Append(path).Append("\n\nReplace:\n").Append(before ?? "").Append("\n\nWith:\n").Append(after ?? "");
                else
                    sb.Append("Write this file:\n").Append(path).Append(content != null ? "\n\nContents:\n" + content : "");
            }
            else
            {
                string url = Field(input, "url");
                string query = Field(input, "query");
                if (url != null) sb.Append("Open this address:\n").Append(url);
                else if (query != null) sb.Append("Search the web for:\n").Append(query);
                else sb.Append(input.Length > 0 ? input : "No details were given for this request.");
            }
            return Clean(sb.ToString(), 1600);
        }

        // Reads one text value out of the request's JSON. Enough for flat
        // objects like {"command": "...", "description": "..."}.
        static string Field(string json, string key)
        {
            string needle = "\"" + key + "\"";
            int at = json.IndexOf(needle, System.StringComparison.Ordinal);
            if (at < 0) return null;
            int i = at + needle.Length;
            while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
            if (i >= json.Length || json[i] != ':') return null;
            i++;
            while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
            if (i >= json.Length || json[i] != '"') return null;
            i++;
            var sb = new StringBuilder();
            for (; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '"') return sb.ToString();
                if (c != '\\' || i + 1 >= json.Length) { sb.Append(c); continue; }
                char e = json[++i];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append("  "); break;
                    case 'r': break;
                    case 'u':
                        if (i + 4 < json.Length && ushort.TryParse(json.Substring(i + 1, 4), System.Globalization.NumberStyles.HexNumber, null, out ushort code)) { sb.Append((char)code); i += 4; }
                        break;
                    default: sb.Append(e); break;
                }
            }
            return sb.ToString(); // the preview was cut off mid-text; show what there is
        }

        // The default font only covers basic Latin.
        static string Clean(string s, int maxLength)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c == '\r') continue;
                if (c == '\t') { sb.Append("  "); continue; }
                sb.Append(c == '\n' || (c >= ' ' && c <= '~') ? c : '?');
            }
            string result = sb.ToString();
            return result.Length > maxLength ? result.Substring(0, maxLength - 3) + "..." : result;
        }

        void OnDestroy()
        {
            if (material != null) Destroy(material);
        }
    }
}
