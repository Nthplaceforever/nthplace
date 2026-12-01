using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using Entry = Nthplace.ReadingView.Entry;

namespace Nthplace
{
    // One agent in the scene: its 4D shape, and a terminal panel under it
    // showing its name, state, pending approvals, the tail of its output (as
    // ReadingView words it, or every step) and, when selected, the prompt being
    // typed.
    public class AgentView : MonoBehaviour
    {
        // The terminal's size before the user stretches it, and how far it can go.
        public const float DefaultWidth = 0.50f, DefaultHeight = 0.36f;
        public const float MinWidth = 0.30f, MaxWidth = 1.20f, MinHeight = 0.22f, MaxHeight = 1.20f;
        const float Margin = 0.015f;
        const float HeaderHeight = 0.035f;
        const float ApprovalHeight = 0.035f;
        const float PromptHeight = 0.035f; // one line; each further line adds its own height
        const int MaxPromptLines = 5;
        const float NoteHeight = 0.022f; // the scroll note, when it needs its own line
        const float MinBodyHeight = 0.02f; // one line of output always stays
        // Starts the prompt line. The space does not break, so a long first word
        // starts beside the ">" instead of leaving it alone on its line.
        const string PromptStart = "> ";
        const float FrameThickness = 0.006f;
        const float SelectedScale = 1.25f;
        const int HistoryChars = 12000; // how much output is kept for scrolling back

        // Width of an unstretched terminal with its border, at scale 1.
        public const float OuterWidth = DefaultWidth + 2f * FrameThickness;
        // Width and height of the panel, at scale 1. Wide by default; SetSize
        // stretches it, for example into a tall column that shows more lines.
        public Vector2 Size { get; private set; } = new Vector2(DefaultWidth, DefaultHeight);
        // How far the top of the shape sits above the centre of the panel, at scale 1.
        public float TopExtent { get; private set; }

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly Color Grey = new Color(0.45f, 0.45f, 0.47f);
        static readonly Color Bright = new Color(0.85f, 0.87f, 0.92f);
        static readonly Color Amber = new Color(1f, 0.71f, 0.28f);
        static readonly Color Red = new Color(1f, 0.42f, 0.42f);
        static readonly Color Green = new Color(0.37f, 0.83f, 0.55f);
        static readonly Color FrameIdle = new Color(0.2f, 0.212f, 0.25f);
        static readonly Color FrameHover = new Color(0.4f, 0.43f, 0.5f);
        static readonly Color FrameSelected = new Color(0.9f, 0.94f, 1f);

        readonly Dictionary<int, Entry> byId = new Dictionary<int, Entry>();
        readonly List<Entry> entries = new List<Entry>();

        public string AgentName { get; private set; }
        public string Cwd { get; private set; }
        public string State { get; private set; } = "";
        public Approval[] Approvals { get; private set; }
        public bool Busy => State == "working" || State == "needs_approval";
        public bool Selected => selected;
        public bool Hovered => hovered;
        // The raw terminal with every step, rather than Reading view.
        public bool ShowsSteps { get; private set; }
        // Where the shape sits, in this agent's own space.
        public Vector3 ShapePosition => shape.transform.localPosition;
        // 0 = the shape as usual, 1 = folded away while its menu is open.
        public float Fold { get; set; }

        Tesseract shape;
        Transform frameQuad, panelQuad;
        Material frameMaterial, surfaceMaterial;
        AudioSource audioSource;
        TextMeshPro nameText, stateText, bodyText, approvalText, promptText, scrollText;
        int scrollOffset, lastLineCount; // lines scrolled up from the newest output
        string detail;
        string typedPrompt; // what SetPrompt last showed; null while the line shows something else
        string hint = ""; // what the prompt line shows while nothing is typed into it
        float promptHeight = PromptHeight, noteLift; // noteLift: room above the prompt for the scroll note
        readonly ReadingView.Paint paint = new ReadingView.Paint(); // Reading view's colours
        bool bodyDirty, hovered, selected;
        float nextBodyUpdate, shapeScale = 1f;
        int nextLocalId = -1;

        public void Build(string agentName, string cwd, Material lineMaterial, Material panelMaterial)
        {
            AgentName = agentName;
            Cwd = cwd;
            name = "Agent " + agentName;

            var shapeObject = new GameObject("Shape");
            shapeObject.transform.SetParent(transform, false);
            shape = shapeObject.AddComponent<Tesseract>();
            shape.Build(lineMaterial);

            // A slightly larger quad behind the panel shows as a border. Its
            // colour marks hover and selection.
            // Rounded like the menus: a frame whose colour shows hover and
            // selection, and a dark surface inside it, a shade lighter at the top.
            Ui.Ready(FindFirstObjectByType<AgentField>());
            frameMaterial = Ui.Surface(FrameIdle, FrameIdle, 0.026f, 0f, Color.clear, 2985, true);
            surfaceMaterial = Ui.Surface(Ui.TerminalFill, Ui.TerminalBottom, 0.02f, 0f, Color.clear, 2987, false);
            frameQuad = MakeQuad("Frame", 0.001f, frameMaterial);
            panelQuad = MakeQuad("Panel", 0f, surfaceMaterial);

            nameText = MakeText("Name", 0.26f, TextAlignmentOptions.MidlineLeft);
            nameText.text = Clean(agentName);
            nameText.color = Bright;
            stateText = MakeText("State", 0.2f, TextAlignmentOptions.MidlineRight);

            promptText = MakeText("Prompt", 0.16f, TextAlignmentOptions.MidlineLeft);
            promptText.color = FrameSelected;
            promptText.textWrappingMode = TextWrappingModes.Normal;
            promptText.overflowMode = TextOverflowModes.Truncate; // never past the terminal's edge
            scrollText = MakeText("Scroll", 0.13f, TextAlignmentOptions.MidlineRight);
            scrollText.color = Grey;
            scrollText.textWrappingMode = TextWrappingModes.NoWrap;
            scrollText.overflowMode = TextOverflowModes.Truncate;

            approvalText = MakeText("Approval", 0.16f, TextAlignmentOptions.MidlineLeft);
            approvalText.color = Amber;
            approvalText.overflowMode = TextOverflowModes.Ellipsis;
            approvalText.textWrappingMode = TextWrappingModes.NoWrap;

            bodyText = MakeText("Output", 0.14f, TextAlignmentOptions.BottomLeft);
            bodyText.color = new Color(0.78f, 0.8f, 0.85f);
            bodyText.overflowMode = TextOverflowModes.Overflow;
            bodyText.OnPreRenderText += paint.Apply;
            ShowsSteps = ReadingView.ShowsSteps(agentName);
            Layout();

            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 1f; // sounds come from where the agent is
            audioSource.minDistance = 1f;
            audioSource.maxDistance = 10f;

            ApplyFrame();
            SetState("working", "starting", null, false);
        }

        // Stretch the terminal to a new width and height (metres at scale 1).
        // The text keeps its size, so a taller terminal shows more lines and a
        // wider one longer lines.
        public void SetSize(Vector2 size)
        {
            size = new Vector2(Mathf.Clamp(size.x, MinWidth, MaxWidth), Mathf.Clamp(size.y, MinHeight, MaxHeight));
            if (size == Size) return;
            Size = size;
            Layout();
            SetState(State, detail, Approvals, false); // the state line is cut to fit the width
            FitPrompt();
            bodyDirty = true;
            nextBodyUpdate = 0f;
        }

        // Puts every part where the current size wants it.
        void Layout()
        {
            float width = Size.x, height = Size.y;

            // High enough that the shape clears the top of the frame even at
            // its widest turn while swollen from being selected.
            float clearance = shape.Reach * SelectedScale + 0.01f;
            shape.transform.localPosition = new Vector3(0f, height / 2f + FrameThickness + clearance, 0f);
            TopExtent = shape.transform.localPosition.y + shape.Reach * SelectedScale;

            frameQuad.localScale = new Vector3(width + 2f * FrameThickness, height + 2f * FrameThickness, 1f);
            panelQuad.localScale = new Vector3(width, height, 1f);

            float inner = width - 2f * Margin;
            float top = height / 2f - Margin;
            Place(nameText, inner, HeaderHeight, top - HeaderHeight / 2f);
            Place(stateText, inner, HeaderHeight, top - HeaderHeight / 2f);
            LayoutFooter();
        }

        // The parts whose place depends on how tall the prompt is: from the
        // bottom up the prompt, the scroll note if it has its own line, the
        // approval line, and the output in what is left under the header.
        void LayoutFooter()
        {
            float inner = Size.x - 2f * Margin;
            float top = Size.y / 2f - Margin;
            float bottom = -Size.y / 2f + Margin;
            Place(promptText, inner, promptHeight, bottom + promptHeight / 2f);
            // Sharing the prompt's line, or on its own line above it.
            float noteHeight = noteLift > 0f ? noteLift : PromptHeight;
            float noteBottom = noteLift > 0f ? bottom + promptHeight : bottom;
            Place(scrollText, inner, noteHeight, noteBottom + noteHeight / 2f);
            float footer = promptHeight + noteLift;
            Place(approvalText, inner, ApprovalHeight, bottom + footer + ApprovalHeight / 2f);
            float bodyHeight = Size.y - 2f * Margin - HeaderHeight - ApprovalHeight - footer;
            Place(bodyText, inner, bodyHeight, top - HeaderHeight - bodyHeight / 2f);
        }

        static void Place(TextMeshPro text, float width, float height, float y)
        {
            text.rectTransform.sizeDelta = new Vector2(width, height);
            // Just in front of the panel. The panel and the text both face -Z.
            text.transform.localPosition = new Vector3(0f, y, -0.002f);
        }

        // Roughly how many characters fit across the panel, compared with the
        // count that fits an unstretched one.
        int Fit(int charsAtDefaultWidth)
        {
            return Mathf.Max(8, Mathf.RoundToInt(charsAtDefaultWidth * (Size.x - 2f * Margin) / (DefaultWidth - 2f * Margin)));
        }

        Transform MakeQuad(string objectName, float z, Material material)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = objectName;
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(transform, false);
            quad.transform.localPosition = new Vector3(0f, 0f, z);
            var quadRenderer = quad.GetComponent<Renderer>();
            quadRenderer.sharedMaterial = material;
            quadRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return quad.transform;
        }

        TextMeshPro MakeText(string objectName, float fontSize, TextAlignmentOptions alignment)
        {
            var go = new GameObject(objectName);
            go.transform.SetParent(transform, false);
            var text = go.AddComponent<TextMeshPro>();
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.richText = false; // agent output is shown as-is, never parsed as markup
            text.parseCtrlCharacters = false; // a Windows path is text, not line breaks
            return text;
        }

        // announce: play a sound when the state actually changes. Off while
        // filling the scene from a snapshot.
        public void SetState(string state, string detail, Approval[] approvals, bool announce = true)
        {
            bool changed = state != State;
            if (changed) bodyDirty = true; // Reading view's "now" line comes and goes
            State = state;
            Approvals = approvals;
            this.detail = detail;

            Color color;
            string label;
            AudioClip cue = null;
            switch (state)
            {
                case "working": color = Bright; label = "working"; shape.speed = 1.3f; shape.pulse = 0f; break;
                case "needs_approval": color = Amber; label = "NEEDS APPROVAL"; shape.speed = 0.6f; shape.pulse = 1.2f; cue = Sounds.NeedsApproval; break;
                case "error": color = Red; label = "error"; shape.speed = 0.05f; shape.pulse = 0f; cue = Sounds.Error; break;
                case "done": color = Green; label = "done"; shape.speed = 0.25f; shape.pulse = 0f; cue = Sounds.Done; break;
                default: color = Grey; label = "idle"; shape.speed = 0.25f; shape.pulse = 0f; break;
            }
            shape.color = color;
            stateText.color = color;
            // On a narrow terminal the detail would run into the name, so it is dropped.
            bool roomForDetail = !string.IsNullOrEmpty(detail) && Size.x >= DefaultWidth - 0.01f;
            stateText.text = roomForDetail ? label + " - " + Clean(detail, Fit(40)) : label;

            int pending = approvals != null ? approvals.Length : 0;
            if (pending == 0) approvalText.text = "";
            else
            {
                string keys = selected ? "  [Ctrl+Y yes / Ctrl+N no]" : "";
                approvalText.text = "Approve? " + Clean(approvals[0].title, Fit(60)) + (pending > 1 ? "  (+" + (pending - 1) + " more)" : "") + keys;
            }

            if (announce && changed && cue != null) Play(cue, 0.8f);
        }

        public void SetHover(bool value)
        {
            if (hovered == value) return;
            hovered = value;
            ApplyFrame();
            if (!selected) ShowHint(value);
        }

        // Scroll the output. Positive goes back in time; a huge negative value
        // jumps to the newest output.
        public void Scroll(int lines)
        {
            scrollOffset = Mathf.Max(0, scrollOffset + lines);
            bodyDirty = true;
            nextBodyUpdate = 0f;
        }

        // Switch between Reading view and the raw terminal, at the newest output.
        public string ToggleSteps()
        {
            ShowsSteps = !ShowsSteps;
            ReadingView.Remember(AgentName, ShowsSteps);
            scrollOffset = 0;
            lastLineCount = 0;
            bodyDirty = true;
            nextBodyUpdate = 0f;
            return AgentName + (ShowsSteps ? ": showing every step" : ": showing just the words");
        }

        public void SetSelected(bool value)
        {
            if (selected == value) return;
            selected = value;
            ApplyFrame();
            SetState(State, detail, Approvals, false); // refresh the approval hint
            if (!value) ShowHint(hovered);
        }

        public void SetPrompt(string typed)
        {
            typedPrompt = typed;
            FitPrompt();
        }

        void ShowHint(bool lookedAt)
        {
            typedPrompt = null;
            hint = lookedAt ? "Enter or pinch to select" : "";
            FitPrompt();
        }

        // Shows the typed prompt (or the hint), wrapped onto as many lines as it
        // needs, and gives it that much room.
        void FitPrompt()
        {
            string line = typedPrompt != null ? PromptStart + Clean(typedPrompt).Replace('\n', ' ') + "_" : hint;
            float width = promptText.rectTransform.rect.width;

            // The scroll note shares the line only while everything fits beside
            // it. Otherwise it goes above, and the prompt has the full width.
            float lift = 0f;
            if (scrollText.text.Length > 0)
            {
                float beside = width - scrollText.GetPreferredValues(scrollText.text).x - Margin;
                if (promptText.GetPreferredValues(line).x > beside) lift = NoteHeight;
            }

            float oneLine = promptText.GetPreferredValues("Ay", width, 100f).y;
            float step = promptText.GetPreferredValues("Ay\nAy", width, 100f).y - oneLine;
            int LinesIn(string s) => step > 0f ? 1 + Mathf.Max(0, Mathf.RoundToInt((promptText.GetPreferredValues(s, width, 100f).y - oneLine) / step)) : 1;

            // A short terminal allows fewer lines, so that nothing leaves the box.
            float spare = Size.y - 2f * Margin - HeaderHeight - ApprovalHeight - MinBodyHeight - lift - PromptHeight;
            int most = step > 0f ? Mathf.Clamp(1 + Mathf.FloorToInt(spare / step), 1, MaxPromptLines) : 1;

            int lines = LinesIn(line);
            if (lines > most)
            {
                if (typedPrompt != null) line = DropTopLines(line, most, LinesIn);
                lines = Mathf.Min(LinesIn(line), most);
            }

            float height = PromptHeight + (lines - 1) * step;
            if (!Mathf.Approximately(height, promptHeight) || lift != noteLift)
            {
                promptHeight = height;
                noteLift = lift;
                LayoutFooter();
                bodyDirty = true; // the output has more or less room now
                nextBodyUpdate = 0f;
            }
            promptText.text = line;
            promptText.ForceMeshUpdate(true, true); // measuring reuses the text's buffers
        }

        // Cuts whole lines off the top of a prompt that is past the cap, leaving
        // "..." in their place, so the newest text and the caret stay in view.
        string DropTopLines(string line, int most, System.Func<string, int> linesIn)
        {
            // Lay it all out once to learn where the lines start. Truncating
            // would stop at the bottom of the box, so it is off for this.
            promptText.overflowMode = TextOverflowModes.Overflow;
            promptText.text = line;
            promptText.ForceMeshUpdate(true, true);
            TMP_TextInfo info = promptText.textInfo;
            var starts = new List<int>();
            for (int i = 1; i < info.lineCount; i++)
                starts.Add(info.characterInfo[info.lineInfo[i].firstCharacterIndex].index);
            promptText.overflowMode = TextOverflowModes.Truncate;

            // The "..." takes room too, which can cost one more line.
            for (int i = Mathf.Max(0, starts.Count - most); i < starts.Count; i++)
            {
                if (starts[i] <= 0 || starts[i] >= line.Length) continue;
                string tail = PromptStart + "..." + line.Substring(starts[i]);
                if (linesIn(tail) <= most) return tail;
            }
            return PromptStart + "..._";
        }

        // The note at the right, on the prompt line or just above it. The prompt
        // is re-fitted around it when it changes.
        void SetScrollNote(string note)
        {
            if (scrollText.text == note) return;
            scrollText.text = note;
            scrollText.ForceMeshUpdate(true, true);
            FitPrompt();
        }

        public void Play(AudioClip clip, float volume = 0.6f)
        {
            if (clip != null && audioSource != null) audioSource.PlayOneShot(clip, volume);
        }

        // A note from the app itself (for example an error from the brain).
        public void AddNote(string text)
        {
            ApplyOutput(nextLocalId--, "system", text, null, null);
        }

        void ApplyFrame()
        {
            frameMaterial.SetColor(BaseColor, selected ? FrameSelected : hovered ? FrameHover : FrameIdle);
        }

        public void ApplyOutput(int entryId, string kind, string text, string title, string status)
        {
            if (!byId.TryGetValue(entryId, out Entry entry))
            {
                entry = new Entry { kind = kind };
                byId[entryId] = entry;
                entries.Add(entry);
                if (entries.Count > 200) entries.RemoveAt(0);
            }
            if (!string.IsNullOrEmpty(text)) entry.text.Append(text);
            if (!string.IsNullOrEmpty(title)) entry.title = title;
            if (!string.IsNullOrEmpty(status)) entry.status = status;
            bodyDirty = true;
        }

        void Update()
        {
            // The shape swells a little when looked at or selected.
            float target = selected ? SelectedScale : hovered ? 1.12f : 1f;
            shapeScale = Mathf.Lerp(shapeScale, target, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
            shape.transform.localScale = Vector3.one * (shapeScale * (1f - 0.85f * Fold));
        }

        void LateUpdate()
        {
            // Re-laying out text is costly, so do it at most ten times a second.
            if (!bodyDirty || Time.unscaledTime < nextBodyUpdate) return;
            bodyDirty = false;
            nextBodyUpdate = Time.unscaledTime + 0.1f;
            ShowWindow(ComposeHistory());
        }

        string ComposeHistory()
        {
            if (!ShowsSteps) return paint.Join(ReadingView.Fold(entries, Busy), line => Clean(line), HistoryChars);
            paint.Clear();
            var parts = new List<string>();
            int length = 0;
            for (int i = entries.Count - 1; i >= 0 && length < HistoryChars; i--)
            {
                Entry e = entries[i];
                string line;
                switch (e.kind)
                {
                    case "user": line = "> " + e.text; break;
                    case "tool": line = "[" + (e.status.Length > 0 ? e.status : "...") + "] " + e.title; break;
                    case "thought": line = "~ " + e.text; break;
                    case "system": line = "! " + e.text; break;
                    default: line = e.text.ToString(); break;
                }
                parts.Add(line);
                length += line.Length + 1;
            }
            parts.Reverse();
            string all = Clean(string.Join("\n", parts), 0);
            return all.Length > HistoryChars ? all.Substring(all.Length - HistoryChars) : all;
        }

        // Lay out the whole history once to learn where its lines break, then
        // show just the window of lines that fits, counted up from the newest.
        void ShowWindow(string full)
        {
            paint.From = 0;
            if (full.Length == 0) { bodyText.text = ""; scrollOffset = 0; lastLineCount = 0; SetScrollNote(""); return; }
            bodyText.text = full;
            bodyText.ForceMeshUpdate(true, true); // a hidden terminal is measured too
            TMP_TextInfo info = bodyText.textInfo;
            int lineCount = info.lineCount;
            float lineHeight = lineCount > 0 ? info.lineInfo[0].lineHeight : 0f;
            if (lineCount == 0 || lineHeight <= 0f) { ShowSafeTail(full); return; }
            int fits = Mathf.Max(1, Mathf.FloorToInt(bodyText.rectTransform.rect.height / lineHeight));

            // While scrolled up, hold the view still as new output arrives below.
            // Reading view's newest lines also go away again (the "Now:" line),
            // so there it follows both ways.
            if (scrollOffset > 0 && lastLineCount > 0 && (lineCount > lastLineCount || !ShowsSteps)) scrollOffset += lineCount - lastLineCount;
            lastLineCount = lineCount;
            scrollOffset = Mathf.Clamp(scrollOffset, 0, Mathf.Max(0, lineCount - fits));
            SetScrollNote(scrollOffset > 0 ? scrollOffset + " lines up - PgDn / End" : "");
            // The note may have changed how much room the output has.
            fits = Mathf.Max(1, Mathf.FloorToInt(bodyText.rectTransform.rect.height / lineHeight));
            scrollOffset = Mathf.Clamp(scrollOffset, 0, Mathf.Max(0, lineCount - fits));
            if (lineCount <= fits) return;

            int firstLine = lineCount - fits - scrollOffset;
            int lastLine = firstLine + fits - 1;
            int from = info.characterInfo[info.lineInfo[firstLine].firstCharacterIndex].index;
            int to = info.characterInfo[info.lineInfo[lastLine].lastCharacterIndex].index;
            if (from < 0 || to >= full.Length || to < from) { ShowSafeTail(full); return; }
            paint.From = from;
            bodyText.text = full.Substring(from, to - from + 1).TrimEnd('\n');
        }

        // For when the lines could not be measured: the last few lines, each cut
        // so short that it cannot wrap, which stays in the box without measuring.
        // The whole history must never be left on show, because it would run far
        // above the terminal: no TextMeshPro overflow mode clips the top of a
        // text and keeps its newest lines. Tries again on the next pass.
        void ShowSafeTail(string full)
        {
            Rect box = bodyText.rectTransform.rect;
            // A font size of 1 is about 0.1 m. These allow a little over that.
            int rows = Mathf.Max(1, Mathf.FloorToInt(box.height / (bodyText.fontSize * 0.125f)));
            int columns = Mathf.Max(1, Mathf.FloorToInt(box.width / (bodyText.fontSize * 0.105f)));
            string[] lines = full.TrimEnd('\n').Split('\n');
            var tail = new StringBuilder();
            for (int i = Mathf.Max(0, lines.Length - rows); i < lines.Length; i++)
            {
                if (tail.Length > 0) tail.Append('\n');
                tail.Append(lines[i], 0, Mathf.Min(lines[i].Length, columns));
            }
            paint.From = -1; // these lines are cut up, so they stay one colour
            bodyText.text = tail.ToString();
            bodyDirty = true;
        }

        // Fit the prompt and cut the output again. TerminalSwitch calls this when
        // it shows a hidden terminal, which may get no new output to prompt it.
        public void Redraw()
        {
            FitPrompt();
            bodyDirty = true;
            nextBodyUpdate = 0f;
        }

        void OnDestroy()
        {
            if (frameMaterial != null) Destroy(frameMaterial);
            if (surfaceMaterial != null) Destroy(surfaceMaterial);
        }

        // The default font only covers basic Latin. Swap the common typographic
        // characters for plain ones and anything else outside it for "?".
        static string Clean(string s, int maxLength = 0)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\r': break;
                    case '\t': sb.Append("  "); break;
                    case '‘': case '’': sb.Append('\''); break;
                    case '“': case '”': sb.Append('"'); break;
                    case '–': case '—': sb.Append('-'); break;
                    case '…': sb.Append("..."); break;
                    case '•': sb.Append('*'); break;
                    case ' ': sb.Append(' '); break;
                    default: sb.Append(c == '\n' || (c >= ' ' && c <= '~') ? c : '?'); break;
                }
            }
            string result = sb.ToString();
            return maxLength > 0 && result.Length > maxLength ? result.Substring(0, maxLength - 3) + "..." : result;
        }
    }
}
