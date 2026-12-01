using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nthplace
{
    // The room menu. It opens from the dock's Rooms button (F4) and from "Rooms"
    // in the command list.
    //
    // Changing room takes two presses, so it cannot happen by a stray pinch:
    // pick a room from the list on the left, read what it is on the right, then
    // press "Go to this room". Picking only moves the highlight. The room you are
    // in is marked, and has no Go button.
    //
    // The list holds the rooms the headset carries, then the ones kept on the
    // PC, five to a page. A room on the PC that cannot be shown is listed with
    // the reason.
    //
    // Under the list is making a room. "Make a new room" asks for a few words
    // (typed; Enter starts), and an agent on the PC, the room maker, then writes
    // the room while you stand in it: this menu closes, watching switches on,
    // and the room maker appears as an agent to talk to ("make the ceiling
    // lower"). While a room is being made the same row offers "Keep this room"
    // (it joins the list) and "Throw it away" (the room maker goes, and you are
    // back in the room you were in).
    //
    // Last come the two things that are not rooms: watching the room being made,
    // and the real room (passthrough).
    public class RoomsPanel : MonoBehaviour
    {
        public static RoomsPanel Instance { get; private set; }

        const float W = 0.98f, H = 0.73f;
        const float Distance = 1.1f, Drop = -0.07f; // raised: its last row must clear the dock
        const float Margin = 0.03f, Gap = 0.012f;
        const float ListWidth = 0.4f;
        const float RowHeight = 0.062f;
        const int PerPage = 5;
        const float ToggleHeight = 0.075f;
        const int MostWords = 600;

        AgentField field;
        ModeSwitch mode;
        Transform head, root, content;
        bool open, describing;
        string shown = "";
        string picked = "";
        int page;
        float checkAt;
        int openedFrame;
        Keyboard keyboard;
        TextMeshPro typedLabel;
        readonly StringBuilder words = new StringBuilder();
        const string Maker = "room-maker";
        // How the new room should arrive: the user's choice, passed on with their words.
        static readonly string[] Arrivals = { "none", "fade", "grow", "rise" };
        static readonly string[] ArrivalNames = { "Just appear", "Fade in", "Grow outward", "Rise from the floor" };
        const string ArrivalPref = "nthplace.room.arrive";
        int arrival = 2;
        float selectUntil;

        bool MakerThere()
        {
            foreach (AgentView view in field.Views) if (view != null && view.AgentName == Maker) return true;
            return false;
        }

        public bool IsOpen => open;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (RoomHost.UseOldSky || agentField == null || agentField.GetComponent<RoomsPanel>() != null) return;
            agentField.gameObject.AddComponent<RoomsPanel>();
        }

        void Awake()
        {
            Instance = this;
            field = GetComponent<AgentField>();
            mode = FindFirstObjectByType<ModeSwitch>();
            Ui.Ready(field);
            root = new GameObject("Rooms Panel").transform;
            Ui.Panel(root, W, H, Ui.Accent);
            root.gameObject.SetActive(false);
            arrival = Mathf.Clamp(PlayerPrefs.GetInt(ArrivalPref, 2), 0, Arrivals.Length - 1);
        }

        void OnDisable()
        {
            Listen(false);
            InputFocus.Release(this);
        }

        public void Toggle()
        {
            if (open) Close(); else Open();
        }

        public void Open()
        {
            if (open) return;
            if (Menus.Instance != null) Menus.Instance.Dismiss();
            if (Home.Instance != null && Home.Instance.IsOpen) Home.Instance.Close();
            open = true;
            describing = false;
            openedFrame = Time.frameCount;
            Place();
            // Start on the room you are in, on the page that holds it.
            picked = RoomLink.ShowingId();
            int at = RoomLink.Choices().FindIndex(room => room.id == picked);
            page = at < 0 ? 0 : at / PerPage;
            shown = "";
            Rebuild();
            root.gameObject.SetActive(true);
            Ui.Sound(Sounds.Select, 0.35f);
        }

        // Straight to typing what room to make (the command list's entry).
        public void OpenToMake()
        {
            Open();
            if (RoomLink.Instance == null || !RoomLink.Instance.Connected) return;
            Describe(true);
            shown = "";
            checkAt = 0f;
        }

        public void Close()
        {
            if (!open) return;
            open = false;
            Describe(false);
            root.gameObject.SetActive(false);
            Ui.Sound(Sounds.Deselect, 0.35f);
        }

        // In front of the user, level, wherever they are facing.
        void Place()
        {
            if (head == null && Camera.main != null) head = Camera.main.transform;
            if (head == null) return;
            Vector3 forward = head.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            Vector3 position = head.position + forward.normalized * Distance + Vector3.down * Drop;
            root.SetPositionAndRotation(position, Quaternion.LookRotation(position - head.position, Vector3.up));
        }

        void Update()
        {
            // The room maker just asked for: select it once it is in the room, so
            // what is typed next ("make the ceiling lower") goes to it.
            if (selectUntil > 0f)
            {
                if (Time.unscaledTime > selectUntil) selectUntil = 0f;
                else if (!open && !InputFocus.Taken && AgentSelector.Instance != null && MakerThere())
                {
                    AgentSelector.Instance.SelectByName(Maker);
                    selectUntil = 0f;
                }
            }
            if (!open) return;
            // Follow the keyboard in use: the one current when the screen opened may
            // not be the one typed on (a second keyboard, or keys sent over adb).
            if (describing && Keyboard.current != keyboard) Listen(true);
            // Esc leaves the typing first, then the menu.
            if (describing && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) { Describe(false); shown = ""; checkAt = 0f; }
            if (Time.unscaledTime < checkAt) return;
            checkAt = Time.unscaledTime + 0.25f;
            // Another screen opened over this one: give way.
            if ((Home.Instance != null && Home.Instance.IsOpen) || (Menus.Instance != null && Menus.Instance.IsOpen)) { Close(); return; }
            Rebuild();
        }

        // ---- typing what room to make ----

        // While the words are being typed the keyboard is this menu's: nothing
        // typed reaches an agent.
        void Describe(bool on)
        {
            if (describing == on) return;
            describing = on;
            if (on)
            {
                words.Clear();
                openedFrame = Time.frameCount;
                InputFocus.Take(this);
                Listen(true);
            }
            else
            {
                Listen(false);
                InputFocus.Release(this);
                typedLabel = null;
            }
        }

        void Listen(bool on)
        {
            if (keyboard != null) keyboard.onTextInput -= OnText;
            keyboard = on ? Keyboard.current : null;
            if (keyboard != null) keyboard.onTextInput += OnText;
        }

        void OnText(char c)
        {
            if (!open || !describing || Time.frameCount <= openedFrame) return;
            if (keyboard != null && (keyboard.ctrlKey.isPressed || keyboard.altKey.isPressed)) return;
            if (c == '\r' || c == '\n') { StartMaking(); return; }
            if (c == '\b') { if (words.Length > 0) words.Length--; }
            else if (c >= ' ' && c != 127 && words.Length < MostWords) words.Append(c);
            else return;
            Ui.Sound(Sounds.Key, 0.2f);
            ShowWords();
        }

        void ShowWords()
        {
            if (typedLabel == null) return;
            typedLabel.text = words.Length == 0 ? "_\n\n(for example: a quiet snowy hilltop at night)" : Ui.Clean(words.ToString()) + "_";
            typedLabel.color = words.Length == 0 ? Ui.Dim : Ui.Text;
        }

        void StartMaking()
        {
            string text = words.ToString().Trim();
            if (text.Length == 0) return;
            // Making a room means wanting to see it: leave the real room first.
            if (mode != null && mode.Desk) TogglePassthrough();
            text += arrival == 0 ? "\n\n(How it arrives: leave arrive out.)" : "\n\n(How it arrives, chosen by the user: set arrive.type to \"" + Arrivals[arrival] + "\".)";
            Say(RoomLink.Make(text), 6f);
            selectUntil = Time.unscaledTime + 30f;
            Close();
        }

        // What the panel shows, as one line: it is rebuilt only when this changes.
        string Signature(List<RoomLink.Choice> rooms, string current, bool watching, bool desk)
        {
            var text = new StringBuilder();
            foreach (RoomLink.Choice room in rooms) text.Append(room.id).Append(room.ok ? '+' : '-').Append(room.name).Append(';');
            RoomLink link = RoomLink.Instance;
            return text.Append('|').Append(current).Append('|').Append(picked).Append('|').Append(page).Append('|').Append(watching).Append('|').Append(desk)
                .Append('|').Append(link != null && link.Connected).Append('|').Append(link != null && link.DraftThere)
                .Append('|').Append(link != null ? link.DraftAgent : "").Append('|').Append(describing).Append('|').Append(arrival).ToString();
        }

        UiButton Add(float x, float y, float width, float height, string text, System.Action onClick, float fontSize, string sub = null, Color? fill = null)
        {
            return Ui.Button(content, new Vector3(x, y, -0.003f), width, height, text, onClick, fontSize, sub, fill);
        }

        TextMeshPro Text(float x, float y, float width, float height, string text, float fontSize, Color color, bool wrap)
        {
            TextMeshPro label = Ui.Label(content, new Vector3(x, y, -0.002f), width, height, text, fontSize, color, wrap ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft);
            if (!wrap) { label.textWrappingMode = TextWrappingModes.NoWrap; label.overflowMode = TextOverflowModes.Ellipsis; }
            return label;
        }

        void Rebuild()
        {
            RoomLink link = RoomLink.Instance;
            List<RoomLink.Choice> rooms = RoomLink.Choices();
            bool watching = link != null && link.Watching;
            bool desk = mode != null && mode.Desk;
            string current = RoomLink.ShowingId();
            int pages = Mathf.Max(1, (rooms.Count + PerPage - 1) / PerPage);
            page = Mathf.Clamp(page, 0, pages - 1);
            if (!rooms.Exists(room => room.id == picked)) picked = current;
            string signature = Signature(rooms, current, watching, desk);
            if (signature == shown) return;
            shown = signature;

            if (content != null) { content.gameObject.SetActive(false); Destroy(content.gameObject); }
            content = new GameObject("Content").transform;
            content.SetParent(root, false);
            typedLabel = null;

            float topY = H / 2f - 0.055f;
            Add(W / 2f - Margin - 0.05f, topY, 0.1f, 0.05f, "Close", Close, 0.1f);
            if (describing) { BuildDescribe(topY); return; }

            // The top line: the title, the pages.
            Text(-W / 2f + Margin + 0.15f, topY, 0.3f, 0.07f, "Rooms", 0.27f, Ui.Accent, false).fontStyle = FontStyles.Bold;
            if (pages > 1)
            {
                float pagesX = -W / 2f + Margin + ListWidth - 0.16f;
                UiButton earlier = Add(pagesX, topY, 0.1f, 0.045f, "Earlier", () => { page--; checkAt = 0f; }, 0.085f);
                UiButton more = Add(pagesX + 0.11f, topY, 0.1f, 0.045f, "More", () => { page++; checkAt = 0f; }, 0.085f);
                earlier.Interactable = page > 0;
                more.Interactable = page < pages - 1;
                if (page == 0) earlier.TextColor = Ui.Dim;
                if (page == pages - 1) more.TextColor = Ui.Dim;
            }

            // The list: picking a room only moves the highlight.
            float listTop = H / 2f - 0.105f;
            float listX = -W / 2f + Margin + ListWidth / 2f;
            for (int i = page * PerPage; i < rooms.Count && i < (page + 1) * PerPage; i++)
            {
                RoomLink.Choice room = rooms[i];
                string id = room.id;
                bool here = !desk && !watching && id == current;
                float y = listTop - RowHeight / 2f - (i - page * PerPage) * (RowHeight + Gap);
                UiButton row = Add(listX, y, ListWidth, RowHeight, room.name, () => { picked = id; checkAt = 0f; }, 0.12f,
                    here ? "you are here" : !room.ok ? "cannot be shown" : null, id == picked ? Ui.Selected : (Color?)null);
                if (!room.ok) row.TextColor = Ui.Dim;
            }
            if (pages > 1)
                Text(listX, listTop - PerPage * (RowHeight + Gap) - 0.004f, ListWidth, 0.03f, "Page " + (page + 1) + " of " + pages + "  (" + rooms.Count + " rooms)", 0.075f, Ui.Dim, false);

            // The room that is picked: what it is, and the one button that goes there.
            float paneLeft = -W / 2f + Margin + ListWidth + 2f * Gap;
            float paneWidth = W / 2f - Margin - paneLeft;
            float paneX = paneLeft + paneWidth / 2f;
            int at = rooms.FindIndex(room => room.id == picked);
            if (at >= 0)
            {
                RoomLink.Choice room = rooms[at];
                bool here = !desk && !watching && room.id == current;
                Text(paneX, listTop - 0.03f, paneWidth, 0.06f, room.name, 0.2f, Ui.Text, false).fontStyle = FontStyles.Bold;
                Text(paneX, listTop - 0.075f, paneWidth, 0.035f, room.source == "kept" ? "On your PC" : "Carried in the headset", 0.085f, Ui.Dim, false);
                string about = !room.ok ? "This room cannot be shown: " + room.problem
                    : string.IsNullOrEmpty(room.description) ? "No description." : room.description;
                Text(paneX, listTop - 0.185f, paneWidth, 0.17f, about, 0.1f, room.ok ? Ui.Text : Ui.Warm, true);

                float goY = listTop - PerPage * (RowHeight + Gap) + Gap + 0.045f;
                if (here) Text(paneX, goY, paneWidth, 0.06f, "You are in this room.", 0.11f, Ui.Dim, false);
                else if (room.ok)
                {
                    string id = room.id;
                    Add(paneX, goY, paneWidth, 0.09f, "Go to this room", () => Go(id), 0.15f,
                        desk ? "leaves your real room" : watching ? "stops watching the room being made" : null, Ui.Good);
                }
            }

            float toggleWidth = (W - 2f * Margin - Gap) / 2f;
            float leftX = -W / 2f + Margin + toggleWidth / 2f, rightX = W / 2f - Margin - toggleWidth / 2f;

            // Making a room: start one, or keep or throw away the one being made.
            float makeY = -H / 2f + 0.05f + ToggleHeight + Gap + ToggleHeight / 2f;
            bool connected = link != null && link.Connected;
            bool beingMade = link != null && link.DraftAgent.Length > 0;
            if (beingMade)
            {
                Add(leftX, makeY, toggleWidth, ToggleHeight, "Keep this room", () => Say(RoomLink.Keep(), 4f), 0.12f,
                    link.DraftThere ? "it joins the list above" : "it is not ready yet", link.DraftThere ? Ui.Good : (Color?)null).Interactable = link.DraftThere;
                Add(rightX, makeY, toggleWidth, ToggleHeight, "Throw it away", () => { Say(RoomLink.Discard(), 4f); checkAt = 0f; }, 0.12f, "the room maker goes; back to the room before");
            }
            else
            {
                UiButton make = Add(0f, makeY, W - 2f * Margin, ToggleHeight, "Make a new room", () => { Describe(true); shown = ""; checkAt = 0f; }, 0.13f,
                    connected ? "say what you want, and an agent builds it around you" : "needs your PC");
                make.Interactable = connected;
                if (!connected) make.TextColor = Ui.Dim;
            }

            // Not rooms: the one being made, and the real one.
            float toggleY = -H / 2f + 0.05f + ToggleHeight / 2f;
            string watchSub = watching ? "on: it changes as it is written. Press to stop"
                : connected ? (link.DraftThere ? "a draft is ready to watch" : "nothing is being made yet") : "needs your PC";
            Add(leftX, toggleY, toggleWidth, ToggleHeight, "Watch a room being made",
                () => Say(RoomLink.ToggleWatch(), 3f), 0.12f, watchSub, watching ? Ui.Selected : (Color?)null);
            Add(rightX, toggleY, toggleWidth, ToggleHeight, "Your real room",
                TogglePassthrough, 0.12f, desk ? "on: rooms are hidden. Press to come back" : "see your desk instead (passthrough)", desk ? Ui.Selected : (Color?)null);

            string note = RoomHost.Instance == null ? "Rooms are off."
                : connected ? "Pick a room, then press Go."
                : "Not connected to your PC: only the rooms the headset carries.";
            Text(0f, -H / 2f + 0.026f, W - 2f * Margin, 0.035f, note, 0.08f, Ui.Dim, false);
        }

        // The screen for saying what room to make.
        void BuildDescribe(float topY)
        {
            Text(-W / 2f + Margin + 0.3f, topY, 0.6f, 0.07f, "Make a new room", 0.24f, Ui.Accent, false).fontStyle = FontStyles.Bold;
            Text(0f, topY - 0.07f, W - 2f * Margin, 0.05f, "Say what you want in a few words. An agent on your PC builds it around you, and you can tell it what to change.", 0.095f, Ui.Dim, false);

            float boxHeight = 0.3f, boxY = topY - 0.12f - boxHeight / 2f, boxWidth = W - 2f * Margin;
            Ui.Rounded(content, new Vector3(0f, boxY, -0.0025f), boxWidth, boxHeight, Ui.Inset, 0.014f, 0.0012f, new Color(1f, 1f, 1f, 0.16f), 2994, out _, "Words");
            typedLabel = Ui.Label(content, new Vector3(0f, boxY, -0.0035f), boxWidth - 0.03f, boxHeight - 0.02f, "", 0.13f, Ui.Text, TextAlignmentOptions.TopLeft);
            ShowWords();

            // How it arrives: one of four, the chosen one lit.
            float rowY = boxY - boxHeight / 2f - 0.05f;
            float labelWidth = 0.13f, each = (W - 2f * Margin - labelWidth - 4f * Gap) / 4f;
            Text(-W / 2f + Margin + labelWidth / 2f, rowY, labelWidth, 0.05f, "It arrives:", 0.095f, Ui.Dim, false);
            for (int i = 0; i < Arrivals.Length; i++)
            {
                int which = i;
                float x = -W / 2f + Margin + labelWidth + Gap + each / 2f + i * (each + Gap);
                Add(x, rowY, each, 0.06f, ArrivalNames[i], () => { arrival = which; PlayerPrefs.SetInt(ArrivalPref, which); shown = ""; checkAt = 0f; }, 0.095f, null, i == arrival ? Ui.Selected : (Color?)null);
            }

            float y = -H / 2f + 0.05f + ToggleHeight / 2f + 0.02f;
            float width = (W - 2f * Margin - Gap) / 2f;
            Add(-W / 2f + Margin + width / 2f, y, width, 0.09f, "Start", StartMaking, 0.15f, "or press Enter", Ui.Good);
            Add(W / 2f - Margin - width / 2f, y, width, 0.09f, "Back", () => { Describe(false); shown = ""; checkAt = 0f; }, 0.13f, "or press Esc");
            Text(0f, -H / 2f + 0.026f, W - 2f * Margin, 0.035f, "Type on the keyboard. It starts on a cheaper model; the room maker's card on the PC can change that.", 0.08f, Ui.Dim, false);
        }

        void Go(string id)
        {
            // Going to a room means wanting to see it: leave the real room and stop watching.
            if (mode != null && mode.Desk) TogglePassthrough();
            if (RoomLink.Instance != null && RoomLink.Instance.Watching) RoomLink.ToggleWatch();
            Say(RoomLink.Choose(id), 3f);
            Close();
        }

        void TogglePassthrough()
        {
            if (Menus.Instance != null) Menus.Instance.Press(Key.D, true);
        }

        void Say(string text, float seconds)
        {
            if (field != null && !string.IsNullOrEmpty(text)) field.Flash(text, seconds);
        }
    }
}
