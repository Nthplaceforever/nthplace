using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

namespace Nthplace
{
    // The home screen's project menu ("Start coding"), for a PC with many
    // projects. Four sections, in this order:
    //
    //   Pinned    the ones the user keeps at the top (remembered on the headset)
    //   In use    projects that have an agent now
    //   Recent    the few changed most recently
    //   All       every project, by name or by most recent
    //
    // A project is listed once among the first three, and again under All. Each
    // row says how many agents are in the project. What does not fit goes on
    // further pages. Typing shows only the projects whose name matches.
    //
    // New project, at the top, asks for a name, has the PC make an empty
    // project, and goes on to the goal screen with it chosen.
    //
    // The brain sends the list most recently used first (those in use ahead of
    // the rest), so "recent" is simply the order received.
    public partial class Home
    {
        const string PinnedKey = "nthplace.projects.pinned";   // folder paths, one per line
        const string ByRecentKey = "nthplace.projects.byRecent";

        const int RecentCount = 4;
        const float ListTop = 0.166f, ListBottom = -0.198f;
        const float HeaderHeight = 0.032f, RowHeight = 0.06f, RowGap = 0.007f;
        const float CellWidth = 0.425f, CellGap = 0.01f, PinWidth = 0.08f, PinGap = 0.005f;
        const int ParentLength = 32; // characters of the parent folder that fit beside the agent count
        const int NameLength = 40;      // the longest project name the brain takes
        const float AnswerWait = 20f;   // seconds to wait for the PC to make a project

        [Serializable] class NewProjectMessage { public string type = "new_project"; public string name; }

        // The New project step.
        readonly StringBuilder newName = new StringBuilder();
        string newFolder;     // where the PC will make it, once it has said
        string newProblem;    // the PC's words for why it could not
        string creating;      // the name asked for and not yet answered
        float creatingUntil;
        TextMeshPro whereLabel;
        UiButton createButton;

        // One line of a page: a section's heading, or up to two projects side by side.
        class Line { public string heading; public Project left, right; }

        // What a button in the list does, so the keyboard keeps its place when the list is rebuilt.
        readonly Dictionary<UiButton, string> navKeys = new Dictionary<UiButton, string>();
        // Where each agent in its own copy was copied from, by agent name.
        readonly Dictionary<string, string> agentHomes = new Dictionary<string, string>();
        bool projectsStale;

        static string KeyOf(string path)
        {
            return (path ?? "").Replace('\\', '/').TrimEnd('/').ToLowerInvariant();
        }

        void NoteAgents(BrainMessage m)
        {
            agentHomes.Clear();
            if (m.agents != null)
                foreach (AgentSnapshot agent in m.agents)
                    if (!string.IsNullOrEmpty(agent.home)) agentHomes[agent.name] = agent.home;
            projectsStale = true; // an agent came or went
        }

        // --- what there is to list -------------------------------------------------

        static List<string> LoadPins()
        {
            var pins = new List<string>();
            foreach (string path in PlayerPrefs.GetString(PinnedKey, "").Split('\n'))
                if (path.Length > 0) pins.Add(path);
            return pins;
        }

        void TogglePin(Project project)
        {
            List<string> pins = LoadPins();
            string key = KeyOf(project.path);
            if (pins.RemoveAll(path => KeyOf(path) == key) == 0) pins.Add(project.path);
            PlayerPrefs.SetString(PinnedKey, string.Join("\n", pins));
            PlayerPrefs.Save();
            RefreshProjects();
        }

        // The brain's projects, plus any it left out that are pinned or have an
        // agent, each with its number of agents.
        List<Project> Collect()
        {
            var all = new List<Project>();
            var byKey = new Dictionary<string, Project>();

            Project Include(string path, string name, int rank)
            {
                string key = KeyOf(path);
                if (byKey.TryGetValue(key, out Project there)) return there;
                var added = new Project { name = name, path = path, rank = rank };
                byKey[key] = added;
                all.Add(added);
                return added;
            }

            for (int i = 0; i < projects.Count; i++) Include(projects[i].path, projects[i].name, i);
            if (projects.Count == 0) return all; // not heard from the PC yet

            foreach (AgentView view in field.Views)
            {
                if (view == null || view.AgentName == GuideOrb.GuideName) continue;
                Project owner = null;
                if (agentHomes.TryGetValue(view.AgentName, out string home))
                    owner = Include(home, LeafOf(home), int.MaxValue);
                else if (!string.IsNullOrEmpty(view.Cwd))
                {
                    // The agent may be in a folder inside a project; the closest one counts.
                    string cwd = KeyOf(view.Cwd);
                    foreach (Project project in all)
                    {
                        string key = KeyOf(project.path);
                        bool inside = cwd == key || cwd.StartsWith(key + "/", StringComparison.Ordinal);
                        if (inside && (owner == null || key.Length > KeyOf(owner.path).Length)) owner = project;
                    }
                    // A worker's copy is not a project of its own.
                    if (owner == null && !cwd.Contains("/.nthplace/work/")) owner = Include(view.Cwd, LeafOf(view.Cwd), int.MaxValue);
                }
                if (owner != null) owner.agents++;
            }

            foreach (string path in LoadPins()) Include(path, LeafOf(path), int.MaxValue);
            return all;
        }

        static int ByName(Project a, Project b)
        {
            int order = string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase);
            return order != 0 ? order : string.Compare(a.path, b.path, StringComparison.OrdinalIgnoreCase);
        }

        static int ByRecent(Project a, Project b)
        {
            return a.rank != b.rank ? a.rank.CompareTo(b.rank) : ByName(a, b);
        }

        // --- pages -------------------------------------------------------------------

        // Adds a section's projects to the pages, two to a line. A section that
        // runs onto the next page has its heading repeated there.
        static void AddSection(List<List<Line>> pages, ref float used, string heading, List<Project> items)
        {
            float room = ListTop - ListBottom + 0.0001f;
            bool needsHeading = true;
            for (int i = 0; i < items.Count; i += Columns)
            {
                float height = RowHeight + RowGap + (needsHeading ? HeaderHeight : 0f);
                if (pages.Count == 0 || used + height - RowGap > room)
                {
                    pages.Add(new List<Line>());
                    used = 0f;
                    height = RowHeight + RowGap + HeaderHeight;
                    needsHeading = true;
                }
                List<Line> current = pages[pages.Count - 1];
                if (needsHeading) current.Add(new Line { heading = i == 0 ? heading : heading + " (continued)" });
                needsHeading = false;
                current.Add(new Line { left = items[i], right = i + 1 < items.Count ? items[i + 1] : null });
                used += height;
            }
        }

        void BuildProjects()
        {
            title.text = "Start coding";
            navKeys.Clear();
            projectsStale = false;

            var pinned = new HashSet<string>();
            foreach (string path in LoadPins()) pinned.Add(KeyOf(path));
            bool byRecent = PlayerPrefs.GetInt(ByRecentKey, 0) == 1;
            List<Project> all = Collect();
            all.Sort(byRecent ? (Comparison<Project>)ByRecent : ByName);

            string wanted = filter.ToString().Trim().ToLowerInvariant();
            bool typedPath = wanted.Length > 2 && (wanted.Contains(":") || wanted.Contains("\\") || wanted.Contains("/"));
            shown.Clear();
            var pages = new List<List<Line>>();
            float used = 0f;
            if (wanted.Length > 0)
            {
                // One list while filtering: pinned first, then in use, then the rest.
                bool Matches(Project p) => p.name.ToLowerInvariant().Contains(wanted) || (typedPath && KeyOf(p.path).Contains(KeyOf(wanted)));
                shown.AddRange(all.FindAll(p => Matches(p) && pinned.Contains(KeyOf(p.path))));
                shown.AddRange(all.FindAll(p => Matches(p) && !pinned.Contains(KeyOf(p.path)) && p.agents > 0));
                shown.AddRange(all.FindAll(p => Matches(p) && !pinned.Contains(KeyOf(p.path)) && p.agents == 0));
                AddSection(pages, ref used, "Matching", shown);
            }
            else
            {
                List<Project> kept = all.FindAll(p => pinned.Contains(KeyOf(p.path)));
                kept.Sort(ByName);
                List<Project> busy = all.FindAll(p => p.agents > 0 && !pinned.Contains(KeyOf(p.path)));
                busy.Sort(ByName);
                List<Project> recent = all.FindAll(p => p.agents == 0 && p.rank != int.MaxValue && !pinned.Contains(KeyOf(p.path)));
                recent.Sort(ByRecent);
                if (recent.Count > RecentCount) recent.RemoveRange(RecentCount, recent.Count - RecentCount);
                AddSection(pages, ref used, "Pinned", kept);
                AddSection(pages, ref used, "In use", busy);
                AddSection(pages, ref used, "Recent", recent);
                AddSection(pages, ref used, byRecent ? "All, most recent first" : "All, by name", all);
                shown.AddRange(all);
            }

            if (projects.Count == 0) subtitle.text = brain.Connected ? "Looking for the projects on your PC..." : "Not connected to your PC yet.";
            else if (typedPath && shown.Count == 0) subtitle.text = "Press Enter to use this folder:  " + Ui.Clean(filter.ToString()) + "_";
            else if (filter.Length > 0)
                subtitle.text = (shown.Count == 0 ? "No project matches" : shown.Count + (shown.Count == 1 ? " match" : " matches")) + " for:  " + Ui.Clean(filter.ToString()) + "_     (Esc clears)";
            else subtitle.text = "Which project?   Type to filter by name.";

            projectPages = Mathf.Max(1, pages.Count);
            page = Mathf.Clamp(page, 0, projectPages - 1);

            if (pages.Count > 0)
            {
                float y = ListTop;
                foreach (Line line in pages[page])
                {
                    if (line.heading != null)
                    {
                        Ui.Label(content, new Vector3(0f, y - HeaderHeight * 0.5f, -0.003f), W - 2f * Margin, HeaderHeight, line.heading, 0.095f, Ui.Dim, TextAlignmentOptions.MidlineLeft);
                        y -= HeaderHeight;
                        continue;
                    }
                    float middle = y - RowHeight * 0.5f;
                    AddProject(line.left, -(CellWidth + CellGap) * 0.5f, middle, pinned);
                    if (line.right != null) AddProject(line.right, (CellWidth + CellGap) * 0.5f, middle, pinned);
                    y -= RowHeight + RowGap;
                }
            }
            navColumns = 1; // up and down go by where the buttons are (MoveInList)

            // At the top, beside Close. Added after the list, so the keyboard still starts on a project.
            Keyed(Add(new Vector3(W / 2f - Margin - 0.205f, H / 2f - 0.055f, 0f), 0.18f, 0.05f, "New project", OpenNewProject, 0.1f, null, Ui.Good), "new");

            float bottom = -0.228f, tall = 0.048f;
            Keyed(Add(new Vector3(-0.37f, bottom, 0f), 0.12f, tall, "Home", () => Show(Screen.Main), 0.095f), "home");
            Keyed(Add(new Vector3(-0.2f, bottom, 0f), 0.19f, tall, byRecent ? "Sort: recent" : "Sort: name", ToggleSort, 0.095f), "sort").Interactable = filter.Length > 0 || all.Count > 1;
            if (projectPages > 1)
            {
                UiButton back = Keyed(Add(new Vector3(0.23f, bottom, 0f), 0.13f, tall, "Back", () => TurnPage(-1), 0.095f), "back");
                back.Interactable = page > 0;
                UiButton next = Keyed(Add(new Vector3(0.365f, bottom, 0f), 0.13f, tall, "Next", () => TurnPage(1), 0.095f), "next");
                next.Interactable = page < projectPages - 1;
                Ui.Label(content, new Vector3(0.06f, bottom, -0.003f), 0.18f, 0.04f, "Page " + (page + 1) + " of " + projectPages, 0.09f, Ui.Dim, TextAlignmentOptions.Center);
            }
        }

        void AddProject(Project project, float x, float y, HashSet<string> pinned)
        {
            float width = CellWidth - PinWidth - PinGap;
            string count = project.agents == 0 ? "No agents" : project.agents + (project.agents == 1 ? " agent" : " agents");
            // The end of the parent folder tells two projects of the same name apart.
            string parent = ParentOf(project.path);
            if (parent.Length > ParentLength) parent = "..." + parent.Substring(parent.Length - ParentLength + 3);
            UiButton open = Add(new Vector3(x - CellWidth * 0.5f + width * 0.5f, y, 0f), width, RowHeight, project.name, () => Choose(project), 0.13f, count + "   " + parent);
            open.Align(TextAlignmentOptions.MidlineLeft);
            if (project.agents > 0) open.SubStyle(0.13f * 0.62f, Ui.Text);

            bool isPinned = pinned.Contains(KeyOf(project.path));
            UiButton pin = Add(new Vector3(x + CellWidth * 0.5f - PinWidth * 0.5f, y, 0f), PinWidth, RowHeight, isPinned ? "Unpin" : "Pin", () => TogglePin(project), 0.09f, null, isPinned ? Ui.Selected : (Color?)null);

            // A project can be on a page twice (its own section and All); the first keeps the plain key.
            string key = KeyOf(project.path);
            if (navKeys.ContainsValue("open " + key)) key += " again";
            Keyed(open, "open " + key);
            Keyed(pin, "pin " + key);
        }

        static string ParentOf(string path)
        {
            string trimmed = path.TrimEnd('\\', '/');
            int cut = Mathf.Max(trimmed.LastIndexOf('\\'), trimmed.LastIndexOf('/'));
            return cut > 0 ? trimmed.Substring(0, cut) : "";
        }

        UiButton Keyed(UiButton button, string key)
        {
            navKeys[button] = key;
            return button;
        }

        // --- a new project -------------------------------------------------------

        void OpenNewProject()
        {
            newName.Clear();
            newFolder = null;
            newProblem = null;
            Show(Screen.NewProject);
            brain.Send(JsonUtility.ToJson(new ReportRequest { kind = "projects_folder" }));
        }

        void BuildNewProject()
        {
            title.text = "New project";
            subtitle.text = "What is it called?  Type a name, then press Enter.";
            float boxWidth = W - 2f * Margin, boxHeight = 0.075f, boxY = 0.1f;
            Ui.Rounded(content, new Vector3(0f, boxY, -0.002f), boxWidth, boxHeight, Ui.Inset, 0.014f, 0.0012f, new Color(1f, 1f, 1f, 0.16f), 2994, out _, "Name box");
            typedLabel = Ui.Label(content, new Vector3(0f, boxY, -0.0035f), boxWidth - 0.03f, boxHeight - 0.02f, "", 0.15f, Ui.Text, TextAlignmentOptions.MidlineLeft);
            whereLabel = Ui.Label(content, new Vector3(0f, -0.04f, -0.003f), boxWidth, 0.13f, "", 0.11f, Ui.Dim, TextAlignmentOptions.TopLeft);

            float bottom = -0.205f;
            Add(new Vector3(-0.36f, bottom, 0f), 0.14f, 0.06f, "Back", OpenProjectsKeep, 0.1f);
            createButton = Add(new Vector3(0.3f, bottom, 0f), 0.26f, 0.06f, "Create", CreateProject, 0.14f, null, Ui.Good);
            navColumns = 1;
            focus = 1;
            ShowNewProject();
        }

        void ShowNewProject()
        {
            if (typedLabel == null || whereLabel == null) return;
            typedLabel.text = Ui.Clean(newName.ToString()) + "_";
            if (newProblem != null) whereLabel.text = Ui.Clean(newProblem);
            else if (creating != null) whereLabel.text = "Creating...";
            else if (newFolder == null) whereLabel.text = brain.Connected ? "Asking your PC where it will go..." : "Not connected to your PC yet.";
            else
            {
                string separator = newFolder.IndexOf('\\') >= 0 ? "\\" : "/";
                string path = newFolder.TrimEnd('\\', '/') + separator + newName.ToString().Trim();
                whereLabel.text = "It will be created at:\n" + Ui.Clean(path);
            }
            whereLabel.color = newProblem != null ? Ui.Text : Ui.Dim;
            createButton.Interactable = creating == null && newName.ToString().Trim().Length > 0;
        }

        void OnProjectsFolder(string folder)
        {
            newFolder = folder;
            if (open && screen == Screen.NewProject) ShowNewProject();
        }

        void CreateProject()
        {
            string name = newName.ToString().Trim();
            if (creating != null || name.Length == 0) return;
            if (!brain.Connected) { newProblem = "Not connected to your PC yet."; ShowNewProject(); return; }
            creating = name;
            creatingUntil = Time.unscaledTime + AnswerWait;
            newProblem = null;
            brain.Send(JsonUtility.ToJson(new NewProjectMessage { name = name }));
            ShowNewProject();
        }

        void OnProjectMade(BrainMessage m)
        {
            if (creating == null || m.name != creating) return;
            creating = null;
            bool here = open && screen == Screen.NewProject;
            if (!m.ok)
            {
                newProblem = m.message;
                if (here) ShowNewProject();
                else field.Flash(Ui.Clean(m.message), 6f);
                return;
            }
            var project = new Project { name = LeafOf(m.path), path = m.path };
            if (here) Choose(project);
            else field.Flash("Made the project " + Ui.Clean(project.name) + ". It is in Start coding.", 5f);
        }

        void WaitForProject()
        {
            if (creating == null || Time.unscaledTime < creatingUntil) return;
            creating = null;
            newProblem = "Your PC did not answer. Look in the list of projects before trying again.";
            if (open && screen == Screen.NewProject) ShowNewProject();
        }

        // --- moving about --------------------------------------------------------

        // Rebuilds the list in place, keeping the keyboard on the same button.
        void RefreshProjects()
        {
            int keep = focus;
            string key = null;
            // With nothing listed yet there was no place to keep: start at the first project.
            bool listed = false;
            foreach (string each in navKeys.Values) if (each.StartsWith("open ", StringComparison.Ordinal)) listed = true;
            if (!listed) keep = 0;
            else if (focus >= 0 && focus < nav.Count) navKeys.TryGetValue(nav[focus], out key);
            Rebuild();
            focus = Mathf.Clamp(keep, 0, Mathf.Max(0, nav.Count - 1));
            for (int i = 0; i < nav.Count; i++)
                if (key != null && navKeys.TryGetValue(nav[i], out string there) && there == key) { focus = i; break; }
        }

        void TurnPage(int by)
        {
            int to = Mathf.Clamp(page + by, 0, projectPages - 1);
            if (to == page) return;
            page = to;
            RefreshProjects();
            // On the first or last page the button just used is off; go to the list.
            if (focus < nav.Count && !nav[focus].Interactable) focus = 0;
        }

        void ToggleSort()
        {
            PlayerPrefs.SetInt(ByRecentKey, PlayerPrefs.GetInt(ByRecentKey, 0) == 1 ? 0 : 1);
            PlayerPrefs.Save();
            RefreshProjects();
        }

        // The up and down arrows: the closest button on the next line that way.
        void MoveInList(int dy)
        {
            if (focus < 0 || focus >= nav.Count) return;
            Vector3 from = nav[focus].transform.localPosition;
            int best = -1;
            float bestLine = float.MaxValue, bestAside = float.MaxValue;
            for (int i = 0; i < nav.Count; i++)
            {
                if (!nav[i].Interactable) continue;
                Vector3 to = nav[i].transform.localPosition;
                float line = (from.y - to.y) * dy; // positive when it lies that way
                if (line < 0.01f) continue;
                float aside = Mathf.Abs(to.x - from.x);
                bool nearer = line < bestLine - 0.01f;
                if (best < 0 || nearer || (line < bestLine + 0.01f && aside < bestAside)) { best = i; bestLine = line; bestAside = aside; }
            }
            if (best >= 0) focus = best;
        }
    }
}
