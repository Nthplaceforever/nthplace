using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nthplace
{
    // Which project each agent belongs to, and "Collapse everything but this".
    //
    // An agent's project is the repository its own copy was made from, or else
    // the folder it works in. A team counts as one project, its own lead's.
    //
    // Collapsing everything but one project hides the terminals of all other
    // agents and collapses every team that is not in it. A hidden terminal still
    // shows while its agent is selected or waiting for an approval. Any of them
    // can be expanded by hand meanwhile. Running it again puts things back as
    // they were: each team's settings, and which agents were collapsed. The
    // project focus itself is not remembered between runs.
    public class ProjectGroups : MonoBehaviour
    {
        static ProjectGroups instance;

        AgentField field;
        // Each agent's folder, tidied for comparing, from the latest snapshot.
        readonly Dictionary<string, string> folders = new Dictionary<string, string>();
        bool rearrange;

        string kept;                // the project left open; null while everything shows
        List<TeamLinks.Choice> before; // the teams' settings from before
        // The leads whose teams the user has since opened themselves.
        readonly HashSet<string> released = new HashSet<string>();
        // Which agents the user had collapsed before, by name.
        readonly Dictionary<string, bool> hiddenBefore = new Dictionary<string, bool>();
        readonly HashSet<string> opened = new HashSet<string>(); // expanded by hand since

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<ProjectGroups>() == null)
                agentField.gameObject.AddComponent<ProjectGroups>();
        }

        void Awake()
        {
            instance = this;
            field = GetComponent<AgentField>();
        }

        void OnEnable()
        {
            if (field.brain != null) field.brain.MessageReceived += OnMessage;
        }

        void OnDisable()
        {
            if (field.brain != null) field.brain.MessageReceived -= OnMessage;
        }

        void OnMessage(BrainMessage m)
        {
            if (m.type != "snapshot") return;
            folders.Clear();
            if (m.agents != null)
                foreach (AgentSnapshot a in m.agents)
                {
                    if (a == null || a.name == null) continue;
                    string folder = string.IsNullOrEmpty(a.home) ? a.cwd : a.home;
                    folders[a.name] = (folder ?? "").Replace('\\', '/').TrimEnd('/');
                }
            rearrange = true;
        }

        // The arc was first laid out before the folders above were read.
        void Update()
        {
            if (!rearrange) return;
            rearrange = false;
            field.Relayout();
        }

        string Folder(string agentName)
        {
            return agentName != null && folders.TryGetValue(agentName, out string folder) ? folder : "";
        }

        static bool Same(string a, string b)
        {
            return a.Length > 0 && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // The folder that stands for an agent's project. A lead's stands for its
        // whole team, and for anyone else working in that team's repository.
        string Project(string agentName)
        {
            string lead = TeamLinks.TeamOf(agentName) ?? SharedLead(agentName);
            string team = Folder(lead);
            return team.Length > 0 ? team : Folder(agentName);
        }

        // The lead whose project an agent in no team works on, or null. Of two
        // leads on one project, the first by name.
        string SharedLead(string agentName)
        {
            string own = Folder(agentName);
            if (own.Length == 0) return null;
            string best = null;
            for (int i = 0; i < TeamLinks.Count; i++)
            {
                string lead = TeamLinks.LeadAt(i);
                if (Same(own, Folder(lead)) && Earlier(lead, best)) best = lead;
            }
            if (best != null) return best;
            // A lead working in a sub-folder: its workers' copies name the repository.
            for (int i = 0; i < TeamLinks.Count; i++)
            {
                string lead = TeamLinks.LeadAt(i);
                if (Folder(lead).Length == 0 || !Earlier(lead, best)) continue;
                IReadOnlyList<string> workers = TeamLinks.WorkersOf(lead);
                for (int j = 0; j < workers.Count; j++)
                    if (Same(own, Folder(workers[j]))) { best = lead; break; }
            }
            return best;
        }

        static bool Earlier(string name, string than)
        {
            return than == null || string.CompareOrdinal(name, than) < 0;
        }

        // The lead an agent outside every team stands beside in the arc, or null.
        public static string LeadBeside(string agentName)
        {
            return instance != null && TeamLinks.TeamOf(agentName) == null ? instance.SharedLead(agentName) : null;
        }

        // The last part of the folder of an agent's project, for showing; the
        // agent's own name while no folder is known.
        public static string ProjectName(string agentName)
        {
            string folder = instance != null ? instance.Project(agentName) : "";
            return folder.Length == 0 ? agentName : folder.Substring(folder.LastIndexOf('/') + 1);
        }

        public static bool HidesTerminal(string agentName)
        {
            if (instance == null || instance.kept == null || agentName == GuideOrb.GuideName) return false;
            if (instance.opened.Contains(agentName)) return false;
            // A team the user has opened shows as it would otherwise.
            string lead = TeamLinks.TeamOf(agentName);
            if (lead != null && instance.released.Contains(lead)) return false;
            return !Same(instance.Project(agentName), instance.kept);
        }

        // The user expanded this agent by hand, which counts for more.
        public static void Open(string agentName)
        {
            if (instance != null && instance.kept != null) instance.opened.Add(agentName);
        }

        // Whether a lead's team is collapsed because another project was chosen.
        public static bool CollapsesTeam(string lead)
        {
            return instance != null && instance.kept != null && !instance.released.Contains(lead)
                && !Same(instance.Project(lead), instance.kept);
        }

        // The user opened a team by hand, which counts for more.
        public static void ReleaseTeam(string lead)
        {
            if (instance != null && instance.kept != null) instance.released.Add(lead);
        }

        // Keeps only the project of the selected (or else aimed-at) agent open,
        // or puts everything back. Says what happened.
        public static string Toggle()
        {
            return instance != null ? instance.Switch() : "";
        }

        string Switch()
        {
            if (kept != null)
            {
                kept = null;
                // Only agents still here: a removed one's name starts afresh.
                foreach (AgentView view in field.Views)
                    if (view != null && hiddenBefore.TryGetValue(view.AgentName, out bool hidden)) TerminalSwitch.SetHidden(view.AgentName, hidden);
                TeamLinks.Restore(before);
                return "Everything is back as it was.";
            }
            AgentSelector selector = AgentSelector.Instance;
            string chosen = selector != null ? selector.SelectedName : null;
            if (chosen == null && selector != null && selector.Hovered != null) chosen = selector.Hovered.AgentName;
            if (chosen == null || chosen == GuideOrb.GuideName || Project(chosen).Length == 0)
                return "Select an agent first, then collapse everything but its project.";
            before = TeamLinks.Current();
            hiddenBefore.Clear();
            foreach (AgentView view in field.Views)
                if (view != null) hiddenBefore[view.AgentName] = TerminalSwitch.IsHidden(view.AgentName);
            opened.Clear();
            released.Clear();
            kept = Project(chosen);
            TeamLinks.Rearrange();
            return "Only " + chosen + "'s project is open. Run it again to bring the rest back.";
        }
    }
}
