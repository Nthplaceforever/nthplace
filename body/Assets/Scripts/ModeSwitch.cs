using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;

namespace Nthplace
{
    // Switches between the two ways of seeing the agents:
    //
    //   Void   a dark empty space
    //   Desk   passthrough: the real room, with the agents floating in it
    //
    // Ctrl+D toggles. The choice is remembered between runs.
    //
    // Passthrough is drawn by the headset behind our picture, wherever our
    // picture is transparent. So Desk mode turns the passthrough camera on and
    // makes the camera's background colour fully transparent.
    public class ModeSwitch : MonoBehaviour
    {
        public Camera viewCamera;
        public ARCameraManager passthrough;
        public AgentField field;
        public GameObject[] voidOnly;      // things that only make sense in the Void (the floor)
        public Color voidColor = new Color(0.012f, 0.014f, 0.022f, 1f);

        const string PrefKey = "nthplace.deskMode";

        public bool Desk { get; private set; }

        void Start()
        {
            // On the headset itself, start in the real room; over Link, in the Void.
            int fallback = Application.platform == RuntimePlatform.Android ? 1 : 0;
            Apply(PlayerPrefs.GetInt(PrefKey, fallback) == 1, false);
        }

        void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.ctrlKey.isPressed && keyboard.dKey.wasPressedThisFrame) Apply(!Desk, true);
        }

        void Apply(bool desk, bool announce)
        {
            Desk = desk;
            PlayerPrefs.SetInt(PrefKey, desk ? 1 : 0);

            if (passthrough != null) passthrough.enabled = desk;
            viewCamera.backgroundColor = desk ? new Color(0f, 0f, 0f, 0f) : voidColor;
            foreach (GameObject go in voidOnly)
                if (go != null) go.SetActive(!desk);

            if (!announce) return;
            if (field != null) field.Flash(desk ? "Desk mode" : "Void mode", 2f);
            StopAllCoroutines();
            if (desk) StartCoroutine(CheckPassthrough());
        }

        // If the headset never starts sending passthrough, say why instead of
        // leaving the user in an unexplained black room.
        IEnumerator CheckPassthrough()
        {
            yield return new WaitForSecondsRealtime(2.5f);
            if (!Desk || passthrough == null) yield break;
            if (passthrough.subsystem == null || !passthrough.subsystem.running)
            {
                if (field != null) field.Flash("Passthrough did not start. In the Link PC app, turn on Developer runtime features and Passthrough over Link. Ctrl+D returns to the Void.", 10f);
                Debug.LogWarning("[Nthplace] Passthrough subsystem is not running.");
            }
        }
    }
}
