using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nthplace
{
    // The dock: a row of buttons low in front of the user, always there, for
    // the things that are not about one agent. Look at one and pinch; F1 to F7
    // press them from the keyboard.
    //
    //   Home      start coding, the tutorial, the guide
    //   Inbox     everything waiting for an answer; lights up with a count
    //   Board     what every agent is doing
    //   Rooms     choose the room around you, or your real room (RoomsPanel.cs)
    //   Recenter  bring everything back in front
    //   Sound     voices on or off
    //   Commands  the full list
    //   Delta-flow  maps of how data moves through a system (Flow/FlowMap.cs)
    //
    // Above the buttons is a row of small tabs, one per agent, showing its name
    // and what it is doing. A tab turns orange when its agent needs an answer.
    // Pressing a tab swings that agent round to the front and selects it (F8 and
    // F9 step through the tabs).
    //
    // The dock hangs under the same root as the agents, so recentering moves it too.
    public class Dock : MonoBehaviour
    {
        const float ButtonWidth = 0.135f, ButtonHeight = 0.062f, Gap = 0.012f;
        const float Height = 0.575f;    // above the floor; the eyes are near 1.2
        const float Forward = 1.0f;
        const float Tilt = 31f;         // leaning back to face the eyes
        const float TabHeight = 0.044f;
        const int MaxTabs = 8;

        AgentField field;
        Transform bar, tabs;
        UiButton inbox;
        int shownWaiting = -1;
        float total;
        string tabsShown = "";
        float tabsAt;
        TextMeshPro note;           // shown in place of the tabs when there are no agents
        readonly List<UiButton> tabButtons = new List<UiButton>();
        readonly List<string> tabNames = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<Dock>() == null)
                agentField.gameObject.AddComponent<Dock>();
        }

        void Start()
        {
            field = GetComponent<AgentField>();
            Ui.Ready(field);
            bar = new GameObject("Dock").transform;
            bar.SetParent(field.content, false);
            bar.localPosition = new Vector3(0f, Height, Forward);
            bar.localRotation = Quaternion.Euler(Tilt, 0f, 0f);

            string[] names = { "Home", "Inbox", "Board", "Rooms", "Recenter", "Sound", "Commands", "Delta-flow" };
            string[] keys = { "F1", "F2", "F3", "F4", "F5", "F6", "F7", "maps" };
            total = names.Length * ButtonWidth + (names.Length - 1) * Gap;
            for (int i = 0; i < names.Length; i++)
            {
                int which = i;
                float x = -total / 2f + ButtonWidth / 2f + i * (ButtonWidth + Gap);
                UiButton button = Ui.Button(bar, new Vector3(x, 0f, 0f), ButtonWidth, ButtonHeight, names[i], () => Press(which), 0.115f, keys[i], i == 0 ? Ui.Good : (Color?)null);
                if (i == 1) inbox = button;
            }

            float tabsY = ButtonHeight / 2f + Gap + TabHeight / 2f;
            tabs = new GameObject("Agent Tabs").transform;
            tabs.SetParent(bar, false);
            tabs.localPosition = new Vector3(0f, tabsY, 0f);
            note = Ui.Label(bar, new Vector3(0f, tabsY, -0.001f), total, TabHeight, "", 0.09f, Ui.Dim, TextAlignmentOptions.Center);
            note.textWrappingMode = TextWrappingModes.NoWrap;
            note.overflowMode = TextOverflowModes.Ellipsis;
        }

        void Press(int which)
        {
            Menus menus = Menus.Instance;
            switch (which)
            {
                case 0:
                    if (Home.Instance == null) break;
                    if (Home.Instance.IsOpen) { Home.Instance.Close(); break; }
                    if (menus != null) menus.Dismiss();
                    Home.Instance.Open();
                    break;
                // What waits for the user, one card at a time (ReviewQueue.cs). On a brain
                // from before the queue it opens the older inbox by itself.
                case 1:
                    if (ReviewQueue.Instance != null) ReviewQueue.Instance.Toggle();
                    else if (menus != null) menus.Toggle("inbox");
                    break;
                case 2: if (menus != null) menus.Toggle("board"); break;
                case 3:
                    // The rooms to choose from, the real room among them. Without rooms: Void or Desk, as before.
                    if (RoomsPanel.Instance != null) RoomsPanel.Instance.Toggle();
                    else if (menus != null) menus.Press(Key.D, true);
                    break;
                case 4: BringHere(); break;
                case 5: if (menus != null) menus.Press(Key.Q, true); break;
                case 6: if (menus != null) menus.Toggle("palette"); break;
                case 7: if (FlowMap.Instance != null) FlowMap.Instance.Toggle(); break;
            }
        }

        void BringHere()
        {
            if (Recenter.Instance != null) Recenter.Instance.Now();
            Ui.Sound(Sounds.Select, 0.4f);
        }

        // The Recenter button lives on the dock, which is no help when the dock
        // itself has ended up behind you or far away. So when the dock has been
        // out of view for a moment, a "Bring everything here" button appears in
        // front of you, wherever you are looking.
        UiButton rescue;
        float lostSince = -1f;

        void Rescue()
        {
            if (Camera.main == null) return;
            Transform head = Camera.main.transform;
            Vector3 toDock = bar.position - head.position;
            Vector3 flatLook = head.forward; flatLook.y = 0f;
            Vector3 flatDock = toDock; flatDock.y = 0f;
            bool lost = toDock.magnitude > 2.2f || Vector3.Angle(flatLook, flatDock) > 65f;
            if (!lost)
            {
                lostSince = -1f;
                if (rescue != null && rescue.gameObject.activeSelf) rescue.gameObject.SetActive(false);
                return;
            }
            if (lostSince < 0f) lostSince = Time.unscaledTime;
            if (Time.unscaledTime - lostSince < 1.2f) return;

            if (rescue == null)
            {
                var holder = new GameObject("Bring Here").transform;
                rescue = Ui.Button(holder, Vector3.zero, 0.42f, 0.09f, "Bring everything here", BringHere, 0.13f, "pinch, or press F5", Ui.Good);
                rescue.gameObject.SetActive(false);
            }
            Transform spot = rescue.transform.parent;
            bool showing = rescue.gameObject.activeSelf;
            // Put it in front once, and again only if the user turns well away from it.
            if (!showing || Vector3.Angle(flatLook, spot.position - head.position) > 50f)
            {
                Vector3 forward = flatLook.sqrMagnitude < 0.0001f ? Vector3.forward : flatLook.normalized;
                Vector3 position = head.position + forward * 0.95f + Vector3.down * 0.3f;
                spot.SetPositionAndRotation(position, Quaternion.LookRotation(position - head.position, Vector3.up));
            }
            if (!showing) rescue.gameObject.SetActive(true);
        }

        // F1 to F7 press the dock's buttons in order, for hands on the keyboard.
        void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || bar == null) return;
            if (keyboard.f1Key.wasPressedThisFrame) Press(0);
            else if (keyboard.f2Key.wasPressedThisFrame) Press(1);
            else if (keyboard.f3Key.wasPressedThisFrame) Press(2);
            else if (keyboard.f4Key.wasPressedThisFrame) Press(3);
            else if (keyboard.f5Key.wasPressedThisFrame) Press(4);
            else if (keyboard.f6Key.wasPressedThisFrame) Press(5);
            else if (keyboard.f7Key.wasPressedThisFrame) Press(6);
            // F8 and F9 step through the agents' tabs: the previous or next agent
            // swings round to the front and is selected.
            else if ((keyboard.f8Key.wasPressedThisFrame || keyboard.f9Key.wasPressedThisFrame) && tabNames.Count > 0)
            {
                string selected = AgentSelector.Instance != null ? AgentSelector.Instance.SelectedName : null;
                int at = tabNames.IndexOf(selected);
                int step = keyboard.f9Key.wasPressedThisFrame ? 1 : -1;
                at = at < 0 ? (step > 0 ? 0 : tabNames.Count - 1) : ((at + step) % tabNames.Count + tabNames.Count) % tabNames.Count;
                Go(tabNames[at]);
            }
            // For checking the interface from pictures: F12 turns everything to face
            // the headset exactly as it lies, tilt included. Recenter undoes it.
            else if (keyboard.f12Key.wasPressedThisFrame && Camera.main != null)
            {
                Transform head = Camera.main.transform;
                field.content.rotation = Quaternion.LookRotation(head.forward, head.up);
                field.content.position = head.position - field.content.rotation * new Vector3(0f, keyboard.shiftKey.isPressed ? 0.7f : 0.95f, 0f);
            }
        }

        static string Doing(AgentView view)
        {
            switch (view.State)
            {
                case "needs_approval": return "NEEDS YOU";
                case "error": return "ERROR";
                case "working": return "working";
                case "done": return "done";
                default: return "idle";
            }
        }

        // One tab per agent the user talks to. The guide is left out, and so are
        // workers, except those of collapsed teams: their tabs come last.
        void ShowTabs()
        {
            var signature = new StringBuilder();
            var agents = new List<AgentView>();
            foreach (AgentView view in field.Views)
            {
                if (view == null || view.AgentName == GuideOrb.GuideName || TeamLinks.IsWorker(view.AgentName)) continue;
                if (agents.Count >= MaxTabs) break;
                agents.Add(view);
                signature.Append(view.AgentName).Append('=').Append(view.State).Append(';');
            }
            // A folded worker is a small moving shape, hard to aim at.
            foreach (AgentView view in field.Views)
            {
                if (view == null || !TeamLinks.Folded(view.AgentName)) continue;
                if (agents.Count >= MaxTabs) break;
                agents.Add(view);
                signature.Append(view.AgentName).Append('=').Append(view.State).Append(';');
            }
            if (agents.Count == 0) signature.Append(field.brain != null && field.brain.Connected ? "none" : "offline");

            if (signature.ToString() != tabsShown)
            {
                tabsShown = signature.ToString();
                foreach (UiButton old in tabButtons) if (old != null) { old.gameObject.SetActive(false); Destroy(old.gameObject); }
                tabButtons.Clear();
                tabNames.Clear();
                note.text = agents.Count > 0 ? "" : tabsShown == "none" ? "No agents yet.  Look at Home and pinch to start." : "Not connected to your PC.";

                float gap = 0.008f;
                float width = Mathf.Min(0.24f, (total - gap * (agents.Count - 1)) / Mathf.Max(1, agents.Count));
                float all = agents.Count * width + (agents.Count - 1) * gap;
                for (int i = 0; i < agents.Count; i++)
                {
                    AgentView view = agents[i];
                    string agentName = view.AgentName;
                    Color fill = view.State == "needs_approval" ? Ui.Warm : view.State == "error" ? Ui.Bad : Ui.ButtonFill;
                    float x = -all / 2f + width / 2f + i * (width + gap);
                    UiButton tab = Ui.Button(tabs, new Vector3(x, 0f, 0f), width, TabHeight, agentName + ":  " + Doing(view), () => Go(agentName), 0.09f, null, fill);
                    tabButtons.Add(tab);
                    tabNames.Add(agentName);
                }
            }

            // The selected agent's tab is lit.
            string selected = AgentSelector.Instance != null ? AgentSelector.Instance.SelectedName : null;
            for (int i = 0; i < tabButtons.Count; i++) if (tabButtons[i] != null) tabButtons[i].Focused = tabNames[i] == selected;
        }

        void Go(string agentName)
        {
            if (AgentSelector.Instance == null || InputFocus.Taken) return;
            // Swing it round to the front; a worker comes forward by its lead.
            field.Face(TeamLinks.LeadOf(agentName) ?? agentName);
            AgentSelector.Instance.SelectByName(agentName);
        }

        void LateUpdate()
        {
            if (inbox == null) return;
            Rescue();
            if (Time.unscaledTime >= tabsAt) { tabsAt = Time.unscaledTime + 0.3f; ShowTabs(); }

            int waiting = 0;
            foreach (AgentView view in field.Views)
                if (view != null && view.Approvals != null) waiting += view.Approvals.Length;
            if (Menus.Instance != null) waiting += Menus.Instance.PackagesWaiting;
            if (waiting == shownWaiting) return;
            shownWaiting = waiting;
            inbox.Set(waiting > 0 ? "Inbox  " + waiting : "Inbox", waiting > 0 ? "waiting for you" : "F2");
            inbox.Fill = waiting > 0 ? Ui.Warm : Ui.ButtonFill;
        }
    }
}
