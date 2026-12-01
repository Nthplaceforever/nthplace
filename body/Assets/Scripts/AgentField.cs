using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Nthplace
{
    // Turns the brain's messages into the scene: one AgentView per agent,
    // arranged in an arc in front of the user.
    public class AgentField : MonoBehaviour
    {
        public BrainClient brain;
        public Transform content;          // parent of everything placed around the user
        public Material lineMaterial;
        public Material panelMaterial;

        [Header("Layout (metres, degrees)")]
        public float distance = 1.3f;
        public float panelHeight = 1.05f;  // centre of the terminal panel above the floor
        public float degreesPerAgent = 32f;
        public float maxArc = 130f;

        [Header("Size")]
        public float maxAutoScale = 1.3f;  // how large terminals get when there is room
        public float fill = 0.92f;         // share of its slot a terminal fills; the rest is gap

        const float MinUserScale = 0.5f, MaxUserScale = 2.5f, ScaleStep = 1.1f;
        const string ScaleKey = "nthplace.scale.";
        const float OverlayHeight = 1.7f;

        float autoScale = 1f;

        // Agents in left-to-right order.
        public IReadOnlyList<AgentView> Views => ordered;

        readonly Dictionary<string, AgentView> views = new Dictionary<string, AgentView>();
        readonly List<AgentView> ordered = new List<AgentView>();
        TextMeshPro notice, overlay;
        string shownStatus;
        float overlayUntil; // 0 = stays until hidden

        void Awake()
        {
            var go = new GameObject("Notice");
            go.transform.SetParent(content, false);
            go.transform.localPosition = new Vector3(0f, 1.2f, distance);
            notice = go.AddComponent<TextMeshPro>();
            notice.rectTransform.sizeDelta = new Vector2(1.2f, 0.4f);
            notice.fontSize = 0.4f;
            notice.alignment = TextAlignmentOptions.Center;
            notice.color = new Color(0.6f, 0.62f, 0.68f);
            notice.richText = false;
            notice.parseCtrlCharacters = false; // a Windows path is text, not line breaks
            ShowNotice(brain.Status);

            // A line of text above the agents, for input prompts and brief messages.
            var overlayObject = new GameObject("Overlay");
            overlayObject.transform.SetParent(content, false);
            overlayObject.transform.localPosition = new Vector3(0f, OverlayHeight, distance);
            overlay = overlayObject.AddComponent<TextMeshPro>();
            overlay.rectTransform.sizeDelta = new Vector2(1.5f, 0.3f);
            overlay.fontSize = 0.24f;
            overlay.alignment = TextAlignmentOptions.Center;
            overlay.color = new Color(0.75f, 0.86f, 1f);
            overlay.richText = false;
            overlay.parseCtrlCharacters = false; // a Windows path is text, not line breaks
            overlayObject.SetActive(false);
        }

        void Update()
        {
            if (overlayUntil > 0f && Time.unscaledTime > overlayUntil) ShowOverlay(null);
            // Not connected: say what is happening (searching, waiting for Allow on the PC...).
            if (!brain.Connected && brain.Status != shownStatus) { shownStatus = brain.Status; ShowNotice(shownStatus); }
        }

        // Text above the agents. It stays until replaced or hidden with null.
        public void ShowOverlay(string text)
        {
            overlayUntil = 0f;
            overlay.gameObject.SetActive(!string.IsNullOrEmpty(text));
            if (!string.IsNullOrEmpty(text)) overlay.text = text;
        }

        // The same, but it goes away by itself.
        public void Flash(string text, float seconds = 6f)
        {
            ShowOverlay(text);
            overlayUntil = Time.unscaledTime + seconds;
        }

        void OnEnable()
        {
            brain.MessageReceived += OnMessage;
            brain.ConnectionChanged += OnConnection;
        }

        void OnDisable()
        {
            brain.MessageReceived -= OnMessage;
            brain.ConnectionChanged -= OnConnection;
        }

        void OnConnection(bool connected)
        {
            if (connected) return; // the snapshot that follows fills the scene
            Clear();
            ShowNotice(brain.Status);
        }

        void OnMessage(BrainMessage m)
        {
            switch (m.type)
            {
                case "snapshot":
                    Clear();
                    if (m.agents == null || m.agents.Length == 0) { ShowNotice(null); break; }
                    ShowNotice(null);
                    // The guide floats by the dock and a team's workers circle their
                    // lead, so neither takes a place in the arc.
                    int inArc = 0;
                    foreach (AgentSnapshot each in m.agents) if (InArc(each.name)) inArc++;
                    int places = Mathf.Max(1, inArc), place = 0;
                    autoScale = AutoScale(places);
                    for (int i = 0; i < m.agents.Length; i++)
                    {
                        AgentSnapshot a = m.agents[i];
                        AgentView view = Create(a.name, a.cwd, InArc(a.name) ? place++ : 0, places);
                        if (a.output != null)
                            foreach (OutputEntry e in a.output) view.ApplyOutput(e.id, e.kind, e.text, e.title, e.status);
                        view.SetState(a.state, a.detail, a.approvals, false);
                    }
                    if (arcTurn != 0f) Relayout(); // keep the arc turned the way the user left it
                    PlaceOverlay();
                    break;
                case "state":
                    if (views.TryGetValue(m.agent ?? "", out AgentView stateView)) stateView.SetState(m.state, m.detail, m.approvals);
                    break;
                case "output":
                    if (views.TryGetValue(m.agent ?? "", out AgentView outputView)) outputView.ApplyOutput(m.entryId, m.kind, m.text, m.title, m.status);
                    break;
                case "error":
                    // The brain could not do something this viewer asked for.
                    if (views.TryGetValue(m.agent ?? "", out AgentView errorView))
                    {
                        errorView.AddNote(m.message);
                        errorView.Play(Sounds.Deny);
                    }
                    else Flash("Brain: " + m.message);
                    break;
            }
        }

        static bool InArc(string agentName)
        {
            return agentName != GuideOrb.GuideName && !TeamLinks.IsWorker(agentName);
        }

        // How far the arc is turned, in degrees, so that a chosen agent is straight ahead.
        float arcTurn;

        // Turns the arc so this agent is straight in front of the user. The dock
        // stays where it is; only the agents swing round.
        public void Face(string agentName)
        {
            if (!InArc(agentName) || !views.ContainsKey(agentName)) return; // a worker or the guide is not in the arc
            Size(); // ArcPlan measures agents at their natural size
            List<AgentView> arc = Arc();
            int at = arc.FindIndex(view => view.AgentName == agentName);
            if (at < 0) return;
            arcTurn = -ArcAngles(arc)[at];
            Relayout();
        }

        List<AgentView> Arc()
        {
            return ordered.FindAll(view => view != null && InArc(view.AgentName));
        }

        // Evenly spaced, except that a team's cluster is given room (ArcPlan).
        List<float> ArcAngles(List<AgentView> arc)
        {
            int count = arc.Count;
            float step = count <= 1 ? 0f : Mathf.Min(maxArc, degreesPerAgent * (count - 1)) / (count - 1);
            return ArcPlan.Angles(arc, step, distance);
        }

        // Lays the agents out again, when who is in the arc has changed (a team
        // formed, or a worker joined it).
        public void Relayout()
        {
            ArcPlan.Arrange(ordered); // a project's agents stand together
            List<AgentView> arc = Arc();
            autoScale = AutoScale(Mathf.Max(1, arc.Count));
            // Sizes first: how much room a team needs depends on its lead's size.
            Size();
            List<float> angles = ArcAngles(arc);
            // Too crowded even so: everything in the arc gets smaller together.
            foreach (AgentView view in arc) view.transform.localScale *= ArcPlan.Squeeze;
            int place = 0;
            foreach (AgentView view in ordered)
            {
                if (view == null) continue;
                int at = InArc(view.AgentName) ? place++ : 0;
                Pose(view.transform, at < angles.Count ? angles[at] : 0f);
            }
            PlaceOverlay();
        }

        void Size()
        {
            foreach (AgentView view in ordered)
                if (view != null) view.transform.localScale = Vector3.one * (autoScale * UserScale(view.AgentName));
        }

        void Pose(Transform agent, float angle)
        {
            angle += arcTurn;
            Vector3 direction = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            agent.localPosition = direction * distance + Vector3.up * panelHeight;
            // Panels and text face -Z, so point +Z away from the user.
            agent.localRotation = Quaternion.LookRotation(direction);
        }

        AgentView Create(string agentName, string cwd, int index, int count)
        {
            float arc = Mathf.Min(maxArc, degreesPerAgent * (count - 1));
            float angle = count == 1 ? 0f : Mathf.Lerp(-arc / 2f, arc / 2f, index / (float)(count - 1));
            Vector3 direction = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;

            var go = new GameObject();
            go.transform.SetParent(content, false);
            go.transform.localPosition = direction * distance + Vector3.up * panelHeight;
            // Panels and text face -Z, so point +Z away from the user.
            go.transform.localRotation = Quaternion.LookRotation(direction);
            var view = go.AddComponent<AgentView>();
            view.Build(agentName, cwd, lineMaterial, panelMaterial);
            go.transform.localScale = Vector3.one * (autoScale * UserScale(agentName));
            views[agentName] = view;
            ordered.Add(view);
            return view;
        }

        // The size at which terminals fill the space between neighbours: large
        // when there are few agents, smaller as the arc gets crowded.
        float AutoScale(int count)
        {
            if (count <= 1) return maxAutoScale;
            float step = Mathf.Min(maxArc, degreesPerAgent * (count - 1)) / (count - 1);
            float slot = 2f * distance * Mathf.Sin(step * Mathf.Deg2Rad / 2f);
            return Mathf.Clamp(slot * fill / AgentView.OuterWidth, 0.4f, maxAutoScale);
        }

        // The user's own adjustment on top of the automatic size, kept per agent name.
        static float UserScale(string agentName)
        {
            return Mathf.Clamp(PlayerPrefs.GetFloat(ScaleKey + agentName, 1f), MinUserScale, MaxUserScale);
        }

        // Make one terminal larger (1), smaller (-1) or automatic again (0).
        public void Resize(AgentView view, int direction)
        {
            if (view == null) return;
            string key = ScaleKey + view.AgentName;
            float scale = direction == 0 ? 1f : Mathf.Clamp(UserScale(view.AgentName) * Mathf.Pow(ScaleStep, direction), MinUserScale, MaxUserScale);
            if (Mathf.Abs(scale - 1f) < 0.03f) { scale = 1f; PlayerPrefs.DeleteKey(key); }
            else PlayerPrefs.SetFloat(key, scale);
            PlayerPrefs.Save();
            view.transform.localScale = Vector3.one * (autoScale * scale * (InArc(view.AgentName) ? ArcPlan.Squeeze : 1f));
            PlaceOverlay();
            Flash(view.AgentName + (scale == 1f ? ": automatic size" : ": " + Mathf.RoundToInt(scale * 100f) + "% of automatic  (Ctrl+0 resets)"), 2f);
        }

        // Keep the overlay line above the tallest agent.
        public void PlaceOverlay()
        {
            float top = 0f;
            foreach (AgentView view in ordered)
                if (view != null) top = Mathf.Max(top, panelHeight + view.TopExtent * view.transform.localScale.y);
            overlay.transform.localPosition = new Vector3(0f, Mathf.Max(OverlayHeight, top + 0.1f), distance);
        }

        void Clear()
        {
            foreach (AgentView view in ordered)
                if (view != null) Destroy(view.gameObject);
            views.Clear();
            ordered.Clear();
        }

        void ShowNotice(string text)
        {
            notice.gameObject.SetActive(!string.IsNullOrEmpty(text));
            if (!string.IsNullOrEmpty(text)) notice.text = text;
        }
    }
}
