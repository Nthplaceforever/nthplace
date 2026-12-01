using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Nthplace
{
    // Owns the room that is showing. A room is built from a recipe
    // (`RoomRecipe`). The app carries three, in Resources/Rooms (nebula, stars,
    // silver-lattice), so there are rooms with no PC. (Ember Ring and Dusk Grove
    // were parked by the user on 2026-11-30 as too rough; their recipes are in
    // docs/room-examples and the checks still build them.) Others come from the brain
    // (`RoomLink`). The room chosen last is remembered with its recipe and shown
    // at the next start, PC or not.
    //
    // A new room is built out of sight and takes the old one's place when it is
    // ready, so changing never shows a half-made sky. A recipe that cannot be
    // read or built is refused whole and the room that was showing stays.
    public class RoomHost : MonoBehaviour
    {
        const string PrefKey = "nthplace.room";
        const string OldSkyPref = "nthplace.sky";         // what VoidSky remembered: 0 Stars, 1 Nebula
        const string UseOldSkyPref = "nthplace.sky.old";  // 1: draw the sky with VoidSky, as before rooms
        const string SavedFile = "room.json";           // the recipe of a remembered room that is not built in

        public static readonly string[] BuiltIn = { "nebula", "stars", "silver-lattice", "deep-field" };

        // True while the sky from before rooms is asked for (a way back, until the
        // new one has been seen to match).
        public static bool UseOldSky => PlayerPrefs.GetInt(UseOldSkyPref, 0) == 1;

        public static RoomHost Instance { get; private set; }

        // The room on show, and the one being built to replace it (or null).
        public RoomRecipe Current { get; private set; }
        public RoomRecipe Coming => nextRecipe;

        // A room has taken its place.
        public event Action<RoomRecipe> Shown;

        ModeSwitch mode;
        RoomSky sky, next;              // a room's sky,
        RoomBody body, nextBody;        // its ground and shapes,
        RoomParticles air, nextAir;     // its particles,
        RoomSound sound, nextSound;     // and its sound (each null when the room has none)
        RoomRecipe nextRecipe;
        readonly Dictionary<string, RoomRecipe> known = new Dictionary<string, RoomRecipe>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            // A scene built when there was still a floor disc has it; the sky goes
            // all the way round without one.
            GameObject floor = GameObject.Find("/Floor");
            if (floor != null) Destroy(floor);

            var modeSwitch = FindFirstObjectByType<ModeSwitch>();
            if (modeSwitch == null || UseOldSky || FindFirstObjectByType<RoomHost>() != null) return;
            new GameObject("Room Host").AddComponent<RoomHost>().mode = modeSwitch;
        }

        void Awake() { Instance = this; }

        void Start()
        {
            string id = PlayerPrefs.GetString(PrefKey, "");
            if (id == "") id = PlayerPrefs.GetInt(OldSkyPref, 1) == 0 ? "stars" : "nebula";
            if (IsBuiltIn(id) ? Show(id) : Show(Saved(id))) return;
            // A saved room that fails at the start gives way to the built-in Nebula.
            if (!Show(BuiltIn[0]))
                Debug.LogError("[Nthplace] room: no built-in room could be read; the sky stays empty.");
        }

        public static bool IsBuiltIn(string id) => Array.IndexOf(BuiltIn, id) >= 0;

        static string SavedPath => Path.Combine(Application.persistentDataPath, SavedFile);

        // The remembered room's recipe, if it is the one asked for and still reads.
        static RoomRecipe Saved(string id)
        {
            try
            {
                if (!File.Exists(SavedPath)) return null;
                RoomRecipe recipe = Read(File.ReadAllText(SavedPath), "saved " + id);
                return recipe != null && recipe.id == id ? recipe : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Nthplace] room: the saved room could not be read: " + e.Message);
                return null;
            }
        }

        // Makes this the room to start with next time.
        public void Remember(RoomRecipe recipe)
        {
            if (recipe == null) return;
            try
            {
                if (!IsBuiltIn(recipe.id)) File.WriteAllText(SavedPath, JsonUtility.ToJson(recipe));
                PlayerPrefs.SetString(PrefKey, recipe.id);
                PlayerPrefs.Save();
            }
            catch (Exception e) { Debug.LogWarning("[Nthplace] room: could not remember the room: " + e.Message); }
        }

        // A built-in room by its id. False if it is missing or cannot be read.
        public bool Show(string id)
        {
            RoomRecipe recipe = BuiltInRecipe(id);
            return recipe != null && Show(recipe);
        }

        // The recipe of a room the app carries, or null if it is missing or cannot be read.
        public RoomRecipe BuiltInRecipe(string id)
        {
            if (known.TryGetValue(id, out RoomRecipe recipe)) return recipe;
            var file = Resources.Load<TextAsset>("Rooms/" + id);
            if (file == null) { Debug.LogError("[Nthplace] room: there is no built-in room '" + id + "'."); return null; }
            recipe = Read(file.text, id);
            known[id] = recipe;     // a failure is remembered too, so it is not read again every time
            return recipe;
        }

        // The recipe in the text, or null with the reason in the log.
        public static RoomRecipe Read(string json, string label)
        {
            RoomRecipe recipe = RoomRecipe.Read(json, out string error);
            if (recipe == null) { Debug.LogError("[Nthplace] room '" + label + "' refused: " + error); return null; }
            foreach (string warning in recipe.warnings) Debug.LogWarning("[Nthplace] room '" + label + "': " + warning);
            return recipe;
        }

        // Builds the room out of sight; it takes over when it is ready. False,
        // with the room on show untouched, if it cannot be built.
        public bool Show(RoomRecipe recipe)
        {
            if (recipe == null) return false;
            float started = Time.realtimeSinceStartup;
            RoomSky made = null;
            RoomBody madeBody = null;
            RoomParticles madeAir = null;
            RoomSound madeSound = null;
            try
            {
                made = RoomSky.Build(recipe, mode, sky != null);
                if (made == null) return false;
                madeBody = RoomBody.Build(recipe, mode, true);
                madeAir = RoomParticles.Build(recipe, mode, true);
                madeSound = RoomSound.Build(recipe, mode, true);
            }
            catch (Exception e)
            {
                if (made != null) Destroy(made.gameObject);
                if (madeBody != null) Destroy(madeBody.gameObject);
                if (madeAir != null) Destroy(madeAir.gameObject);
                Debug.LogError("[Nthplace] room '" + recipe.id + "' could not be built: " + e);
                return false;
            }
            // One that never got to show.
            if (next != null) Destroy(next.gameObject);
            if (nextBody != null) Destroy(nextBody.gameObject);
            if (nextAir != null) Destroy(nextAir.gameObject);
            if (nextSound != null) Destroy(nextSound.gameObject);
            next = made;
            nextBody = madeBody;
            nextAir = madeAir;
            nextSound = madeSound;
            nextRecipe = recipe;
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[Nthplace] room '{0}' building, first part took {1:0.0} ms", recipe.id, (Time.realtimeSinceStartup - started) * 1000f));
            if (sky == null) Swap();    // nothing to keep showing: the stars at once, the rest when it is made
            return true;
        }

        void Update()
        {
            if (next != null && next.Ready && (nextBody == null || nextBody.Ready)) Swap();
            // At the very start the sky shows before the shapes are made.
            if (next == null && body != null && body.Hidden && body.Ready) body.Hidden = false;
        }

        // Switches part of the room off because it runs too slowly (`RoomGuard`).
        // False if this room has nothing of that kind. Level 1 is particles,
        // level 2 point lights and moving layers. A room chosen again starts whole.
        public bool Lower(int level)
        {
            if (level == 1 && air != null && air.On)
            {
                air.On = false;
                return true;
            }
            if (level == 2 && body != null && (body.HasMotion || body.HasLights) && (body.MotionOn || body.LightsOn))
            {
                body.MotionOn = false;
                body.LightsOn = false;
                return true;
            }
            return false;
        }

        void Swap()
        {
            if (sky != null && sky != next) Destroy(sky.gameObject);
            if (body != null && body != nextBody) Destroy(body.gameObject);
            if (air != null && air != nextAir) Destroy(air.gameObject);
            if (sound != null && sound != nextSound) Destroy(sound.gameObject);
            sky = next;
            body = nextBody;
            air = nextAir;
            sound = nextSound;
            next = null;
            nextBody = null;
            nextAir = null;
            nextSound = null;
            if (air != null) air.Hidden = false;
            if (sound != null) sound.Hidden = false;
            // The room comes in its own way, when it is a new room and not the next save of the same one.
            if (RoomArrive.Wanted(Current, nextRecipe)) RoomArrive.Play(nextRecipe, body != null ? body.transform.position : sky.transform.position);
            else if (nextRecipe.arrive.type == "none") RoomArrive.Whole();
            Current = nextRecipe;
            nextRecipe = null;
            sky.Hidden = false;
            if (body != null)
            {
                if (body.Ready) body.Hidden = false;
                Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "[Nthplace] room '{0}' shapes: {1} triangles in {2} draw calls, {3} copies left out of the clear space, built in {4:0.0} ms",
                    Current.id, body.Triangles, body.DrawCalls, body.LeftOut, body.BuildMs));
            }
            // The colour behind everything; ModeSwitch uses it whenever the Void shows.
            mode.voidColor = Current.Background;
            if (!mode.Desk && mode.viewCamera != null) mode.viewCamera.backgroundColor = mode.voidColor;
            Debug.Log("[Nthplace] room '" + Current.id + "' showing");
            Shown?.Invoke(Current);
        }
    }
}
