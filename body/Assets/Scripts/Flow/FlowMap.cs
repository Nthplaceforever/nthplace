using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nthplace
{
    // Delta-flow: a map of how data moves through a system, room-sized: it
    // wraps round the user, who stands inside it. Each point shows who is
    // responsible for it; the story is walked through a step at a time on a
    // desk low in front, and pinching a point's label says what that point is
    // and which files or source it comes from.
    //
    // Maps have levels: a point marked + opens a closer map of itself.
    // Pinching it once reads about it, pinching it again steps inside; Step
    // out goes back up.
    //
    // It opens from the dock's Delta-flow button and from "Delta-flow" in the
    // command list. Right and left arrows step, the down arrow or Esc steps
    // out, and Esc closes from the top.
    //
    // The maps it shows are the ones the app carries (Resources/Flows/*.json),
    // each built from published reports. A map is data, never code
    // (docs/delta-flow.md); FlowScene draws it.
    public class FlowMap : MonoBehaviour
    {
        public static FlowMap Instance { get; private set; }

        const float Distance = FlowScene.Radius, Raise = 0.05f;

        AgentField field;
        Transform head, root;
        // `maps` are the tops, the ones "Another map" goes through; `all` also
        // holds the closer maps that points open; `path` is the way back up.
        readonly List<FlowFile> maps = new List<FlowFile>();
        readonly Dictionary<string, FlowFile> all = new Dictionary<string, FlowFile>();
        readonly List<FlowFile> path = new List<FlowFile>();
        FlowScene scene;
        int map;
        bool open, loaded;
        float checkAt;
        int openedFrame;

        public bool IsOpen => open;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField == null || agentField.GetComponent<FlowMap>() != null) return;
            agentField.gameObject.AddComponent<FlowMap>();
        }

        void Awake()
        {
            Instance = this;
            field = GetComponent<AgentField>();
            Ui.Ready(field);
            root = new GameObject("Delta-flow").transform;
            root.gameObject.SetActive(false);
        }

        void OnDisable()
        {
            InputFocus.Release(this);
        }

        // The maps the app carries, in name order. One that cannot be read is
        // left out and named in the log.
        void Load()
        {
            if (loaded) return;
            loaded = true;
            var files = new List<TextAsset>(Resources.LoadAll<TextAsset>("Flows"));
            files.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            foreach (TextAsset file in files)
            {
                FlowFile read = FlowFile.Read(file.text, out string error);
                if (read != null && !all.ContainsKey(read.id)) all[read.id] = read;
                else Debug.LogWarning("[Nthplace] flow map " + file.name + " refused: " + (error ?? "its id is used twice"));
            }
            // A map that some point opens is a closer level, not a top.
            var opened = new HashSet<string>();
            foreach (FlowFile one in all.Values)
                foreach (FlowNode node in one.nodes)
                    if (!string.IsNullOrEmpty(node.inside) && all.ContainsKey(node.inside)) opened.Add(node.inside);
            foreach (TextAsset file in files)
                if (all.TryGetValue(file.name, out FlowFile top) && !opened.Contains(top.id) && !maps.Contains(top)) maps.Add(top);
            // Maps that only open each other would leave nothing to start from.
            if (maps.Count == 0) maps.AddRange(all.Values);
        }

        public void Toggle()
        {
            if (open) Close(); else Open();
        }

        public void Open()
        {
            if (open) return;
            Load();
            if (maps.Count == 0) { field.Flash("No flow maps in this build.", 3f); return; }
            if (Menus.Instance != null) Menus.Instance.Dismiss();
            if (Home.Instance != null && Home.Instance.IsOpen) Home.Instance.Close();
            if (RoomsPanel.Instance != null && RoomsPanel.Instance.IsOpen) RoomsPanel.Instance.Close();
            open = true;
            path.Clear();
            openedFrame = Time.frameCount;
            Place();
            Build();
            root.gameObject.SetActive(true);
            InputFocus.Take(this);
            Ui.Sound(Sounds.Select, 0.35f);
        }

        public void Close()
        {
            if (!open) return;
            open = false;
            InputFocus.Release(this);
            root.gameObject.SetActive(false);
            if (scene != null) { scene.Destroy(); scene = null; }
            Ui.Sound(Sounds.Deselect, 0.35f);
        }

        // In front of the user, upright, wherever they are facing.
        void Place()
        {
            if (head == null && Camera.main != null) head = Camera.main.transform;
            if (head == null) return;
            Vector3 forward = head.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            Vector3 position = head.position + forward.normalized * Distance + Vector3.up * Raise;
            root.SetPositionAndRotation(position, Quaternion.LookRotation(forward.normalized, Vector3.up));
        }

        void Build()
        {
            if (scene != null) scene.Destroy();
            var buttons = new List<KeyValuePair<string, Action>>
            {
                new KeyValuePair<string, Action>("Back", () => Step(-1)),
                new KeyValuePair<string, Action>("Next", () => Step(1)),
                new KeyValuePair<string, Action>("Whole map", () => Show(-1)),
            };
            if (path.Count > 0) buttons.Add(new KeyValuePair<string, Action>("Step out", StepOut));
            else if (maps.Count > 1) buttons.Add(new KeyValuePair<string, Action>("Another map", NextMap));
            buttons.Add(new KeyValuePair<string, Action>("Close", Close));
            scene = new FlowScene(Current, root, Pick, buttons, all.ContainsKey);
        }

        // The map being shown: the deepest level stepped into, or the top.
        FlowFile Current => path.Count > 0 ? path[path.Count - 1] : maps[map];

        void StepInside(int node)
        {
            if (scene == null || !scene.Opens(node)) return;
            if (path.Count >= 8) return;        // the checker refuses loops; this is the headset's own stop
            path.Add(all[scene.File.nodes[node].inside]);
            Build();
            Ui.Sound(Sounds.Select, 0.35f);
        }

        void StepOut()
        {
            if (path.Count == 0) return;
            path.RemoveAt(path.Count - 1);
            Build();
            Ui.Sound(Sounds.Deselect, 0.35f);
        }

        void Show(int step)
        {
            if (scene == null) return;
            scene.Show(step, -1);
        }

        // Next from the last step goes back to the whole map; Back from the whole map stays.
        void Step(int by)
        {
            if (scene == null) return;
            int steps = scene.File.steps.Length;
            if (steps == 0) return;
            int to = scene.Step + by;
            if (to >= steps) to = -1;
            if (to < -1) to = -1;
            scene.Show(to, -1);
            Ui.Sound(Sounds.Key, 0.25f);
        }

        // Pinching the picked point again steps inside it when it opens a
        // closer map, and lets go of it when it does not.
        void Pick(int node)
        {
            if (scene == null) return;
            if (scene.Picked == node && scene.Opens(node)) { StepInside(node); return; }
            scene.Show(scene.Step, scene.Picked == node ? -1 : node);
        }

        void NextMap()
        {
            map = (map + 1) % maps.Count;
            path.Clear();
            Build();
        }

        void Update()
        {
            if (!open || scene == null) return;
            scene.Tick(Time.unscaledDeltaTime, Time.unscaledTime);

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && Time.frameCount > openedFrame)
            {
                if (keyboard.escapeKey.wasPressedThisFrame)
                {
                    if (path.Count > 0) StepOut(); else Close();
                    return;
                }
                if (keyboard.rightArrowKey.wasPressedThisFrame) Step(1);
                else if (keyboard.leftArrowKey.wasPressedThisFrame) Step(-1);
                else if (keyboard.upArrowKey.wasPressedThisFrame && maps.Count > 1) NextMap();
                else if (keyboard.downArrowKey.wasPressedThisFrame) StepOut();
            }

            if (Time.unscaledTime < checkAt) return;
            checkAt = Time.unscaledTime + 0.25f;
            // Another screen opened over this one: give way.
            if ((Home.Instance != null && Home.Instance.IsOpen) || (Menus.Instance != null && Menus.Instance.IsOpen)
                || (RoomsPanel.Instance != null && RoomsPanel.Instance.IsOpen) || (ReviewQueue.Instance != null && ReviewQueue.Instance.IsOpen))
                Close();
        }
    }
}
