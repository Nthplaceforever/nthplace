using UnityEngine;

namespace Nthplace
{
    // How a room arrives (the recipe's `arrive`): for a few seconds after it
    // takes over, its ground, shapes and particles come in rather than snapping
    // on. The sky is there from the start.
    //
    //   fade  everything brightens from black
    //   grow  it spreads outward from the user, with a bright edge
    //   rise  it builds from the floor up, with a bright edge
    //
    // It is one shader global, `_RoomArrive`, read by both room shaders:
    //   x  how much is still dimmed away (0 = none)
    //   y  the radius shown so far, in metres from the centre (0 = all of it)
    //   z  the height shown so far, in metres above the lowest point (0 = all)
    // All zeros is "nothing is arriving", which is also what a shader global
    // holds before anyone sets it, so tools that never run this still draw rooms
    // whole. `_RoomCentre` is where the user sits.
    //
    // It plays when the room on show changes, and when a draft's `arrive`
    // itself changes, but not on every save of a draft: a room being written
    // must not restart with each line.
    public class RoomArrive : MonoBehaviour
    {
        static readonly int ArriveId = Shader.PropertyToID("_RoomArrive");
        static readonly int CentreId = Shader.PropertyToID("_RoomCentre");

        const float Far = 62f;      // past the furthest thing a room may hold
        const float Low = 4f;       // how far below the floor rise starts (mirrored copies hang there)
        const float High = 64f;

        static RoomArrive instance;
        string type = "none";
        float seconds, started;
        bool playing;

        // Whether going from one room to another should play the arrival.
        public static bool Wanted(RoomRecipe before, RoomRecipe now)
        {
            if (now == null || now.arrive == null || now.arrive.type == "none") return false;
            if (before == null || before.id != now.id) return true;
            return before.arrive == null || before.arrive.type != now.arrive.type || !Mathf.Approximately(before.arrive.seconds, now.arrive.seconds);
        }

        public static void Play(RoomRecipe recipe, Vector3 centre)
        {
            if (instance == null)
            {
                var holder = new GameObject("Room Arrive");
                DontDestroyOnLoad(holder);
                instance = holder.AddComponent<RoomArrive>();
            }
            Shader.SetGlobalVector(CentreId, centre);
            instance.type = recipe.arrive.type;
            instance.seconds = recipe.arrive.seconds;
            instance.started = Time.time;
            instance.playing = true;
            instance.Set(0f);
        }

        // Everything shown at once (a room with no arrival took over mid-way).
        public static void Whole()
        {
            if (instance != null) instance.playing = false;
            Shader.SetGlobalVector(ArriveId, Vector4.zero);
        }

        void Update()
        {
            if (!playing) return;
            float t = Mathf.Clamp01((Time.time - started) / Mathf.Max(0.1f, seconds));
            if (t >= 1f) { Whole(); return; }
            Set(t);
        }

        void Set(float t)
        {
            Vector4 value = Vector4.zero;
            float eased = t * t * (3f - 2f * t);
            if (type == "fade") value.x = 1f - eased;
            // Faster as it goes: the far parts are large and dim, the near ones are what is watched.
            else if (type == "grow") value.y = Mathf.Max(0.01f, Far * t * t);
            else if (type == "rise") value.z = Mathf.Max(0.01f, (Low + High) * t * t);
            Shader.SetGlobalVector(ArriveId, value);
        }

        void OnDestroy() { Shader.SetGlobalVector(ArriveId, Vector4.zero); }
    }
}
