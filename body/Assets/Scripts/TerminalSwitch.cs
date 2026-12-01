using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nthplace
{
    // Turning a terminal off, two ways. Both act on the selected agent, or the
    // one being looked at.
    //
    //   Ctrl+W        collapse or expand it (also the button under the selected
    //                 agent). The agent keeps running: its shape stays, with its
    //                 name under it, and still shows its state by colour.
    //                 Remembered per agent name on this headset. For a team's
    //                 lead it collapses the whole team (TeamLinks).
    //   Ctrl+Delete   remove the agent. Its conversation ends, so it asks first:
    //                 press Ctrl+Delete again within a few seconds. Esc cancels.
    //
    // A hidden terminal comes back by itself while its agent is selected or is
    // waiting for an approval, so nothing is ever typed or approved unseen. Team
    // view (TeamLinks) shows its workers' terminals too, while it is on. A
    // collapsed team or project (TeamLinks, ProjectGroups) hides them.
    public class TerminalSwitch : MonoBehaviour
    {
        const string HiddenKey = "nthplace.hidden.";
        // An agent whose terminal stays hidden even while it is selected (the
        // guide, while its options are open). Set by GuideOrb.
        public static string KeepHidden;
        const string LabelName = "Hidden Name";
        const float ConfirmSeconds = 6f;
        // Everything AgentView builds for the terminal itself. Its shape, its
        // menu and what other scripts hang on the agent are left alone.
        static readonly string[] Parts = { "Frame", "Panel", "Name", "State", "Prompt", "Scroll", "Approval", "Output" };

        [Serializable] class RemoveMessage { public string type = "remove_agent"; public string agent; }

        AgentField field;
        // The name label of each agent whose terminal is hidden right now.
        readonly Dictionary<AgentView, TextMeshPro> labels = new Dictionary<AgentView, TextMeshPro>();
        readonly List<AgentView> gone = new List<AgentView>();
        string removing;      // the agent waiting for a second Ctrl+Delete
        float removeUntil;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<TerminalSwitch>() == null)
                agentField.gameObject.AddComponent<TerminalSwitch>();
        }

        void Awake()
        {
            field = GetComponent<AgentField>();
        }

        void Update()
        {
            if (removing != null && Time.unscaledTime > removeUntil) removing = null;

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (removing != null && keyboard.escapeKey.wasPressedThisFrame)
                {
                    removing = null;
                    field.Flash("Kept.", 1.5f);
                }
                if (keyboard.ctrlKey.isPressed)
                {
                    if (keyboard.wKey.wasPressedThisFrame)
                    {
                        AgentView target = Target();
                        if (target != null) field.Flash(ToggleFold(target), 3f);
                    }
                    if (keyboard.deleteKey.wasPressedThisFrame) Remove(Target());
                }
            }

            Apply();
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

        // The user's own choice for one agent's terminal. A lead's is not used:
        // its terminal follows its own team (TeamLinks.Collapsed).
        public static bool IsHidden(string agentName)
        {
            return PlayerPrefs.GetInt(HiddenKey + agentName, 0) == 1;
        }

        public static void SetHidden(string agentName, bool hidden)
        {
            if (hidden) PlayerPrefs.SetInt(HiddenKey + agentName, 1);
            else PlayerPrefs.DeleteKey(HiddenKey + agentName);
        }

        // Whether this agent is put away, so that its button reads Expand.
        public static bool IsCollapsed(string agentName)
        {
            if (TeamLinks.IsLead(agentName)) return TeamLinks.Collapsed(agentName);
            return TeamLinks.HidesTerminal(agentName) || ProjectGroups.HidesTerminal(agentName) || IsHidden(agentName);
        }

        // Collapses or expands an agent, and says what happened. A lead, or a
        // worker in a collapsed team, does it to that whole team.
        public static string ToggleFold(AgentView view)
        {
            string agentName = view.AgentName;
            if (TeamLinks.IsLead(agentName) || TeamLinks.HidesTerminal(agentName)) return TeamLinks.ToggleCollapsed(TeamLinks.TeamOf(agentName));
            bool fold = !IsCollapsed(agentName);
            SetHidden(agentName, fold);
            if (!fold) ProjectGroups.Open(agentName);
            PlayerPrefs.Save();
            view.Play(fold ? Sounds.Deselect : Sounds.Select, 0.5f);
            if (!fold) return agentName + ": expanded.";
            // A selected agent keeps its terminal, so it is let go of. The guide
            // is left to GuideOrb.
            if (view.Selected && agentName != GuideOrb.GuideName && AgentSelector.Instance != null) AgentSelector.Instance.SelectByName(null);
            return agentName + ": collapsed, still running.  Select it and press Expand, or Ctrl+W.";
        }

        // How far off the aim an agent is, in degrees. With the terminal put away
        // the shape is what there is to aim at, well above where the terminal
        // was. Workers are left out: circling shapes would steal their lead's aim.
        public static float AimAngle(AgentView view, Vector3 from, Vector3 along)
        {
            float angle = Vector3.Angle(along, view.transform.position - from);
            if (view.AgentName == GuideOrb.GuideName || TeamLinks.IsWorker(view.AgentName)) return angle;
            Transform panel = view.transform.Find("Panel");
            if (panel == null || panel.gameObject.activeSelf) return angle;
            return Mathf.Min(angle, Vector3.Angle(along, view.transform.TransformPoint(view.ShapePosition) - from));
        }

        void Remove(AgentView view)
        {
            if (view == null) return;
            if (removing != view.AgentName)
            {
                removing = view.AgentName;
                removeUntil = Time.unscaledTime + ConfirmSeconds;
                field.Flash("Remove " + view.AgentName + "? Its conversation ends.  Ctrl+Delete again to remove, Esc to keep.", ConfirmSeconds);
                view.Play(Sounds.NeedsApproval, 0.5f);
                return;
            }
            removing = null;
            field.brain.Send(JsonUtility.ToJson(new RemoveMessage { agent = view.AgentName }));
            PlayerPrefs.DeleteKey(HiddenKey + view.AgentName); // a later agent of the same name starts visible
            PlayerPrefs.Save();
            field.Flash("Removed " + view.AgentName + ".", 2f);
        }

        // Make each agent match what was chosen for it. The scene is rebuilt
        // from every snapshot, so this is checked each frame rather than once.
        void Apply()
        {
            foreach (AgentView view in field.Views)
            {
                if (view == null) continue;
                bool waiting = view.Approvals != null && view.Approvals.Length > 0;
                // Folded away with its team, or outside the one project left open.
                bool folded = TeamLinks.HidesTerminal(view.AgentName) || ProjectGroups.HidesTerminal(view.AgentName);
                bool off = folded || (!TeamLinks.IsLead(view.AgentName) && !TeamLinks.ShowsTerminal(view.AgentName) && IsHidden(view.AgentName));
                bool hide = (off && !view.Selected && !waiting) || (view.AgentName == KeepHidden && !waiting);
                bool hidden = labels.TryGetValue(view, out TextMeshPro label);
                if (hide != hidden)
                {
                    foreach (string part in Parts)
                    {
                        Transform child = view.transform.Find(part);
                        if (child != null) child.gameObject.SetActive(!hide);
                    }
                    if (hide) labels[view] = label = MakeLabel(view);
                    else
                    {
                        labels.Remove(view);
                        if (label != null) Destroy(label.gameObject);
                        view.Redraw(); // cut the output to the box again now it shows
                    }
                }
                // Under the shape, which moves when the terminal is reshaped.
                if (hide && label != null)
                {
                    // A collapsed team has one label for all of it (TeamLinks).
                    bool named = !TeamLinks.HidesTerminal(view.AgentName);
                    if (label.gameObject.activeSelf != named) label.gameObject.SetActive(named);
                    label.transform.localPosition = view.ShapePosition + new Vector3(0f, -0.2f, -0.002f);
                }
            }

            // Forget agents the last snapshot replaced.
            if (labels.Count == 0) return;
            foreach (AgentView view in labels.Keys)
                if (view == null) gone.Add(view);
            foreach (AgentView view in gone) labels.Remove(view);
            gone.Clear();
        }

        static TextMeshPro MakeLabel(AgentView view)
        {
            var go = new GameObject(LabelName);
            go.transform.SetParent(view.transform, false);
            var label = go.AddComponent<TextMeshPro>();
            label.rectTransform.sizeDelta = new Vector2(AgentView.DefaultWidth, 0.05f);
            label.fontSize = 0.2f;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.richText = false;
            label.parseCtrlCharacters = false; // a Windows path is text, not line breaks
            label.color = new Color(0.6f, 0.62f, 0.68f);
            // The default font only covers basic Latin.
            var plain = new StringBuilder();
            foreach (char c in view.AgentName) plain.Append(c >= ' ' && c <= '~' ? c : '?');
            label.text = plain.ToString();
            return label;
        }
    }
}
