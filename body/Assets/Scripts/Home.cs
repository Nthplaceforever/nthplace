using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nthplace
{
    // The home screen: the one place to start from. It opens by itself when the
    // room is empty, from the Home button on the dock, and when the guide's
    // shape is selected.
    //
    //   Start coding    pick a project from the menu (HomeProjects.cs), say what
    //                   should be done, choose one agent or a team, and it
    //                   starts. No names or folder paths to type. New project
    //                   in that menu makes an empty one from a name alone.
    //   Learn           a short tutorial.
    //   Ask the guide   talk to the guide agent instead.
    //
    // Every button can be pressed by looking at it and pinching. The keyboard
    // works too: arrows move, Enter presses, Esc goes back; letters type.
    public partial class Home : MonoBehaviour
    {
        public static Home Instance { get; private set; }

        const float W = 0.92f, H = 0.6f;
        const float Distance = 1.15f, Drop = 0.04f;
        const float Margin = 0.03f;
        const int Columns = 2;

        enum Screen { Main, Projects, NewProject, Goal, Tutorial }

        [Serializable] class ReportRequest { public string type = "report"; public string kind; public string agent = ""; }
        [Serializable] class ReportReply { public string kind; public string title; public string text; }
        [Serializable] class AddAgentMessage { public string type = "add_agent"; public string name; public string cwd; public bool own_copy; public string role = ""; public string kind = "claude"; }
        [Serializable] class PromptMessage { public string type = "prompt"; public string agent; public string text; }

        // rank: its place in the brain's list, most recent first.
        class Project { public string name, path; public int rank, agents; }
        class Pending { public string agent, text; public bool lead, busy; public int turns; public float since, seenAt, readyAt; }

        AgentField field;
        BrainClient brain;
        Transform head, root, content;
        Keyboard keyboard;
        TextMeshPro title, subtitle, status, typedLabel;
        Screen screen;
        bool open, releaseFocus, sawSnapshot, autoOpened;
        int openedFrame;

        readonly List<UiButton> nav = new List<UiButton>();
        int focus;
        UiButton lastHot;
        int navColumns = 1;

        readonly List<Project> projects = new List<Project>();
        readonly List<Project> shown = new List<Project>();
        readonly StringBuilder filter = new StringBuilder();
        int page, projectPages = 1;
        Project chosen;
        readonly StringBuilder goal = new StringBuilder();
        bool team;
        UiButton soloButton, teamButton;
        // The agent program ("kind" on add_agent). The brain refuses a lead that
        // is not Claude Code, so A team is switched off for the others.
        static readonly string[] Programs = { "claude", "gemini", "kiro" };
        static readonly string[] ProgramNames = { "Claude Code", "Gemini", "Kiro" };
        const string TeamSub = "Works in copies, asks nothing. You approve the result.";
        const string TeamSubNotHere = "Needs Claude Code: Gemini and Kiro cannot lead a team yet.";
        int program;
        readonly UiButton[] programButtons = new UiButton[3];
        int tutorialPage;

        readonly List<Pending> pending = new List<Pending>();
        string selectWhenThere;
        float selectUntil;

        public bool IsOpen => open;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<Home>() == null)
                agentField.gameObject.AddComponent<Home>();
        }

        void Awake()
        {
            Instance = this;
            field = GetComponent<AgentField>();
            brain = field.brain;
            Ui.Ready(field);

            root = new GameObject("Home").transform;
            Ui.Panel(root, W, H, Ui.Accent);
            title = Ui.Label(root, new Vector3(-0.06f, H / 2f - 0.05f, -0.002f), W - 2f * Margin - 0.12f, 0.07f, "Nthplace", 0.27f, Ui.Accent, TextAlignmentOptions.MidlineLeft);
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.overflowMode = TextOverflowModes.Ellipsis;
            title.fontStyle = FontStyles.Bold;
            subtitle = Ui.Label(root, new Vector3(0f, H / 2f - 0.105f, -0.002f), W - 2f * Margin, 0.05f, "", 0.13f, Ui.Dim, TextAlignmentOptions.MidlineLeft);
            subtitle.textWrappingMode = TextWrappingModes.NoWrap;
            subtitle.overflowMode = TextOverflowModes.Ellipsis;
            status = Ui.Label(root, new Vector3(0f, -H / 2f + 0.026f, -0.002f), W - 2f * Margin, 0.04f, "", 0.085f, Ui.Dim, TextAlignmentOptions.MidlineLeft);
            status.textWrappingMode = TextWrappingModes.NoWrap;
            status.overflowMode = TextOverflowModes.Ellipsis;
            Ui.Button(root, new Vector3(W / 2f - Margin - 0.05f, H / 2f - 0.055f, -0.003f), 0.1f, 0.05f, "Close", Close, 0.1f);
            content = new GameObject("Content").transform;
            content.SetParent(root, false);
            root.gameObject.SetActive(false);
        }

        void OnEnable()
        {
            if (brain == null) return;
            brain.ReportReceived += OnReport;
            brain.MessageReceived += OnMessage;
        }

        void OnDisable()
        {
            if (brain != null) { brain.ReportReceived -= OnReport; brain.MessageReceived -= OnMessage; }
            if (keyboard != null) keyboard.onTextInput -= OnText;
            keyboard = null;
            InputFocus.Release(this);
        }

        void OnMessage(BrainMessage m)
        {
            if (m.type == "project") { OnProjectMade(m); return; }
            if (m.type != "snapshot") return;
            sawSnapshot = true;
            NoteAgents(m);
        }

        // --- opening and closing -----------------------------------------------

        public void Open()
        {
            Show(Screen.Main);
        }

        public void OpenTutorial()
        {
            tutorialPage = 0;
            Show(Screen.Tutorial);
        }

        public void OpenProjects()
        {
            filter.Clear();
            page = 0;
            Show(Screen.Projects);
        }

        void Show(Screen next)
        {
            if (!open)
            {
                open = true;
                openedFrame = Time.frameCount;
                Place();
                root.gameObject.SetActive(true);
                Ui.Sound(Sounds.Select, 0.35f);
            }
            releaseFocus = false;
            InputFocus.Take(this);
            screen = next;
            if (next == Screen.Projects || next == Screen.Main) brain.Send(JsonUtility.ToJson(new ReportRequest { kind = "folders" }));
            Rebuild();
        }

        public void Close()
        {
            if (!open) return;
            open = false;
            root.gameObject.SetActive(false);
            releaseFocus = true;
            Ui.Sound(Sounds.Deselect, 0.35f);
            // The guide was selected to get here; let go of it so it is a bare shape again.
            if (!GuideOrb.Talking && AgentSelector.Instance != null && AgentSelector.Instance.SelectedName == GuideOrb.GuideName)
                AgentSelector.Instance.SelectByName(null);
        }

        // In front of the user, level, wherever they are facing.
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

        // --- building each screen ------------------------------------------------

        void Clear()
        {
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                GameObject child = content.GetChild(i).gameObject;
                child.SetActive(false); // takes its buttons out of play now; Destroy waits for the end of the frame
                Destroy(child);
            }
            nav.Clear();
            typedLabel = null;
            whereLabel = null;
            createButton = null;
            soloButton = teamButton = null;
            for (int i = 0; i < programButtons.Length; i++) programButtons[i] = null;
            lastHot = null;
        }

        UiButton Add(Vector3 position, float width, float height, string text, Action onClick, float fontSize = 0.14f, string sub = null, Color? fill = null, bool navigable = true)
        {
            position.z = -0.003f;
            UiButton button = Ui.Button(content, position, width, height, text, onClick, fontSize, sub, fill);
            if (navigable) nav.Add(button);
            return button;
        }

        void Rebuild()
        {
            Clear();
            focus = 0;
            navColumns = 1;
            switch (screen)
            {
                case Screen.Main: BuildMain(); break;
                case Screen.Projects: BuildProjects(); break;
                case Screen.NewProject: BuildNewProject(); break;
                case Screen.Goal: BuildGoal(); break;
                case Screen.Tutorial: BuildTutorial(); break;
            }
        }

        void BuildMain()
        {
            title.text = "Nthplace";
            subtitle.text = "What would you like to do?";
            float tileWidth = 0.27f, tileHeight = 0.26f, y = 0.0f;
            UiButton start = Add(new Vector3(-0.295f, y, 0f), tileWidth, tileHeight, "Start coding", OpenProjects, 0.17f, "Pick a project and say what you want done", Ui.Good);
            UiButton learn = Add(new Vector3(0f, y, 0f), tileWidth, tileHeight, "Learn the basics", OpenTutorial, 0.17f, "A two minute tour of how this works");
            UiButton ask = Add(new Vector3(0.295f, y, 0f), tileWidth, tileHeight, "Ask the guide", AskGuide, 0.17f, "Not sure where to start? Talk it through");
            start.WrapSub(); learn.WrapSub(); ask.WrapSub();
            Add(new Vector3(-0.295f, -0.2f, 0f), tileWidth, 0.055f, "All commands", () => { Close(); if (Menus.Instance != null) Menus.Instance.OpenPalette(); }, 0.1f);
            Add(new Vector3(0f, -0.2f, 0f), tileWidth, 0.055f, "Bring agents in front", () => { Close(); if (Recenter.Instance != null) Recenter.Instance.Now(); }, 0.1f);
            Add(new Vector3(0.295f, -0.2f, 0f), tileWidth, 0.055f, "Close", Close, 0.1f);
            navColumns = 3;
            focus = PlayerPrefs.GetInt(GuideOrb.TutorialSeenKey, 0) == 0 ? 1 : 0;
        }

        void Choose(Project project)
        {
            chosen = project;
            goal.Clear();
            Show(Screen.Goal);
        }

        void BuildGoal()
        {
            title.text = chosen.name;
            subtitle.text = "What should be done?  Type it, then press Enter.  (Tab switches between one agent and a team.)";
            float boxWidth = W - 2f * Margin, boxHeight = 0.13f, boxY = 0.085f;
            // A well to type in: darker than the panel, with a soft edge.
            Ui.Rounded(content, new Vector3(0f, boxY, -0.002f), boxWidth, boxHeight, Ui.Inset, 0.014f, 0.0012f, new Color(1f, 1f, 1f, 0.16f), 2994, out _, "Goal box");
            typedLabel = Ui.Label(content, new Vector3(0f, boxY, -0.0035f), boxWidth - 0.03f, boxHeight - 0.02f, "", 0.13f, Ui.Text, TextAlignmentOptions.TopLeft);

            float y = -0.045f;
            soloButton = Add(new Vector3(-0.218f, y, 0f), 0.425f, 0.085f, "One agent", () => { team = false; }, 0.13f, "Works directly in your code. Asks before every change.");
            teamButton = Add(new Vector3(0.218f, y, 0f), 0.425f, 0.085f, "A team", () => { if (program == 0) team = true; }, 0.13f, TeamSub);

            // Which program runs the agent: a row of three, the one chosen lit.
            float programY = -0.13f;
            Ui.Label(content, new Vector3(-0.36f, programY, -0.003f), 0.14f, 0.05f, "Program", 0.1f, Ui.Dim, TextAlignmentOptions.MidlineLeft);
            for (int i = 0; i < Programs.Length; i++)
            {
                int which = i;
                programButtons[i] = Add(new Vector3(-0.17f + 0.21f * i, programY, 0f), 0.2f, 0.05f, ProgramNames[i], () => PickProgram(which), 0.1f);
            }

            float bottom = -0.205f;
            Add(new Vector3(-0.36f, bottom, 0f), 0.14f, 0.06f, "Back", OpenProjectsKeep, 0.1f);
            Add(new Vector3(0.3f, bottom, 0f), 0.26f, 0.06f, "Start", Launch, 0.14f, null, Ui.Good);
            navColumns = 2;
            focus = nav.Count - 1;
            PickProgram(program);
            ShowGoal();
        }

        void PickProgram(int which)
        {
            program = Mathf.Clamp(which, 0, Programs.Length - 1);
            if (program != 0) team = false;
            if (teamButton == null) return;
            teamButton.Interactable = program == 0;
            teamButton.Set("A team", program == 0 ? TeamSub : TeamSubNotHere);
        }

        void OpenProjectsKeep()
        {
            Show(Screen.Projects);
        }

        void ShowGoal()
        {
            if (typedLabel == null) return;
            typedLabel.text = goal.Length == 0 ? "_\n\n(Leave it empty to just start the agent and talk to it afterwards.)" : Ui.Clean(goal.ToString()) + "_";
            typedLabel.color = goal.Length == 0 ? Ui.Dim : Ui.Text;
        }

        void BuildTutorial()
        {
            string[][] pages = Tutorial.Pages;
            tutorialPage = Mathf.Clamp(tutorialPage, 0, pages.Length - 1);
            title.text = pages[tutorialPage][0];
            subtitle.text = "The basics   " + (tutorialPage + 1) + " of " + pages.Length;
            Ui.Label(content, new Vector3(0f, 0.0f, -0.003f), W - 2f * Margin - 0.02f, 0.33f, pages[tutorialPage][1], 0.125f, Ui.Text, TextAlignmentOptions.TopLeft);
            float bottom = -0.215f;
            Add(new Vector3(-0.36f, bottom, 0f), 0.14f, 0.06f, "Back", () => { if (tutorialPage == 0) Show(Screen.Main); else { tutorialPage--; Rebuild(); } }, 0.1f);
            bool last = tutorialPage == pages.Length - 1;
            Add(new Vector3(0.3f, bottom, 0f), 0.26f, 0.06f, last ? "Done" : "Next", NextPage, 0.14f, null, Ui.Good);
            navColumns = 2;
            focus = 1;
        }

        void NextPage()
        {
            if (tutorialPage >= Tutorial.Pages.Length - 1)
            {
                PlayerPrefs.SetInt(GuideOrb.TutorialSeenKey, 1);
                PlayerPrefs.Save();
                Show(Screen.Main);
                return;
            }
            tutorialPage++;
            Rebuild();
        }

        // --- actions ---------------------------------------------------------------

        void AskGuide()
        {
            GuideOrb.Talking = true;
            bool there = false;
            foreach (AgentView view in field.Views) if (view != null && view.AgentName == GuideOrb.GuideName) there = true;
            if (!there) brain.Send("{\"type\":\"guide\"}");
            selectWhenThere = GuideOrb.GuideName;
            selectUntil = Time.unscaledTime + 20f;
            Close();
            field.Flash("Tell the guide what you want to work on, then press Enter.", 8f);
        }

        bool Exists(string agentName)
        {
            foreach (AgentView view in field.Views) if (view != null && view.AgentName == agentName) return true;
            foreach (Pending waiting in pending) if (waiting.agent == agentName) return true;
            return false;
        }

        string NameFor(string project, bool lead)
        {
            var sb = new StringBuilder();
            foreach (char c in project.ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_') sb.Append(c);
                else if (c == ' ' || c == '.') sb.Append('-');
                if (sb.Length >= 20) break;
            }
            string stem = sb.ToString().Trim('-');
            if (stem.Length == 0) stem = "agent";
            if (lead) stem += "-lead";
            if (!Exists(stem)) return stem;
            for (int i = 2; i < 100; i++) if (!Exists(stem + "-" + i)) return stem + "-" + i;
            return stem + "-" + UnityEngine.Random.Range(100, 999);
        }

        void Launch()
        {
            if (chosen == null) return;
            if (!brain.Connected) { field.Flash("Not connected to your PC yet.", 4f); return; }
            if (program != 0) team = false; // the brain refuses a lead that is not Claude Code
            string agent = NameFor(chosen.name, team);
            brain.Send(JsonUtility.ToJson(new AddAgentMessage { name = agent, cwd = chosen.path, own_copy = false, role = team ? "lead" : "", kind = Programs[program] }));
            string text = goal.ToString().Trim();
            if (text.Length > 0) pending.Add(new Pending { agent = agent, text = team ? "Goal: " + text : text, lead = team, since = Time.unscaledTime });
            selectWhenThere = agent;
            selectUntil = Time.unscaledTime + 30f;
            Close();
            field.Flash(team ? "Starting the team's lead in " + chosen.name + ". It reads its brief first, then gets your goal." : "Starting " + agent + (program != 0 ? " (" + ProgramNames[program] + ")" : "") + " in " + chosen.name + "...", team ? 8f : 5f);
        }

        AgentView Find(string agentName)
        {
            foreach (AgentView view in field.Views) if (view != null && view.AgentName == agentName) return view;
            return null;
        }

        // Sends each waiting task once its agent is there and ready for it. A
        // lead reads its brief first, so its goal waits for that turn to end.
        void SendPending()
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                Pending waiting = pending[i];
                float age = Time.unscaledTime - waiting.since;
                if (age > 240f) { pending.RemoveAt(i); field.Flash(waiting.agent + " did not start. Try again from Home.", 6f); continue; }
                AgentView view = Find(waiting.agent);
                if (view == null) continue;
                if (waiting.seenAt == 0f) waiting.seenAt = Time.unscaledTime;
                if (view.State == "working" || view.State == "needs_approval") { waiting.busy = true; waiting.readyAt = 0f; continue; }
                if (view.State != "idle" && view.State != "done") continue;
                if (waiting.busy) { waiting.busy = false; waiting.turns++; }
                // A new agent is busy once while it starts. A lead is then busy a
                // second time reading its brief; its goal must come after that.
                float seen = Time.unscaledTime - waiting.seenAt;
                if (waiting.turns < (waiting.lead ? 2 : 1) && seen < (waiting.lead ? 45f : 6f)) continue;
                if (waiting.readyAt == 0f) { waiting.readyAt = Time.unscaledTime + 1.5f; continue; }
                if (Time.unscaledTime < waiting.readyAt) continue;
                brain.Send(JsonUtility.ToJson(new PromptMessage { agent = waiting.agent, text = waiting.text }));
                view.Play(Sounds.Send);
                pending.RemoveAt(i);
            }
        }

        void OnReport(string json)
        {
            ReportReply reply;
            try { reply = JsonUtility.FromJson<ReportReply>(json); }
            catch (Exception) { return; }
            if (reply != null && reply.kind == "projects_folder") { OnProjectsFolder(reply.text); return; }
            if (reply == null || reply.kind != "folders") return;
            projects.Clear();
            foreach (string line in (reply.text ?? "").Replace("\r", "").Split('\n'))
            {
                string[] parts = line.Split('\t');
                if (parts.Length < 2 || parts[1].Length == 0) continue;
                projects.Add(new Project { name = parts[0], path = parts[1] });
            }
            if (open && screen == Screen.Projects) RefreshProjects();
        }

        // --- input -------------------------------------------------------------------

        void OnText(char c)
        {
            if (!open || Time.frameCount <= openedFrame) return;
            if (keyboard != null && (keyboard.ctrlKey.isPressed || keyboard.altKey.isPressed)) return;
            bool enter = c == '\r' || c == '\n';
            bool printable = c >= ' ' && c != 127;

            if (screen == Screen.Goal)
            {
                if (enter) { Launch(); return; }
                if (c == '\b') { if (goal.Length > 0) goal.Length--; }
                else if (printable && goal.Length < 1500) goal.Append(c);
                Ui.Sound(Sounds.Key, 0.2f);
                ShowGoal();
                return;
            }
            if (screen == Screen.NewProject)
            {
                if (enter) { CreateProject(); return; }
                if (c == '\b') { if (newName.Length > 0) newName.Length--; }
                else if (printable && newName.Length < NameLength) newName.Append(c);
                Ui.Sound(Sounds.Key, 0.2f);
                newProblem = null;
                ShowNewProject();
                return;
            }
            if (screen == Screen.Projects)
            {
                if (enter)
                {
                    string typed = filter.ToString().Trim();
                    if (shown.Count == 0 && typed.Length > 2 && typed.IndexOfAny(new[] { ':', '\\', '/' }) >= 0) { Choose(new Project { name = LeafOf(typed), path = typed }); return; }
                    PressFocused();
                    return;
                }
                if (c == '\b') { if (filter.Length == 0) return; filter.Length--; }
                else if (printable && filter.Length < 80) filter.Append(c);
                else return;
                Ui.Sound(Sounds.Key, 0.2f);
                page = 0;
                Rebuild();
                return;
            }
            if (enter || c == ' ') PressFocused();
        }

        static string LeafOf(string path)
        {
            string trimmed = path.Replace('\\', '/').TrimEnd('/');
            int cut = trimmed.LastIndexOf('/');
            return cut >= 0 && cut < trimmed.Length - 1 ? trimmed.Substring(cut + 1) : trimmed;
        }

        void PressFocused()
        {
            if (nav.Count == 0) return;
            UiButton button = nav[Mathf.Clamp(focus, 0, nav.Count - 1)];
            if (!button.Interactable) return;
            Ui.Sound(Sounds.Select, 0.45f);
            button.Click();
        }

        void Back()
        {
            if (screen == Screen.Goal || screen == Screen.NewProject) Show(Screen.Projects);
            else if (screen == Screen.Projects && filter.Length > 0) { filter.Clear(); page = 0; Rebuild(); }
            else if (screen == Screen.Main) Close();
            else Show(Screen.Main);
        }

        void Update()
        {
            if (head == null && Camera.main != null) head = Camera.main.transform;
            if (Keyboard.current != keyboard)
            {
                if (keyboard != null) keyboard.onTextInput -= OnText;
                keyboard = Keyboard.current;
                if (keyboard != null) keyboard.onTextInput += OnText;
            }
            if (releaseFocus) { releaseFocus = false; InputFocus.Release(this); }
            SendPending();
            WaitForProject();

            // Select an agent the user just asked for, once it is in the room.
            if (selectWhenThere != null)
            {
                if (Time.unscaledTime > selectUntil) selectWhenThere = null;
                else if (!open && Find(selectWhenThere) != null && AgentSelector.Instance != null && !InputFocus.Taken)
                {
                    AgentSelector.Instance.SelectByName(selectWhenThere);
                    selectWhenThere = null;
                }
            }

            // An empty room: open by itself, once, so there is somewhere to start.
            if (!autoOpened && sawSnapshot && !open && head != null && Time.timeSinceLevelLoad > 2f)
            {
                autoOpened = true;
                bool empty = true;
                foreach (AgentView view in field.Views) if (view != null && view.AgentName != GuideOrb.GuideName) empty = false;
                if (empty && !InputFocus.Taken) Open();
            }

            if (!open) return;
            // Done here, not as the message arrives, so the agents are in the room by now.
            if (projectsStale && screen == Screen.Projects) RefreshProjects();
            status.text = brain.Connected ? Summary() : Ui.Clean((brain.Status ?? "Not connected").Replace('\n', ' '));

            // Looking at a button moves the keyboard's place to it, so Enter and a pinch agree.
            if (Ui.Hot != lastHot)
            {
                lastHot = Ui.Hot;
                int at = lastHot != null ? nav.IndexOf(lastHot) : -1;
                if (at >= 0) focus = at;
            }
            if (keyboard != null && Time.frameCount > openedFrame)
            {
                if (keyboard.escapeKey.wasPressedThisFrame) { Back(); return; }
                int dx = (keyboard.rightArrowKey.wasPressedThisFrame ? 1 : 0) - (keyboard.leftArrowKey.wasPressedThisFrame ? 1 : 0);
                int dy = (keyboard.downArrowKey.wasPressedThisFrame ? 1 : 0) - (keyboard.upArrowKey.wasPressedThisFrame ? 1 : 0);
                if (keyboard.tabKey.wasPressedThisFrame)
                {
                    if (screen == Screen.Goal) team = !team && program == 0;
                    else dx = keyboard.shiftKey.isPressed ? -1 : 1;
                }
                if (screen == Screen.Tutorial && dx != 0) { if (dx > 0) NextPage(); else if (tutorialPage > 0) { tutorialPage--; Rebuild(); } return; }
                if (screen == Screen.Projects && (keyboard.pageDownKey.wasPressedThisFrame || keyboard.pageUpKey.wasPressedThisFrame))
                {
                    TurnPage(keyboard.pageDownKey.wasPressedThisFrame ? 1 : -1);
                    return;
                }
                if (screen == Screen.Projects && dy != 0) { MoveInList(dy); dy = 0; }
                if ((dx != 0 || dy != 0) && nav.Count > 0) focus = Mathf.Clamp(focus + dx + dy * navColumns, 0, nav.Count - 1);
            }
            for (int i = 0; i < nav.Count; i++) if (nav[i] != null) nav[i].Focused = i == focus;
            if (soloButton != null) { soloButton.Fill = team ? Ui.ButtonFill : Ui.Selected; teamButton.Fill = team ? Ui.Selected : Ui.ButtonFill; }
            for (int i = 0; i < programButtons.Length; i++) if (programButtons[i] != null) programButtons[i].Fill = i == program ? Ui.Selected : Ui.ButtonFill;
        }

        string Summary()
        {
            int agents = 0, needy = 0;
            foreach (AgentView view in field.Views)
            {
                if (view == null || view.AgentName == GuideOrb.GuideName) continue;
                agents++;
                if (view.State == "needs_approval") needy++;
            }
            string text = "Connected to your PC.   " + (agents == 0 ? "No agents yet." : agents + (agents == 1 ? " agent" : " agents") + (needy > 0 ? ", " + needy + " waiting for you" : ""));
            return text + "      Look and pinch, or use the arrow keys and Enter.";
        }
    }
}
