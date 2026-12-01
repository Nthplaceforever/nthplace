using UnityEngine;

namespace Nthplace
{
    // The guide's presence in the room. The guide is the agent the brain starts
    // by itself (named "guide"). Here it is only a floating 5D shape with no
    // terminal: look at it and pinch (or press Enter) and its options open,
    // with the tutorial first. Choosing "work on a project" shows its terminal
    // so the user can talk to it; deselecting it makes it a bare shape again.
    //
    // Ctrl+W on the guide shows its terminal for good, like any other agent.
    public class GuideOrb : MonoBehaviour
    {
        public const string GuideName = "guide";
        const string SetUpKey = "nthplace.guide.orb";       // the terminal was hidden once, on first sight
        const string HiddenKey = "nthplace.hidden." + GuideName; // TerminalSwitch's own switch for this agent
        public const string TutorialSeenKey = "nthplace.tutorial.seen";

        // True while the user is talking to the guide in its terminal.
        public static bool Talking;

        AgentField field;
        bool wasSelected;
        bool greeted;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<GuideOrb>() == null)
                agentField.gameObject.AddComponent<GuideOrb>();
        }

        void Awake()
        {
            field = GetComponent<AgentField>();
        }

        AgentView Guide()
        {
            foreach (AgentView view in field.Views)
                if (view != null && view.AgentName == GuideName) return view;
            return null;
        }

        void LateUpdate()
        {
            AgentView guide = Guide();
            if (guide == null)
            {
                TerminalSwitch.KeepHidden = null;
                wasSelected = false;
                return;
            }

            // The first time the guide is seen on this headset, hide its terminal.
            if (PlayerPrefs.GetInt(SetUpKey, 0) == 0)
            {
                PlayerPrefs.SetInt(SetUpKey, 1);
                PlayerPrefs.SetInt(HiddenKey, 1);
                PlayerPrefs.Save();
            }
            bool orb = PlayerPrefs.GetInt(HiddenKey, 0) == 1;
            TerminalSwitch.KeepHidden = orb && !Talking ? GuideName : null;

            if (!greeted)
            {
                greeted = true;
                // Home opens by itself in an empty room and says the rest.
            }

            // A bare guide floats small beside the dock's Home button. While the
            // user talks to it, it comes forward with its terminal. Moved by hand,
            // it stays where it was put.
            if (guide != Hands.Held)
            {
                bool bare = orb && !Talking;
                float scale = bare ? 0.4f : 0.9f;
                Vector3 target = bare ? new Vector3(-0.7f, 0.585f, 1.0f) : Quaternion.Euler(0f, -26f, 0f) * Vector3.forward * 0.95f + Vector3.up * 1.0f;
                // Put the shape itself, not the hidden terminal's centre, at the target.
                if (bare) target -= Vector3.up * guide.ShapePosition.y * scale;
                guide.transform.localPosition = target;
                guide.transform.localRotation = Quaternion.LookRotation(new Vector3(target.x, 0f, target.z));
                guide.transform.localScale = Vector3.one * scale;
            }

            bool selected = guide.Selected;
            if (selected && !wasSelected && orb && !Talking && !InputFocus.Taken && Home.Instance != null)
                Home.Instance.Open();
            if (!selected && wasSelected) Talking = false;
            wasSelected = selected;
        }
    }
}
