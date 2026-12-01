using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nthplace
{
    // Buttons under an agent's terminal, so acting on an agent needs no
    // remembered key:
    //
    //   An agent that is asking permission shows  Allow  and  Deny, whether or
    //   not it is selected.
    //   The selected agent shows  Stop  Changes  Bigger  Smaller  Shape
    //   Collapse / Expand  Steps / Words  Remove, one-press replies, and Up /
    //   Down beside its terminal to scroll. Collapse puts the terminal away and
    //   leaves the shape; under a team's lead it folds that whole team into one.
    //   Steps shows the raw terminal and Words goes back to Reading view.
    //   A team's lead also shows  Team,  which brings its whole team forward.
    //
    // Look at a button and pinch. Remove asks once more before it acts.
    public class AgentBar : MonoBehaviour
    {
        const float Below = 0.085f;       // under the terminal's lower edge, past the model line
        const float ConfirmSeconds = 4f;
        // The row of actions. The fold button has room for the longer word.
        const float ButtonWidth = 0.064f, FoldWidth = 0.078f, ButtonGap = 0.0064f;
        // Half of a lead's row, the widest: team view keeps its workers clear of it.
        public const float LeadRowHalf = (FoldWidth + 8f * (ButtonWidth + ButtonGap)) / 2f;

        [Serializable] class ApprovalMessage { public string type = "approval"; public string agent; public string approvalId; public string optionId; }
        [Serializable] class PromptMessage { public string type = "prompt"; public string agent; public string text; }
        [Serializable] class CancelMessage { public string type = "cancel"; public string agent; }
        [Serializable] class RemoveMessage { public string type = "remove_agent"; public string agent; }

        class Bar
        {
            public string kind;           // "ask", "act" or "lead"
            public Transform root;
            public UiButton stop, steps, remove, team, fold;
            public readonly List<UiButton> replies = new List<UiButton>();
            public float removeUntil;
        }

        AgentField field;
        readonly Dictionary<AgentView, Bar> bars = new Dictionary<AgentView, Bar>();
        readonly List<AgentView> stale = new List<AgentView>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<AgentBar>() == null)
                agentField.gameObject.AddComponent<AgentBar>();
        }

        void Awake()
        {
            field = GetComponent<AgentField>();
            Ui.Ready(field);
        }

        void LateUpdate()
        {
            foreach (AgentView view in field.Views)
            {
                if (view == null) continue;
                bool asking = view.Approvals != null && view.Approvals.Length > 0;
                // The guide only talks, so it has no row of actions.
                bool guide = view.AgentName == GuideOrb.GuideName;
                string wanted = asking ? "ask" : view.Selected && !guide ? (TeamLinks.IsLead(view.AgentName) ? "lead" : "act") : null;

                bars.TryGetValue(view, out Bar bar);
                if (bar != null && bar.kind != wanted)
                {
                    bar.root.gameObject.SetActive(false);
                    Destroy(bar.root.gameObject);
                    bars.Remove(view);
                    bar = null;
                }
                if (bar == null && wanted != null) bars[view] = bar = Make(view, wanted);
                if (bar == null) continue;

                bar.root.localPosition = new Vector3(0f, -view.Size.y / 2f - Below, -0.004f);
                if (bar.stop != null) bar.stop.Interactable = view.Busy;
                if (bar.steps != null) bar.steps.Set(view.ShowsSteps ? "Words" : "Steps");
                if (bar.team != null) bar.team.Fill = TeamLinks.TeamView(view.AgentName) ? Ui.Selected : Ui.ButtonFill;
                if (bar.fold != null)
                {
                    bool collapsed = TerminalSwitch.IsCollapsed(view.AgentName);
                    bar.fold.Set(collapsed ? "Expand" : "Collapse");
                    bar.fold.Fill = collapsed ? Ui.Selected : Ui.ButtonFill;
                }
                foreach (UiButton reply in bar.replies) reply.Interactable = !view.Busy;
                if (bar.remove != null && bar.removeUntil > 0f && Time.unscaledTime > bar.removeUntil)
                {
                    bar.removeUntil = 0f;
                    bar.remove.Set("Remove");
                    bar.remove.Fill = Ui.ButtonFill;
                }
            }
            foreach (AgentView view in bars.Keys) if (view == null) stale.Add(view);
            foreach (AgentView view in stale) bars.Remove(view);
            stale.Clear();
        }

        Bar Make(AgentView view, string kind)
        {
            var bar = new Bar { kind = kind, root = new GameObject("Agent Bar").transform };
            bar.root.SetParent(view.transform, false);
            if (kind == "ask")
            {
                Ui.Button(bar.root, new Vector3(-0.125f, 0f, 0f), 0.24f, 0.062f, "Allow", () => Answer(view, "allow"), 0.13f, "Ctrl+Y", Ui.Good);
                Ui.Button(bar.root, new Vector3(0.125f, 0f, 0f), 0.24f, 0.062f, "Deny", () => Answer(view, "reject"), 0.13f, "Ctrl+N", Ui.Bad);
                return bar;
            }

            const int Fold = 5, Steps = 6, Remove = 7;
            string[] names = { "Stop", "Changes", "Bigger", "Smaller", "Shape", TerminalSwitch.IsCollapsed(view.AgentName) ? "Expand" : "Collapse", view.ShowsSteps ? "Words" : "Steps", "Remove" };
            float total = 0.5f, height = 0.046f, gap = ButtonGap; // total: the replies under the row
            float width = ButtonWidth, foldWidth = FoldWidth;
            float row = foldWidth + (names.Length - 1) * (width + gap); // wider than the replies
            // A lead's row has one more button, and is wider so that none gets smaller.
            bool lead = kind == "lead";
            float x = -(row + (lead ? width + gap : 0f)) / 2f; // the left edge of the next button
            for (int i = 0; i < names.Length; i++)
            {
                int which = i;
                float wide = i == Fold ? foldWidth : width;
                UiButton button = Ui.Button(bar.root, new Vector3(x + wide / 2f, 0f, 0f), wide, height, names[i], () => Act(view, bar, which), 0.092f);
                x += wide + gap;
                if (i == 0) bar.stop = button;
                if (i == Fold) bar.fold = button;
                if (i == Steps) bar.steps = button;
                if (i == Remove) bar.remove = button;
            }
            if (lead)
                bar.team = Ui.Button(bar.root, new Vector3(x + width / 2f, 0f, 0f), width, height, "Team", () => { if (view != null) field.Flash(TeamLinks.ToggleTeamView(view.AgentName), 2f); }, 0.092f);

            // Scrolling back through what the agent said, beside the terminal.
            float side = view.Size.x / 2f + 0.042f, middle = view.Size.y / 2f + Below;
            Ui.Button(bar.root, new Vector3(side, middle + 0.05f, 0f), 0.06f, 0.085f, "Up", () => { if (view != null) view.Scroll(6); }, 0.09f);
            Ui.Button(bar.root, new Vector3(side, middle - 0.05f, 0f), 0.06f, 0.085f, "Down", () => { if (view != null) view.Scroll(-6); }, 0.09f);

            // Things people say all the time, so they need no typing.
            string[] say = { "Keep going", "Run the tests", "Explain it", "Commit it" };
            string[] prompts =
            {
                "Keep going.",
                "Run the tests and tell me the result.",
                "Explain briefly what you changed and why.",
                "Commit your work with a clear message.",
            };
            float replyWidth = (total - 3f * gap) / 4f;
            for (int i = 0; i < say.Length; i++)
            {
                string prompt = prompts[i];
                float across = -total / 2f + replyWidth / 2f + i * (replyWidth + gap);
                bar.replies.Add(Ui.Button(bar.root, new Vector3(across, -height - gap, 0f), replyWidth, height, say[i], () => Say(view, prompt), 0.092f, null, Ui.Good));
            }
            return bar;
        }

        void NextShape(AgentView view)
        {
            Tesseract shape = view.GetComponentInChildren<Tesseract>();
            if (shape == null) return;
            shape.SetFamily(shape.NextFamily());
            field.Flash(view.AgentName + ": " + ShapeFamilies.Name(shape.Family), 2f);
        }

        void Say(AgentView view, string prompt)
        {
            if (view == null || view.Busy) return;
            field.brain.Send(JsonUtility.ToJson(new PromptMessage { agent = view.AgentName, text = prompt }));
            view.Play(Sounds.Send);
        }

        void Answer(AgentView view, string wanted)
        {
            if (view == null || view.Approvals == null || view.Approvals.Length == 0) return;
            Approval approval = view.Approvals[0];
            ApprovalOption choice = null;
            if (approval.options != null)
                foreach (ApprovalOption option in approval.options)
                    if (option.kind == wanted + "_once") choice = option;
            if (choice == null) { field.Flash("Answer this one on the dashboard: it has no plain yes or no.", 4f); return; }
            field.brain.Send(JsonUtility.ToJson(new ApprovalMessage { agent = view.AgentName, approvalId = approval.id, optionId = choice.optionId }));
            view.Play(wanted == "allow" ? Sounds.Approve : Sounds.Deny);
        }

        void Act(AgentView view, Bar bar, int which)
        {
            if (view == null) return;
            Menus menus = Menus.Instance;
            switch (which)
            {
                case 0:
                    field.brain.Send(JsonUtility.ToJson(new CancelMessage { agent = view.AgentName }));
                    view.Play(Sounds.Deny);
                    break;
                case 1: if (menus != null) menus.ShowChanges(view.AgentName); break;
                case 2: field.Resize(view, 1); break;
                case 3: field.Resize(view, -1); break;
                case 4: NextShape(view); break;
                case 5: field.Flash(TerminalSwitch.ToggleFold(view), 3f); break;
                case 6: field.Flash(view.ToggleSteps(), 2f); break;
                case 7:
                    if (bar.removeUntil == 0f)
                    {
                        bar.removeUntil = Time.unscaledTime + ConfirmSeconds;
                        bar.remove.Set("Sure?");
                        bar.remove.Fill = Ui.Bad;
                        field.Flash("Remove " + view.AgentName + "? Its conversation ends. Press Sure? to remove it.", ConfirmSeconds);
                    }
                    else
                    {
                        field.brain.Send(JsonUtility.ToJson(new RemoveMessage { agent = view.AgentName }));
                        field.Flash("Removed " + view.AgentName + ".", 2f);
                    }
                    break;
            }
        }
    }
}
