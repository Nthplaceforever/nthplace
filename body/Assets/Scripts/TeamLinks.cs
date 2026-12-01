using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nthplace
{
    // Shows the teams at work. There can be several at once; each is drawn
    // around its own lead and has its own choices.
    //
    // Rank is the number of dimensions of an agent's shape: a lead is a 5D
    // cube, its workers are 3D cubes, and an agent on its own stays 4D.
    //
    // Workers circle their lead's shape as small bare shapes, like moons. One
    // that is selected or needs an answer comes forward with its terminal. A
    // worker you have placed by hand stays where you put it.
    //
    // Team view (a lead's Team button, or the command list) brings every
    // worker of that team forward at once, terminal showing: a curved row
    // beside and below the lead's terminal, and a second row above it for the
    // fifth and sixth. Switching it off sends them back to the ring.
    // Remembered per lead.
    //
    // Collapsing a team (Collapse under its lead) is the opposite: it becomes
    // one compact object. The lead's terminal and the workers' are put away,
    // every worker circles close and slowly round the lead's shape (one placed
    // by hand too; it goes back to its place on Expand), and a label under the
    // shape names the project, counts the workers and turns orange when anything
    // in the team needs the user. Pressing the label expands. A worker that is
    // selected or needs an answer comes forward beside the team, and the lead's
    // terminal shows while it is selected or asking. Turning either of the two
    // on turns the other off. Remembered per lead. Agents glide between the
    // layouts, so the change is seen happening.
    //
    // A thin line joins a lead's shape to each of its workers. When a lead hands
    // out a task, a bright dot travels along the line to that worker. When a
    // worker's request is cleared the line flashes green; when it is refused,
    // red.
    //
    // It only draws what the brain reports ("team" messages); it decides nothing.
    // A message's "teams" lists every team. A brain that sends no "teams" has at
    // most one: its "lead" and "workers".
    //
    // It runs after Hands, which puts hand-placed agents back every frame, so
    // that a collapsed team can still gather them up.
    [DefaultExecutionOrder(50)]
    public class TeamLinks : MonoBehaviour
    {
        const float LineWidth = 0.003f;
        const float TravelSeconds = 0.9f;
        const float FlashSeconds = 1.2f;
        const float MoonScale = 0.38f;         // a circling worker's size next to its lead
        const float OrbitWide = 0.3f;          // metres from the lead's shape to a worker, sideways, at the lead's size 1
        const float OrbitDeep = 0.14f;         // and toward or away from the user
        const float OrbitDegreesPerSecond = 14f;
        const string MoonPrefix = "nthplace.moon.";     // this worker's terminal was hidden once
        const string HiddenPrefix = "nthplace.hidden."; // TerminalSwitch's own switch
        const string PlacedPrefix = "nthplace.place."; // set by Hands when the user puts an agent somewhere
        const string OldViewKey = "nthplace.team.view";  // from when there was one team; read once
        const string ViewPrefix = "nthplace.team.view."; // per lead name
        const string CollapsedPrefix = "nthplace.team.collapsed."; // per lead name

        // A collapsed team's ring: smaller, nearer and slower. In metres at the
        // lead's size 1, like OrbitWide.
        const float TightScale = 0.3f;
        const float TightWide = 0.24f;
        const float TightDeep = 0.1f;
        const float TightDegreesPerSecond = 5f;
        // How far the circling shapes reach to either side, with their own size.
        const float RingHalf = 0.37f, TightHalf = 0.29f;
        // A collapsed team's label, in metres whatever the lead's size, and how
        // far it keeps from the middle of the lead's shape (at the lead's size 1).
        const float LabelWide = 0.46f, LabelHigh = 0.12f;
        const float LabelUnder = 0.17f, LabelOver = 0.19f;
        const float LabelForward = 0.14f;       // nearer the user than the circling shapes
        const float FoldedFront = 0.52f;        // a worker coming out of a collapsed team stands this far to the side
        const float GlideSeconds = 0.4f;        // from one layout to another
        const float SlotSelectedHalf = 10.6f;   // half a selected worker with its scroll buttons

        // Team view. Sizes are for a lead 1.3 m away and grow or shrink with its
        // distance, so what the user sees keeps its angles. Angles are in degrees
        // from the seated eye. In a crowded arc all of it is squeezed with the
        // rest (ArcPlan.Squeeze).
        const int Slots = 6;
        const float SlotDistance = 1.3f;
        const float SlotWide = 0.38f, SlotHigh = 0.28f; // the box a worker's terminal is fitted into
        const float SlotMaxScale = 0.75f;
        const float LeadSide = 0.078f;          // the lead's frame and scroll buttons, beyond half its width
        const float SlotHalfAngle = 8.3f;       // half of SlotWide, seen from the eye
        const float SideGap = 2f;               // between the lead and the nearest workers
        const float MinInner = 24f;             // the nearest column is never closer to the lead's middle
        const float OuterStep = 21f;            // from the nearest column to the one outside it
        const float LowestRow = -13f;           // keeps the lower row and its buttons above the dock
        const float RowBelowLead = 6.4f;        // the lower row, under the lead's middle
        const float RowStep = 29f;              // from the lower row up to the upper one

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly Color Quiet = new Color(0.22f, 0.24f, 0.3f);
        static readonly Color Task = new Color(0.75f, 0.86f, 1f);
        static readonly Color Cleared = new Color(0.37f, 0.83f, 0.55f);
        static readonly Color Refused = new Color(1f, 0.42f, 0.42f);

        [Serializable] class TeamEntry { public string lead; public string[] workers; }

        [Serializable]
        class TeamMessage
        {
            public string lead;
            public string[] workers;
            public TeamEntry[] teams;
            public string @event;
            public string from, to, agent, by;
        }

        class Team
        {
            public string lead;
            public readonly List<string> workers = new List<string>();
            public bool view, collapsed;    // the user's two choices; never both on
            public float orbit;             // where the ring has turned to, in degrees
            public UiButton summary;        // the collapsed team's label; pressing it expands
            public float summaryShown;      // 0 = gone, 1 = full size
            public float summaryOver;       // 0 = under the lead's shape, 1 = over it
            public float summaryTextAt;
        }

        class Link
        {
            public LineRenderer line;
            public Material material;
            public Color flash;
            public float flashUntil;
        }

        class Dot
        {
            public Transform transform;
            public string from, to;
            public float started;
        }

        // The teams as the brain last reported them, and who is in which.
        static readonly List<Team> teams = new List<Team>();
        static readonly Dictionary<string, Team> byLead = new Dictionary<string, Team>();
        static readonly Dictionary<string, Team> byWorker = new Dictionary<string, Team>();
        static readonly string[] nobody = new string[0];

        // True once the brain has listed its teams, so it can have several.
        public static bool ManyTeamsBrain { get; private set; }

        public static int Count => teams.Count;
        public static string LeadAt(int index) { return teams[index].lead; }
        public static bool IsLead(string agentName) { return agentName != null && byLead.ContainsKey(agentName); }
        public static bool IsWorker(string agentName) { return agentName != null && byWorker.ContainsKey(agentName); }
        // The lead a worker works for, or null.
        public static string LeadOf(string worker)
        {
            return worker != null && byWorker.TryGetValue(worker, out Team team) ? team.lead : null;
        }
        public static IReadOnlyList<string> WorkersOf(string lead)
        {
            Team team = Of(lead);
            if (team == null) return nobody;
            return team.workers;
        }
        // The lead of the team this agent leads or works in, or null.
        public static string TeamOf(string agentName) { return IsLead(agentName) ? agentName : LeadOf(agentName); }

        static Team Of(string lead) { return lead != null && byLead.TryGetValue(lead, out Team team) ? team : null; }

        // What is in effect for a lead's team: "Collapse everything but this"
        // (ProjectGroups) can fold it for a while without changing what the user
        // chose.
        public static bool Collapsed(string lead) { return Folds(Of(lead)); }
        public static bool TeamView(string lead) { return Spreads(Of(lead)); }
        static bool Folds(Team team) { return team != null && (team.collapsed || ProjectGroups.CollapsesTeam(team.lead)); }
        static bool Spreads(Team team) { return team != null && team.view && !Folds(team); }

        // The workers whose terminals team view is showing right now.
        static readonly HashSet<string> showing = new HashSet<string>();
        public static bool ShowsTerminal(string agentName) { return showing.Contains(agentName); }
        // A collapsed team's terminals, the lead's too, stay away unless their
        // agent is selected or asking (TerminalSwitch).
        public static bool HidesTerminal(string agentName) { return Collapsed(TeamOf(agentName)); }
        // A worker gathered into a collapsed team: not to be moved by hand.
        public static bool Folded(string agentName) { return Collapsed(LeadOf(agentName)); }

        // For the command list: does something to the selected agent's team, or
        // to the only team there is.
        public static string ForSelected(Func<string, string> act)
        {
            AgentSelector selector = AgentSelector.Instance;
            string lead = TeamOf(selector != null ? selector.SelectedName : null);
            if (lead == null)
            {
                if (teams.Count == 0) return "There is no team yet.";
                if (teams.Count > 1) return "Select a lead first.";
                lead = teams[0].lead;
            }
            return act(lead);
        }

        // Switches a team's view on or off, and says what happened.
        public static string ToggleTeamView(string lead)
        {
            Team team = Of(lead);
            if (team == null) return "There is no team yet.";
            bool on = !Spreads(team);
            if (on)
            {
                ProjectGroups.ReleaseTeam(lead);
                SetCollapsed(team, false);
            }
            SetView(team, on);
            PlayerPrefs.Save();
            Rearrange();
            string whose = teams.Count > 1 ? lead + ": team view " : "Team view ";
            if (!on) return whose + "off.";
            return whose + (team.workers.Count > 0 ? "on." : "on. There are no workers yet.");
        }

        // Folds a team away or opens it again, and says what happened.
        public static string ToggleCollapsed(string lead)
        {
            Team team = Of(lead);
            if (team == null) return "There is no team yet.";
            bool on = !Folds(team);
            if (on) SetView(team, false);
            else ProjectGroups.ReleaseTeam(lead);
            SetCollapsed(team, on);
            PlayerPrefs.Save();
            // A selected agent keeps its terminal, so the team is let go of, or
            // collapsing it would leave that one standing open.
            AgentSelector selector = AgentSelector.Instance;
            if (on && selector != null && TeamOf(selector.SelectedName) == lead) selector.SelectByName(null);
            Rearrange();
            return on ? lead + "'s team collapsed." : lead + "'s team expanded.";
        }

        static void SetView(Team team, bool on)
        {
            team.view = on;
            PlayerPrefs.SetInt(ViewPrefix + team.lead, on ? 1 : 0);
        }

        static void SetCollapsed(Team team, bool on)
        {
            team.collapsed = on;
            if (on) PlayerPrefs.SetInt(CollapsedPrefix + team.lead, 1);
            else PlayerPrefs.DeleteKey(CollapsedPrefix + team.lead);
        }

        // One team's choices as they stand, to be put back later.
        public struct Choice { public string lead; public bool view, collapsed; }

        public static List<Choice> Current()
        {
            var all = new List<Choice>(teams.Count);
            foreach (Team team in teams) all.Add(new Choice { lead = team.lead, view = team.view, collapsed = team.collapsed });
            return all;
        }

        public static void Restore(List<Choice> all)
        {
            foreach (Choice was in all)
            {
                // Written for a team that has gone too, in case it comes back.
                var team = Of(was.lead) ?? new Team { lead = was.lead };
                SetView(team, was.view);
                SetCollapsed(team, was.collapsed);
            }
            PlayerPrefs.Save();
            Rearrange();
        }

        // What is remembered for a lead. If its team is folded, team view goes.
        static void Read(Team team)
        {
            string viewKey = ViewPrefix + team.lead;
            // The one setting from before teams had their own goes to the first
            // team seen.
            if (!PlayerPrefs.HasKey(viewKey) && PlayerPrefs.HasKey(OldViewKey))
            {
                PlayerPrefs.SetInt(viewKey, PlayerPrefs.GetInt(OldViewKey, 0));
                PlayerPrefs.DeleteKey(OldViewKey);
                PlayerPrefs.Save();
            }
            team.view = PlayerPrefs.GetInt(viewKey, 0) == 1;
            team.collapsed = PlayerPrefs.GetInt(CollapsedPrefix + team.lead, 0) == 1;
            if (team.collapsed && team.view) SetView(team, false);
        }

        static TeamLinks instance;

        // The room a team needs changes with how it is shown.
        public static void Rearrange()
        {
            if (instance == null) return;
            instance.BeginGlide();
            instance.field.Relayout();
        }

        // One agent on its way from where it was to where the new layout has it.
        class Glide
        {
            public Vector3 from, to, wrote;
            public Quaternion fromTurn, toTurn, wroteTurn;
            public float fromSize, toSize, wroteSize;
            public bool started;
        }

        readonly Dictionary<AgentView, Glide> glides = new Dictionary<AgentView, Glide>();
        float glideStarted;

        // Notes where everyone is, before they are laid out afresh.
        void BeginGlide()
        {
            glides.Clear();
            glideStarted = Time.unscaledTime;
            foreach (AgentView view in field.Views)
            {
                if (view == null || view.AgentName == GuideOrb.GuideName) continue;
                Transform at = view.transform;
                glides[view] = new Glide { from = at.localPosition, fromTurn = at.localRotation, fromSize = at.localScale.x };
            }
        }

        // Runs after everything that places agents. Whatever placed one since the
        // last frame (the arc, Hands, the ring) has said where it is going; one
        // that nothing touched is still going where it was.
        void Ease()
        {
            if (glides.Count == 0) return;
            float t = Mathf.Clamp01((Time.unscaledTime - glideStarted) / GlideSeconds);
            float eased = Mathf.SmoothStep(0f, 1f, t);
            foreach (var pair in glides)
            {
                AgentView view = pair.Key;
                if (view == null || view == Hands.Held) continue;
                Glide glide = pair.Value;
                Transform at = view.transform;
                if (!glide.started || at.localPosition != glide.wrote) glide.to = at.localPosition;
                if (!glide.started || at.localRotation != glide.wroteTurn) glide.toTurn = at.localRotation;
                if (!glide.started || !Mathf.Approximately(at.localScale.x, glide.wroteSize)) glide.toSize = at.localScale.x;
                glide.started = true;
                at.localPosition = Vector3.Lerp(glide.from, glide.to, eased);
                at.localRotation = Quaternion.Slerp(glide.fromTurn, glide.toTurn, eased);
                at.localScale = Vector3.one * Mathf.Lerp(glide.fromSize, glide.toSize, eased);
                glide.wrote = at.localPosition;
                glide.wroteTurn = at.localRotation;
                glide.wroteSize = at.localScale.x;
            }
            if (t >= 1f) glides.Clear();
        }

        // A worker's saved-setting names, made once rather than every frame.
        class Keys { public string moon, hidden, placed; }
        readonly Dictionary<string, Keys> keys = new Dictionary<string, Keys>();

        AgentField field;
        readonly Dictionary<string, Link> links = new Dictionary<string, Link>();
        readonly List<Dot> dots = new List<Dot>();
        Material dotMaterial;
        Transform head;
        readonly Dictionary<AgentView, Tesseract> shapes = new Dictionary<AgentView, Tesseract>();
        readonly List<AgentView> stale = new List<AgentView>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<TeamLinks>() == null)
                agentField.gameObject.AddComponent<TeamLinks>();
        }

        void Awake()
        {
            instance = this;
            teams.Clear();
            byLead.Clear();
            byWorker.Clear();
            showing.Clear();
            ManyTeamsBrain = false;
            field = GetComponent<AgentField>();
            Ui.Ready(field);
            dotMaterial = new Material(field.lineMaterial);
            dotMaterial.SetColor(BaseColor, Task);
        }

        void OnEnable()
        {
            if (field.brain != null) field.brain.TeamReceived += OnTeam;
        }

        void OnDisable()
        {
            if (field.brain != null) field.brain.TeamReceived -= OnTeam;
        }

        void OnTeam(string json)
        {
            TeamMessage message;
            try { message = JsonUtility.FromJson<TeamMessage>(json); }
            catch (Exception) { return; }
            if (message == null) return;
            // An empty list and no list differ, so the text itself is asked.
            // (Quotes inside a task's words are escaped and do not match.)
            ManyTeamsBrain = json.IndexOf("\"teams\":", StringComparison.Ordinal) >= 0;
            TeamEntry[] reported = ManyTeamsBrain ? message.teams : new[] { new TeamEntry { lead = message.lead, workers = message.workers } };
            // Workers circle their lead and take no place in the arc, so the arc
            // is laid out again when a team changes.
            if (Take(reported ?? new TeamEntry[0])) field.Relayout();

            if (message.@event == "task" && !string.IsNullOrEmpty(message.to)) Launch(string.IsNullOrEmpty(message.from) ? message.lead : message.from, message.to);
            else if (message.@event == "cleared" && !string.IsNullOrEmpty(message.agent)) Flash(message.agent, Cleared);
            else if (message.@event == "refused" && !string.IsNullOrEmpty(message.agent)) Flash(message.agent, Refused);
        }

        // Replaces the teams with what was reported. True if anyone's place in
        // one changed. A team that stays keeps its label and where its ring is.
        bool Take(TeamEntry[] reported)
        {
            var next = new List<Team>();
            var leads = new HashSet<string>();
            foreach (TeamEntry entry in reported)
                if (entry != null && !string.IsNullOrEmpty(entry.lead)) leads.Add(entry.lead);

            var taken = new HashSet<string>();
            var added = new HashSet<string>();
            bool changed = false;
            foreach (TeamEntry entry in reported)
            {
                if (entry == null || string.IsNullOrEmpty(entry.lead) || !added.Add(entry.lead)) continue;
                var workers = new List<string>();
                // A name is in one place only: never a lead's worker as well.
                if (entry.workers != null)
                    foreach (string worker in entry.workers)
                        if (!string.IsNullOrEmpty(worker) && !leads.Contains(worker) && taken.Add(worker)) workers.Add(worker);
                Team team = Of(entry.lead);
                if (team == null)
                {
                    team = new Team { lead = entry.lead };
                    Read(team);
                    changed = true;
                }
                else
                {
                    if (workers.Count != team.workers.Count) changed = true;
                    foreach (string worker in workers) if (!team.workers.Contains(worker)) changed = true;
                }
                team.workers.Clear();
                team.workers.AddRange(workers);
                next.Add(team);
            }

            foreach (Team old in teams)
            {
                if (next.Contains(old)) continue;
                changed = true;
                if (old.summary != null)
                {
                    old.summary.gameObject.SetActive(false); // takes it out of play now
                    Destroy(old.summary.gameObject);
                }
            }

            teams.Clear();
            teams.AddRange(next);
            byLead.Clear();
            byWorker.Clear();
            foreach (Team team in teams)
            {
                byLead[team.lead] = team;
                foreach (string worker in team.workers) byWorker[worker] = team;
            }
            return changed;
        }

        AgentView Find(string agentName)
        {
            if (agentName == null) return null;
            // By index: this runs every frame, and foreach here would allocate.
            for (int i = 0; i < field.Views.Count; i++)
            {
                AgentView view = field.Views[i];
                if (view != null && view.AgentName == agentName) return view;
            }
            return null;
        }

        static Vector3 ShapeOf(AgentView view)
        {
            return view.transform.TransformPoint(view.ShapePosition);
        }

        void Launch(string from, string worker)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Task for " + worker;
            Destroy(go.GetComponent<Collider>());
            go.transform.localScale = Vector3.one * 0.018f;
            var dotRenderer = go.GetComponent<Renderer>();
            dotRenderer.sharedMaterial = dotMaterial;
            dotRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.SetActive(false); // shown once both ends are in the scene
            dots.Add(new Dot { transform = go.transform, from = from, to = worker, started = -1f });
        }

        void Flash(string worker, Color color)
        {
            if (!links.TryGetValue(worker, out Link link)) return;
            link.flash = color;
            link.flashUntil = Time.unscaledTime + FlashSeconds;
        }

        void LateUpdate()
        {
            ShowRank();
            showing.Clear();
            for (int i = 0; i < teams.Count; i++)
            {
                AgentView boss = Find(teams[i].lead);
                if (boss != null) Orbit(teams[i], boss);
            }
            Ease();

            for (int i = 0; i < teams.Count; i++)
            {
                Team team = teams[i];
                AgentView boss = Find(team.lead);
                Summarise(team, boss);
                // One line per worker that is in the scene.
                for (int j = 0; j < team.workers.Count; j++)
                {
                    string worker = team.workers[j];
                    AgentView view = boss != null ? Find(worker) : null;
                    links.TryGetValue(worker, out Link link);
                    if (view == null)
                    {
                        if (link != null) link.line.enabled = false;
                        continue;
                    }
                    if (link == null) links[worker] = link = MakeLink(worker);
                    link.line.enabled = true;
                    link.line.SetPosition(0, ShapeOf(boss));
                    link.line.SetPosition(1, ShapeOf(view));
                    float left = link.flashUntil - Time.unscaledTime;
                    link.material.SetColor(BaseColor, left > 0f ? Color.Lerp(Quiet, link.flash, Mathf.Clamp01(left / FlashSeconds)) : Quiet);
                }
            }
            // Drop the lines of those who are in no team now.
            foreach (var pair in links)
                if (!byWorker.ContainsKey(pair.Key)) pair.Value.line.enabled = false;

            // Tasks in flight, each from its worker's own lead.
            for (int i = dots.Count - 1; i >= 0; i--)
            {
                Dot dot = dots[i];
                AgentView boss = Find(LeadOf(dot.to) ?? (IsLead(dot.from) ? dot.from : null));
                AgentView target = boss != null ? Find(dot.to) : null;
                if (target == null)
                {
                    // A new worker takes a moment to appear; give up after a while.
                    if (dot.started < 0f) dot.started = -Time.unscaledTime - 1f;
                    if (Time.unscaledTime + dot.started + 1f > 20f) { Destroy(dot.transform.gameObject); dots.RemoveAt(i); }
                    continue;
                }
                if (dot.started < 0f) { dot.started = Time.unscaledTime; dot.transform.gameObject.SetActive(true); target.Play(Sounds.Send, 0.4f); }
                float t = (Time.unscaledTime - dot.started) / TravelSeconds;
                if (t >= 1f)
                {
                    Flash(dot.to, Task);
                    Destroy(dot.transform.gameObject);
                    dots.RemoveAt(i);
                    continue;
                }
                dot.transform.position = Vector3.Lerp(ShapeOf(boss), ShapeOf(target), Mathf.SmoothStep(0f, 1f, t));
            }
        }

        // Each agent's shape gets the number of dimensions its rank calls for.
        void ShowRank()
        {
            for (int i = 0; i < field.Views.Count; i++)
            {
                AgentView view = field.Views[i];
                if (view == null) continue;
                if (!shapes.TryGetValue(view, out Tesseract shape))
                {
                    shape = view.GetComponentInChildren<Tesseract>();
                    shapes[view] = shape;
                }
                if (shape == null) continue;
                shape.SetDimension(IsLead(view.AgentName) || view.AgentName == GuideOrb.GuideName ? 5 : IsWorker(view.AgentName) ? 3 : 4);
            }
            foreach (AgentView view in shapes.Keys) if (view == null) stale.Add(view);
            foreach (AgentView view in stale) shapes.Remove(view);
            stale.Clear();
        }

        // Workers are moons: small bare shapes circling their lead's shape, with
        // no terminal of their own to crowd the room. A worker that is selected,
        // or that needs an answer, comes forward in front of its lead with its
        // terminal showing, and goes back when it is done. In team view every
        // worker is forward, each in its own place (Spread). A collapsed team's
        // ring is tighter and slower and takes in hand-placed workers; one that
        // comes forward then stands to the side, clear of the team's label.
        void Orbit(Team team, AgentView boss)
        {
            bool tight = Folds(team), spread = Spreads(team);
            float turning = tight ? TightDegreesPerSecond : OrbitDegreesPerSecond;
            float wide = tight ? TightWide : OrbitWide, deep = tight ? TightDeep : OrbitDeep;
            team.orbit = Mathf.Repeat(team.orbit + turning * Time.unscaledDeltaTime, 360f);
            float size = boss.transform.localScale.x;
            Quaternion facing = boss.transform.localRotation;
            // Agents all hang under the same parent, so this is laid out in its space.
            Vector3 centre = boss.transform.localPosition + facing * (boss.ShapePosition * size);

            int count = 0, forward = 0;
            for (int i = 0; i < team.workers.Count; i++) if (Find(team.workers[i]) != null) count++;
            int place = 0;
            for (int i = 0; i < team.workers.Count; i++)
            {
                string worker = team.workers[i];
                AgentView view = Find(worker);
                if (view == null) continue;
                int at = place++;
                if (!keys.TryGetValue(worker, out Keys key))
                    keys[worker] = key = new Keys { moon = MoonPrefix + worker, hidden = HiddenPrefix + worker, placed = PlacedPrefix + worker };
                // Hidden once, when first seen; Ctrl+W on a worker still shows its terminal for good.
                if (PlayerPrefs.GetInt(key.moon, 0) == 0)
                {
                    PlayerPrefs.SetInt(key.moon, 1);
                    PlayerPrefs.SetInt(key.hidden, 1);
                }
                // Collapsed, a saved place is ignored here but kept for later.
                bool byHand = view == Hands.Held || (!tight && PlayerPrefs.HasKey(key.placed));
                // Team view shows a hand-placed worker's terminal too, where it is.
                if (spread && (byHand || at < Slots)) showing.Add(worker);
                if (byHand) continue;
                // A place is kept for each worker, so moving one by hand does not
                // shuffle the others. Any past the sixth stay on the ring.
                if (spread && at < Slots) { Spread(view, boss, at); continue; }

                bool front = view.Selected || view.State == "needs_approval";
                if (front)
                {
                    float scale = size * 0.8f;
                    float across = forward * 0.46f;
                    // Right of the team, then left, then further out.
                    if (tight) across = (forward % 2 == 0 ? 1f : -1f) * (FoldedFront + forward / 2 * 0.46f);
                    forward++;
                    across *= size;
                    view.transform.localPosition = boss.transform.localPosition + facing * new Vector3(across, 0.1f * size, -0.32f);
                    view.transform.localRotation = facing;
                    view.transform.localScale = Vector3.one * scale;
                }
                else
                {
                    float scale = size * (tight ? TightScale : MoonScale);
                    float angle = (team.orbit + at * 360f / Mathf.Max(1, count)) * Mathf.Deg2Rad;
                    Vector3 point = centre + facing * new Vector3(Mathf.Cos(angle) * wide * size, Mathf.Sin(angle * 2f) * 0.02f * size, -Mathf.Sin(angle) * deep * size);
                    // Put the moon's shape, not its hidden terminal's centre, on the ring.
                    view.transform.localPosition = point - facing * (view.ShapePosition * scale);
                    view.transform.localRotation = facing;
                    view.transform.localScale = Vector3.one * scale;
                }
            }
        }

        // Team view: puts a worker in its place around its lead, facing the user.
        // Places 0 to 3 are the lower row (left, right, further left, further
        // right); 4 and 5 are above the first two.
        void Spread(AgentView view, AgentView boss, int place)
        {
            Vector3 eye = Vector3.up * (Recenter.Instance != null ? Recenter.Instance.seatedEyeHeight : 1.2f);
            Vector3 toLead = boss.transform.localPosition - eye;
            float flat = Mathf.Sqrt(toLead.x * toLead.x + toLead.z * toLead.z);
            float away = Mathf.Clamp(flat, 0.6f, 3f);
            float leadTurn = Mathf.Atan2(toLead.x, toLead.z) * Mathf.Rad2Deg;
            float leadRise = Mathf.Atan2(toLead.y, flat) * Mathf.Rad2Deg;

            float squeeze = ArcPlan.Squeeze;
            float inner = InnerColumn(boss, away, squeeze);
            float side = place % 2 == 0 ? -1f : 1f;
            float turn = leadTurn + side * (place == 2 || place == 3 ? inner + OuterStep * squeeze : inner);
            float rise = Mathf.Max(LowestRow, leadRise - RowBelowLead) + (place >= 4 ? RowStep : 0f);

            // Fitted into the same box whatever shape the user has stretched it to.
            float fit = Mathf.Min(SlotMaxScale, Mathf.Min(SlotWide / (view.Size.x + 0.012f), SlotHigh / (view.Size.y + 0.012f)));
            Quaternion facing = Quaternion.Euler(-rise, turn, 0f); // +Z points from the user to the terminal
            view.transform.localPosition = eye + facing * Vector3.forward * away;
            view.transform.localRotation = facing;
            view.transform.localScale = Vector3.one * (fit * squeeze * away / SlotDistance);
        }

        // Team view: how far from the lead's middle the nearest column stands, in
        // degrees. A wider or larger lead pushes the columns further out.
        static float InnerColumn(AgentView boss, float away, float squeeze)
        {
            // A narrow terminal's row of buttons can be wider than the terminal.
            float reach = Mathf.Max(boss.Size.x / 2f + LeadSide, AgentBar.LeadRowHalf);
            float leadHalf = Mathf.Atan2(reach * boss.transform.localScale.x, away) * Mathf.Rad2Deg;
            return Mathf.Max(MinInner * squeeze, leadHalf + (SlotHalfAngle + SideGap) * squeeze);
        }

        // Half the angle a lead and its workers take up in the arc, in degrees,
        // as the team is shown now, before any squeezing. A worker that has come
        // forward for a moment, or been placed by hand, is not counted.
        public static float ClusterHalfAngle(AgentView boss, float distance)
        {
            Team team = Of(boss.AgentName);
            int count = team != null ? team.workers.Count : 0;
            if (count > 0 && Spreads(team))
                return InnerColumn(boss, distance, 1f) + (count > 2 ? OuterStep : 0f) + SlotSelectedHalf;
            float size = boss.transform.localScale.x;
            float half = boss.Size.x / 2f + 0.006f;
            if (count > 0) half = Mathf.Max(half, RingHalf);
            float metres = Folds(team) ? Mathf.Max(TightHalf * size, LabelWide / 2f) : half * size;
            return Mathf.Atan2(metres, distance) * Mathf.Rad2Deg;
        }

        // A collapsed team's label: its project, how many workers and how many
        // are working, orange when something in it is waiting for the user. It
        // sits under the lead's shape, where the terminal was, and moves above
        // the shape while that terminal is showing. Pressing it expands.
        void Summarise(Team team, AgentView boss)
        {
            bool on = boss != null && Folds(team);
            team.summaryShown = boss == null ? 0f : Mathf.MoveTowards(team.summaryShown, on ? 1f : 0f, Time.unscaledDeltaTime / GlideSeconds);
            if (team.summaryShown <= 0f)
            {
                if (team.summary != null && team.summary.gameObject.activeSelf) team.summary.gameObject.SetActive(false);
                return;
            }
            bool open = boss.Selected || Asking(boss);
            if (team.summary == null)
            {
                // Its own object, not the lead's child: its size does not follow
                // the lead's, and a snapshot rebuilding the agents leaves it.
                string lead = team.lead;
                team.summary = Ui.Button(field.content, Vector3.zero, LabelWide, LabelHigh, lead,
                    () => { if (Collapsed(lead)) field.Flash(ToggleCollapsed(lead), 2f); }, 0.2f, "team");
                team.summary.SubStyle(0.15f, Ui.Text);
                team.summary.gameObject.SetActive(false);
            }
            UiButton summary = team.summary;
            if (!summary.gameObject.activeSelf)
            {
                summary.gameObject.SetActive(true);
                team.summaryOver = open ? 1f : 0f;
                team.summaryTextAt = 0f;
            }
            summary.Interactable = on;

            if (on && Time.unscaledTime >= team.summaryTextAt)
            {
                team.summaryTextAt = Time.unscaledTime + 0.25f;
                int count = 0, working = 0;
                bool needs = Asking(boss) || (Menus.Instance != null && Menus.Instance.HasPackageFrom(team.lead));
                foreach (string worker in team.workers)
                {
                    AgentView view = Find(worker);
                    if (view == null) continue;
                    count++;
                    if (view.State == "working") working++;
                    if (Asking(view)) needs = true;
                }
                summary.Set(ProjectGroups.ProjectName(boss.AgentName),
                    count + (count == 1 ? " worker, " : " workers, ") + working + " working" + (needs ? " - needs you" : ""));
                summary.Fill = needs ? Ui.Warm : Ui.ButtonFill;
            }

            team.summaryOver = Mathf.MoveTowards(team.summaryOver, open ? 1f : 0f, Time.unscaledDeltaTime / GlideSeconds);
            float size = boss.transform.localScale.x;
            float high = LabelHigh * ArcPlan.Squeeze;
            float rise = Mathf.Lerp(-(LabelUnder * size + high / 2f), LabelOver * size + high / 2f, Mathf.SmoothStep(0f, 1f, team.summaryOver));
            Vector3 point = ShapeOf(boss) + boss.transform.up * rise;
            if (head == null && Camera.main != null) head = Camera.main.transform;
            Transform label = summary.transform;
            if (head != null)
            {
                point += (head.position - point).normalized * (LabelForward * size);
                label.SetPositionAndRotation(point, Quaternion.LookRotation(point - head.position, Vector3.up));
            }
            else label.SetPositionAndRotation(point, boss.transform.rotation);
            label.localScale = Vector3.one * (Mathf.SmoothStep(0f, 1f, team.summaryShown) * ArcPlan.Squeeze);
        }

        static bool Asking(AgentView view)
        {
            return view.State == "needs_approval" || (view.Approvals != null && view.Approvals.Length > 0);
        }

        Link MakeLink(string worker)
        {
            var go = new GameObject("Link to " + worker);
            go.transform.SetParent(transform, false);
            var link = new Link { material = new Material(field.lineMaterial) };
            link.line = go.AddComponent<LineRenderer>();
            link.line.sharedMaterial = link.material;
            link.line.useWorldSpace = true;
            link.line.positionCount = 2;
            link.line.startWidth = link.line.endWidth = LineWidth;
            link.line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            link.line.receiveShadows = false;
            link.material.SetColor(BaseColor, Quiet);
            return link;
        }

        void OnDestroy()
        {
            if (dotMaterial != null) Destroy(dotMaterial);
            foreach (Link link in links.Values) if (link.material != null) Destroy(link.material);
        }
    }
}
