using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nthplace
{
    // Choosing an agent and acting on it.
    //
    //   Look or point at one      it lights up (hover). A pointing finger aims;
    //                               with none, looking does (Pointer)
    //   Enter (nothing typed),    select the highlighted agent
    //     Ctrl+Space, pinch,        (a pinch presses a button at once; it selects
    //     or controller trigger     an agent when let go, or moves it: Hands)
    //   Tab / Shift+Tab           select the next / previous agent
    //   Type, then Enter          send a prompt to the selected agent
    //   Ctrl+Y / Ctrl+N           answer its pending approval yes / no
    //   Ctrl+.                    stop its current turn
    //   PgUp / PgDn / wheel       scroll its output; End jumps to the newest
    //   Ctrl+= / Ctrl+- / Ctrl+0  make its terminal larger / smaller / automatic
    //   Ctrl+arrows / Ctrl+L      stretch its terminal / flip wide and tall (TerminalShape)
    //   Ctrl+H                    hide or show the status strip (Hud)
    //   Ctrl+T                    add an agent (type name=folder, Enter)
    //   Ctrl+P                    forget the paired PC and look for one again
    //   Ctrl+M or the Menu key    unfold the agent's shape into its menu:
    //                               look at a cell or use the arrows, then
    //                               Enter or pinch; 1-8 pick directly; Esc closes
    //   Esc                       clear what you typed, then deselect
    //
    // Looking only highlights. Selection never changes on its own, so typing
    // cannot land on an agent you merely glanced at.
    public class AgentSelector : MonoBehaviour
    {
        public BrainClient brain;
        public AgentField field;

        [Header("Aim (degrees)")]
        public float hoverAngle = 13f;     // how close to an agent you must aim to hover it
        public float releaseAngle = 18f;   // how far you must aim away to drop the hover
        public float switchMargin = 4f;    // how much closer another agent must be to steal it

        [Header("Scrolling (lines)")]
        public int pageLines = 8;
        public int wheelLines = 3;

        const string AddHelp = "New agent. Type  name=folder  then Enter.  A name alone reuses the selected agent's folder.  Esc cancels.";

        Transform head;
        AgentView hovered, selected;
        string selectedName;               // survives the scene being rebuilt from a snapshot
        readonly StringBuilder typed = new StringBuilder();
        // A line being typed that is not a prompt: the name and folder of a new agent.
        enum LineMode { None, AddAgent }
        LineMode lineMode;
        readonly StringBuilder adding = new StringBuilder();
        Keyboard keyboard;
        InputAction trigger;
        ShapeMenu menu;                    // the selected agent's shape, unfolded
        int gazeCell = -1;                 // the cell last looked at, so the arrows are not overruled

        [Serializable] class PromptMessage { public string type = "prompt"; public string agent; public string text; }
        [Serializable] class ApprovalMessage { public string type = "approval"; public string agent; public string approvalId; public string optionId; }
        [Serializable] class CancelMessage { public string type = "cancel"; public string agent; }
        [Serializable] class AddAgentMessage { public string type = "add_agent"; public string name; public string cwd; }

        void OnEnable()
        {
            trigger = new InputAction("Select", InputActionType.Button);
            trigger.AddBinding("<XRController>{RightHand}/triggerPressed");
            trigger.AddBinding("<XRController>{LeftHand}/triggerPressed");
            trigger.Enable();
        }

        public static AgentSelector Instance { get; private set; }
        public string SelectedName => selectedName;
        public AgentView Hovered => hovered;

        void Awake()
        {
            Instance = this;
        }

        // Selects the agent with this name, or lets go of the selection (null).
        public void SelectByName(string agentName)
        {
            if (agentName == null) { Select(null); return; }
            foreach (AgentView view in field.Views)
                if (view != null && view.AgentName == agentName) { Select(view); return; }
        }

        void OnDisable()
        {
            trigger?.Disable();
            trigger?.Dispose();
            if (keyboard != null) keyboard.onTextInput -= OnText;
            keyboard = null;
        }

        void Update()
        {
            if (head == null)
            {
                if (Camera.main == null) return;
                head = Camera.main.transform;
            }
            // A pinch (Hands.Tapped) or the trigger presses the button being aimed at,
            // if there is one, before anything else gets it. That works while a menu
            // holds the keyboard too.
            bool click = Hands.Tapped || trigger.WasPressedThisFrame();
            if (!click && Keyboard.current != null && Keyboard.current.ctrlKey.isPressed && Keyboard.current.spaceKey.wasPressedThisFrame && Ui.Hot != null) click = true;
            if (click && Ui.TryClick()) click = false;

            // A menu (palette, inbox, launcher) has the keyboard: see InputFocus.
            if (InputFocus.Taken) return;

            // The scene is rebuilt whenever the brain sends a snapshot (on
            // reconnect, or when an agent is added or removed). Pick the
            // selection up again by name so typing is not lost.
            if (hovered == null) hovered = null;
            if (selected == null && selectedName != null)
            {
                selected = null;
                foreach (AgentView view in field.Views)
                    if (view != null && view.AgentName == selectedName) selected = view;
                if (selected != null) { selected.SetSelected(true); ShowPrompt(); }
                else { selectedName = null; typed.Clear(); }
            }

            if (Keyboard.current != keyboard)
            {
                if (keyboard != null) keyboard.onTextInput -= OnText;
                keyboard = Keyboard.current;
                if (keyboard != null) keyboard.onTextInput += OnText;
            }

            UpdateHover();

            bool pinched = click;
            bool menuOpen = menu != null && !menu.Closing;
            if (pinched)
            {
                if (menuOpen) Pick(menu.Highlight);
                else if (hovered != null) Select(hovered);
            }

            UpdateScroll();
            if (keyboard == null) return;

            bool ctrl = keyboard.ctrlKey.isPressed;
            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                if (lineMode != LineMode.None) { lineMode = LineMode.None; field.ShowOverlay(null); }
                else if (menuOpen) CloseMenu();
                else if (typed.Length > 0) { typed.Clear(); ShowPrompt(); }
                else Select(null);
            }
            if (lineMode != LineMode.None) return;

            bool menuKey = (ctrl && keyboard.mKey.wasPressedThisFrame) || keyboard.contextMenuKey.wasPressedThisFrame;
            if (menu != null && !menu.Closing)
            {
                if (menuKey) CloseMenu();
                else UpdateMenu();
                return;
            }
            if (menuKey) { OpenMenu(); return; }

            if (ctrl && keyboard.pKey.wasPressedThisFrame)
            {
                brain.PairAgain();
                field.Flash("Looking for your PC again...", 3f);
                return;
            }
            if (keyboard.tabKey.wasPressedThisFrame) Cycle(keyboard.shiftKey.isPressed ? -1 : 1);
            if (!ctrl) return;
            if (keyboard.spaceKey.wasPressedThisFrame && hovered != null) Select(hovered);
            if (keyboard.tKey.wasPressedThisFrame)
            {
                lineMode = LineMode.AddAgent;
                adding.Clear();
                ShowLine();
            }
            // Resizing acts on the selected agent, or the one being looked at.
            AgentView sized = selected != null ? selected : hovered;
            if (keyboard.equalsKey.wasPressedThisFrame || keyboard.numpadPlusKey.wasPressedThisFrame) field.Resize(sized, 1);
            if (keyboard.minusKey.wasPressedThisFrame || keyboard.numpadMinusKey.wasPressedThisFrame) field.Resize(sized, -1);
            if (keyboard.digit0Key.wasPressedThisFrame || keyboard.numpad0Key.wasPressedThisFrame) field.Resize(sized, 0);
            if (selected == null) return;
            if (keyboard.yKey.wasPressedThisFrame) Answer("allow");
            if (keyboard.nKey.wasPressedThisFrame) Answer("reject");
            if (keyboard.periodKey.wasPressedThisFrame)
            {
                brain.Send(JsonUtility.ToJson(new CancelMessage { agent = selected.AgentName }));
                selected.Play(Sounds.Deny);
            }
        }

        // Hover the agent nearest the aim (a pointing finger, else the centre of
        // view), with slack so the highlight does not flicker between neighbours.
        void UpdateHover()
        {
            AgentView best = null;
            float bestAngle = float.MaxValue, currentAngle = float.MaxValue;
            foreach (AgentView view in field.Views)
            {
                if (view == null) continue;
                float angle = TerminalSwitch.AimAngle(view, Pointer.Origin, Pointer.Direction);
                if (view == hovered) currentAngle = angle;
                if (angle < bestAngle) { bestAngle = angle; best = view; }
            }

            AgentView next = hovered;
            if (hovered != null && currentAngle > releaseAngle) next = null;
            if (best != null && bestAngle < hoverAngle && (next == null || (best != next && bestAngle < currentAngle - switchMargin))) next = best;
            if (next == hovered) return;

            if (hovered != null) hovered.SetHover(false);
            hovered = next;
            if (hovered != null)
            {
                hovered.SetHover(true);
                if (hovered != selected) hovered.Play(Sounds.Hover, 0.35f);
            }
        }

        // Scrolling acts on the selected agent, or the one being looked at.
        void UpdateScroll()
        {
            AgentView target = selected != null ? selected : hovered;
            if (target == null) return;
            int lines = 0;
            if (keyboard != null)
            {
                if (keyboard.pageUpKey.wasPressedThisFrame) lines += pageLines;
                if (keyboard.pageDownKey.wasPressedThisFrame) lines -= pageLines;
                if (keyboard.endKey.wasPressedThisFrame && typed.Length == 0) lines = -1000000;
            }
            if (Mouse.current != null)
            {
                float wheel = Mouse.current.scroll.ReadValue().y;
                if (wheel > 0.01f) lines += wheelLines;
                else if (wheel < -0.01f) lines -= wheelLines;
            }
            if (lines != 0) target.Scroll(lines);
        }

        // Unfold the shape of the selected agent, or of the one being looked at.
        void OpenMenu()
        {
            if (selected == null && hovered != null) Select(hovered);
            if (selected == null) { field.Flash("Look at an agent first, then open its menu.", 2f); return; }
            if (menu != null) Destroy(menu.gameObject); // one still folding away
            selected.Fold = 0f;
            menu = ShapeMenu.Open(selected, field.lineMaterial);
            // Start on what the agent most likely needs.
            menu.Highlight = HasApproval() ? 0 : selected.Busy ? 2 : 3;
            gazeCell = -1;
            RefreshMenu();
            selected.Play(Sounds.Select, 0.5f);
        }

        void CloseMenu()
        {
            if (menu == null || menu.Closing) return;
            menu.Close();
            if (selected != null) selected.Play(Sounds.Deselect, 0.5f);
        }

        bool HasApproval()
        {
            return selected != null && selected.Approvals != null && selected.Approvals.Length > 0;
        }

        // Each cell shows whether it has anything to do right now.
        void RefreshMenu()
        {
            bool approval = HasApproval();
            menu.SetCell(0, approval, approval);
            menu.SetCell(1, approval, approval);
            menu.SetCell(2, selected.Busy);
        }

        void UpdateMenu()
        {
            if (selected == null) { CloseMenu(); return; }
            RefreshMenu();

            int step = (keyboard.rightArrowKey.wasPressedThisFrame ? 1 : 0) - (keyboard.leftArrowKey.wasPressedThisFrame ? 1 : 0);
            if (step != 0)
            {
                menu.Highlight = Mathf.Clamp(menu.Highlight + step, 0, ShapeMenu.Count - 1);
                selected.Play(Sounds.Hover, 0.35f);
            }

            // Looking moves the highlight only when the gaze reaches a different
            // cell, so it does not fight the arrow keys.
            int looked = menu.CellNear(head, 2.5f);
            if (looked != gazeCell)
            {
                gazeCell = looked;
                if (looked >= 0 && looked != menu.Highlight)
                {
                    menu.Highlight = looked;
                    selected.Play(Sounds.Hover, 0.35f);
                }
            }
        }

        // Do what a cell stands for. Nothing here happens without the user
        // pressing Enter, a number or pinching on that cell.
        void Pick(int cell)
        {
            if (menu == null || menu.Closing || selected == null || cell < 0 || cell >= ShapeMenu.Count) return;
            menu.Highlight = cell;
            if (!menu.IsReady(cell)) { selected.Play(Sounds.Deny, 0.3f); return; }
            switch (cell)
            {
                case 0: Answer("allow"); CloseMenu(); break;
                case 1: Answer("reject"); CloseMenu(); break;
                case 2:
                    brain.Send(JsonUtility.ToJson(new CancelMessage { agent = selected.AgentName }));
                    selected.Play(Sounds.Deny);
                    CloseMenu();
                    break;
                case 3: selected.Scroll(-1000000); CloseMenu(); break;
                case 4: field.Resize(selected, 1); break;   // these stay open so they can be repeated
                case 5: field.Resize(selected, -1); break;
                case 6: field.Resize(selected, 0); break;
                default: CloseMenu(); break;
            }
        }

        void Select(AgentView view)
        {
            if (view == selected) return;
            CloseMenu();
            if (selected != null)
            {
                selected.SetSelected(false);
                if (view == null) selected.Play(Sounds.Deselect);
            }
            selected = view;
            selectedName = view != null ? view.AgentName : null;
            typed.Clear();
            if (selected == null) return;
            selected.SetSelected(true);
            selected.Play(Sounds.Select);
            ShowPrompt();
        }

        void Cycle(int step)
        {
            IReadOnlyList<AgentView> views = field.Views;
            if (views.Count == 0) return;
            int index = -1;
            for (int i = 0; i < views.Count; i++) if (views[i] == selected) index = i;
            if (index < 0) index = step > 0 ? -1 : 0;
            // Tab moves between agents you talk to; the bare guide is passed over.
            for (int tries = 0; tries < views.Count; tries++)
            {
                index = ((index + step) % views.Count + views.Count) % views.Count;
                AgentView next = views[index];
                if (next != null && !(next.AgentName == GuideOrb.GuideName && TerminalSwitch.KeepHidden == GuideOrb.GuideName)) { Select(next); return; }
            }
        }

        void OnText(char c)
        {
            if (InputFocus.Taken) return;
            if (keyboard != null && (keyboard.ctrlKey.isPressed || keyboard.altKey.isPressed)) return;
            bool enter = c == '\r' || c == '\n';

            // With the menu open, keys pick cells instead of typing a prompt.
            if (menu != null && !menu.Closing)
            {
                if (enter) Pick(menu.Highlight);
                else if (c >= '1' && c <= '8') Pick(c - '1');
                return;
            }

            if (lineMode != LineMode.None)
            {
                if (enter) { SubmitAdd(); return; }
                if (c == '\b') { if (adding.Length > 0) adding.Length--; }
                else if (c >= ' ' && c != 127) adding.Append(c);
                ShowLine();
                return;
            }

            // With no agent selected, Enter presses the button being looked at. With
            // one selected, Enter belongs to its prompt: a stray Enter must never
            // press "Commit it" because the eyes happened to rest there.
            if (enter && selected == null && Ui.TryClick()) return;
            // Enter with nothing typed picks the agent being looked at.
            if (enter && typed.Length == 0 && hovered != null && hovered != selected) { Select(hovered); return; }
            if (selected == null) return;
            if (enter) { Submit(); return; }
            if (c == '\b') { if (typed.Length > 0) typed.Length--; }
            else if (c >= ' ' && c != 127) typed.Append(c);
            else return;
            selected.Play(Sounds.Key, 0.2f);
            ShowPrompt();
        }

        void Submit()
        {
            string text = typed.ToString().Trim();
            if (text.Length == 0) return;
            brain.Send(JsonUtility.ToJson(new PromptMessage { agent = selected.AgentName, text = text }));
            selected.Play(Sounds.Send);
            selected.Scroll(-1000000); // show the reply as it arrives
            typed.Clear();
            ShowPrompt();
        }

        void ShowLine()
        {
            field.ShowOverlay(AddHelp + "\n> " + adding + "_");
        }

        void SubmitAdd()
        {
            string text = adding.ToString().Trim();
            if (text.Length == 0) return;
            int equals = text.IndexOf('=');
            string agentName = (equals < 0 ? text : text.Substring(0, equals)).Trim();
            string folder = equals < 0 ? "" : text.Substring(equals + 1).Trim();
            if (folder.Length == 0)
            {
                AgentView source = selected != null ? selected : (field.Views.Count > 0 ? field.Views[0] : null);
                folder = source != null ? source.Cwd : "";
            }
            if (folder.Length == 0) { field.ShowOverlay("Type a folder too:  name=folder\n> " + adding + "_"); return; }
            brain.Send(JsonUtility.ToJson(new AddAgentMessage { name = agentName, cwd = folder }));
            lineMode = LineMode.None;
            field.ShowOverlay(null);
        }

        // Answers the first pending approval with the agent's own "once" option
        // of the wanted kind. Nothing is ever answered without this key press.
        void Answer(string wanted)
        {
            Approval[] approvals = selected.Approvals;
            if (approvals == null || approvals.Length == 0) return;
            Approval approval = approvals[0];
            ApprovalOption choice = null;
            if (approval.options != null)
                foreach (ApprovalOption option in approval.options)
                    if (option.kind == wanted + "_once") choice = option;
            if (choice == null) { selected.AddNote("This request has no \"" + wanted + " once\" option. Use the dashboard."); return; }
            brain.Send(JsonUtility.ToJson(new ApprovalMessage { agent = selected.AgentName, approvalId = approval.id, optionId = choice.optionId }));
            selected.Play(wanted == "allow" ? Sounds.Approve : Sounds.Deny);
        }

        void ShowPrompt()
        {
            if (selected != null) selected.SetPrompt(typed.ToString());
        }
    }
}
