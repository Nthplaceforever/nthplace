using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace Nthplace
{
    // "While you were out". Nobody wears a headset for hours: it comes off for a
    // break and goes back on. When it goes back on after a couple of minutes,
    // this screen is the first thing shown: what needs you, what went wrong,
    // what finished and what is still running, most urgent first.
    //
    // Pinch a line to go to that agent. F11 opens and closes it by hand (then it
    // covers the last absence, or the last half hour), and it is in the command
    // list. The brain writes the report (brain/src/away.ts); this only shows it,
    // so the dashboard on the PC can show the same thing.
    //
    // The headset coming off pauses the app; over a cable to the PC it does not,
    // so whether the headset is being worn is watched as well.
    public class Away : MonoBehaviour
    {
        public static Away Instance { get; private set; }

        const float MinAway = 120f;          // a shorter gap is not worth a screen
        const float DefaultWindow = 1800f;   // opened by hand with no absence to report
        const float MaxAway = 7f * 24f * 3600f;
        const string LeftKey = "nthplace.away.left";

        const float W = 0.9f;
        const float Distance = 1.15f, Drop = 0.04f;
        const float Margin = 0.03f;
        const float Top = 0.13f, Bottom = 0.105f;
        const float RowHeight = 0.064f, RowGap = 0.008f, HeaderHeight = 0.034f;
        const int MaxRows = 7;

        static readonly Color NeedsText = new Color(1f, 0.74f, 0.32f);
        static readonly Color FailedText = new Color(1f, 0.52f, 0.52f);
        static readonly Color FinishedText = new Color(0.47f, 0.86f, 0.63f);

        [Serializable] class AwayRequest { public string type = "report"; public string kind = "away"; public string agent = ""; public float away_seconds; }
        [Serializable] class ReportReply { public string kind; public string title; public string text; }

        class Row { public string section, agent, title, detail, ago; }

        AgentField field;
        BrainClient brain;
        Transform head, root;
        Vector3 placedAt;
        Quaternion placedFacing;
        bool open, placed, settle;
        float lift;                 // how far a long list is raised, so its bottom stays put
        int openedFrame;

        // The absence being reported.
        DateTime? leftAt;           // set while the headset is off
        bool worn = true;
        float presenceAt;
        float window;               // seconds the report reaches back, when it was first asked
        float windowAskedAt;        // so the window keeps its start while the screen stays open
        bool byHand;                // opened by the user, not by coming back
        float lastWindow;           // the last absence, to show again by hand

        // Asking the brain.
        bool waiting;               // an answer is wanted and has not come
        float askedAt, firstAskedAt, refreshAt;
        string shownText = "";
        float clock;                // seconds this app has been awake and running
        bool oldBrain;              // the PC's brain does not know this request; do not ask by itself again

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<Away>() == null)
                agentField.gameObject.AddComponent<Away>();
        }

        void Awake()
        {
            Instance = this;
            field = GetComponent<AgentField>();
            brain = field.brain;
            Ui.Ready(field);
        }

        void Start()
        {
            // The app was closed, or put to sleep and started again, while the user was away.
            string saved = PlayerPrefs.GetString(LeftKey, "");
            if (saved.Length > 0 && long.TryParse(saved, out long ticks))
            {
                leftAt = new DateTime(ticks, DateTimeKind.Utc);
                Back();
            }
        }

        void OnEnable() { if (brain != null) { brain.ReportReceived += OnReport; brain.MessageReceived += OnMessage; } }
        void OnDisable() { if (brain != null) { brain.ReportReceived -= OnReport; brain.MessageReceived -= OnMessage; } }

        // A brain from before this screen existed refuses the request. Ask it once, not over and over.
        void OnMessage(BrainMessage message)
        {
            if (message.type != "error" || !waiting || message.message == null || !message.message.Contains("unknown report")) return;
            waiting = false;
            oldBrain = true;
            if (byHand) field.Flash("Restart Nthplace on the PC to get this screen: its brain is older than this app.", 6f);
        }

        // --- noticing the headset come off and go back on -------------------------

        void OnApplicationPause(bool paused)
        {
            if (paused) Left(); else Back();
        }

        void OnApplicationQuit() { Left(); }

        void Left()
        {
            if (leftAt.HasValue) return;
            leftAt = DateTime.UtcNow;
            PlayerPrefs.SetString(LeftKey, leftAt.Value.Ticks.ToString());
            PlayerPrefs.Save();
        }

        void Back()
        {
            if (!leftAt.HasValue) return;
            double seconds = (DateTime.UtcNow - leftAt.Value).TotalSeconds;
            leftAt = null;
            PlayerPrefs.DeleteKey(LeftKey);
            PlayerPrefs.Save();
            Debug.Log("[Nthplace] away: back after " + (int)seconds + " s");
            if (seconds < MinAway || seconds > MaxAway) return;
            lastWindow = (float)seconds;
            if (!oldBrain) Ask((float)seconds, false);
        }

        // Over a cable the app keeps running while the headset lies on the desk.
        void WatchPresence()
        {
            if (clock < presenceAt) return;
            presenceAt = clock + 0.5f;
            UnityEngine.XR.InputDevice device = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (!device.isValid || !device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.userPresence, out bool present)) return;
            if (present == worn) return;
            worn = present;
            if (present) Back(); else Left();
        }

        // --- asking ---------------------------------------------------------------

        void Ask(float seconds, bool fromUser)
        {
            window = Mathf.Clamp(seconds, 1f, MaxAway);
            windowAskedAt = clock;
            byHand = fromUser;
            waiting = true;
            firstAskedAt = clock;
            // Coming back, the headset needs a moment to find where the head is again.
            askedAt = fromUser ? -100f : clock - 0.8f;
            shownText = "";
        }

        void SendRequest()
        {
            askedAt = clock;
            // The window keeps its start: time spent looking at the screen is added to it.
            float seconds = window + (clock - windowAskedAt);
            brain.Send(JsonUtility.ToJson(new AwayRequest { away_seconds = seconds }));
        }

        void OnReport(string json)
        {
            ReportReply reply;
            try { reply = JsonUtility.FromJson<ReportReply>(json); }
            catch (Exception) { return; }
            if (reply == null || reply.kind != "away") return;
            if (!waiting && !open) return;
            waiting = false;
            string text = (reply.text ?? "").Replace("\r", "");
            if (open && text == shownText) return;

            var rows = new List<Row>();
            string gone = "", summary = "";
            foreach (string line in text.Split('\n'))
            {
                string[] parts = line.Split('\t');
                if (parts.Length < 4) continue;
                if (parts[0] == "away") { gone = parts[2]; summary = parts[3]; continue; }
                rows.Add(new Row { section = parts[0], agent = parts[1], title = parts[2], detail = parts[3], ago = parts.Length > 4 ? parts[4] : "" });
            }

            // Coming back to nothing new is said in a line, not with a screen.
            if (!open && !byHand && rows.Count == 0)
            {
                field.Flash("Welcome back. Nothing changed while you were out.", 4f);
                return;
            }
            shownText = text;
            Build(rows, gone, summary);
        }

        // --- the screen -------------------------------------------------------------

        public bool IsOpen => open;

        // Opens it by hand, or closes it if it is showing.
        public void Toggle()
        {
            if (open) { Close(); return; }
            Ask(lastWindow > 0f ? lastWindow : DefaultWindow, true);
        }

        public void Close()
        {
            if (!open) return;
            open = false;
            waiting = false;
            if (root != null) root.gameObject.SetActive(false);
            Ui.Sound(Sounds.Deselect, 0.35f);
        }

        void Place()
        {
            if (head == null && Camera.main != null) head = Camera.main.transform;
            if (head == null) return;
            Vector3 forward = head.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            placedAt = head.position + forward.normalized * Distance + Vector3.down * Drop;
            placedFacing = Quaternion.LookRotation(placedAt - head.position, Vector3.up);
            placed = true;
            // Straight after waking, the head can still read as the room's origin.
            settle = head.localPosition.sqrMagnitude < 0.0001f;
        }

        static string Heading(string section)
        {
            switch (section)
            {
                case "needs": return "NEEDS YOU";
                case "failed": return "WENT WRONG";
                case "finished": return "FINISHED";
                default: return "STILL WORKING";
            }
        }

        static Color HeadingColor(string section)
        {
            switch (section)
            {
                case "needs": return NeedsText;
                case "failed": return FailedText;
                case "finished": return FinishedText;
                default: return Ui.Dim;
            }
        }

        // Colour is kept for meaning, as everywhere else: orange needs you, red
        // went wrong, green finished. The lines are only tinted, so a full list
        // reads as a list and not as a wall of colour; the headings say it outright.
        static Color RowFill(string section)
        {
            switch (section)
            {
                case "needs": return Color.Lerp(Ui.ButtonFill, Ui.Warm, 0.42f);
                case "failed": return Color.Lerp(Ui.ButtonFill, Ui.Bad, 0.42f);
                case "finished": return Color.Lerp(Ui.ButtonFill, Ui.Good, 0.3f);
                default: return Ui.ButtonFill;
            }
        }

        void Build(List<Row> rows, string gone, string summary)
        {
            bool wasOpen = open;
            if (root != null) { root.gameObject.SetActive(false); Destroy(root.gameObject); }

            int shown = Mathf.Min(rows.Count, MaxRows);
            int sections = 0;
            string previous = null;
            for (int i = 0; i < shown; i++) if (rows[i].section != previous) { previous = rows[i].section; sections++; }
            bool more = rows.Count > shown;
            float body = rows.Count == 0 ? 0.09f : shown * (RowHeight + RowGap) + sections * HeaderHeight + (more ? 0.03f : 0f);
            float height = Top + body + Bottom;

            root = new GameObject("Away").transform;
            if (!wasOpen || !placed) Place();
            // Its bottom edge stays where the home screen's is, clear of the dock; a longer list grows upward.
            lift = Mathf.Max(0f, (height - 0.6f) / 2f);
            root.SetPositionAndRotation(placedAt + Vector3.up * lift, placedFacing);
            Ui.Panel(root, W, height, Ui.Accent);
            float inner = W - 2f * Margin;
            float top = height / 2f;

            bool absence = !byHand || lastWindow > 0f;
            TextMeshPro title = Ui.Label(root, new Vector3(-0.06f, top - 0.05f, -0.002f), inner - 0.12f, 0.07f, absence ? "While you were out" : "Catch up", 0.25f, Ui.Accent, TextAlignmentOptions.MidlineLeft);
            title.fontStyle = FontStyles.Bold;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            string when = absence ? "Away " + gone + "." : "The last " + gone + ".";
            TextMeshPro subtitle = Ui.Label(root, new Vector3(0f, top - 0.1f, -0.002f), inner, 0.04f, when + "   " + summary + ".", 0.12f, Ui.Dim, TextAlignmentOptions.MidlineLeft);
            subtitle.textWrappingMode = TextWrappingModes.NoWrap;
            subtitle.overflowMode = TextOverflowModes.Ellipsis;
            Ui.Button(root, new Vector3(W / 2f - Margin - 0.05f, top - 0.055f, -0.003f), 0.1f, 0.05f, "Close", Close, 0.1f);

            float y = top - Top;
            int needs = 0;
            foreach (Row row in rows) if (row.section == "needs") needs++;
            if (rows.Count == 0)
            {
                Ui.Label(root, new Vector3(0f, y - 0.045f, -0.002f), inner, 0.08f, "Nothing needs you, and nothing finished or went wrong.", 0.13f, Ui.Text, TextAlignmentOptions.MidlineLeft);
            }
            previous = null;
            for (int i = 0; i < shown; i++)
            {
                Row row = rows[i];
                if (row.section != previous)
                {
                    previous = row.section;
                    TextMeshPro heading = Ui.Label(root, new Vector3(0f, y - HeaderHeight / 2f - 0.003f, -0.002f), inner - 0.012f, HeaderHeight, Heading(row.section), 0.082f, HeadingColor(row.section), TextAlignmentOptions.MidlineLeft);
                    heading.fontStyle = FontStyles.Bold;
                    heading.characterSpacing = 8f;
                    y -= HeaderHeight;
                }
                Row picked = row;
                string line = "  " + row.agent + ":   " + row.title;
                string under = (row.ago.Length > 0 ? (row.section == "working" ? "For " + row.ago + ".   " : row.ago == "just now" ? "Just now.   " : row.ago + " ago.   ") : "") + row.detail;
                UiButton button = Ui.Button(root, new Vector3(0f, y - RowHeight / 2f, -0.003f), inner, RowHeight, line, () => Pick(picked), 0.122f, "  " + under, RowFill(row.section));
                button.SubStyle(0.092f, new Color(0.84f, 0.86f, 0.9f));
                button.Align(TextAlignmentOptions.MidlineLeft);
                y -= RowHeight + RowGap;
            }
            if (more)
                Ui.Label(root, new Vector3(0f, y - 0.012f, -0.002f), inner - 0.012f, 0.03f, "+ " + (rows.Count - shown) + " more.  The Board has everyone.", 0.085f, Ui.Dim, TextAlignmentOptions.MidlineLeft);

            float buttonsY = -height / 2f + 0.068f;
            float x = -inner / 2f;
            if (needs > 0)
            {
                Ui.Button(root, new Vector3(x + 0.13f, buttonsY, -0.003f), 0.26f, 0.056f, needs == 1 ? "Answer it" : "Answer all " + needs, OpenInbox, 0.115f, null, Ui.Good);
                x += 0.26f + 0.012f;
            }
            Ui.Button(root, new Vector3(x + 0.08f, buttonsY, -0.003f), 0.16f, 0.056f, "Board", OpenBoard, 0.105f);
            Ui.Button(root, new Vector3(inner / 2f - 0.08f, buttonsY, -0.003f), 0.16f, 0.056f, "Close", Close, 0.105f);
            TextMeshPro hint = Ui.Label(root, new Vector3(0f, -height / 2f + 0.022f, -0.002f), inner, 0.03f, rows.Count > 0 ? "Pinch a line to go to that agent.      F11 opens this again." : "F11 opens this again.", 0.08f, Ui.Dim, TextAlignmentOptions.MidlineLeft);
            hint.textWrappingMode = TextWrappingModes.NoWrap;

            if (!wasOpen)
            {
                // One screen at a time in front of the user.
                if (Home.Instance != null && Home.Instance.IsOpen) Home.Instance.Close();
                if (Menus.Instance != null) Menus.Instance.Dismiss();
                open = true;
                openedFrame = Time.frameCount;
                Ui.Sound(needs > 0 ? Sounds.NeedsApproval : Sounds.Select, 0.4f);
            }
            refreshAt = clock + 3f;
            Debug.Log("[Nthplace] away: showing " + rows.Count + " rows at " + root.position);
        }

        // --- what the buttons do ------------------------------------------------------

        void Pick(Row row)
        {
            if (row.section == "needs" && row.title.StartsWith("A package")) { OpenInbox(); return; }
            AgentView found = null;
            foreach (AgentView view in field.Views) if (view != null && view.AgentName == row.agent) found = view;
            Close();
            if (found == null) { field.Flash(row.agent + " has left the room; its work is in the Board.", 4f); return; }
            field.Face(row.agent); // swing it round to the front (a worker comes forward when selected)
            if (AgentSelector.Instance != null && !InputFocus.Taken) AgentSelector.Instance.SelectByName(row.agent);
        }

        void OpenInbox()
        {
            Close();
            if (Menus.Instance != null) Menus.Instance.Toggle("inbox");
        }

        void OpenBoard()
        {
            Close();
            if (Menus.Instance != null) Menus.Instance.Toggle("board");
        }

        void Update()
        {
            // This class keeps its own time. The app's clock jumps forward by the whole
            // absence in the first frame back, which would end every wait at once.
            clock += Mathf.Min(Time.unscaledDeltaTime, 0.25f);
            WatchPresence();
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.f11Key.wasPressedThisFrame) Toggle();

            if (waiting)
            {
                float age = clock - firstAskedAt;
                // Coming back, the link to the PC may need a moment; ask again until it answers.
                if (brain != null && brain.Connected && clock - askedAt > 2f) SendRequest();
                if (age > (byHand ? 5f : 45f))
                {
                    waiting = false;
                    if (byHand) field.Flash(brain != null && brain.Connected ? "Your PC did not answer. Restart Nthplace on the PC to get this screen." : "Not connected to your PC.", 5f);
                }
            }

            if (!open) return;
            if (settle && head != null && head.localPosition.sqrMagnitude >= 0.0001f)
            {
                Place();
                if (root != null) root.SetPositionAndRotation(placedAt + Vector3.up * lift, placedFacing);
            }
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame && !InputFocus.Taken) { Close(); return; }
            // Another screen opened over this one: give way to it.
            if (Time.frameCount > openedFrame + 1 && ((Home.Instance != null && Home.Instance.IsOpen) || (Menus.Instance != null && Menus.Instance.IsOpen))) { Close(); return; }
            // Kept up to date while it is looked at: an answered request leaves the list.
            if (clock >= refreshAt && brain != null && brain.Connected)
            {
                refreshAt = clock + 3f;
                SendRequest();
            }
        }
    }
}
