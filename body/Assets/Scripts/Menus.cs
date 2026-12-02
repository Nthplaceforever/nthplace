using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Nthplace
{
    // The menus that are not part of one agent's terminal. They all appear on
    // one small panel that follows the view, and only one is open at a time.
    //
    //   Ctrl+K   Command palette: type a few letters of what you want, Enter.
    //            Every action in the headset is listed with its shortcut.
    //   Ctrl+I   Approval inbox: every request that is waiting, from any agent,
    //            one after another. Y allows, N denies, Tab skips.
    //   Ctrl+B   Work board: who is doing what, and which files more than one
    //            agent has touched.
    //   Ctrl+G   Changes: what is uncommitted in the looked-at agent's folder.
    //   (palette) New agent: name, folder and an optional starting brief.
    //
    // While a menu is open it holds the keyboard (see InputFocus), so typing
    // goes to the menu and not into an agent's prompt.
    //
    // Adding a feature with a shortcut? Add a row to BuildCommands so it shows
    // up in the palette. Rows with a key are run by pressing that key for the
    // user, so the feature needs no other change.
    public class Menus : MonoBehaviour
    {
        public static Menus Instance { get; private set; }

        enum Mode { Closed, Palette, Inbox, Launcher, Report, Package, Packages, Guide, Tutorial }

        class Command
        {
            public string name, keys;
            public Key key;
            public bool ctrl, shift;
            public Action run; // set for things this class does itself
        }

        class Role { public string name, brief; public bool ownCopy, lead; }

        static readonly Role[] Roles =
        {
            new Role { name = "No brief: just start it", brief = "" },
            new Role { name = "Lead: runs a team of workers and brings you one package to review", lead = true, brief = "" },
            new Role { name = "Builder", ownCopy = true, brief = "You are a builder on this project. Read the project notes first. Then wait for a task. When you get one, make the change in small steps and say what you checked." },
            new Role { name = "Reviewer", brief = "You are the reviewer. Read the uncommitted changes in this folder (git status and git diff) and report bugs, risks and anything that looks unfinished. Do not change any files." },
            new Role { name = "Tester", brief = "You are the tester. Find out how this project is run and checked, run what can be run safely, and report what works and what fails. Do not change any files unless asked." },
            new Role { name = "Planner", brief = "You are the planner. Read the project notes and the recent history, then propose the next three things worth doing, each with why and how big it is. Do not change any files." },
        };

        [Serializable] class ApprovalMessage { public string type = "approval"; public string agent; public string approvalId; public string optionId; }
        [Serializable] class AddAgentMessage { public string type = "add_agent"; public string name; public string cwd; public bool own_copy; public string role = ""; }
        [Serializable] class SetLeadMessage { public string type = "set_lead"; public string agent; }
        [Serializable] class PackageAnswer { public string type = "package_answer"; public string id; public bool approve; }
        [Serializable] class PackageMerge { public string worker, branch, diff; public string[] commits, files; }
        [Serializable] class PackageBody { public string id, lead, notes, state, result; public PackageMerge[] merges; public string[] commands; }
        [Serializable] class PackageMessage { public PackageBody package; }
        [Serializable] class PromptMessage { public string type = "prompt"; public string agent; public string text; }
        [Serializable] class RestartMessage { public string type = "restart_brain"; }
        [Serializable] class ReportRequest { public string type = "report"; public string kind; public string agent; }
        [Serializable] class ReportReply { public string kind; public string title; public string text; }

        const string FoldersKey = "nthplace.folders";

        AgentField field;
        BrainClient brain;
        ViewPanel panel;
        Keyboard keyboard;
        Transform head;
        Mode mode;
        bool releaseFocus;
        readonly StringBuilder typed = new StringBuilder();
        int index;

        // Palette
        readonly List<Command> commands = new List<Command>();
        readonly List<Command> matches = new List<Command>();

        // Inbox
        struct Waiting { public AgentView view; public Approval approval; }
        readonly List<Waiting> waiting = new List<Waiting>();
        readonly HashSet<string> answered = new HashSet<string>();

        // Launcher
        int step;
        string newName, newFolder;
        bool ownCopy;        // the new agent works in its own copy of the repository
        readonly List<string> folders = new List<string>();
        // What to show for each folder: its project name and where it is.
        readonly Dictionary<string, string> folderLabels = new Dictionary<string, string>();
        readonly Dictionary<string, string> briefs = new Dictionary<string, string>();   // agent name -> brief to send once it is ready
        readonly Dictionary<string, float> briefDeadline = new Dictionary<string, float>();

        // Packages: what a lead wants merged and run, for one answer. The latest
        // from each lead, in the order the leads first sent one.
        readonly List<PackageBody> packages = new List<PackageBody>();
        PackageBody shown;   // the one on screen; the only one an answer is for
        string[] packageLines = new string[0];
        int packageScroll;

        // The guide's options and the tutorial.
        static readonly string[] GuideChoices =
        {
            "Show me how to use Nthplace   (a short tutorial)",
            "Work on a project   (tell the guide what you want to do)",
            "Start an agent myself",
            "Show everything Nthplace can do",
        };
        int tutorialPage;
        int openedFrame;     // so the Enter that selected the guide does not also pick an option

        // Report
        string reportTitle = "";
        string[] reportLines = new string[0];
        int reportScroll;
        float reportAsked;
        bool reportArrived;

        // A key press made on the user's behalf.
        int pressStage;
        Key pressKey;
        bool pressCtrl, pressShift;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<Menus>() == null)
                agentField.gameObject.AddComponent<Menus>();
        }

        void Awake()
        {
            Instance = this;
            field = GetComponent<AgentField>();
            brain = field.brain;
            Ui.Ready(field);
            panel = ViewPanel.Create(field.panelMaterial);
            BuildCommands();
        }

        void OnEnable()
        {
            if (brain != null) brain.ReportReceived += OnReport;
            if (brain != null) { brain.PackageReceived += OnPackage; brain.ConnectionChanged += OnConnection; }
        }

        void OnDisable()
        {
            if (brain != null) brain.ReportReceived -= OnReport;
            if (brain != null) { brain.PackageReceived -= OnPackage; brain.ConnectionChanged -= OnConnection; }
            if (keyboard != null) keyboard.onTextInput -= OnText;
            keyboard = null;
            InputFocus.Release(this);
        }

        void BuildCommands()
        {
            void Key_(string name, string keys, Key key, bool ctrl = true, bool shift = false) =>
                commands.Add(new Command { name = name, keys = keys, key = key, ctrl = ctrl, shift = shift });
            void Do(string name, string keys, Action run) =>
                commands.Add(new Command { name = name, keys = keys, run = run });

            Do("Start coding in a project (new agent or team)", "", () => { Close(); if (Home.Instance != null) Home.Instance.OpenProjects(); });
            Do("Home: start coding, the tutorial, the guide", "", OpenGuide);
            Do("Tutorial: how to use Nthplace", "", OpenTutorial);
            Do("Ask the guide (helps you pick a project and start agents)", "", AskGuide);
            Do("While you were out: what needs you, what finished", "F11", () => { Close(); if (Away.Instance != null) Away.Instance.Toggle(); });
            Do("Review what is waiting, one card at a time", "F2", () => { Close(); if (ReviewQueue.Instance != null) ReviewQueue.Instance.Open(); });
            Do("Approval inbox: answer everything that is waiting", "Ctrl+I", OpenInbox);
            Key_("Approve the selected agent's request", "Ctrl+Y", Key.Y);
            Key_("Deny the selected agent's request", "Ctrl+N", Key.N);
            Key_("Stop the selected agent's turn", "Ctrl+.", Key.Period);
            Key_("Agent menu: unfold its shape", "Ctrl+M", Key.M);
            Do("New agent, the long way (name, folder, role)", "", OpenLauncher);
            Key_("New agent, one line (name=folder)", "Ctrl+T", Key.T);
            Key_("Remove agent (run twice to confirm)", "Ctrl+Delete", Key.Delete);
            Key_("Collapse or expand this agent", "Ctrl+W", Key.W);
            Do("Work board: who is doing what", "Ctrl+B", () => OpenReport("board"));
            Do("Review the lead's package", "Ctrl+I", OpenPackage);
            Do("Make this agent the team's lead (run again to undo)", "", MakeLead);
            Do("Restart the brain (agents keep their conversations)", "", () =>
            {
                brain.Send(JsonUtility.ToJson(new RestartMessage()));
                field.Flash("Restarting the brain...", 4f);
                Close();
            });
            Do("Changes: what is uncommitted in this agent's folder", "Ctrl+G", () => OpenReport("changes"));
            Do("Tokens used: by each agent, today and in all", "", () => OpenReport("usage"));
            Key_("Terminal larger", "Ctrl+=", Key.Equals);
            Key_("Terminal smaller", "Ctrl+-", Key.Minus);
            Key_("Terminal back to automatic size and shape", "Ctrl+0", Key.Digit0);
            Key_("Terminal wider", "Ctrl+Right", Key.RightArrow);
            Key_("Terminal narrower", "Ctrl+Left", Key.LeftArrow);
            Key_("Terminal taller", "Ctrl+Up", Key.UpArrow);
            Key_("Terminal shorter", "Ctrl+Down", Key.DownArrow);
            Key_("Terminal flip between wide and tall", "Ctrl+L", Key.L);
            Key_("Scroll to the newest output", "End", Key.End, false);
            Key_("Model: next", "Ctrl+]", Key.RightBracket);
            Key_("Model: previous", "Ctrl+[", Key.LeftBracket);
            Key_("Effort: next level", "Ctrl+E", Key.E);
            Key_("Fast mode on or off", "Ctrl+F", Key.F);
            Key_("Voices: mute or unmute agents", "Ctrl+Q", Key.Q);
            Do("Frame rate: show or hide", "F10", () => { Close(); FrameRate.Toggle(); });
            Do("Notices: on or off", "", () => { Close(); field.Flash(Notices.Toggle(), 2f); });
            Do("Room bench: on or off", "Insert twice", () => { Close(); RoomBench.Toggle(); });
            Key_("Void or Desk (passthrough)", "Ctrl+D", Key.D);
            Do("Rooms: choose the room around you", "F4", () => { Close(); if (RoomsPanel.Instance != null) RoomsPanel.Instance.Open(); });
            Do("Make a new room: an agent builds it around you", "", () => { Close(); if (RoomsPanel.Instance != null) RoomsPanel.Instance.OpenToMake(); });
            Do("Delta-flow: maps of how data moves, and where it went wrong", "", () => { Close(); if (FlowMap.Instance != null) FlowMap.Instance.Open(); });
            Do("Change the room (sky)", "", () => { Close(); field.Flash(RoomHost.UseOldSky ? "Sky: " + VoidSky.Next() : RoomLink.Next(), 3f); });
            Do("Watch the room being made: on or off", "", () => { Close(); field.Flash(RoomLink.ToggleWatch(), 5f); });
            Do("Back to Nebula (the room)", "", () => { Close(); field.Flash(RoomLink.BackToNebula(), 3f); });
            Do("Show the steps or just the words", "", () => { Close(); ToggleSteps(); });
            Do("Show or hide the whole team", "", () => { Close(); field.Flash(TeamLinks.ForSelected(TeamLinks.ToggleTeamView), 2f); });
            Do("Collapse or expand this team", "", () => { Close(); field.Flash(TeamLinks.ForSelected(TeamLinks.ToggleCollapsed), 2f); });
            Do("Collapse everything but this", "", () => { Close(); field.Flash(ProjectGroups.Toggle(), 4f); });
            Key_("Recenter everything in front of me", "Ctrl+R", Key.R);
            Key_("Put this agent back where the layout had it", "Ctrl+Home", Key.Home);
            Key_("Pair with a PC again", "Ctrl+P", Key.P);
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
            // The keyboard is handed back a frame late, so the Enter or Esc that
            // closed a menu is not also seen by whatever takes over.
            if (releaseFocus) { releaseFocus = false; InputFocus.Release(this); }
            RunPress();
            SendBriefs();
            if (keyboard == null) return;

            if (mode == Mode.Closed)
            {
                if (!keyboard.ctrlKey.isPressed || InputFocus.Taken) return;
                if (keyboard.kKey.wasPressedThisFrame) OpenPalette();
                else if (keyboard.iKey.wasPressedThisFrame) OpenInbox();
                else if (keyboard.bKey.wasPressedThisFrame) OpenReport("board");
                else if (keyboard.gKey.wasPressedThisFrame) OpenReport("changes");
                return;
            }

            if (keyboard.escapeKey.wasPressedThisFrame) { Close(); return; }
            int move = (keyboard.downArrowKey.wasPressedThisFrame ? 1 : 0) - (keyboard.upArrowKey.wasPressedThisFrame ? 1 : 0);
            switch (mode)
            {
                case Mode.Palette:
                    if (matches.Count > 0) index = Mathf.Clamp(index + move, 0, matches.Count - 1);
                    break;
                case Mode.Guide:
                    index = Mathf.Clamp(index + move, 0, GuideChoices.Length - 1);
                    break;
                case Mode.Tutorial:
                    int turn = (keyboard.rightArrowKey.wasPressedThisFrame || keyboard.downArrowKey.wasPressedThisFrame ? 1 : 0) - (keyboard.leftArrowKey.wasPressedThisFrame || keyboard.upArrowKey.wasPressedThisFrame ? 1 : 0);
                    if (turn != 0) TutorialStep(turn);
                    break;
                case Mode.Packages:
                    index = Mathf.Clamp(index + move, 0, Mathf.Max(0, packages.Count - 1));
                    break;
                case Mode.Package:
                    int packagePage = (keyboard.pageDownKey.wasPressedThisFrame ? 1 : 0) - (keyboard.pageUpKey.wasPressedThisFrame ? 1 : 0);
                    packageScroll = Mathf.Clamp(packageScroll + move * 3 + packagePage * (panel.Lines - 2), 0, Mathf.Max(0, packageLines.Length - 4));
                    break;
                case Mode.Inbox:
                    Collect();
                    if (keyboard.tabKey.wasPressedThisFrame || keyboard.rightArrowKey.wasPressedThisFrame) index++;
                    if (keyboard.leftArrowKey.wasPressedThisFrame) index--;
                    index = waiting.Count == 0 ? 0 : ((index % waiting.Count) + waiting.Count) % waiting.Count;
                    break;
                case Mode.Launcher:
                    int count = step == 1 ? folders.Count : step == 2 ? Roles.Length : 0;
                    if (count > 0) index = Mathf.Clamp(index + move, 0, count - 1);
                    if (step == 2)
                    {
                        // Each way of starting has a sensible default; Tab overrides it.
                        if (move != 0) ownCopy = Roles[index].ownCopy;
                        if (keyboard.tabKey.wasPressedThisFrame) ownCopy = !ownCopy;
                    }
                    break;
                case Mode.Report:
                    int page = (keyboard.pageDownKey.wasPressedThisFrame ? 1 : 0) - (keyboard.pageUpKey.wasPressedThisFrame ? 1 : 0);
                    reportScroll = Mathf.Clamp(reportScroll + move * 3 + page * (panel.Lines - 2), 0, Mathf.Max(0, reportLines.Length - 4));
                    if (!reportArrived && Time.unscaledTime - reportAsked > 5f)
                    {
                        reportArrived = true;
                        reportLines = new[] { "The brain did not answer.", "", "It may be an older brain that does not know this request.", "Restart Nthplace on the PC and try again." };
                    }
                    break;
            }
            Render();
        }

        // --- opening and closing ---------------------------------------------

        void Open(Mode next)
        {
            mode = next;
            typed.Clear();
            index = 0;
            releaseFocus = false;
            InputFocus.Take(this);
        }

        void Close()
        {
            mode = Mode.Closed;
            panel.Hide();
            releaseFocus = true;
        }

        // The guide's options: what opens when the guide's shape is selected.
        public void OpenGuide()
        {
            if (Home.Instance != null) { if (mode != Mode.Closed) Close(); Home.Instance.Open(); return; }
            Open(Mode.Guide);
            index = PlayerPrefs.GetInt(GuideOrb.TutorialSeenKey, 0) == 0 ? 0 : 1;
            openedFrame = Time.frameCount;
            Render();
        }

        void OpenTutorial()
        {
            if (Home.Instance != null) { if (mode != Mode.Closed) Close(); Home.Instance.OpenTutorial(); return; }
            Open(Mode.Tutorial);
            tutorialPage = 0;
            Render();
        }

        void TutorialStep(int direction)
        {
            tutorialPage += direction;
            if (tutorialPage < 0) tutorialPage = 0;
            if (tutorialPage >= Tutorial.Pages.Length)
            {
                PlayerPrefs.SetInt(GuideOrb.TutorialSeenKey, 1);
                PlayerPrefs.Save();
                OpenGuide();
            }
        }

        void RunGuide(int choice)
        {
            if (choice == 0) OpenTutorial();
            else if (choice == 1)
            {
                // Its terminal shows while the user talks to it.
                GuideOrb.Talking = true;
                bool selected = false;
                foreach (AgentView view in field.Views) if (view != null && view.AgentName == GuideOrb.GuideName && view.Selected) selected = true;
                field.Flash(selected ? "Type what you want to work on, then press Enter." : "Look at the guide, press Enter, then type what you want to work on.", 8f);
                Close();
            }
            else if (choice == 2) OpenLauncher();
            else OpenPalette();
        }

        public void OpenPalette()
        {
            Open(Mode.Palette);
            Filter();
            Render();
        }

        // A package comes before single requests: it is a lead's whole answer.
        // The only one there is to see opens by itself; otherwise they are listed.
        void OpenPackage()
        {
            if (packages.Count == 0) { field.Flash("There is no package from a lead.", 3f); Close(); return; }
            if (PackagesWaiting == 1) ShowPackage(packages.Find(Waits));
            else if (packages.Count == 1) ShowPackage(packages[0]);
            else OpenPackages();
        }

        void OpenPackages()
        {
            Open(Mode.Packages);
            index = Mathf.Max(0, packages.FindIndex(Waits));
            Render();
        }

        void ShowPackage(PackageBody package)
        {
            Open(Mode.Package);
            shown = package;
            packageLines = Lines(package);
            packageScroll = 0;
            Render();
        }

        void ShowListed()
        {
            if (packages.Count > 0) ShowPackage(packages[Mathf.Clamp(index, 0, packages.Count - 1)]);
        }

        static bool Waits(PackageBody package) { return package.state == "waiting"; }

        void MakeLead()
        {
            AgentView view = LookedAt();
            if (view == null && field.Views.Count > 0) view = field.Views[0];
            if (view != null)
            {
                brain.Send(JsonUtility.ToJson(new SetLeadMessage { agent = view.AgentName }));
                field.Flash(view.AgentName + " is asked to lead the team.", 3f);
            }
            Close();
        }

        void OnPackage(string json)
        {
            PackageMessage message;
            try { message = JsonUtility.FromJson<PackageMessage>(json); }
            catch (Exception) { return; }
            if (message == null || message.package == null) return;
            PackageBody package = message.package;
            // A brain with one team has one package: a new lead's takes its place.
            if (!TeamLinks.ManyTeamsBrain) packages.RemoveAll(other => other.lead != package.lead);
            int at = packages.FindIndex(other => other.lead == package.lead);
            bool fresh = at < 0 || packages[at].id != package.id;
            if (at < 0) packages.Add(package);
            else packages[at] = package;

            if (shown != null && shown.lead == package.lead && shown.id == package.id)
            {
                shown = package;
                packageLines = Lines(package);
            }
            // The one being read has been replaced. The new one is not put under
            // the user's buttons: they open it themselves.
            else if (mode == Mode.Package && !packages.Contains(shown)) OpenPackages();
            if (mode == Mode.Packages) index = Mathf.Clamp(index, 0, packages.Count - 1);

            string whose = packages.Count > 1 ? package.lead + "'s package" : null;
            if (package.state == "waiting" && fresh) field.Flash(package.lead + " has a package for you.  Ctrl+I to review it.", 8f);
            else if (package.state == "done") field.Flash((whose ?? "Package") + " merged into the main code.", 5f);
            else if (package.state == "failed") field.Flash((whose ?? "The package") + " did not fully go through.  Ctrl+I to see why.", 8f);
        }

        // The brain sends every package it still holds to a viewer that connects.
        // One still open from before may be gone (the brain may have restarted),
        // so those are let go with the connection, as the dashboard does.
        void OnConnection(bool connected)
        {
            if (connected || packages.RemoveAll(package => package.state == "waiting" || package.state == "working") == 0) return;
            if (mode == Mode.Packages || (mode == Mode.Package && !packages.Contains(shown))) Close();
        }

        // A package written out for the panel.
        static string[] Lines(PackageBody package)
        {
            var lines = new List<string>();
            lines.Add("From " + package.lead + ".  Status: " + package.state.ToUpperInvariant());
            lines.Add("");
            lines.AddRange((package.notes ?? "").Replace("\r", "").Split('\n'));
            lines.Add("");
            if (package.merges != null)
                foreach (PackageMerge merge in package.merges)
                {
                    lines.Add("Merge " + merge.worker + "'s work (" + (merge.commits != null ? merge.commits.Length : 0) + " commit(s)):");
                    if (merge.files != null) foreach (string file in merge.files) lines.Add("   " + file);
                }
            // The line-by-line changes, so the notes can be checked against what was done.
            // Lines starting with + were added, with - removed.
            if (package.merges != null)
                foreach (PackageMerge merge in package.merges)
                {
                    if (string.IsNullOrEmpty(merge.diff)) continue;
                    lines.Add("");
                    lines.Add("--- " + merge.worker + "'s changes, line by line (+ added, - removed) ---");
                    foreach (string line in merge.diff.Replace("\r", "").Split('\n'))
                    {
                        // Skip git's own bookkeeping lines; keep the file names and the changes.
                        if (line.StartsWith("index ") || line.StartsWith("new file mode") || line.StartsWith("--- ") || line.StartsWith("similarity ")) continue;
                        lines.Add(line.StartsWith("diff --git") ? "" : line.StartsWith("+++ b/") ? "File: " + line.Substring(6) : line.Length > 96 ? line.Substring(0, 96) + "..." : line);
                    }
                }
            if (package.commands != null && package.commands.Length > 0)
            {
                lines.Add("");
                lines.Add("Then run in the main code:");
                foreach (string command in package.commands) lines.Add("   " + command);
            }
            if (!string.IsNullOrEmpty(package.result))
            {
                lines.Add("");
                lines.Add("Result:");
                lines.AddRange(package.result.Replace("\r", "").Split('\n'));
            }
            return lines.ToArray();
        }

        void AnswerPackage(bool approve)
        {
            if (shown == null || !Waits(shown)) return;
            brain.Send(JsonUtility.ToJson(new PackageAnswer { id = shown.id, approve = approve }));
            foreach (AgentView view in field.Views) { if (view != null) { view.Play(approve ? Sounds.Approve : Sounds.Deny); break; } }
        }

        void OpenInbox()
        {
            if (PackagesWaiting > 0) { OpenPackage(); return; }
            Open(Mode.Inbox);
            answered.Clear();
            Collect();
            Render();
        }

        void OpenLauncher()
        {
            Open(Mode.Launcher);
            step = 0;
            newName = newFolder = "";
            folders.Clear();
            foreach (AgentView view in field.Views)
                if (view != null && !string.IsNullOrEmpty(view.Cwd) && !folders.Contains(view.Cwd)) folders.Add(view.Cwd);
            foreach (string folder in PlayerPrefs.GetString(FoldersKey, "").Split('\n'))
                if (folder.Length > 0 && !folders.Contains(folder)) folders.Add(folder);
            // The brain looks for the projects on the PC; they are added when its answer arrives.
            brain.Send(JsonUtility.ToJson(new ReportRequest { kind = "folders", agent = "" }));
            Render();
        }

        // Selects the guide, or asks the brain to bring it back.
        void AskGuide()
        {
            bool there = false;
            foreach (AgentView view in field.Views) if (view != null && view.AgentName == "guide") there = true;
            if (there) field.Flash("The guide is the agent named \"guide\". Look at it, press Enter, and say what you want to do.", 7f);
            else
            {
                brain.Send("{\"type\":\"guide\"}");
                field.Flash("The guide is on its way. Look at it, press Enter, and say what you want to do.", 7f);
            }
            Close();
        }

        // For buttons elsewhere (the dock, an agent's own row).
        public int PackagesWaiting
        {
            get
            {
                int count = 0;
                for (int i = 0; i < packages.Count; i++) if (Waits(packages[i])) count++;
                return count;
            }
        }
        public bool HasPackageFrom(string lead)
        {
            for (int i = 0; i < packages.Count; i++) if (packages[i].lead == lead && Waits(packages[i])) return true;
            return false;
        }
        public bool IsOpen => mode != Mode.Closed;

        // Closes whichever panel is showing.
        public void Dismiss()
        {
            if (mode != Mode.Closed) Close();
        }

        // Opens one of the panels, or closes it if it is the one showing.
        public void Toggle(string what)
        {
            Mode wanted = what == "inbox" ? Mode.Inbox : what == "board" ? Mode.Report : Mode.Palette;
            bool showing = mode == wanted || (what == "inbox" && (mode == Mode.Package || mode == Mode.Packages));
            if (mode != Mode.Closed) Close();
            if (showing) return;
            if (Home.Instance != null && Home.Instance.IsOpen) Home.Instance.Close();
            if (what == "inbox") OpenInbox();
            else if (what == "board") OpenReport("board");
            else OpenPalette();
        }

        public void ShowChanges(string agentName)
        {
            if (mode != Mode.Closed) Close();
            reportAgent = agentName;
            OpenReport("changes");
        }

        string reportAgent;

        void OpenReport(string kind)
        {
            Open(Mode.Report);
            AgentView view = null;
            if (reportAgent != null) foreach (AgentView candidate in field.Views) if (candidate != null && candidate.AgentName == reportAgent) view = candidate;
            reportAgent = null;
            if (view == null) view = LookedAt();
            if (view == null && field.Views.Count > 0) view = field.Views[0];
            reportTitle = kind == "board" ? "Work board" : kind == "usage" ? "Tokens used" : "Changes";
            reportLines = new[] { "Asking the brain..." };
            reportScroll = 0;
            reportAsked = Time.unscaledTime;
            reportArrived = false;
            brain.Send(JsonUtility.ToJson(new ReportRequest { kind = kind, agent = view != null ? view.AgentName : "" }));
            Render();
        }

        // --- typing ----------------------------------------------------------

        void OnText(char c)
        {
            if (mode == Mode.Closed) return;
            if (keyboard != null && (keyboard.ctrlKey.isPressed || keyboard.altKey.isPressed)) return;
            bool enter = c == '\r' || c == '\n';
            bool printable = c >= ' ' && c != 127;

            switch (mode)
            {
                case Mode.Palette:
                    if (enter) { if (matches.Count > 0) Run(matches[Mathf.Clamp(index, 0, matches.Count - 1)]); return; }
                    if (c == '\b') { if (typed.Length > 0) typed.Length--; }
                    else if (printable) typed.Append(c);
                    else return;
                    index = 0;
                    Filter();
                    break;

                case Mode.Guide:
                    if (enter && Time.frameCount > openedFrame) { RunGuide(index); return; }
                    break;

                case Mode.Tutorial:
                    if (enter || c == ' ') TutorialStep(1);
                    else if (c == '\b') TutorialStep(-1);
                    if (mode != Mode.Tutorial) return;
                    break;

                case Mode.Packages:
                    if (enter) { ShowListed(); return; }
                    break;

                case Mode.Package:
                    if (c == 'y' || c == 'Y') AnswerPackage(true);
                    else if (c == 'n' || c == 'N') AnswerPackage(false);
                    break;

                case Mode.Inbox:
                    if (c == 'y' || c == 'Y') Answer("allow");
                    else if (c == 'n' || c == 'N') Answer("reject");
                    break;

                case Mode.Launcher:
                    if (enter) { NextStep(); return; }
                    if (step == 2) return;
                    if (c == '\b') { if (typed.Length > 0) typed.Length--; }
                    else if (printable) typed.Append(c);
                    break;
            }
            Render();
        }

        // --- palette ---------------------------------------------------------

        void Filter()
        {
            matches.Clear();
            string[] words = typed.ToString().ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (Command command in commands)
            {
                string haystack = (command.name + " " + command.keys).ToLowerInvariant();
                bool all = true;
                foreach (string word in words) if (!haystack.Contains(word)) { all = false; break; }
                if (all) matches.Add(command);
            }
        }

        void Run(Command command)
        {
            if (command.run != null)
            {
                // Its own menus open straight away and keep the keyboard.
                mode = Mode.Closed;
                command.run();
                return;
            }
            Close();
            Press(command.key, command.ctrl, command.shift);
        }

        // Presses a key combination for the user, a couple of frames from now
        // (after the keyboard has been handed back). Features react exactly as
        // if the user had pressed it.
        public void Press(Key key, bool ctrl, bool shift = false)
        {
            pressKey = key;
            pressCtrl = ctrl;
            pressShift = shift;
            pressStage = 3;
        }

        void RunPress()
        {
            if (pressStage == 0 || keyboard == null) return;
            pressStage--;
            if (pressStage == 1)
            {
                var state = new KeyboardState();
                if (pressCtrl) state.Set(Key.LeftCtrl, true);
                if (pressShift) state.Set(Key.LeftShift, true);
                state.Set(pressKey, true);
                InputSystem.QueueStateEvent(keyboard, state);
            }
            else if (pressStage == 0)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            }
        }

        // --- inbox -----------------------------------------------------------

        void Collect()
        {
            waiting.Clear();
            foreach (AgentView view in field.Views)
            {
                if (view == null || view.Approvals == null) continue;
                foreach (Approval approval in view.Approvals)
                    if (!answered.Contains(view.AgentName + "/" + approval.id)) waiting.Add(new Waiting { view = view, approval = approval });
            }
        }

        // Sends the user's answer for the request on screen. Nothing is answered
        // unless Y or N is pressed while that request is the one being shown.
        void Answer(string wanted)
        {
            if (waiting.Count == 0) return;
            Waiting item = waiting[Mathf.Clamp(index, 0, waiting.Count - 1)];
            ApprovalOption choice = null;
            if (item.approval.options != null)
                foreach (ApprovalOption option in item.approval.options)
                    if (option.kind == wanted + "_once") choice = option;
            if (choice == null) { field.Flash("That request has no \"" + wanted + " once\" choice. Answer it on the dashboard.", 4f); return; }
            brain.Send(JsonUtility.ToJson(new ApprovalMessage { agent = item.view.AgentName, approvalId = item.approval.id, optionId = choice.optionId }));
            answered.Add(item.view.AgentName + "/" + item.approval.id);
            item.view.Play(wanted == "allow" ? Sounds.Approve : Sounds.Deny);
            Collect();
        }

        // --- launcher --------------------------------------------------------

        void NextStep()
        {
            if (step == 0)
            {
                string candidate = typed.ToString().Trim();
                bool ok = candidate.Length >= 1 && candidate.Length <= 32;
                foreach (char c in candidate) if (!(char.IsLetterOrDigit(c) && c < 128) && c != '-' && c != '_') ok = false;
                foreach (AgentView view in field.Views) if (view != null && view.AgentName == candidate) ok = false;
                if (!ok) { field.Flash("A name is 1 to 32 letters, digits, - or _, and not already in use.", 3f); return; }
                newName = candidate;
                step = 1;
            }
            else if (step == 1)
            {
                string folder = typed.ToString().Trim();
                if (folder.Length == 0 && folders.Count > 0) folder = folders[Mathf.Clamp(index, 0, folders.Count - 1)];
                if (folder.Length == 0) { field.Flash("Type a folder path on the PC.", 3f); return; }
                newFolder = folder;
                step = 2;
                ownCopy = Roles[0].ownCopy;
            }
            else
            {
                Role role = Roles[Mathf.Clamp(index, 0, Roles.Length - 1)];
                brain.Send(JsonUtility.ToJson(new AddAgentMessage { name = newName, cwd = newFolder, own_copy = ownCopy && !role.lead, role = role.lead ? "lead" : "" }));
                if (role.brief.Length > 0)
                {
                    briefs[newName] = role.brief;
                    briefDeadline[newName] = Time.unscaledTime + 180f;
                }
                if (!folders.Contains(newFolder)) folders.Insert(0, newFolder);
                PlayerPrefs.SetString(FoldersKey, string.Join("\n", folders.GetRange(0, Mathf.Min(8, folders.Count))));
                PlayerPrefs.Save();
                field.Flash("Starting " + newName + "...", 3f);
                Close();
                return;
            }
            typed.Clear();
            index = 0;
            Render();
        }

        // A new agent's brief is sent once it has started and is ready for a prompt.
        void SendBriefs()
        {
            if (briefs.Count == 0) return;
            foreach (AgentView view in field.Views)
            {
                if (view == null || view.State != "idle" || !briefs.TryGetValue(view.AgentName, out string brief)) continue;
                brain.Send(JsonUtility.ToJson(new PromptMessage { agent = view.AgentName, text = brief }));
                briefs.Remove(view.AgentName);
                briefDeadline.Remove(view.AgentName);
                return;
            }
            foreach (var entry in briefDeadline)
            {
                if (Time.unscaledTime < entry.Value) continue;
                briefs.Remove(entry.Key);
                briefDeadline.Remove(entry.Key);
                return;
            }
        }

        // --- reports ---------------------------------------------------------

        void OnReport(string json)
        {
            ReportReply reply;
            try { reply = JsonUtility.FromJson<ReportReply>(json); }
            catch (Exception) { return; }
            if (reply == null) return;
            if (reply.kind == "folders")
            {
                // One project per line: name, path, note. Folders already listed keep their place.
                foreach (string line in (reply.text ?? "").Replace("\r", "").Split('\n'))
                {
                    string[] parts = line.Split('\t');
                    if (parts.Length < 2 || parts[1].Length == 0) continue;
                    if (!folders.Contains(parts[1])) folders.Add(parts[1]);
                    string parent = parts[1].Replace('\\', '/');
                    int cut = parent.LastIndexOf('/');
                    folderLabels[parts[1]] = parts[0] + "    (" + (cut > 0 ? parent.Substring(0, cut) : parent) + ")" + (parts.Length > 2 && parts[2].Length > 0 ? "  " + parts[2] : "");
                }
                return;
            }
            if (mode != Mode.Report) return;
            reportArrived = true;
            if (!string.IsNullOrEmpty(reply.title)) reportTitle = reply.title;
            reportLines = (reply.text ?? "").Replace("\r", "").Split('\n');
            reportScroll = 0;
        }

        // --- drawing ---------------------------------------------------------

        // The buttons under the panel's text, for whatever is showing.
        void PanelButtons()
        {
            switch (mode)
            {
                case Mode.Inbox:
                    if (waiting.Count == 0) panel.SetButtons("close", new[] { "Close" }, new Action[] { Close });
                    else panel.SetButtons("inbox", new[] { "+Allow", "-Deny", "Next one", "Close" }, new Action[] { () => Answer("allow"), () => Answer("reject"), () => { index++; }, Close });
                    break;
                case Mode.Packages:
                    // Open is third, so that a second pinch on it lands on a
                    // scroll button of the package, never on Approve.
                    panel.SetButtons("packages", new[] { "Up", "Down", "+Open", "Close" }, new Action[] { () => { index = Mathf.Max(0, index - 1); }, () => { index = Mathf.Min(Mathf.Max(0, packages.Count - 1), index + 1); }, ShowListed, Close });
                    break;
                case Mode.Package:
                {
                    var labels = new List<string>();
                    var actions = new List<Action>();
                    if (shown != null && Waits(shown))
                    {
                        labels.Add("+Approve all"); actions.Add(() => AnswerPackage(true));
                        labels.Add("-Reject"); actions.Add(() => AnswerPackage(false));
                    }
                    labels.Add("Scroll down"); actions.Add(() => PackageScroll(1));
                    labels.Add("Scroll up"); actions.Add(() => PackageScroll(-1));
                    if (packages.Count > 1) { labels.Add("All packages"); actions.Add(OpenPackages); }
                    labels.Add("Close"); actions.Add(Close);
                    // The row is rebuilt only when the set of buttons changes.
                    panel.SetButtons("package:" + string.Join(",", labels), labels.ToArray(), actions.ToArray());
                    break;
                }
                case Mode.Report:
                    panel.SetButtons("report", new[] { "Scroll down", "Scroll up", "Close" }, new Action[] { () => ReportScroll(1), () => ReportScroll(-1), Close });
                    break;
                case Mode.Launcher:
                    panel.SetButtons("launcher", new[] { "+Next", "Cancel" }, new Action[] { NextStep, Close });
                    break;
                case Mode.Palette:
                    panel.SetButtons("palette", new[] { "+Run it", "Up", "Down", "Close" }, new Action[] { () => { if (matches.Count > 0) Run(matches[Mathf.Clamp(index, 0, matches.Count - 1)]); }, () => { index = Mathf.Max(0, index - 1); }, () => { index = Mathf.Min(Mathf.Max(0, matches.Count - 1), index + 1); }, Close });
                    break;
                default:
                    panel.SetButtons("close", new[] { "Close" }, new Action[] { Close });
                    break;
            }
        }

        void PackageScroll(int direction)
        {
            packageScroll = Mathf.Clamp(packageScroll + direction * (panel.Lines - 3), 0, Mathf.Max(0, packageLines.Length - 4));
        }

        void ReportScroll(int direction)
        {
            reportScroll = Mathf.Clamp(reportScroll + direction * (panel.Lines - 3), 0, Mathf.Max(0, reportLines.Length - 4));
        }

        void Render()
        {
            if (mode != Mode.Closed) PanelButtons();
            var body = new StringBuilder();
            switch (mode)
            {
                case Mode.Palette:
                {
                    body.Append("> ").Append(typed).Append("_\n\n");
                    int first = Mathf.Clamp(index - 4, 0, Mathf.Max(0, matches.Count - 10));
                    for (int i = first; i < matches.Count && i < first + 10; i++)
                        body.Append(i == index ? "> " : "   ").Append(matches[i].name).Append(matches[i].keys.Length > 0 ? "   [" + matches[i].keys + "]" : "").Append('\n');
                    if (matches.Count == 0) body.Append("   Nothing matches.");
                    panel.Show("What do you want to do?", body.ToString(), "Type to filter    Up / Down    Enter run    Esc close");
                    break;
                }
                case Mode.Packages:
                {
                    // Two lines each, a window of them around the chosen one.
                    int first = Mathf.Clamp(index - 2, 0, Mathf.Max(0, packages.Count - 5));
                    for (int i = first; i < packages.Count && i < first + 5; i++)
                    {
                        PackageBody one = packages[i];
                        int merges = one.merges != null ? one.merges.Length : 0;
                        int runs = one.commands != null ? one.commands.Length : 0;
                        string notes = (one.notes ?? "").Replace("\r", "").Split('\n')[0];
                        body.Append(i == index ? "> " : "   ").Append(one.lead).Append("   ").Append(one.state.ToUpperInvariant())
                            .Append("   ").Append(merges).Append(" to merge, ").Append(runs).Append(" to run\n      ")
                            .Append(notes.Length > 60 ? notes.Substring(0, 60) + "..." : notes).Append('\n');
                    }
                    panel.Show("Packages to review   " + PackagesWaiting + " waiting", body.ToString(), "Up / Down choose    Enter open    Esc close");
                    break;
                }
                case Mode.Package:
                {
                    for (int i = packageScroll; i < packageLines.Length && i < packageScroll + panel.Lines; i++) body.Append(packageLines[i]).Append('\n');
                    string keys = shown != null && Waits(shown) ? "Y approve all of it    N reject    " : "";
                    string title = packages.Count > 1 && shown != null ? "Package from " + shown.lead : "Package to review";
                    panel.Show(title, body.ToString(), keys + "Up / Down scroll    Esc close");
                    break;
                }
                case Mode.Inbox:
                {
                    if (waiting.Count == 0)
                    {
                        panel.Show("Approval inbox", "Nothing is waiting for you.", "Esc close");
                        break;
                    }
                    Waiting item = waiting[Mathf.Clamp(index, 0, waiting.Count - 1)];
                    body.Append(item.view.AgentName).Append(" asks:  ").Append(item.approval.title).Append("\n\n").Append(ApprovalCards.Describe(item.approval));
                    panel.Show("Approval inbox   " + (Mathf.Clamp(index, 0, waiting.Count - 1) + 1) + " of " + waiting.Count, body.ToString(), "Y allow    N deny    Tab next    Esc close");
                    break;
                }
                case Mode.Launcher:
                {
                    if (step == 0) body.Append("Name for the new agent (letters, digits, - or _):\n\n> ").Append(typed).Append('_');
                    else if (step == 1)
                    {
body.Append("Which project should ").Append(newName).Append(" work in?\nThese are the projects on your PC, newest first. Up / Down to choose.\n(Or type a folder path.)\n\n> ").Append(typed).Append("_\n\n");
                        // A window of the list around the chosen one.
                        int first = Mathf.Clamp(index - 3, 0, Mathf.Max(0, folders.Count - 6));
                        for (int i = first; i < folders.Count && i < first + 6; i++)
                            body.Append(typed.Length == 0 && i == index ? "> " : "   ").Append(folderLabels.TryGetValue(folders[i], out string label) ? label : folders[i]).Append('\n');
                        if (folders.Count == 0) body.Append("   (looking for projects...)\n");
                    }
                    else
                    {
                        body.Append("How should ").Append(newName).Append(" start?\n\n");
                        for (int i = 0; i < Roles.Length; i++) body.Append(i == index ? "> " : "   ").Append(Roles[i].name).Append('\n');
                        body.Append('\n').Append(Roles[Mathf.Clamp(index, 0, Roles.Length - 1)].brief);
                        body.Append("\n\nOwn copy of the code: ").Append(ownCopy ? "YES" : "no").Append("   (Tab changes it. Yes keeps this agent from overwriting others.)");
                    }
                    panel.Show("New agent   step " + (step + 1) + " of 3", body.ToString(), "Up / Down    Enter next    Esc cancel");
                    break;
                }
                case Mode.Guide:
                {
                    body.Append("Hello. I am the guide. What would you like to do?\n\n");
                    for (int i = 0; i < GuideChoices.Length; i++) body.Append(i == index ? "> " : "   ").Append(GuideChoices[i]).Append("\n\n");
                    panel.Show("Guide", body.ToString(), "Up / Down choose    Enter pick    Esc close");
                    break;
                }
                case Mode.Tutorial:
                {
                    string[] page = Tutorial.Pages[Mathf.Clamp(tutorialPage, 0, Tutorial.Pages.Length - 1)];
                    panel.Show("Tutorial   " + (tutorialPage + 1) + " of " + Tutorial.Pages.Length + "   " + page[0], page[1], "Enter or Right: next    Left: back    Esc close");
                    break;
                }
                case Mode.Report:
                {
                    for (int i = reportScroll; i < reportLines.Length && i < reportScroll + panel.Lines; i++) body.Append(reportLines[i]).Append('\n');
                    string more = reportLines.Length > panel.Lines ? "Up / Down / PgUp / PgDn scroll    " : "";
                    panel.Show(reportTitle, body.ToString(), more + "Esc close");
                    break;
                }
            }
        }

        // The selected agent, or else the one being looked at.
        void ToggleSteps()
        {
            AgentView target = null;
            foreach (AgentView view in field.Views) if (view != null && view.Selected) target = view;
            if (target == null) target = LookedAt();
            if (target == null) field.Flash("Look at an agent first.", 2f);
            else field.Flash(target.ToggleSteps(), 2f);
        }

        AgentView LookedAt()
        {
            if (head == null) return null;
            AgentView best = null;
            float bestAngle = 25f;
            foreach (AgentView view in field.Views)
            {
                if (view == null) continue;
                float angle = Vector3.Angle(head.forward, view.transform.position - head.position);
                if (angle < bestAngle) { bestAngle = angle; best = view; }
            }
            return best;
        }
    }
}
