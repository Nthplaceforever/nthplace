using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;

namespace Nthplace
{
    // Notice cards: when an agent finishes, fails or needs an answer, a small
    // card appears low in view saying which, what it last said and what it did.
    //
    //   Go        swing that agent round to the front and select it
    //   Dismiss   take the card away
    //
    // A card fades by itself after a few seconds; one for an agent that needs an
    // answer stays until it is answered or dismissed. Up to three stack, the
    // newest at the bottom. There is none for the agent being worked with (it is
    // selected and in front), for the guide, for a team's workers unless they
    // need an answer (the lead reports for them), for what was already so when
    // the app connected, or for what happens while the home screen or "While you
    // were out" is open. The command list switches them off.
    //
    // The cards stand above the dock, to one side, and move further aside so as
    // never to cover the selected agent's terminal. They stay put in the room and
    // follow only when the user turns well away.
    //
    // A request is the user's when it is in the agent's list of approvals. While
    // a team's lead is deciding a worker's request the brain lists nothing and
    // calls the worker working, so that makes no card.
    //
    // It only reads what the brain reports; it changes nothing.
    public class Notices : MonoBehaviour
    {
        const string OffKey = "nthplace.notices.off";
        const int MaxCards = 3;
        const float Settle = 0.15f;          // lets the rest of a turn's messages arrive
        const float Lasts = 8f, FadeSeconds = 1f;

        const float W = 0.44f, Margin = 0.016f, CardGap = 0.01f;
        const float TitleHeight = 0.028f, SaidHeight = 0.052f, CountHeight = 0.02f;
        const float ButtonWidth = 0.12f, ButtonHeight = 0.036f;
        const int SaidChars = 190;           // what fits on three lines

        const float Distance = 0.9f;         // from the head, level
        const float Aside = 30f;             // degrees from where the user faces
        const float Clear = 1.5f;            // degrees kept between a card and the selected terminal
        const float Turned = 50f;            // the cards follow once the user has turned this far
        const float InFront = 35f;           // a selected agent within this angle is being watched
        // The top edge of the dock's tabs, in the content's space (see Dock.cs).
        static readonly Vector3 DockTop = new Vector3(0f, 0.65f, 1.045f);

        static readonly Color NeedsText = new Color(1f, 0.74f, 0.32f);
        static readonly Color FailedText = new Color(1f, 0.52f, 0.52f);
        static readonly Color FinishedText = new Color(0.47f, 0.86f, 0.63f);

        // What is kept of an agent's present turn.
        class Turn
        {
            public string state = "", detail;
            public bool asking;              // some request is waiting for the user
            public readonly HashSet<string> asked = new HashSet<string>(); // requests already seen
            public bool started;             // the prompt that began it has been seen
            public int promptId = int.MinValue, saidId = int.MinValue;
            public readonly StringBuilder said = new StringBuilder();
            public readonly Dictionary<int, Tool> tools = new Dictionary<int, Tool>();
        }

        class Tool { public string title = "", status = ""; }

        class Pending { public string agent, state; public float at; }

        class Card
        {
            public string agent, state;
            public Transform root;
            public float height, age;
            public Material surface;
            public readonly List<TextMeshPro> texts = new List<TextMeshPro>();
            public readonly List<UiButton> buttons = new List<UiButton>();
        }

        static Notices instance;

        AgentField field;
        BrainClient brain;
        Transform head, stack;
        readonly Dictionary<string, Turn> turns = new Dictionary<string, Turn>();
        readonly List<Pending> pending = new List<Pending>();
        readonly List<Card> cards = new List<Card>();   // oldest first

        // Where the stack was put.
        float anchorYaw, placedOffset;
        Vector3 placedHead;
        bool anchored;

        public static bool On => PlayerPrefs.GetInt(OffKey, 0) == 0;

        // Switches the cards on or off, and says what happened.
        public static string Toggle()
        {
            bool on = !On;
            if (on) PlayerPrefs.DeleteKey(OffKey);
            else PlayerPrefs.SetInt(OffKey, 1);
            PlayerPrefs.Save();
            if (!on && instance != null) instance.RemoveAll();
            return on ? "Notices on." : "Notices off.";
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<Notices>() == null)
                agentField.gameObject.AddComponent<Notices>();
        }

        void Awake()
        {
            instance = this;
            field = GetComponent<AgentField>();
            brain = field.brain;
            Ui.Ready(field);
        }

        void OnEnable()
        {
            if (brain == null) return;
            brain.MessageReceived += OnMessage;
            brain.ConnectionChanged += OnConnection;
        }

        void OnDisable()
        {
            if (brain == null) return;
            brain.MessageReceived -= OnMessage;
            brain.ConnectionChanged -= OnConnection;
        }

        // --- what the brain says ----------------------------------------------------

        void OnConnection(bool connected)
        {
            if (connected) return;
            turns.Clear();
            RemoveAll();
        }

        void OnMessage(BrainMessage m)
        {
            switch (m.type)
            {
                case "snapshot": Snapshot(m); break;
                case "state": StateChanged(m); break;
                case "output":
                    if (m.agent != null && turns.TryGetValue(m.agent, out Turn turn)) Note(turn, m.entryId, m.kind, m.text, m.title, m.status);
                    break;
            }
        }

        // A snapshot is how things are, not news: it never makes a card. It does
        // take away the cards it has made untrue.
        void Snapshot(BrainMessage m)
        {
            turns.Clear();
            if (m.agents != null)
                foreach (AgentSnapshot a in m.agents)
                {
                    if (a == null || a.name == null) continue;
                    var turn = new Turn { state = a.state ?? "", detail = a.detail };
                    NewRequest(turn, a.approvals);
                    if (a.output != null)
                        foreach (OutputEntry e in a.output) Note(turn, e.id, e.kind, e.text, e.title, e.status);
                    turns[a.name] = turn;
                }
            for (int i = cards.Count - 1; i >= 0; i--)
                if (!turns.TryGetValue(cards[i].agent, out Turn turn) || (cards[i].state == "needs_approval" && !turn.asking))
                    Remove(cards[i]);
            pending.RemoveAll(p => !turns.TryGetValue(p.agent, out Turn turn) || !StillTrue(turn, p.state));
        }

        void StateChanged(BrainMessage m)
        {
            if (m.agent == null || !turns.TryGetValue(m.agent, out Turn turn)) return;
            string was = turn.state;
            turn.state = m.state ?? "";
            turn.detail = m.detail;
            bool request = NewRequest(turn, m.approvals);

            // The list decides, not the state: a worker with a request for the
            // user reads as working again while its lead decides a second one.
            if (!turn.asking)
            {
                pending.RemoveAll(p => p.agent == m.agent && p.state == "needs_approval");
                for (int i = cards.Count - 1; i >= 0; i--)
                    if (cards[i].agent == m.agent && cards[i].state == "needs_approval") Remove(cards[i]);
            }
            if (request) Raise(m.agent, "needs_approval");

            // The end of a turn: from working, or while it was asking.
            if (turn.state != was && (turn.state == "done" || turn.state == "error") && (was == "working" || was == "needs_approval"))
                Raise(m.agent, turn.state);
        }

        // Takes in the list of requests waiting for the user. True if one is new.
        static bool NewRequest(Turn turn, Approval[] approvals)
        {
            bool fresh = false;
            turn.asking = approvals != null && approvals.Length > 0;
            if (turn.asking)
                foreach (Approval approval in approvals)
                    if (approval != null && turn.asked.Add(approval.id ?? "")) fresh = true;
            return fresh;
        }

        static bool StillTrue(Turn turn, string news)
        {
            return news == "needs_approval" ? turn.asking : turn.state == news;
        }

        void Raise(string agentName, string news)
        {
            if (!Wanted(agentName, news)) return;
            pending.RemoveAll(p => p.agent == agentName);
            pending.Add(new Pending { agent = agentName, state = news, at = Time.unscaledTime + Settle });
        }

        static void Note(Turn turn, int id, string kind, string text, string title, string status)
        {
            if (kind == "user")
            {
                if (id <= turn.promptId) return;
                turn.promptId = id;
                turn.started = true;
                turn.saidId = int.MinValue;
                turn.said.Length = 0;
                turn.tools.Clear();
            }
            else if (kind == "agent")
            {
                if (string.IsNullOrEmpty(text) || id < turn.saidId) return;
                if (id != turn.saidId) { turn.saidId = id; turn.said.Length = 0; }
                // Only the start of a reply is shown.
                if (turn.said.Length < 4 * SaidChars) turn.said.Append(text);
            }
            else if (kind == "tool")
            {
                if (turn.started && id < turn.promptId) return; // a late word on an earlier turn
                if (!turn.tools.TryGetValue(id, out Tool tool)) turn.tools[id] = tool = new Tool();
                if (!string.IsNullOrEmpty(title)) tool.title = title;
                if (!string.IsNullOrEmpty(status)) tool.status = status;
            }
        }

        // --- whether to say it --------------------------------------------------------

        static bool ScreenOpen =>
            (Home.Instance != null && Home.Instance.IsOpen) || (Away.Instance != null && Away.Instance.IsOpen);

        bool Wanted(string agentName, string state)
        {
            if (!On || ScreenOpen || agentName == GuideOrb.GuideName) return false;
            return state == "needs_approval" || !TeamLinks.IsWorker(agentName);
        }

        AgentView View(string agentName)
        {
            foreach (AgentView view in field.Views)
                if (view != null && view.AgentName == agentName) return view;
            return null;
        }

        // Selected and straight enough ahead that the user is looking at it.
        bool Watched(string agentName)
        {
            if (AgentSelector.Instance == null || AgentSelector.Instance.SelectedName != agentName || head == null) return false;
            AgentView view = View(agentName);
            if (view == null) return false;
            Vector3 to = view.transform.position - head.position, look = head.forward;
            to.y = 0f;
            look.y = 0f;
            return Vector3.Angle(look, to) < InFront;
        }

        // --- the cards ----------------------------------------------------------------

        void Add(string agentName, string news)
        {
            if (!turns.TryGetValue(agentName, out Turn turn)) return;
            AgentView view = View(agentName);
            if (view == null) return;

            for (int i = cards.Count - 1; i >= 0; i--) if (cards[i].agent == agentName) Remove(cards[i]);
            // Room for it: the oldest goes, but one still asking is kept if another can go.
            while (cards.Count >= MaxCards)
            {
                int old = cards.FindIndex(c => c.state != "needs_approval");
                Remove(cards[old < 0 ? 0 : old]);
            }

            string what;
            Color color;
            switch (news)
            {
                case "needs_approval": what = " needs an answer"; color = NeedsText; break;
                case "error": what = " hit an error"; color = FailedText; break;
                default: what = " finished"; color = FinishedText; break;
            }

            // What it last said in this turn; failing that, what it wants or what went wrong.
            string said = Shorten(turn.said.ToString(), SaidChars);
            if (said.Length == 0 && news == "needs_approval" && view.Approvals != null && view.Approvals.Length > 0)
                said = Shorten("Asks to: " + view.Approvals[0].title, SaidChars);
            if (said.Length == 0 && news == "error") said = Shorten(turn.detail, SaidChars);
            string count = Count(turn);

            var card = new Card { agent = agentName, state = news };
            card.height = 2f * Margin + TitleHeight + (said.Length > 0 ? SaidHeight : 0f) + (count.Length > 0 ? CountHeight : 0f) + 0.008f + ButtonHeight;
            if (stack == null)
            {
                stack = new GameObject("Notices").transform;
                stack.SetParent(field.content, false);
            }
            card.root = new GameObject("Notice " + agentName).transform;
            card.root.SetParent(stack, false);
            Ui.Panel(card.root, W, card.height, Ui.Accent);
            Transform background = card.root.Find("Background");
            if (background != null) card.surface = background.GetComponent<Renderer>().sharedMaterial;

            float inner = W - 2f * Margin;
            float y = card.height / 2f - Margin;
            TextMeshPro title = Line(card, ref y, inner, TitleHeight, agentName + what, 0.12f, color);
            title.fontStyle = FontStyles.Bold;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            if (said.Length > 0) Line(card, ref y, inner, SaidHeight, said, 0.082f, Ui.Text).alignment = TextAlignmentOptions.TopLeft;
            if (count.Length > 0) Line(card, ref y, inner, CountHeight, count, 0.074f, Ui.Dim);

            float buttonsY = -card.height / 2f + Margin + ButtonHeight / 2f;
            card.buttons.Add(Ui.Button(card.root, new Vector3(-inner / 2f + ButtonWidth / 2f, buttonsY, -0.003f), ButtonWidth, ButtonHeight, "Go", () => Go(card), 0.09f, null, Ui.Good));
            card.buttons.Add(Ui.Button(card.root, new Vector3(-inner / 2f + ButtonWidth * 1.5f + 0.01f, buttonsY, -0.003f), ButtonWidth, ButtonHeight, "Dismiss", () => Remove(card), 0.09f));

            cards.Add(card);
        }

        // One line (or block) of text, placed under the one before it.
        static TextMeshPro Line(Card card, ref float y, float width, float height, string text, float fontSize, Color color)
        {
            TextMeshPro label = Ui.Label(card.root, new Vector3(0f, y - height / 2f, -0.002f), width, height, text, fontSize, color, TextAlignmentOptions.MidlineLeft);
            label.parseCtrlCharacters = false; // a Windows path is text, not line breaks
            label.overflowMode = TextOverflowModes.Ellipsis;
            card.texts.Add(label);
            y -= height;
            return label;
        }

        void Go(Card card)
        {
            if (AgentSelector.Instance == null || InputFocus.Taken) return;
            string agentName = card.agent;
            Remove(card);
            // As the dock does it: a worker comes forward by its lead.
            field.Face(TeamLinks.LeadOf(agentName) ?? agentName);
            AgentSelector.Instance.SelectByName(agentName);
        }

        void Remove(Card card)
        {
            if (!cards.Remove(card)) return;
            if (card.root != null)
            {
                card.root.gameObject.SetActive(false); // takes its buttons out of play now
                Destroy(card.root.gameObject);
            }
            if (card.surface != null) Destroy(card.surface);
            anchored &= cards.Count > 0;
        }

        void RemoveAll()
        {
            pending.Clear();
            while (cards.Count > 0) Remove(cards[0]);
        }

        // --- the words ------------------------------------------------------------------

        // One run of plain text, cut at a word to about `most` characters.
        static string Shorten(string s, int most)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            bool space = false;
            foreach (char c in s)
            {
                if (char.IsWhiteSpace(c)) { space = sb.Length > 0; continue; }
                if (c == '*' || c == '`' || c == '#') continue; // markdown's marks say nothing here
                if (space) { sb.Append(' '); space = false; }
                switch (c)
                {
                    case '‘': case '’': sb.Append('\''); break;
                    case '“': case '”': sb.Append('"'); break;
                    case '–': case '—': sb.Append('-'); break;
                    case '…': sb.Append("..."); break;
                    case '•': sb.Append('-'); break;
                    default: sb.Append(c); break;
                }
            }
            string text = sb.ToString();
            if (text.Length <= most) return text;
            int cut = text.LastIndexOf(' ', most - 3);
            if (cut < most / 2) cut = most - 3; // one very long word, such as a path
            return text.Substring(0, cut).TrimEnd(' ', ',', ';', ':', '.') + "...";
        }

        // "edited 3 files, ran 2 commands", or nothing. The output entries do not
        // say what kind of tool ran, so this goes by the titles Claude's adapter
        // gives: "Edit <file>", "Write <file>", and for a command the command.
        static string Count(Turn turn)
        {
            if (!turn.started) return ""; // the start of the turn is not known
            var files = new HashSet<string>();
            int commands = 0;
            foreach (Tool tool in turn.tools.Values)
            {
                if (tool.status != "completed") continue;
                if (tool.title.StartsWith("Edit ") || tool.title.StartsWith("Write ")) files.Add(tool.title.Substring(tool.title.IndexOf(' ') + 1));
                else if (IsCommand(tool.title)) commands++;
            }
            string edited = files.Count == 0 ? "" : "edited " + files.Count + (files.Count == 1 ? " file" : " files");
            string ran = commands == 0 ? "" : "ran " + commands + (commands == 1 ? " command" : " commands");
            return edited.Length > 0 && ran.Length > 0 ? edited + ", " + ran : edited + ran;
        }

        // Other tools are titled with a capital ("Read ...", "Fetch ..."), a
        // search as "grep ...", and an outside tool as "server: tool". A command
        // starts with a program or shell syntax, or is a PowerShell cmdlet.
        static bool IsCommand(string title)
        {
            if (title.Length == 0 || title.StartsWith("grep ") || title.StartsWith("mcp__")) return false;
            int space = title.IndexOf(' ');
            string first = space < 0 ? title : title.Substring(0, space);
            if (first.Length == 0 || first.EndsWith(":")) return false;
            return char.IsLower(first[0]) || "./$&\"'(".IndexOf(first[0]) >= 0 || first.IndexOf('=') > 0
                || Regex.IsMatch(first, "^[A-Z][a-z]+-[A-Z]");
        }

        // --- showing them -----------------------------------------------------------------

        void LateUpdate()
        {
            if (head == null)
            {
                if (Camera.main == null) return;
                head = Camera.main.transform;
            }

            for (int i = 0; i < pending.Count; i++)
            {
                Pending next = pending[i];
                if (Time.unscaledTime < next.at) continue;
                pending.RemoveAt(i--);
                // Asked again: a screen may have opened, or the team been reported.
                if (Wanted(next.agent, next.state) && !Watched(next.agent)) Add(next.agent, next.state);
            }
            if (cards.Count == 0) return;

            // A menu, the home screen or "While you were out" has the user's
            // attention: the cards wait behind the scenes, and so does their time.
            bool covered = ScreenOpen || (Menus.Instance != null && Menus.Instance.IsOpen);
            // Capped, so that waking from a pause does not use up a card's time at once.
            float step = Mathf.Min(Time.unscaledDeltaTime, 0.25f);

            for (int i = cards.Count - 1; i >= 0; i--)
            {
                Card card = cards[i];
                bool asking = card.state == "needs_approval";
                bool watched = Watched(card.agent);
                if (watched && !asking) { Remove(card); continue; } // seen for itself
                bool show = !covered && !watched;
                if (card.root.gameObject.activeSelf != show) card.root.gameObject.SetActive(show);
                if (!show || asking) continue;
                // Aimed at, it stays, and a fading one comes back.
                if (Aimed(card)) card.age = 0f;
                else card.age += step;
                if (card.age >= Lasts + FadeSeconds) Remove(card);
                else Fade(card, 1f - Mathf.Clamp01((card.age - Lasts) / FadeSeconds));
            }

            Place();
        }

        static bool Aimed(Card card)
        {
            Vector3 origin = card.root.InverseTransformPoint(Pointer.Origin);
            Vector3 direction = card.root.InverseTransformDirection(Pointer.Direction);
            if (Mathf.Abs(direction.z) < 0.0001f) return false;
            float along = -origin.z / direction.z;
            if (along <= 0f) return false;
            Vector3 at = origin + direction * along;
            return Mathf.Abs(at.x) <= W / 2f && Mathf.Abs(at.y) <= card.height / 2f;
        }

        static void Fade(Card card, float alpha)
        {
            if (card.surface != null)
            {
                Tint(card.surface, Ui.BaseColor, Ui.PanelFill.a * alpha);
                Tint(card.surface, Ui.BottomColor, Ui.PanelBottom.a * alpha);
            }
            foreach (TextMeshPro text in card.texts) text.alpha = alpha;
            // A button repaints itself every frame from these.
            foreach (UiButton button in card.buttons)
            {
                button.Fill.a = alpha;
                button.TextColor.a = alpha;
            }
        }

        static void Tint(Material material, int property, float alpha)
        {
            if (!material.HasProperty(property)) return;
            Color color = material.GetColor(property);
            color.a = alpha;
            material.SetColor(property, color);
        }

        // Puts the stack above the dock, to one side of where the user faces, and
        // never across the selected terminal.
        void Place()
        {
            Transform content = field.content;
            Vector3 eye = content.InverseTransformPoint(head.position);
            Vector3 look = content.InverseTransformDirection(head.forward);
            float yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;

            // Follow a user who has turned well away, but not one turning to the cards.
            if (!anchored || (eye - placedHead).magnitude > 0.35f
                || (Mathf.Abs(Mathf.DeltaAngle(anchorYaw, yaw)) > Turned && Mathf.Abs(Mathf.DeltaAngle(anchorYaw + placedOffset, yaw)) > Aside))
            {
                anchored = true;
                anchorYaw = yaw;
                placedHead = eye;
            }

            float offset = Offset(placedHead, anchorYaw);
            placedOffset = offset;
            Vector3 direction = Quaternion.Euler(0f, anchorYaw + offset, 0f) * Vector3.forward;

            // The bottom edge is just above the dock as the eye sees it.
            Vector3 toDock = DockTop - placedHead;
            float level = Mathf.Max(0.2f, new Vector2(toDock.x, toDock.z).magnitude);
            float bottom = Mathf.Clamp(placedHead.y + Distance * (toDock.y / level + 0.025f), DockTop.y + 0.03f, 1.2f);
            Vector3 foot = new Vector3(placedHead.x, bottom, placedHead.z) + direction * Distance;

            float height = -CardGap;
            foreach (Card card in cards) if (card.root.gameObject.activeSelf) height += card.height + CardGap;
            if (height <= 0f) return;
            Quaternion facing = Quaternion.LookRotation(foot + Vector3.up * (height / 2f) - placedHead, Vector3.up);
            stack.localPosition = foot;
            stack.localRotation = facing;

            // Newest at the bottom.
            float y = 0f;
            for (int i = cards.Count - 1; i >= 0; i--)
            {
                Card card = cards[i];
                if (!card.root.gameObject.activeSelf) continue;
                card.root.localPosition = new Vector3(0f, y + card.height / 2f, 0f);
                y += card.height + CardGap;
            }
        }

        // How far to the side the stack goes, in degrees from `yaw`: the usual
        // place on the right, unless the selected terminal is there; then just
        // past whichever of its edges is nearer the usual places.
        float Offset(Vector3 eye, float yaw)
        {
            string selected = AgentSelector.Instance != null ? AgentSelector.Instance.SelectedName : null;
            AgentView view = selected != null ? View(selected) : null;
            if (view == null) return Aside;

            // The terminal with the buttons beside it (AgentBar).
            float half = view.Size.x / 2f + 0.075f;
            float middle = Azimuth(eye, view.transform.position) - yaw;
            float spread = 0f;
            for (int side = -1; side <= 1; side += 2)
                spread = Mathf.Max(spread, Mathf.Abs(Mathf.DeltaAngle(middle + yaw, Azimuth(eye, view.transform.TransformPoint(side * half, 0f, 0f)))));
            float keep = spread + Mathf.Atan2(W / 2f, Distance) * Mathf.Rad2Deg + Clear;

            middle = Mathf.DeltaAngle(0f, middle);
            if (Mathf.Abs(Mathf.DeltaAngle(middle, Aside)) >= keep) return Aside;
            if (Mathf.Abs(Mathf.DeltaAngle(middle, -Aside)) >= keep) return -Aside;
            float right = Mathf.DeltaAngle(0f, middle + keep), left = Mathf.DeltaAngle(0f, middle - keep);
            return Mathf.Abs(right) <= Mathf.Abs(left) ? right : left;
        }

        float Azimuth(Vector3 eye, Vector3 worldPoint)
        {
            Vector3 to = field.content.InverseTransformPoint(worldPoint) - eye;
            return Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
        }
    }
}
