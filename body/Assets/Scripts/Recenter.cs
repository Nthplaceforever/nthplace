using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nthplace
{
    // Puts the scene's content in front of wherever the user is actually
    // looking, once head tracking starts. The headset's idea of "forward" comes
    // from its room setup, not from the desk, so content placed at fixed world
    // positions can end up behind the user.
    //
    // Press Ctrl+R on the keyboard to recenter again.
    public class Recenter : MonoBehaviour
    {
        public Transform content;
        public float seatedEyeHeight = 1.2f; // the content is laid out for this eye height

        Transform head;

        public static Recenter Instance { get; private set; }

        void Awake()
        {
            Instance = this;
        }

        // Puts everything back in front of the user, from a button or a gesture.
        public void Now()
        {
            if (head == null && Camera.main != null) head = Camera.main.transform;
            if (head != null && content != null) Apply();
        }

        IEnumerator Start()
        {
            head = Camera.main != null ? Camera.main.transform : null;
            if (head == null || content == null)
            {
                Debug.LogWarning($"[Nthplace] Recenter: camera found={head != null}, content set={content != null}");
                yield break;
            }

            // Wait (up to 5 s) for the headset to report a real position.
            float waited = 0f;
            while (waited < 5f && head.localPosition == Vector3.zero)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            yield return new WaitForSecondsRealtime(0.5f);
            Apply();
        }

        void Update()
        {
            // Ctrl+R, not plain R: prompts are typed on the same keyboard, and a
            // bare R would move the content every time a prompt contained an "r".
            var keyboard = Keyboard.current;
            if (head != null && content != null && keyboard != null
                && keyboard.ctrlKey.isPressed && keyboard.rKey.wasPressedThisFrame) Apply();
        }

        void Apply()
        {
            Vector3 forward = head.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            var position = new Vector3(head.position.x, head.position.y - seatedEyeHeight, head.position.z);
            content.SetPositionAndRotation(position, Quaternion.LookRotation(forward.normalized));
            Debug.Log($"[Nthplace] Recentered content to {position} facing yaw {content.eulerAngles.y:F0}");
        }
    }
}
