using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace Nthplace
{
    // A frame-rate readout for stress testing, off unless asked for. Once a
    // second it shows, on one small line under the status strip:
    //
    //   72 fps  slowest 18 ms  agents 8
    //
    // and writes the same numbers to the log, so they can be read with
    // `adb logcat -s Unity` while nobody wears the headset. Amber means the
    // average is more than 5 percent away from the display's refresh rate.
    //
    // F10, or "Frame rate: show or hide" in the command list, switches it.
    public class FrameRate : MonoBehaviour
    {
        const float Distance = 0.9f;       // metres from the eyes, as the status strip
        const float StripBelow = 16f;      // where Hud puts the strip, degrees under the centre of view
        const float UnderStrip = 3.5f;     // and this much further down, clear of it
        const float FollowRate = 5f;       // as Hud, so the two move together
        const float FontSize = 0.11f;      // Ui.Label scales it up to about the strip's size
        const float Window = 1f;           // seconds per measurement
        const float AssumedRefresh = 72f;
        const string ShownKey = "nthplace.fps.shown";

        static readonly Color Amber = new Color(1f, 0.71f, 0.28f);

        static FrameRate instance;

        readonly List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();
        AgentField field;
        Transform head, root;
        TextMeshPro label;
        InputAction toggleKey;
        Quaternion aim;
        bool shown, placed, skip, held;
        int frames;
        float elapsed, slowest;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<FrameRate>() == null)
                agentField.gameObject.AddComponent<FrameRate>();
        }

        public static void Toggle()
        {
            if (instance == null) return;
            instance.Show(!instance.shown);
            PlayerPrefs.SetInt(ShownKey, instance.shown ? 1 : 0);
            PlayerPrefs.Save();
            instance.field.Flash(instance.shown ? "Frame rate shown  (F10 hides it again)" : "Frame rate hidden", 2f);
        }

        // Keeps the readout and its log on while something is measuring (the
        // room bench), whatever the user's saved choice, which is not changed.
        public static void Hold(bool hold)
        {
            if (instance == null || instance.held == hold) return;
            instance.held = hold;
            bool want = hold || PlayerPrefs.GetInt(ShownKey, 0) == 1;
            if (want != instance.shown) instance.Show(want);
        }

        void Awake()
        {
            instance = this;
            field = GetComponent<AgentField>();

            root = new GameObject("Frame Rate").transform;
            root.SetParent(transform, false);
            label = Ui.Label(root, Vector3.zero, 0.6f, 0.03f, "", FontSize, Ui.Text, TextAlignmentOptions.Center);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;

            // Told of the key by the input system, so nothing is polled while off.
            toggleKey = new InputAction("Frame rate", InputActionType.Button, "<Keyboard>/f10");
            toggleKey.performed += _ => Toggle();
            toggleKey.Enable();

            Show(PlayerPrefs.GetInt(ShownKey, 0) == 1);
        }

        void Show(bool on)
        {
            shown = on;
            placed = false;
            label.text = "measuring...";
            label.color = Ui.Text;
            root.gameObject.SetActive(false); // until it has been put in view
            Restart();
        }

        // Starts a new window. The frame under way is not counted: part of it
        // belongs to the time before.
        void Restart()
        {
            skip = true;
            frames = 0;
            elapsed = 0f;
            slowest = 0f;
        }

        // The time the headset was off the head is not a slow frame.
        void OnApplicationPause(bool paused)
        {
            if (!paused) Restart();
        }

        void LateUpdate()
        {
            if (!shown) return;
            Measure();
            Follow();
        }

        void Measure()
        {
            if (skip) { skip = false; return; }
            float frame = Time.unscaledDeltaTime;
            frames++;
            elapsed += frame;
            if (frame > slowest) slowest = frame;
            if (elapsed < Window) return;

            Report(frames / elapsed, slowest * 1000f);
            frames = 0;
            elapsed = 0f;
            slowest = 0f;
        }

        // Once per window: the only place that builds text.
        void Report(float average, float worst)
        {
            float refresh = RefreshRate();
            int agents = AgentCount();
            CultureInfo plain = CultureInfo.InvariantCulture;
            label.text = string.Format(plain, "{0:0} fps  slowest {1:0} ms  agents {2}", average, worst, agents);
            label.color = Mathf.Abs(average - refresh) <= refresh * 0.05f ? Ui.Text : Amber;
            Debug.Log(string.Format(plain, "[Nthplace] fps avg={0:0.0} worst_ms={1:0.0} agents={2} refresh={3:0}", average, worst, agents, refresh));
        }

        int AgentCount()
        {
            int count = 0;
            for (int i = 0; i < field.Views.Count; i++)
            {
                AgentView view = field.Views[i];
                if (view != null && view.gameObject.activeInHierarchy) count++;
            }
            return count;
        }

        // Asked every window, because a headset can change its rate while running.
        float RefreshRate()
        {
            SubsystemManager.GetSubsystems(displays);
            foreach (XRDisplaySubsystem display in displays)
                if (display.running && display.TryGetDisplayRefreshRate(out float rate) && rate > 0f) return rate;
            double screen = Screen.currentResolution.refreshRateRatio.value;
            return screen > 0.0 ? (float)screen : AssumedRefresh;
        }

        // Low in view, just under where the status strip sits, whether or not
        // the strip is showing.
        void Follow()
        {
            if (head == null)
            {
                if (Camera.main == null) return;
                head = Camera.main.transform;
            }
            Vector3 euler = head.eulerAngles;
            // Limited the same way as the strip, then moved down, so looking far
            // up or down never brings the two together.
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, euler.x) + StripBelow, -75f, 75f) + UnderStrip;
            Quaternion target = Quaternion.Euler(pitch, euler.y, 0f);
            aim = placed ? Quaternion.Slerp(aim, target, 1f - Mathf.Exp(-FollowRate * Time.unscaledDeltaTime)) : target;
            placed = true;
            // Text faces -Z, so +Z points from the user to the text.
            root.SetPositionAndRotation(head.position + aim * Vector3.forward * Distance, aim);
            if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        }

        void OnDestroy()
        {
            if (toggleKey != null) toggleKey.Dispose();
            if (instance == this) instance = null;
        }
    }
}
