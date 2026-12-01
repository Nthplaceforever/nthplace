using UnityEngine;

namespace Nthplace
{
    // The caps on a recipe cannot promise a steady frame rate by themselves:
    // heat, the number of agents and long output cost time too. So while a room
    // shows, this watches the frame rate, and steps the room down when it is too
    // low for five seconds (docs/rooms-plan.md 1.12):
    //
    //   level 1   without particles
    //   level 2   also without point lights and moving layers
    //   level 3   back to the built-in Nebula, with a line saying why
    //
    // A level that has nothing to switch off in this room is passed over. It
    // stays at the lower level until a room is chosen again. If Nebula itself is
    // too slow, the room is not the cause: it says so once and stops.
    //
    // The brain is told each step (`room_status`), so whoever made the room hears.
    public class RoomGuard : MonoBehaviour
    {
        const float TooSlow = 69f;          // frames a second, averaged; the headset runs at 72 or more
        const float Window = 5f;            // seconds averaged
        const float Settle = 3f;            // seconds left alone after a room appears or the headset wakes
        const float Gap = 0.25f;            // a frame longer than this is a pause, not a slow room

        public static RoomGuard Instance { get; private set; }

        // 0 for the full room; see above.
        public int Level { get; private set; }

        RoomHost host;
        ModeSwitch mode;
        AgentField field;
        RoomRecipe watched;
        float quiet, seconds, worst;
        int frames;
        bool toldNebula;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (RoomHost.UseOldSky || FindFirstObjectByType<RoomGuard>() != null) return;
            new GameObject("Room Guard").AddComponent<RoomGuard>();
        }

        void Awake() { Instance = this; }

        void Update()
        {
            if (host == null)
            {
                host = RoomHost.Instance;
                mode = FindFirstObjectByType<ModeSwitch>();
                field = FindFirstObjectByType<AgentField>();
                if (host == null) return;
            }
            // A room that has just appeared, or one being replaced, is not judged.
            if (host.Current != watched || host.Coming != null)
            {
                if (host.Current != watched) Level = 0;
                watched = host.Current;
                Restart(Settle);
                return;
            }
            if (watched == null || (mode != null && mode.Desk)) { Restart(Settle); return; }

            float frame = Time.unscaledDeltaTime;
            if (frame > Gap) { Restart(Settle); return; }      // the headset was off, or the app was held up
            if (quiet > 0f) { quiet -= frame; return; }
            frames++;
            seconds += frame;
            worst = Mathf.Max(worst, frame);
            if (seconds < Window) return;

            float rate = frames / seconds, slowest = worst * 1000f;
            Restart(0f);
            if (rate >= TooSlow) return;

            if (watched.id == RoomHost.BuiltIn[0])
            {
                if (toldNebula) return;
                toldNebula = true;
                Debug.LogWarning("[Nthplace] room guard: " + rate.ToString("0.0") + " frames a second in Nebula itself. The room is not the cause.");
                return;
            }

            // Step down to the next level that has something to switch off.
            while (Level < 3)
            {
                Level++;
                if (host.Lower(Level)) break;
            }
            string id = watched.id;
            string problem = rate.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " frames a second";
            if (Level >= 3)
            {
                Debug.LogWarning("[Nthplace] room guard: '" + id + "' ran at " + problem + ". Back to Nebula.");
                if (field != null) field.Flash("That room ran too slowly here (" + problem + "), so this is Nebula again.", 8f);
                if (RoomLink.Instance != null) RoomLink.Instance.TellGuard(id, 3, rate, slowest, "too slow: " + problem + "; the headset went back to Nebula");
                RoomLink.BackToNebula();
            }
            else
            {
                Debug.LogWarning("[Nthplace] room guard: '" + id + "' ran at " + problem + ". Now at level " + Level + ".");
                if (RoomLink.Instance != null) RoomLink.Instance.TellGuard(id, Level, rate, slowest, "too slow: " + problem + "; parts of the room were switched off");
                Restart(Settle);
            }
        }

        void Restart(float settle)
        {
            quiet = Mathf.Max(quiet, settle);
            frames = 0;
            seconds = 0f;
            worst = 0f;
        }
    }
}
