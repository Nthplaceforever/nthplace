using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Nthplace
{
    // Rooms that come from the PC. The brain keeps the library (its built-in
    // rooms and the ones the user kept) and watches the draft, the one file a
    // room is being written in. This
    //
    //  - keeps the brain's list, and lets the command list step through it
    //    ("Change the room"); a room that is not carried in the app is asked for
    //    by its id and shown when its recipe arrives;
    //  - can watch the draft ("Watch the room being made"): every good revision
    //    is built out of sight and swapped in, at most one swap every two
    //    seconds and only ever the newest; a bad revision leaves the room on
    //    show and says what is wrong; switching it off goes back to the room
    //    that was showing before;
    //  - tells the brain how each room it built is running (`room_status`), so
    //    whoever is writing it hears.
    //
    // Nothing from the brain is trusted: every recipe goes through
    // `RoomRecipe.Check`, which clamps and refuses, before anything is built.
    // "Back to Nebula" needs no brain.
    public class RoomLink : MonoBehaviour
    {
        const float SwapEvery = 2f;         // seconds between swaps while watching
        const float MeasureFor = 3f;        // seconds of frames behind a room_status

        [Serializable] class Entry { public string id; public string name; public string description; public string source; public bool ok; public string problem; }
        [Serializable] class Draft { public string id; public string agent; public int revision; public bool ok; }
        [Serializable] class RoomsMessage { public string type; public Entry[] rooms; public Draft draft; }
        [Serializable] class RoomMessage { public string type; public string id; public int revision; public RoomRecipe recipe; }
        [Serializable] class ProblemMessage { public string type; public string id; public int revision; public string[] errors; }

        public static RoomLink Instance { get; private set; }

        public bool Watching { get; private set; }

        BrainClient brain;
        AgentField field;
        readonly List<Entry> rooms = new List<Entry>();
        string asked = "";                  // the id of a room asked for and not yet arrived
        RoomRecipe before;                  // what was showing when watching began
        RoomRecipe queued;                  // the newest draft, waiting its turn
        int queuedRevision;
        float lastSwap = -100f;

        // The room whose frames are being counted for a report.
        string measuring = "";
        int measuringRevision;
        int shownRevision = 1;              // of the room on show, when it came from the brain
        float measured, worst;
        int frames;
        readonly Dictionary<RoomRecipe, int> revisions = new Dictionary<RoomRecipe, int>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (RoomHost.UseOldSky || FindFirstObjectByType<RoomLink>() != null) return;
            var client = FindFirstObjectByType<BrainClient>();
            if (client == null) return;
            var link = new GameObject("Room Link").AddComponent<RoomLink>();
            link.brain = client;
            link.field = FindFirstObjectByType<AgentField>();
        }

        void Awake() { Instance = this; }

        void Start()
        {
            brain.RoomReceived += OnRoom;
            brain.ConnectionChanged += OnConnection;
            if (RoomHost.Instance != null) RoomHost.Instance.Shown += OnShown;
        }

        void OnDestroy()
        {
            if (brain != null)
            {
                brain.RoomReceived -= OnRoom;
                brain.ConnectionChanged -= OnConnection;
            }
            if (RoomHost.Instance != null) RoomHost.Instance.Shown -= OnShown;
        }

        void OnConnection(bool connected)
        {
            if (!connected) { rooms.Clear(); asked = ""; DraftThere = false; DraftAgent = ""; return; }
            // The brain forgets who was watching when the connection drops.
            if (Watching) brain.Send("{\"type\":\"watch_room\",\"on\":true}");
        }

        // ---- what the command list calls ----

        // A room that can be chosen: one the app carries, or one on the PC.
        public struct Choice { public string id, name, description, source, problem; public bool ok; }

        public bool Connected => brain != null && brain.Connected;

        // True when the brain says a room is being made and its last revision is good.
        public bool DraftThere { get; private set; }

        // The agent writing the draft ("room-maker"), or "" when nobody is.
        public string DraftAgent { get; private set; } = "";

        // Asks the PC for a new room from a few words. An agent there writes it,
        // and it is watched as it is written.
        public static string Make(string words)
        {
            RoomLink link = Instance;
            RoomHost host = RoomHost.Instance;
            if (link == null || host == null) return "Rooms are off";
            if (!link.brain.Connected) return "Not connected to your PC, so no room can be made";
            link.brain.Send("{\"type\":\"make_room\",\"text\":\"" + Escape(words) + "\"}");
            if (!link.Watching)
            {
                link.Watching = true;
                link.before = host.Current;
                link.asked = "";
                link.brain.Send("{\"type\":\"watch_room\",\"on\":true}");
            }
            return "The room maker is starting. The room appears around you as it is written.";
        }

        // Keeps the room being made: it joins the list, under its own name.
        public static string Keep()
        {
            RoomLink link = Instance;
            if (link == null || !link.brain.Connected) return "Not connected to your PC";
            link.brain.Send("{\"type\":\"keep_room\",\"replace\":true}");
            return "Keeping this room...";
        }

        // Throws the room being made away, and goes back to the room before.
        public static string Discard()
        {
            RoomLink link = Instance;
            if (link == null || !link.brain.Connected) return "Not connected to your PC";
            link.brain.Send("{\"type\":\"discard_room\"}");
            return link.Watching ? ToggleWatch() : "Thrown away.";
        }

        // Every room there is to choose from: the ones the app carries first (they
        // need no PC), then the ones kept on the PC, broken ones included.
        public static List<Choice> Choices()
        {
            var found = new List<Choice>();
            RoomHost host = RoomHost.Instance;
            foreach (string id in RoomHost.BuiltIn)
            {
                // Its name and description come from the recipe the app carries.
                RoomRecipe recipe = host != null ? host.BuiltInRecipe(id) : null;
                found.Add(new Choice { id = id, name = recipe != null ? recipe.name : id, description = recipe != null ? recipe.description : "", source = "builtin", ok = true, problem = "" });
            }
            RoomLink link = Instance;
            if (link != null)
                foreach (Entry room in link.rooms)
                    if (!RoomHost.IsBuiltIn(room.id) && !found.Exists(other => other.id == room.id))
                        found.Add(new Choice { id = room.id, name = string.IsNullOrEmpty(room.name) ? room.id : room.name, description = room.description ?? "", source = room.source, ok = room.ok, problem = room.problem ?? "" });
            return found;
        }

        // The id of the room on show, or of the one on its way.
        public static string ShowingId()
        {
            RoomLink link = Instance;
            RoomHost host = RoomHost.Instance;
            if (link != null && link.asked != "") return link.asked;
            if (host == null) return "";
            return host.Coming != null ? host.Coming.id : host.Current != null ? host.Current.id : "";
        }

        // Stands the user in a room, by its id. Gives a line to show.
        public static string Choose(string id)
        {
            RoomLink link = Instance;
            RoomHost host = RoomHost.Instance;
            if (host == null) return "Rooms are off";
            if (link != null && link.Watching) return "Watching the room being made. Switch that off first.";
            if (RoomHost.IsBuiltIn(id))
            {
                if (link != null) link.asked = "";
                if (!host.Show(id)) return "That room could not be read";
                host.Remember(host.Coming ?? host.Current);
                return "Room: " + (host.Coming ?? host.Current).name;
            }
            Choice room = Choices().Find(other => other.id == id);
            if (room.id != id || link == null || !link.Connected) return "That room is on your PC, which is not connected";
            if (!room.ok) return "That room cannot be shown: " + room.problem;
            link.asked = id;
            link.brain.Send("{\"type\":\"get_room\",\"id\":\"" + id + "\"}");
            return "Room: " + room.name;
        }

        // Steps to the next room that can be shown.
        public static string Next()
        {
            List<Choice> rooms = Choices().FindAll(room => room.ok);
            if (rooms.Count == 0) return "Rooms are off";
            int at = rooms.FindIndex(room => room.id == ShowingId());
            return Choose(rooms[(at + 1) % rooms.Count].id);
        }

        // Shows the draft as it is written, or stops and goes back.
        public static string ToggleWatch()
        {
            RoomLink link = Instance;
            RoomHost host = RoomHost.Instance;
            if (link == null || host == null) return "Rooms are off";
            if (!link.Watching)
            {
                if (!link.brain.Connected) return "Not connected to your PC, so there is no room being made to watch";
                link.Watching = true;
                link.before = host.Current;
                link.asked = "";
                link.brain.Send("{\"type\":\"watch_room\",\"on\":true}");
                return "Watching the room being made. It changes around you as it is written.";
            }
            link.Watching = false;
            link.queued = null;
            link.brain.Send("{\"type\":\"watch_room\",\"on\":false}");
            if (link.before != null && link.before != host.Current) host.Show(link.before);
            string name = link.before != null ? link.before.name : "the room before";
            link.before = null;
            return "Stopped watching. Back to " + name + ".";
        }

        // Always there, brain or not.
        public static string BackToNebula()
        {
            RoomLink link = Instance;
            RoomHost host = RoomHost.Instance;
            if (host == null) return "Rooms are off";
            if (link != null)
            {
                if (link.Watching) link.brain.Send("{\"type\":\"watch_room\",\"on\":false}");
                link.Watching = false;
                link.queued = null;
                link.before = null;
                link.asked = "";
            }
            if (!host.Show(RoomHost.BuiltIn[0])) return "Nebula could not be read";
            host.Remember(host.Coming ?? host.Current);
            return "Room: Nebula";
        }

        // ---- from the brain ----

        void OnRoom(string json)
        {
            try
            {
                if (json.StartsWith("{\"type\":\"rooms\"", StringComparison.Ordinal))
                {
                    RoomsMessage list = JsonUtility.FromJson<RoomsMessage>(json);
                    rooms.Clear();
                    if (list != null && list.rooms != null) rooms.AddRange(list.rooms);
                    DraftThere = list != null && list.draft != null && list.draft.id == "draft" && list.draft.ok;
                    DraftAgent = list != null && list.draft != null && list.draft.agent != null ? list.draft.agent : "";
                }
                else if (json.StartsWith("{\"type\":\"room_problem\"", StringComparison.Ordinal))
                {
                    ProblemMessage problem = JsonUtility.FromJson<ProblemMessage>(json);
                    if (problem == null) return;
                    string first = problem.errors != null && problem.errors.Length > 0 ? problem.errors[0] : "it could not be read";
                    int more = problem.errors != null ? problem.errors.Length - 1 : 0;
                    if (problem.id == "draft" && Watching)
                        Say("The room being made has a problem, so this one stays: " + first + (more > 0 ? " (and " + more + " more)" : ""), 6f);
                    else if (problem.id == asked && asked != "")
                    {
                        asked = "";
                        Say("That room cannot be shown: " + first, 6f);
                    }
                }
                else if (json.StartsWith("{\"type\":\"room\",", StringComparison.Ordinal))
                {
                    RoomMessage message = JsonUtility.FromJson<RoomMessage>(json);
                    if (message == null) return;
                    bool draft = message.id == "draft";
                    if (draft ? !Watching : message.id != asked || asked == "") return;     // not asked for
                    RoomRecipe recipe = RoomRecipe.Check(message.recipe, out string error);
                    if (recipe == null)
                    {
                        if (!draft) asked = "";
                        Report(message.id, message.revision, false, 0f, 0f, error);
                        Say("That room cannot be shown: " + error, 6f);
                        return;
                    }
                    foreach (string warning in recipe.warnings) Debug.LogWarning("[Nthplace] room '" + message.id + "': " + warning);
                    revisions[recipe] = message.revision;
                    if (draft)
                    {
                        // Only the newest waits; Update shows it when its turn comes.
                        queued = recipe;
                        queuedRevision = message.revision;
                        return;
                    }
                    asked = "";
                    Build(recipe, message.id, message.revision, true);
                }
                // room_status is other viewers' news; a headset has no use for it yet.
            }
            catch (Exception e) { Debug.LogWarning("[Nthplace] room: a message from the brain could not be used: " + e.Message); }
        }

        void Build(RoomRecipe recipe, string id, int revision, bool remember)
        {
            RoomHost host = RoomHost.Instance;
            if (host == null) return;
            if (!host.Show(recipe))
            {
                Report(id, revision, false, 0f, 0f, "the headset could not build it");
                Say("That room could not be built, so this one stays.", 6f);
                return;
            }
            lastSwap = Time.unscaledTime;
            if (remember) host.Remember(recipe);
        }

        void OnShown(RoomRecipe recipe)
        {
            // Count frames from now, to tell the brain how the room runs.
            measuring = "";
            if (!revisions.TryGetValue(recipe, out int revision)) return;      // not from the brain
            revisions.Clear();
            measuring = Watching ? "draft" : recipe.id;
            measuringRevision = revision;
            shownRevision = revision;
            measured = 0f; worst = 0f; frames = 0;
        }

        void Update()
        {
            if (Watching && queued != null && Time.unscaledTime - lastSwap >= SwapEvery)
            {
                RoomRecipe recipe = queued;
                queued = null;
                Build(recipe, "draft", queuedRevision, false);
            }

            if (measuring == "") return;
            float frame = Time.unscaledDeltaTime;
            if (frames > 0 || frame < 0.2f)     // the frame of the swap itself does not count
            {
                frames++;
                measured += frame;
                worst = Mathf.Max(worst, frame);
            }
            if (measured < MeasureFor) return;
            Report(measuring, measuringRevision, true, frames / measured, worst * 1000f, "");
            measuring = "";
        }

        void Report(string id, int revision, bool ok, float fps, float worstMs, string problem, int level = 0)
        {
            if (brain == null || !brain.Connected) return;
            brain.Send(string.Format(CultureInfo.InvariantCulture,
                "{{\"type\":\"room_status\",\"id\":\"{0}\",\"revision\":{1},\"ok\":{2},\"level\":{6},\"fps\":{3:0.0},\"worstMs\":{4:0.0},\"problem\":\"{5}\"}}",
                Escape(id), revision, ok ? "true" : "false", fps, worstMs, Escape(problem), level));
        }

        // The guard stepped a room down because it ran too slowly.
        public void TellGuard(string id, int level, float fps, float worstMs, string problem)
        {
            bool draft = Watching && id != RoomHost.BuiltIn[0];
            Report(draft ? "draft" : id, draft ? shownRevision : 1, level < 3, fps, worstMs, problem, level);
        }

        static string Escape(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var safe = new System.Text.StringBuilder(text.Length + 8);
            foreach (char c in text)
            {
                if (c == '"' || c == '\\') safe.Append('\\').Append(c);
                else if (c < ' ') safe.Append(' ');
                else safe.Append(c);
            }
            return safe.ToString();
        }

        void Say(string text, float seconds)
        {
            Debug.Log("[Nthplace] room: " + text);
            if (field != null) field.Flash(text, seconds);
        }
    }
}
