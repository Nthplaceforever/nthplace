using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nthplace
{
    // Stretching a terminal: wide for long lines, tall for a long column of
    // output. Acts on the selected agent, or the one being looked at.
    //
    //   Ctrl+Right / Ctrl+Left    wider / narrower
    //   Ctrl+Up / Ctrl+Down       taller / shorter
    //   Ctrl+L                    flip between wide and tall (swaps width and height)
    //   Ctrl+0                    back to the usual shape (and the automatic size)
    //
    // The text keeps its size, so a taller terminal shows more lines. The shape
    // is remembered per agent name, like its size and place.
    public class TerminalShape : MonoBehaviour
    {
        const float Step = 1.12f;
        const string ShapeKey = "nthplace.shape.";

        static readonly Vector2 Usual = new Vector2(AgentView.DefaultWidth, AgentView.DefaultHeight);

        AgentField field;
        // The shape each agent should have, by name. Filled from what was saved
        // the first time an agent is seen.
        readonly Dictionary<string, Vector2> wanted = new Dictionary<string, Vector2>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<TerminalShape>() == null)
                agentField.gameObject.AddComponent<TerminalShape>();
        }

        void Awake()
        {
            field = GetComponent<AgentField>();
        }

        void Update()
        {
            // Terminals are rebuilt at the usual shape whenever the brain sends
            // a snapshot; put each one back the way the user left it.
            bool changed = false;
            AgentView target = null;
            foreach (AgentView view in field.Views)
            {
                if (view == null) continue;
                if (!wanted.TryGetValue(view.AgentName, out Vector2 size)) wanted[view.AgentName] = size = Load(view.AgentName);
                if (view.Size != size) { view.SetSize(size); changed = true; }
                if (view.Selected || (target == null && view.Hovered)) target = view;
            }
            if (changed) field.PlaceOverlay();

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.ctrlKey.isPressed || target == null) return;

            Vector2 now = target.Size;
            Vector2 next = now;
            if (keyboard.rightArrowKey.wasPressedThisFrame) next.x *= Step;
            if (keyboard.leftArrowKey.wasPressedThisFrame) next.x /= Step;
            if (keyboard.upArrowKey.wasPressedThisFrame) next.y *= Step;
            if (keyboard.downArrowKey.wasPressedThisFrame) next.y /= Step;
            if (keyboard.lKey.wasPressedThisFrame) next = new Vector2(now.y, now.x);
            bool reset = keyboard.digit0Key.wasPressedThisFrame || keyboard.numpad0Key.wasPressedThisFrame;
            if (reset) next = Usual;

            next.x = Mathf.Clamp(next.x, AgentView.MinWidth, AgentView.MaxWidth);
            next.y = Mathf.Clamp(next.y, AgentView.MinHeight, AgentView.MaxHeight);
            if (next == now) return;

            // A step that lands next to the usual shape snaps onto it.
            if ((next - Usual).magnitude < 0.02f) next = Usual;
            wanted[target.AgentName] = next;
            Save(target.AgentName, next);
            target.SetSize(next);
            field.PlaceOverlay();
            // Ctrl+0 also resets the size, and AgentField says so itself.
            if (!reset)
                field.Flash(target.AgentName + ": " + Mathf.RoundToInt(next.x * 100f) + " x " + Mathf.RoundToInt(next.y * 100f)
                    + (next == Usual ? "  (the usual shape)" : "  (Ctrl+L flips, Ctrl+0 resets)"), 2f);
        }

        static Vector2 Load(string agent)
        {
            string[] parts = PlayerPrefs.GetString(ShapeKey + agent, "").Split(' ');
            if (parts.Length != 2
                || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float width)
                || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float height)) return Usual;
            return new Vector2(Mathf.Clamp(width, AgentView.MinWidth, AgentView.MaxWidth), Mathf.Clamp(height, AgentView.MinHeight, AgentView.MaxHeight));
        }

        static void Save(string agent, Vector2 size)
        {
            if (size == Usual) PlayerPrefs.DeleteKey(ShapeKey + agent);
            else PlayerPrefs.SetString(ShapeKey + agent, size.x.ToString("R", CultureInfo.InvariantCulture) + " " + size.y.ToString("R", CultureInfo.InvariantCulture));
            PlayerPrefs.Save();
        }
    }
}
