using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

namespace Nthplace
{
    // Reading view, the way a terminal shows a conversation unless the user asks
    // for the steps: the agent's words are the main text, what the user typed is
    // one short line, and each run of tool steps and thoughts between messages
    // is folded to one dim line. A note that a step was cleared, by rule or by
    // the lead, is only counted in that line. A failed step keeps its title and a
    // refusal its note, both in red, and while the agent works the last line says
    // what it is doing now.
    //
    // Fold is a pure function from the output entries to lines. The colours are
    // painted onto the letters after TextMeshPro has laid them out, so rich
    // text stays off and nothing an agent writes is ever read as markup.
    public static class ReadingView
    {
        // One piece of an agent's output, as the brain sends it.
        public sealed class Entry
        {
            public string kind;
            public readonly StringBuilder text = new StringBuilder();
            public string title = "";
            public string status = "";
        }

        public enum Tone { Words, You, Steps, Failed, Note, Now }

        public readonly struct Line
        {
            public readonly string Text;
            public readonly Tone Tone;
            public Line(string text, Tone tone) { Text = text; Tone = tone; }
        }

        const int YouChars = 100;   // what the user typed is cut to this
        const int TitleChars = 90;  // so is a tool's title
        const int MostFailed = 3;   // failed steps named in one run; the rest are counted

        // How the brain's system notes about a step's permission begin (agent.ts).
        // Change them there and here together.
        const string ByRule = "Allowed by rule (";
        const string ByLead = "Allowed by the lead: ";
        const string RefusedByLead = "Refused by the lead: ";
        // The gatekeeper decides most of a worker's requests in the lead's place (brain/src/gate.ts).
        const string ByGate = "Allowed by the gatekeeper: ";
        const string RefusedByGate = "Refused by the gatekeeper: ";
        const string RefusedForAgent = "Not allowed for this agent: ";

        // --- which view an agent shows ----------------------------------------

        const string StepsKey = "nthplace.steps."; // 1: this agent shows the raw terminal

        public static bool ShowsSteps(string agentName)
        {
            return PlayerPrefs.GetInt(StepsKey + agentName, 0) == 1;
        }

        public static void Remember(string agentName, bool steps)
        {
            if (steps) PlayerPrefs.SetInt(StepsKey + agentName, 1);
            else PlayerPrefs.DeleteKey(StepsKey + agentName);
            PlayerPrefs.Save();
        }

        // --- folding ----------------------------------------------------------

        // busy: the agent is in a turn, so the last line says what it is doing.
        public static List<Line> Fold(IReadOnlyList<Entry> entries, bool busy)
        {
            var lines = new List<Line>();
            var steps = new List<Entry>();  // the tools and thoughts since the last message
            var notes = new List<Entry>();  // system notes among them, shown after their line
            int byRule = 0, byLead = 0;     // steps cleared with nobody asking the user

            void EndRun()
            {
                Summarise(steps, byRule, byLead, lines);
                foreach (Entry note in notes) AddNote(note, lines);
                steps.Clear();
                notes.Clear();
                byRule = byLead = 0;
            }

            foreach (Entry e in entries)
            {
                switch (e.kind)
                {
                    case "tool":
                    case "thought":
                        steps.Add(e);
                        break;
                    case "system":
                        if (Begins(e, ByRule)) { byRule++; break; }
                        if (Begins(e, ByLead) || Begins(e, ByGate)) { byLead++; break; }
                        // A note does not break a run, or an agent allowed by
                        // rule would get a line of steps for every step.
                        if (steps.Count > 0) notes.Add(e);
                        else AddNote(e, lines);
                        break;
                    case "user":
                        EndRun();
                        if (lines.Count > 0) lines.Add(new Line("", Tone.Words)); // between turns
                        lines.Add(new Line("You: " + OneLine(e.text.ToString(), YouChars), Tone.You));
                        break;
                    default:
                        string words = e.text.ToString().Trim('\r', '\n');
                        if (words.Trim().Length == 0) break;
                        EndRun();
                        lines.Add(new Line(words, Tone.Words));
                        break;
                }
            }
            EndRun();

            if (busy) lines.Add(new Line(Doing(entries), Tone.Now));
            return lines;
        }

        static void AddNote(Entry note, List<Line> lines)
        {
            Tone tone = Begins(note, RefusedByLead) || Begins(note, RefusedByGate) || Begins(note, RefusedForAgent) ? Tone.Failed : Tone.Note;
            lines.Add(new Line("! " + note.text.ToString().TrimEnd('\r', '\n'), tone));
        }

        static bool Begins(Entry note, string start)
        {
            return note.text.ToString().StartsWith(start, StringComparison.Ordinal);
        }

        // "12 steps: edited 3 files, ran 2 commands; 9 allowed by rule, 1 by the
        // lead", then the steps that failed.
        static void Summarise(List<Entry> run, int byRule, int byLead, List<Line> lines)
        {
            var allowed = new List<string>();
            if (byRule > 0) allowed.Add(byRule + " allowed by rule");
            if (byLead > 0) allowed.Add(byLead + (byRule > 0 ? " by the gatekeeper or lead" : " allowed by the gatekeeper or lead"));
            string cleared = string.Join(", ", allowed);
            if (run.Count == 0)
            {
                // Cleared steps whose own entries are not in this run.
                if (cleared.Length > 0) lines.Add(new Line(cleared, Tone.Steps));
                return;
            }
            if (cleared.Length > 0) cleared = "; " + cleared;
            var edited = new HashSet<string>();
            var read = new HashSet<string>();
            var failed = new List<Entry>();
            int total = 0, commands = 0, searches = 0, pages = 0, others = 0;
            foreach (Entry e in run)
            {
                if (e.kind != "tool") continue;
                total++;
                if (e.status == "failed") { failed.Add(e); continue; }
                if (e.status != "completed") continue; // still going: the "now" line names it
                string title = e.title.Trim();
                int space = title.IndexOf(' ');
                string verb = space < 0 ? title : title.Substring(0, space);
                string rest = space < 0 ? title : title.Substring(space + 1);
                switch (verb)
                {
                    case "Edit": case "Write": case "MultiEdit": case "NotebookEdit": case "Create": case "Delete":
                        edited.Add(rest); break;
                    case "Read": read.Add(rest); break;
                    case "grep": case "Grep": case "Glob": case "Find": case "Search": case "List": case "LS":
                        searches++; break;
                    case "Fetch": case "WebFetch": case "WebSearch":
                        pages++; break;
                    default:
                        if (LooksLikeCommand(title)) commands++;
                        else if (title.StartsWith("\"")) pages++; // a web search is titled by its quoted words
                        else others++;
                        break;
                }
            }

            if (total == 0) { lines.Add(new Line("Thought it over" + cleared, Tone.Steps)); return; }

            var did = new List<string>();
            if (edited.Count > 0) did.Add("edited " + Count(edited.Count, "file"));
            if (commands > 0) did.Add("ran " + Count(commands, "command"));
            if (read.Count > 0) did.Add("read " + Count(read.Count, "file"));
            if (searches > 0) did.Add("searched " + Count(searches, "time"));
            if (pages > 0) did.Add("looked up " + Count(pages, "page"));
            if (others > 0 && did.Count > 0) did.Add(others + " other");
            if (failed.Count > 0) did.Add(failed.Count + " failed");
            string summary = Count(total, "step");
            if (did.Count > 0) summary += ": " + string.Join(", ", did);
            lines.Add(new Line(summary + cleared, Tone.Steps));

            int first = Mathf.Max(0, failed.Count - MostFailed);
            if (first > 0) lines.Add(new Line(Count(first, "earlier failed step") + " (press Steps to see)", Tone.Failed));
            for (int i = first; i < failed.Count; i++)
                lines.Add(new Line("Failed: " + OneLine(failed[i].title, TitleChars), Tone.Failed));
        }

        // The brain sends a command's own text as its title, so there is no verb
        // to go by: programs start in lower case or with a path, and PowerShell
        // commands look like Get-Content.
        static bool LooksLikeCommand(string title)
        {
            if (title.Length == 0) return false;
            if (title == "Terminal") return true;
            char c = title[0];
            if (c == '`' || c == '.' || c == '/' || c == '&' || c == '$' || char.IsLower(c)) return true;
            int space = title.IndexOf(' ');
            string first = space < 0 ? title : title.Substring(0, space);
            return first.IndexOf('-') > 0 || first.IndexOf('\\') >= 0 || first.IndexOf('/') >= 0;
        }

        // What the agent is doing now: the newest tool of this turn still going.
        static string Doing(IReadOnlyList<Entry> entries)
        {
            for (int i = entries.Count - 1; i >= 0 && entries[i].kind != "user"; i--)
            {
                Entry e = entries[i];
                if (e.kind == "tool" && (e.status == "pending" || e.status == "in_progress"))
                    return "Now: " + OneLine(e.title, TitleChars);
            }
            bool thinking = entries.Count > 0 && entries[entries.Count - 1].kind == "thought";
            return thinking ? "Now: thinking..." : "Now: working...";
        }

        static string Count(int n, string thing)
        {
            return n + " " + thing + (n == 1 ? "" : "s");
        }

        static string OneLine(string s, int max)
        {
            s = s.Replace("\r", "").Replace('\n', ' ').Trim();
            return s.Length > max ? s.Substring(0, max - 3) + "..." : s;
        }

        // --- colour -----------------------------------------------------------

        static Color32 ColourOf(Tone tone)
        {
            switch (tone)
            {
                case Tone.You: return new Color32(128, 148, 184, 255);
                case Tone.Steps: return new Color32(112, 116, 128, 255);
                case Tone.Failed: return new Color32(255, 107, 107, 255); // AgentView's error red
                case Tone.Note: return new Color32(112, 116, 128, 255);
                case Tone.Now: return new Color32(170, 176, 190, 255);
                default: return new Color32(217, 222, 235, 255); // AgentView's bright
            }
        }

        // The lines as one string for a TextMeshPro text, and the colour of each
        // part of it. With nothing to show in colour (the raw terminal) it does
        // nothing, and the text keeps its own colour.
        public sealed class Paint
        {
            readonly List<int> starts = new List<int>(); // where each line begins in the whole text
            readonly List<Tone> tones = new List<Tone>();

            // Where the text on show begins within the whole text. Negative when
            // that is not known, and then nothing is coloured.
            public int From;

            public void Clear()
            {
                starts.Clear();
                tones.Clear();
                From = 0;
            }

            // clean makes a line safe for the font. Only the newest maxChars are kept.
            public string Join(List<Line> lines, Func<string, string> clean, int maxChars)
            {
                Clear();
                var all = new StringBuilder();
                foreach (Line line in lines)
                {
                    if (starts.Count > 0) all.Append('\n');
                    starts.Add(all.Length);
                    tones.Add(line.Tone);
                    all.Append(clean(line.Text));
                }
                int cut = Mathf.Max(0, all.Length - maxChars);
                if (cut > 0)
                    for (int i = 0; i < starts.Count; i++) starts[i] -= cut;
                return all.ToString(cut, all.Length - cut);
            }

            // For TMP_Text.OnPreRenderText: it runs every time the mesh is made,
            // including when a hidden terminal is shown again.
            public void Apply(TMP_TextInfo info)
            {
                if (starts.Count == 0 || From < 0 || info == null || info.characterInfo == null || info.meshInfo == null) return;
                int line = 0;
                int count = Mathf.Min(info.characterCount, info.characterInfo.Length);
                for (int i = 0; i < count; i++)
                {
                    TMP_CharacterInfo c = info.characterInfo[i];
                    if (!c.isVisible) continue;
                    int at = c.index + From;
                    while (line + 1 < starts.Count && starts[line + 1] <= at) line++;
                    if (c.materialReferenceIndex < 0 || c.materialReferenceIndex >= info.meshInfo.Length) continue;
                    Color32[] colours = info.meshInfo[c.materialReferenceIndex].colors32;
                    if (colours == null || c.vertexIndex < 0) continue;
                    Color32 colour = ColourOf(tones[line]);
                    for (int v = c.vertexIndex; v < c.vertexIndex + 4 && v < colours.Length; v++) colours[v] = colour;
                }
            }
        }
    }
}
