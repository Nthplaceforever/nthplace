using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nthplace
{
    // Which model each agent runs on, shown under its terminal, and keys to
    // change it. They act on the selected agent, or the one being looked at.
    //
    //   Ctrl+] / Ctrl+[     next / previous model
    //   Ctrl+E              next effort level (with Shift: previous)
    //   Ctrl+F              fast mode on / off, for models that have it
    //
    // Keep pressing to step through the choices; the one showing is sent to the
    // brain a moment after the last press. The brain refuses a change while the
    // agent is busy, and remembers the choice for next time.
    //
    // What can be chosen comes from the brain ("options" in docs/protocol.md).
    //
    // The same line ends with the cache timer ("cache" in docs/protocol.md): how
    // large the agent's conversation is and how long it stays stored. A prompt
    // while it is stored is cheap; one after it has run out stores the whole
    // conversation again, so "cold" on a large agent means: give it a fresh start
    // before asking it anything. Counted down here from what the brain last said.
    public class AgentOptions : MonoBehaviour
    {
        const float ClockEvery = 15f;      // seconds between redrawing the countdown
        const int LargeContext = 60000;    // tokens; below this, going cold costs little

        class Stored { public float since; public bool replied; public int keptMinutes; public int context; }
        readonly Dictionary<string, Stored> stored = new Dictionary<string, Stored>();
        float clockAt;

        const float SendDelay = 0.8f;      // seconds after the last press before the choice is sent
        const string LabelName = "Options";
        const float LabelHeight = 0.03f;
        const float LabelGap = 0.008f;     // between the terminal's border and the label

        [Serializable] class SetOptionMessage { public string type = "set_option"; public string agent; public string id; public string value; }

        class Item
        {
            public TextMeshPro text;
            public int version = -1;       // which state of the options it shows
        }

        AgentField field;
        readonly Dictionary<string, AgentOption[]> options = new Dictionary<string, AgentOption[]>();
        // The agent program, for agents that are not Claude Code ("kind" in the
        // snapshot), shown first on the line, as the dashboard's card does.
        readonly Dictionary<string, string> programs = new Dictionary<string, string>();
        readonly Dictionary<AgentView, Item> labels = new Dictionary<AgentView, Item>();
        readonly List<AgentView> gone = new List<AgentView>();
        int version;                       // goes up whenever any agent's options change

        // The choice being stepped to, not yet sent.
        string pendingAgent, pendingId, pendingValue;
        float sendAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<AgentOptions>() == null)
                agentField.gameObject.AddComponent<AgentOptions>();
        }

        void Awake()
        {
            field = GetComponent<AgentField>();
        }

        void OnEnable()
        {
            if (field != null && field.brain != null) field.brain.MessageReceived += OnMessage;
        }

        void OnDisable()
        {
            if (field != null && field.brain != null) field.brain.MessageReceived -= OnMessage;
        }

        void OnMessage(BrainMessage m)
        {
            if (m.type == "snapshot")
            {
                options.Clear();
                programs.Clear();
                if (m.agents != null)
                    foreach (AgentSnapshot a in m.agents)
                    {
                        if (a == null || a.name == null) continue;
                        if (a.options != null) options[a.name] = a.options;
                        if (a.kind == "gemini") programs[a.name] = "Gemini";
                        else if (a.kind == "kiro") programs[a.name] = "Kiro";
                    }
                version++;
            }
            else if (m.type == "cache" && m.agent != null)
            {
                // The brain's own measure of how long ago, so this headset's clock need not be right.
                stored[m.agent] = new Stored { since = Time.realtimeSinceStartup - Mathf.Max(0, m.idleSeconds), replied = m.idleSeconds >= 0, keptMinutes = m.keptMinutes, context = m.context };
                version++;
            }
            else if (m.type == "options" && m.agent != null)
            {
                options[m.agent] = m.options ?? new AgentOption[0];
                version++;
            }
        }

        void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.ctrlKey.isPressed)
            {
                if (keyboard.rightBracketKey.wasPressedThisFrame) Step("model", 1);
                if (keyboard.leftBracketKey.wasPressedThisFrame) Step("model", -1);
                if (keyboard.eKey.wasPressedThisFrame) Step("effort", keyboard.shiftKey.isPressed ? -1 : 1);
                if (keyboard.fKey.wasPressedThisFrame) Step("fast", 1);
            }
            if (pendingAgent != null && Time.unscaledTime >= sendAt) SendPending();
            // The countdown moves on even when nothing else changes.
            if (Time.realtimeSinceStartup >= clockAt)
            {
                clockAt = Time.realtimeSinceStartup + ClockEvery;
                if (stored.Count > 0) version++;
            }
            ShowLabels();
        }

        // The selected agent, or else the one being looked at.
        AgentView Target()
        {
            AgentView looked = null;
            foreach (AgentView view in field.Views)
            {
                if (view == null) continue;
                if (view.Selected) return view;
                if (view.Hovered) looked = view;
            }
            if (looked == null) field.Flash("Look at an agent first.", 2f);
            return looked;
        }

        AgentOption Find(string agentName, string id)
        {
            if (!options.TryGetValue(agentName, out AgentOption[] list) || list == null) return null;
            foreach (AgentOption option in list)
                if (option != null && option.id == id) return option;
            return null;
        }

        // Move one choice along. Nothing is sent yet: see SendPending.
        void Step(string id, int direction)
        {
            AgentView view = Target();
            if (view == null) return;
            AgentOption option = Find(view.AgentName, id);
            if (option == null || option.choices == null || option.choices.Length == 0)
            {
                string what = id == "fast" ? "fast mode on the model it is using" : "a choice of " + id;
                field.Flash(Clean(view.AgentName) + " does not offer " + what + ".", 3f);
                view.Play(Sounds.Deny, 0.3f);
                return;
            }
            if (view.Busy)
            {
                field.Flash(Clean(view.AgentName) + " is busy. Change this when its turn is over.", 3f);
                view.Play(Sounds.Deny, 0.3f);
                return;
            }

            // Stepping a different setting: send the one that was waiting first.
            bool same = pendingAgent == view.AgentName && pendingId == id;
            if (pendingAgent != null && !same) SendPending();

            string from = same ? pendingValue : option.value;
            int count = option.choices.Length;
            int index = 0;
            for (int i = 0; i < count; i++)
                if (option.choices[i] != null && option.choices[i].value == from) index = i;
            index = ((index + direction) % count + count) % count;
            AgentChoice choice = option.choices[index];
            if (choice == null) return;

            view.Play(Sounds.Hover, 0.35f);
            string line = Clean(view.AgentName) + ":  " + Clean(option.name) + "  ->  " + ChoiceName(choice) + "   (" + (index + 1) + " of " + count + ")";
            if (choice.value == option.value)
            {
                // Back where it started: nothing to send.
                pendingAgent = pendingId = pendingValue = null;
                field.Flash(line + "   unchanged", 3f);
                return;
            }
            pendingAgent = view.AgentName;
            pendingId = id;
            pendingValue = choice.value;
            sendAt = Time.unscaledTime + SendDelay;
            field.Flash(line, 3f);
        }

        void SendPending()
        {
            if (pendingAgent == null) return;
            field.brain.Send(JsonUtility.ToJson(new SetOptionMessage { agent = pendingAgent, id = pendingId, value = pendingValue }));
            pendingAgent = pendingId = pendingValue = null;
        }

        // The brain's description of "default" names a model that was seen to be wrong.
        static string ChoiceName(AgentChoice choice)
        {
            return choice.value == "default" ? "Account default" : Clean(choice.name);
        }

        // One line under each terminal: "Fable 5.2 - Xhigh - fast".
        string Describe(string agentName)
        {
            if (!options.TryGetValue(agentName, out AgentOption[] list) || list == null) return "";
            var sb = new StringBuilder();
            foreach (AgentOption option in list)
            {
                if (option == null) continue;
                string part;
                if (option.id == "fast")
                {
                    if (option.value != "on") continue;
                    part = "fast";
                }
                else part = Clean(string.IsNullOrEmpty(option.label) ? option.value : option.label);
                if (part.Length == 0) continue;
                if (sb.Length > 0) sb.Append(" - ");
                sb.Append(part);
            }
            return sb.ToString();
        }

        // The project an agent is working in, by its folder's name. A worker's
        // folder is its own copy, and the guide has no project.
        static string Where(AgentView view)
        {
            string folder = (view.Cwd ?? "").Replace('\\', '/').TrimEnd('/');
            if (folder.Length == 0 || folder.EndsWith("/.nthplace/guide")) return "";
            if (folder.Contains("/.nthplace/work/")) return "in its own copy";
            return "in " + Clean(folder.Substring(folder.LastIndexOf('/') + 1));
        }

        // The scene is rebuilt from every snapshot, so the labels are checked
        // each frame rather than made once.
        void ShowLabels()
        {
            foreach (AgentView view in field.Views)
            {
                if (view == null) continue;
                if (!labels.TryGetValue(view, out Item item))
                {
                    item = new Item { text = MakeLabel(view) };
                    labels[view] = item;
                }
                if (item.text == null) continue;
                if (item.version != version)
                {
                    item.version = version;
                    string where = Where(view);
                    string what = Describe(view.AgentName);
                    string line = where.Length > 0 && what.Length > 0 ? where + "   -   " + what : where + what;
                    if (programs.TryGetValue(view.AgentName, out string program)) line = line.Length > 0 ? program + "   -   " + line : program;
                    string kept = Kept(view);
                    item.text.text = line.Length > 0 && kept.Length > 0 ? line + "   -   " + kept : line + kept;
                }
                // Hidden along with the terminal (TerminalSwitch switches its parts off).
                Transform panel = view.transform.Find("Panel");
                bool show = panel == null || panel.gameObject.activeSelf;
                if (item.text.gameObject.activeSelf != show) item.text.gameObject.SetActive(show);
                if (!show) continue;
                // Just under the terminal, which can be stretched (TerminalShape).
                Vector2 size = view.Size;
                item.text.rectTransform.sizeDelta = new Vector2(size.x, LabelHeight);
                item.text.transform.localPosition = new Vector3(0f, -size.y / 2f - LabelGap - LabelHeight / 2f, -0.002f);
            }

            // Forget agents the last snapshot replaced.
            if (labels.Count == 0) return;
            foreach (AgentView view in labels.Keys)
                if (view == null) gone.Add(view);
            foreach (AgentView view in gone) labels.Remove(view);
            gone.Clear();
        }

        // The cache timer's words for one agent: "300k, 42 min left", "300k, COLD".
        string Kept(AgentView view)
        {
            if (!stored.TryGetValue(view.AgentName, out Stored s) || !s.replied) return "";
            string size = s.context >= 1000 ? Mathf.RoundToInt(s.context / 1000f) + "k" : s.context.ToString();
            if (view.State == "working" || view.State == "needs_approval") return size;
            float left = s.keptMinutes * 60f - (Time.realtimeSinceStartup - s.since);
            if (left > 0f) return size + ", " + Mathf.CeilToInt(left / 60f) + " min left";
            return s.context >= LargeContext ? size + ", COLD: fresh start first" : size + ", cold";
        }

        static TextMeshPro MakeLabel(AgentView view)
        {
            var go = new GameObject(LabelName);
            go.transform.SetParent(view.transform, false);
            var label = go.AddComponent<TextMeshPro>();
            label.fontSize = 0.13f;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.richText = false;
            label.parseCtrlCharacters = false; // a Windows path is text, not line breaks
            label.color = new Color(0.5f, 0.52f, 0.58f);
            return label;
        }

        // The default font only covers basic Latin.
        static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) sb.Append(c >= ' ' && c <= '~' ? c : '?');
            return sb.ToString();
        }
    }
}
