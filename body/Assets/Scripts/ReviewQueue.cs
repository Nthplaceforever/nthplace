using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nthplace
{
    // The review queue: everything waiting for the user, one card at a time
    // (the user's idea: "a summary of what each sub agent did and what it
    // changed so you can quickly move on to the next thing"). It opens from the
    // dock's Inbox button (F2) and from "Review what is waiting" in the command
    // list.
    //
    // The brain builds the cards (brain/src/review.ts; docs/protocol.md, "The
    // review queue"). A card is one of:
    //
    //   a request    one agent is stopped, asking to do one thing: Allow, Deny
    //   a worker's   its part of a waiting package: two lines on what it did,
    //   work         the files with lines added and removed, whether its last
    //                test command failed, anything worth a look. Read, next.
    //   a package    the one card that merges anything: Approve and merge, Send
    //                back (type what should change), Reject.
    //
    // Answering a card brings the next one: the brain sends the queue again and
    // the card after it takes the same place. Nothing is ever answered without
    // a press on this card; a queue that changes under the user never moves a
    // different card under a button already aimed at (see `settle`).
    public class ReviewQueue : MonoBehaviour
    {
        public static ReviewQueue Instance { get; private set; }

        [Serializable] class FileRow { public string path; public int added; public int removed; public string note; }
        [Serializable]
        class Card
        {
            public string id, kind, agent, project, title, summaryBy, tests, testsLine, detail;
            public string approvalId, allowId, denyId, packageId, lead;
            public string[] summary, risks, commands;
            public FileRow[] files;
            public int moreFiles, added, removed;
        }
        [Serializable] class Reply { public string type; public Card[] cards; }
        [Serializable] class Ask { public string type = "review"; }
        [Serializable] class ApprovalAnswer { public string type = "approval"; public string agent; public string approvalId; public string optionId; }
        [Serializable] class PackageReply { public string type = "package_answer"; public string id; public bool approve; public string note = ""; }

        const float W = 1.14f, H = 0.8f;
        const float Distance = 1.15f, Drop = -0.15f; // raised: its buttons must clear the dock and its tabs
        const float Margin = 0.045f;
        const int DetailLines = 17;
        const int MostNote = 400;

        static readonly Color Plus = new Color(0.47f, 0.86f, 0.62f);
        static readonly Color Minus = new Color(1f, 0.52f, 0.52f);
        static readonly Color Amber = new Color(1f, 0.74f, 0.33f);
        static readonly Color Blue = new Color(0.5f, 0.74f, 1f);
        static readonly Color RiskFill = new Color(0.2f, 0.15f, 0.06f, 1f);
        static readonly Color ChipFill = new Color(0.16f, 0.17f, 0.2f, 1f);

        AgentField field;
        BrainClient brain;
        Transform head, root, content;
        bool open, detail, noting;
        readonly List<Card> cards = new List<Card>();
        int at;
        string keep = "";      // the id of the card on show
        string shown = "";
        int scroll;
        float askAt = -1f, checkAt, settle;
        // Whether this brain answers "review" at all. One from before the queue
        // does not: then the Inbox button falls back to the older inbox, and
        // nothing is asked in the background (each ask would be an error line).
        bool supported;
        float fallbackAt = -1f;
        int openedFrame;
        Keyboard keyboard;
        TextMeshPro noteLabel;
        readonly StringBuilder note = new StringBuilder();

        public bool IsOpen => open;
        // How many cards need an answer (requests and packages), for the dock.
        public int Waiting { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField == null || agentField.GetComponent<ReviewQueue>() != null) return;
            agentField.gameObject.AddComponent<ReviewQueue>();
        }

        void Awake()
        {
            Instance = this;
            field = GetComponent<AgentField>();
            brain = field.brain;
            Ui.Ready(field);
            root = new GameObject("Review Queue").transform;
            Ui.Panel(root, W, H, Ui.Accent);
            root.gameObject.SetActive(false);
        }

        void OnEnable()
        {
            if (brain == null) return;
            brain.ReviewReceived += OnReview;
            brain.MessageReceived += OnMessage;
            brain.PackageReceived += OnPackage;
            brain.ConnectionChanged += OnConnection;
        }

        void OnDisable()
        {
            if (brain != null)
            {
                brain.ReviewReceived -= OnReview;
                brain.MessageReceived -= OnMessage;
                brain.PackageReceived -= OnPackage;
                brain.ConnectionChanged -= OnConnection;
            }
            Listen(false);
            InputFocus.Release(this);
        }

        // ---- the brain ----

        void AskSoon(float after = 0.3f)
        {
            if (askAt < 0f || Time.unscaledTime + after < askAt) askAt = Time.unscaledTime + after;
        }

        void OnMessage(BrainMessage message)
        {
            if (!supported && !open) return;
            if (message != null && (message.type == "state" || message.type == "snapshot")) AskSoon();
        }

        void OnPackage(string json) { if (supported || open) AskSoon(); }

        void OnConnection(bool connected)
        {
            if (connected) { if (open) AskSoon(0.6f); }
            else { cards.Clear(); Waiting = 0; shown = ""; supported = false; }
        }

        void OnReview(string json)
        {
            // "review_changed": a summary was written since; ask again.
            if (!json.StartsWith("{\"type\":\"review\",", StringComparison.Ordinal)) { AskSoon(0.1f); return; }
            Reply reply;
            try { reply = JsonUtility.FromJson<Reply>(json); }
            catch (Exception) { return; }
            if (reply == null) return;
            supported = true;
            fallbackAt = -1f;
            string before = cards.Count > 0 && at < cards.Count ? cards[at].id : "";
            cards.Clear();
            if (reply.cards != null) foreach (Card card in reply.cards) if (card != null && !string.IsNullOrEmpty(card.id)) cards.Add(card);
            int waiting = 0;
            foreach (Card card in cards) if (card.kind != "work") waiting++;
            Waiting = waiting;
            // Stay on the card being read. If it is gone (answered, here or
            // elsewhere) the next one takes its place.
            int found = cards.FindIndex(card => card.id == keep);
            if (found >= 0) at = found;
            at = Mathf.Clamp(at, 0, Mathf.Max(0, cards.Count - 1));
            string after = cards.Count > 0 ? cards[at].id : "";
            keep = after;
            if (open && after != before)
            {
                // A different card is now under the buttons: do not let a pinch
                // already on its way land on it.
                settle = Time.unscaledTime + 0.6f;
                detail = false;
                scroll = 0;
                if (noting) Note(false);
            }
            shown = "";
            checkAt = 0f;
        }

        // ---- opening and closing ----

        public void Toggle()
        {
            if (open) Close(); else Open();
        }

        public void Open()
        {
            if (open) return;
            if (Menus.Instance != null) Menus.Instance.Dismiss();
            if (Home.Instance != null && Home.Instance.IsOpen) Home.Instance.Close();
            if (RoomsPanel.Instance != null && RoomsPanel.Instance.IsOpen) RoomsPanel.Instance.Close();
            open = true;
            detail = false;
            scroll = 0;
            openedFrame = Time.frameCount;
            Place();
            shown = "";
            checkAt = 0f;
            AskSoon(0f);
            if (!supported && brain != null && brain.Connected) fallbackAt = Time.unscaledTime + 1.5f;
            Rebuild();
            root.gameObject.SetActive(true);
            Ui.Sound(Sounds.Select, 0.35f);
        }

        public void Close()
        {
            if (!open) return;
            open = false;
            Note(false);
            root.gameObject.SetActive(false);
            Ui.Sound(Sounds.Deselect, 0.35f);
        }

        void Place()
        {
            if (head == null && Camera.main != null) head = Camera.main.transform;
            if (head == null) return;
            Vector3 forward = head.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            Vector3 position = head.position + forward.normalized * Distance + Vector3.down * Drop;
            root.SetPositionAndRotation(position, Quaternion.LookRotation(position - head.position, Vector3.up));
        }

        void Update()
        {
            if (askAt >= 0f && Time.unscaledTime >= askAt)
            {
                askAt = -1f;
                if (brain != null && brain.Connected) brain.Send(JsonUtility.ToJson(new Ask()));
            }
            if (!open) return;
            // No answer from the brain: it is from before the queue. Use the older inbox.
            if (fallbackAt >= 0f && Time.unscaledTime >= fallbackAt)
            {
                fallbackAt = -1f;
                if (!supported)
                {
                    Close();
                    if (Menus.Instance != null) Menus.Instance.Toggle("inbox");
                    return;
                }
            }
            Keyboard k = Keyboard.current;
            if (noting && k != keyboard) Listen(true);
            if (k != null && Time.frameCount > openedFrame)
            {
                if (k.escapeKey.wasPressedThisFrame)
                {
                    if (noting) { Note(false); shown = ""; }
                    else if (detail) { detail = false; shown = ""; }
                    else { Close(); return; }
                }
                else if (!noting && !detail && k.rightArrowKey.wasPressedThisFrame) Step(1);
                else if (!noting && !detail && k.leftArrowKey.wasPressedThisFrame) Step(-1);
                else if (detail && k.downArrowKey.wasPressedThisFrame) Scroll(1);
                else if (detail && k.upArrowKey.wasPressedThisFrame) Scroll(-1);
            }
            if (Time.unscaledTime < checkAt) return;
            checkAt = Time.unscaledTime + 0.25f;
            // Another screen opened over this one: give way.
            if ((Home.Instance != null && Home.Instance.IsOpen) || (Menus.Instance != null && Menus.Instance.IsOpen) || (RoomsPanel.Instance != null && RoomsPanel.Instance.IsOpen)) { Close(); return; }
            Rebuild();
        }

        // ---- acting on a card ----

        Card Current => cards.Count > 0 ? cards[Mathf.Clamp(at, 0, cards.Count - 1)] : null;

        void Step(int by)
        {
            if (cards.Count == 0) return;
            at = (at + by + cards.Count) % cards.Count;
            keep = cards[at].id;
            detail = false;
            scroll = 0;
            shown = "";
            checkAt = 0f;
            Ui.Sound(Sounds.Key, 0.25f);
        }

        void Scroll(int by)
        {
            scroll = Mathf.Max(0, scroll + by * (DetailLines - 3));
            shown = "";
            checkAt = 0f;
        }

        // A press that arrives just after the card changed is dropped.
        bool Steady()
        {
            return Time.unscaledTime >= settle;
        }

        void Answer(bool allow)
        {
            Card card = Current;
            if (card == null || card.kind != "request" || !Steady()) return;
            string option = allow ? card.allowId : card.denyId;
            if (string.IsNullOrEmpty(option)) { field.Flash("That request cannot be answered here. Answer it on the dashboard.", 4f); return; }
            brain.Send(JsonUtility.ToJson(new ApprovalAnswer { agent = card.agent, approvalId = card.approvalId, optionId = option }));
            Done(allow);
        }

        void AnswerPackage(bool approve, string words)
        {
            Card card = Current;
            if (card == null || card.kind != "package" || !Steady()) return;
            brain.Send(JsonUtility.ToJson(new PackageReply { id = card.packageId, approve = approve, note = words ?? "" }));
            Done(approve);
        }

        // After an answer: the card stays until the brain sends the queue
        // without it, and nothing more can be pressed on it meanwhile.
        void Done(bool good)
        {
            Ui.Sound(good ? Sounds.Approve : Sounds.Deny, 0.5f);
            keep = "";
            settle = Time.unscaledTime + 1.2f;
            AskSoon(0.4f);
        }

        // ---- typing what should change (Send back) ----

        void Note(bool on)
        {
            if (noting == on) return;
            noting = on;
            if (on)
            {
                note.Clear();
                openedFrame = Time.frameCount;
                InputFocus.Take(this);
                Listen(true);
            }
            else
            {
                Listen(false);
                InputFocus.Release(this);
                noteLabel = null;
            }
            shown = "";
            checkAt = 0f;
        }

        void Listen(bool on)
        {
            if (keyboard != null) keyboard.onTextInput -= OnText;
            keyboard = on ? Keyboard.current : null;
            if (keyboard != null) keyboard.onTextInput += OnText;
        }

        void OnText(char c)
        {
            if (!open || !noting || Time.frameCount <= openedFrame) return;
            if (keyboard != null && (keyboard.ctrlKey.isPressed || keyboard.altKey.isPressed)) return;
            if (c == '\r' || c == '\n') { SendBack(); return; }
            if (c == '\b') { if (note.Length > 0) note.Length--; }
            else if (c >= ' ' && c != 127 && note.Length < MostNote) note.Append(c);
            else return;
            Ui.Sound(Sounds.Key, 0.2f);
            ShowNote();
        }

        void ShowNote()
        {
            if (noteLabel == null) return;
            noteLabel.text = note.Length == 0 ? "_\n\n(for example: keep the old test, and use bcrypt for the password)" : Ui.Clean(note.ToString()) + "_";
            noteLabel.color = note.Length == 0 ? Ui.Dim : Ui.Text;
        }

        void SendBack()
        {
            string words = note.ToString().Trim();
            if (words.Length == 0) return;
            settle = 0f;
            AnswerPackage(false, words);
            Note(false);
        }

        // ---- drawing ----

        UiButton Add(float x, float y, float width, float height, string text, Action onClick, float fontSize, string sub = null, Color? fill = null)
        {
            return Ui.Button(content, new Vector3(x, y, -0.003f), width, height, text, onClick, fontSize, sub, fill);
        }

        // A line of text across the card, its top edge at `top`.
        TextMeshPro Line(float top, float height, string text, float fontSize, Color color, bool wrap = false, float left = 0f, float width = 0f)
        {
            float w = width > 0f ? width : W - 2f * Margin - left;
            float x = -W / 2f + Margin + left + w / 2f;
            TextMeshPro label = Ui.Label(content, new Vector3(x, top - height / 2f, -0.002f), w, height, text, fontSize, color, wrap ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft);
            if (!wrap) { label.textWrappingMode = TextWrappingModes.NoWrap; label.overflowMode = TextOverflowModes.Ellipsis; }
            return label;
        }

        // A small rounded tag with words in it; returns its width.
        float Chip(float left, float top, string text, Color color, Color fill)
        {
            float width = Mathf.Clamp(0.04f + text.Length * 0.0126f, 0.12f, W - 2f * Margin - left);
            float x = -W / 2f + Margin + left + width / 2f;
            Ui.Rounded(content, new Vector3(x, top - 0.02f, -0.0015f), width, 0.04f, fill, 1f, 0.0012f, new Color(color.r, color.g, color.b, 0.55f), 2993, out _, "Chip");
            TextMeshPro label = Ui.Label(content, new Vector3(x, top - 0.02f, -0.0025f), width - 0.02f, 0.04f, text, 0.095f, color, TextAlignmentOptions.Center);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            return width;
        }

        string Signature()
        {
            Card card = Current;
            var text = new StringBuilder();
            text.Append(cards.Count).Append('|').Append(at).Append('|').Append(detail).Append('|').Append(scroll).Append('|').Append(noting).Append('|')
                .Append(brain != null && brain.Connected).Append('|').Append(Steady()).Append('|').Append(supported).Append('|');
            if (card != null)
            {
                text.Append(card.id).Append('|').Append(card.summaryBy).Append('|').Append(card.added).Append('|').Append(card.removed).Append('|').Append(card.tests).Append('|');
                if (card.summary != null) foreach (string line in card.summary) text.Append(line).Append('|');
                if (card.risks != null) text.Append(card.risks.Length);
            }
            return text.ToString();
        }

        void Rebuild()
        {
            string signature = Signature();
            if (signature == shown) return;
            shown = signature;

            if (content != null) { content.gameObject.SetActive(false); Destroy(content.gameObject); }
            content = new GameObject("Content").transform;
            content.SetParent(root, false);
            noteLabel = null;

            float top = H / 2f - 0.03f;
            Add(W / 2f - Margin - 0.05f, top - 0.025f, 0.1f, 0.05f, "Close", Close, 0.1f);
            Card card = Current;

            if (card == null)
            {
                bool connected = brain != null && brain.Connected;
                if (connected && !supported) { Ui.Label(content, new Vector3(0f, 0f, -0.002f), W - 0.2f, 0.1f, "Asking your PC what is waiting...", 0.13f, Ui.Dim, TextAlignmentOptions.Center); return; }
                Line(top, 0.05f, "REVIEW", 0.085f, Ui.Dim).characterSpacing = 12f;
                TextMeshPro done = Ui.Label(content, new Vector3(0f, 0.04f, -0.002f), W - 0.2f, 0.1f, connected ? "Nothing is waiting for you." : "Not connected to your PC.", 0.2f, Ui.Text, TextAlignmentOptions.Center);
                done.fontStyle = FontStyles.Bold;
                Ui.Label(content, new Vector3(0f, -0.05f, -0.002f), W - 0.2f, 0.08f, connected ? "Requests and packages from your agents come here, one card at a time." : "Cards appear when the connection is back.", 0.1f, Ui.Dim, TextAlignmentOptions.Center);
                return;
            }

            bool request = card.kind == "request", work = card.kind == "work";
            Color tone = request ? Amber : work ? Ui.Dim : Blue;
            // The top line: what kind of card, whose, where in the queue.
            string kind = request ? "NEEDS AN ANSWER" : work ? "PART OF A PACKAGE" : "PACKAGE TO APPROVE";
            Line(top, 0.05f, kind, 0.092f, tone, false, 0f, 0.3f).characterSpacing = 12f;
            Line(top, 0.05f, card.agent + " in " + card.project + (work && !string.IsNullOrEmpty(card.lead) ? ", for " + card.lead : ""), 0.09f, Ui.Dim, false, 0.31f, 0.4f);
            TextMeshPro count = Ui.Label(content, new Vector3(W / 2f - Margin - 0.19f, top - 0.025f, -0.002f), 0.16f, 0.05f, (at + 1) + " of " + cards.Count, 0.09f, Ui.Dim, TextAlignmentOptions.MidlineRight);
            count.textWrappingMode = TextWrappingModes.NoWrap;
            // A thin bar under the top line: how far through the queue.
            float barWidth = W - 2f * Margin;
            Ui.Rounded(content, new Vector3(0f, top - 0.062f, -0.0015f), barWidth, 0.005f, new Color(1f, 1f, 1f, 0.08f), 1f, 0f, Ui.BorderSoft, 2993, out _, "Track");
            float part = barWidth * (at + 1) / cards.Count;
            Ui.Rounded(content, new Vector3(-barWidth / 2f + part / 2f, top - 0.062f, -0.002f), part, 0.005f, new Color(tone.r, tone.g, tone.b, 0.9f), 1f, 0f, Ui.BorderSoft, 2994, out _, "Done");

            float y = top - 0.085f;
            Line(y, 0.07f, card.title, 0.2f, Ui.Text).fontStyle = FontStyles.Bold;
            y -= 0.078f;

            if (noting) { BuildNote(y); return; }
            if (detail) { BuildDetail(card, y); return; }

            // The two lines.
            if (card.summary != null)
            {
                foreach (string line in card.summary)
                {
                    int rows = line != null && line.Length > 78 ? 2 : 1;
                    Line(y, 0.043f * rows, line, 0.115f, Ui.Text, true);
                    y -= 0.043f * rows + 0.004f;
                }
            }
            string by = card.summaryBy == "model" ? "Written by a small model from the changes themselves. It can be wrong; the counts below are not."
                : card.summaryBy == "commits" ? "From its commit messages (no written summary yet)."
                : card.summaryBy == "lead" ? "The lead's own notes." : "";
            if (by.Length > 0) { Line(y, 0.032f, by, 0.078f, Ui.Dim); y -= 0.044f; }

            // Counted, not written: size and the last test command.
            if (!request)
            {
                int files = (card.files != null ? card.files.Length : 0) + card.moreFiles;
                float x = 0f;
                x += Chip(x, y, files + (files == 1 ? " file" : " files") + "   +" + card.added + "   -" + card.removed, Ui.Text, ChipFill) + 0.014f;
                Color testColor = card.tests == "failed" ? Minus : card.tests == "passed" ? Plus : Ui.Dim;
                Chip(x, y, string.IsNullOrEmpty(card.testsLine) ? "No test run seen" : card.testsLine, testColor, ChipFill);
                y -= 0.06f;
            }

            // What is worth a look before saying yes.
            int risks = card.risks != null ? card.risks.Length : 0;
            int showRisks = Mathf.Min(risks, 4);
            for (int i = 0; i < showRisks; i++)
            {
                string text = i == 3 && risks > 4 ? "and " + (risks - 3) + " more: open the details" : card.risks[i];
                Ui.Rounded(content, new Vector3(0f, y - 0.019f, -0.0015f), W - 2f * Margin, 0.036f, RiskFill, 0.008f, 0f, Ui.BorderSoft, 2993, out _, "Risk");
                Ui.Rounded(content, new Vector3(-W / 2f + Margin + 0.003f, y - 0.019f, -0.002f), 0.006f, 0.036f, Amber, 0.003f, 0f, Ui.BorderSoft, 2994, out _, "Risk mark");
                Line(y, 0.038f, text, 0.1f, Amber, false, 0.022f);
                y -= 0.041f;
            }
            if (showRisks > 0) y -= 0.006f;

            // The files, largest change first.
            float floor = -H / 2f + 0.125f; // the buttons sit below this
            if (card.files != null)
            {
                int shownFiles = 0;
                foreach (FileRow file in card.files)
                {
                    if (y - 0.034f < floor) break;
                    Line(y, 0.034f, file.path, 0.095f, Ui.Text, false, 0f, 0.62f);
                    TextMeshPro added = Line(y, 0.034f, "+" + file.added, 0.095f, Plus, false, 0.64f, 0.1f);
                    added.alignment = TextAlignmentOptions.MidlineRight;
                    TextMeshPro removed = Line(y, 0.034f, "-" + file.removed, 0.095f, Minus, false, 0.75f, 0.1f);
                    removed.alignment = TextAlignmentOptions.MidlineRight;
                    if (!string.IsNullOrEmpty(file.note)) Line(y, 0.034f, file.note, 0.08f, Ui.Dim, false, 0.875f, 0.16f);
                    y -= 0.034f;
                    shownFiles++;
                }
                int hidden = card.files.Length - shownFiles + card.moreFiles;
                if (hidden > 0 && y - 0.03f >= floor) { Line(y, 0.03f, "and " + hidden + " more", 0.08f, Ui.Dim); y -= 0.03f; }
            }
            if (request && !string.IsNullOrEmpty(card.detail))
            {
                // A request has no counts: show the start of what it wants to do.
                float most = y - floor - 0.01f;
                int asked = Mathf.Max(2, card.detail.Replace("\r", "").Split('\n').Length);
                float room = Mathf.Min(most, asked * 0.034f + 0.03f);
                if (room > 0.06f)
                {
                    Ui.Rounded(content, new Vector3(0f, y - room / 2f, -0.0015f), W - 2f * Margin, room, Ui.Inset, 0.012f, 0.0012f, new Color(1f, 1f, 1f, 0.12f), 2993, out _, "Asked");
                    Line(y - 0.012f, room - 0.024f, Head(card.detail, Mathf.Max(2, (int)((room - 0.024f) / 0.034f))), 0.09f, Ui.Text, true, 0.018f, W - 2f * Margin - 0.036f);
                }
            }
            if (card.commands != null && card.commands.Length > 0 && y - 0.034f >= floor)
                Line(y, 0.034f, "Then runs in your main code:  " + string.Join("   |   ", card.commands), 0.082f, Amber);

            // The buttons.
            float by2 = -H / 2f + 0.075f;
            float left = -W / 2f + Margin;
            bool steady = Steady();
            if (request)
            {
                UiButton allow = Add(left + 0.13f, by2, 0.26f, 0.08f, "Allow", () => Answer(true), 0.14f, null, Ui.Good);
                UiButton deny = Add(left + 0.13f + 0.275f, by2, 0.26f, 0.08f, "Deny", () => Answer(false), 0.14f, null, Ui.Bad);
                allow.Interactable = steady && !string.IsNullOrEmpty(card.allowId);
                deny.Interactable = steady && !string.IsNullOrEmpty(card.denyId);
                Add(left + 0.63f, by2, 0.16f, 0.06f, "All of it", () => { detail = true; scroll = 0; shown = ""; checkAt = 0f; }, 0.1f);
            }
            else if (work)
            {
                Add(left + 0.15f, by2, 0.3f, 0.08f, "Read, next", () => Step(1), 0.14f, null, Ui.Selected);
                Add(left + 0.42f, by2, 0.2f, 0.06f, "The changes", () => { detail = true; scroll = 0; shown = ""; checkAt = 0f; }, 0.1f);
            }
            else
            {
                UiButton approve = Add(left + 0.155f, by2, 0.31f, 0.08f, "Approve and merge", () => AnswerPackage(true, ""), 0.125f, null, Ui.Good);
                UiButton back = Add(left + 0.42f, by2, 0.2f, 0.07f, "Send back", () => Note(true), 0.115f);
                UiButton reject = Add(left + 0.6f, by2, 0.14f, 0.07f, "Reject", () => AnswerPackage(false, ""), 0.115f, null, Ui.Bad);
                approve.Interactable = back.Interactable = reject.Interactable = steady;
                Add(left + 0.735f, by2, 0.11f, 0.055f, "Notes", () => { detail = true; scroll = 0; shown = ""; checkAt = 0f; }, 0.095f);
            }
            if (cards.Count > 1)
            {
                Add(W / 2f - Margin - 0.165f, by2, 0.1f, 0.055f, "Back", () => Step(-1), 0.095f);
                Add(W / 2f - Margin - 0.05f, by2, 0.1f, 0.055f, "Skip", () => Step(1), 0.095f);
            }
            string foot = request ? "Answering brings the next card."
                : work ? "Nothing is merged from this card. The package card after the workers is the one you approve."
                : "Approving merges every worker's branch into your main code" + (card.commands != null && card.commands.Length > 0 ? " and runs the commands." : ".");
            Line(-H / 2f + 0.03f, 0.028f, foot, 0.075f, Ui.Dim);
        }

        static string Head(string text, int lines)
        {
            string[] all = (text ?? "").Replace("\r", "").Split('\n');
            if (all.Length <= lines) return string.Join("\n", all);
            return string.Join("\n", all, 0, lines - 1) + "\n... " + (all.Length - lines + 1) + " more lines: press All of it";
        }

        // The changes line by line (or the request, or the lead's notes), a page at a time.
        void BuildDetail(Card card, float y)
        {
            string[] lines = (card.detail ?? "").Replace("\r", "").Replace("\t", "  ").Split('\n');
            scroll = Mathf.Clamp(scroll, 0, Mathf.Max(0, lines.Length - DetailLines));
            float height = DetailLines * 0.0285f + 0.02f;
            Ui.Rounded(content, new Vector3(0f, y - height / 2f, -0.0015f), W - 2f * Margin, height, Ui.Inset, 0.012f, 0.0012f, new Color(1f, 1f, 1f, 0.12f), 2993, out _, "Detail");
            float lineY = y - 0.01f;
            bool diff = card.kind == "work";
            for (int i = scroll; i < lines.Length && i < scroll + DetailLines; i++)
            {
                string line = lines[i];
                Color color = !diff ? Ui.Text
                    : line.StartsWith("+") && !line.StartsWith("+++") ? Plus
                    : line.StartsWith("-") && !line.StartsWith("---") ? Minus
                    : line.StartsWith("@@") || line.StartsWith("diff ") || line.StartsWith("+++") || line.StartsWith("---") ? Ui.Dim : Ui.Text;
                Line(lineY, 0.0285f, line.Length > 118 ? line.Substring(0, 115) + "..." : line, 0.072f, color, false, 0.018f, W - 2f * Margin - 0.036f);
                lineY -= 0.0285f;
            }
            float by = -H / 2f + 0.075f;
            float left = -W / 2f + Margin;
            Add(left + 0.11f, by, 0.22f, 0.07f, "Back to the card", () => { detail = false; shown = ""; checkAt = 0f; }, 0.105f, null, Ui.Selected);
            UiButton up = Add(left + 0.31f, by, 0.14f, 0.06f, "Up", () => Scroll(-1), 0.1f);
            UiButton down = Add(left + 0.46f, by, 0.14f, 0.06f, "Down", () => Scroll(1), 0.1f);
            up.Interactable = scroll > 0;
            down.Interactable = scroll + DetailLines < lines.Length;
            int last = Mathf.Min(lines.Length, scroll + DetailLines);
            Line(-H / 2f + 0.03f, 0.028f, "Lines " + (lines.Length == 0 ? 0 : scroll + 1) + " to " + last + " of " + lines.Length + ". Nothing can be answered from here.", 0.068f, Ui.Dim);
        }

        // Typing what should change, before sending a package back.
        void BuildNote(float y)
        {
            Line(y, 0.04f, "What should change? The lead gets your words and nothing is merged.", 0.1f, Ui.Dim);
            y -= 0.055f;
            float height = 0.3f;
            Ui.Rounded(content, new Vector3(0f, y - height / 2f, -0.0015f), W - 2f * Margin, height, Ui.Inset, 0.014f, 0.0012f, new Color(1f, 1f, 1f, 0.16f), 2994, out _, "Words");
            noteLabel = Line(y - 0.015f, height - 0.03f, "", 0.115f, Ui.Text, true, 0.02f, W - 2f * Margin - 0.04f);
            noteLabel.overflowMode = TextOverflowModes.Truncate;
            ShowNote();
            float by = -H / 2f + 0.075f;
            float left = -W / 2f + Margin;
            Add(left + 0.15f, by, 0.3f, 0.08f, "Send it back", SendBack, 0.13f, "or press Enter", Ui.Selected);
            Add(left + 0.4f, by, 0.16f, 0.06f, "Cancel", () => Note(false), 0.1f);
            Line(-H / 2f + 0.03f, 0.028f, "Type on your keyboard. Esc cancels.", 0.068f, Ui.Dim);
        }
    }
}
