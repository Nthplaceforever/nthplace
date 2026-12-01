using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;

namespace Nthplace
{
    // A few buttons that appear above an open palm turned toward the face.
    // Touch one with the index finger of the other hand. It needs no keyboard,
    // so it is the way in when your hands are off the keys.
    //
    // The buttons do what their shortcut does, by pressing it for the user
    // through Menus, so nothing else needs to know the palm menu exists.
    public class PalmMenu : MonoBehaviour
    {
        const float FacingDot = 0.55f;     // how squarely the palm must face the eyes
        const float Rise = 0.07f;          // how far above the palm the buttons float
        const float Spacing = 0.045f;
        const float ButtonSize = 0.03f;
        const float TouchDistance = 0.022f;
        const float Cooldown = 0.7f;

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly Color Idle = new Color(0.35f, 0.38f, 0.45f);
        static readonly Color Near = new Color(0.75f, 0.86f, 1f);

        class Button
        {
            public string label;
            public Key key;
            public bool palette;
            public Transform root;
            public Material material;
        }

        readonly Button[] buttons =
        {
            new Button { label = "Menu", palette = true },
            new Button { label = "Quiet", key = Key.Q },
            new Button { label = "Room", key = Key.D },
            new Button { label = "Center", key = Key.R },
        };

        AgentField field;
        Transform head, origin, root;
        XRHandSubsystem subsystem;
        static readonly List<XRHandSubsystem> subsystems = new List<XRHandSubsystem>();
        float shownFor, lastTouch;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<PalmMenu>() == null)
                agentField.gameObject.AddComponent<PalmMenu>();
        }

        void Awake()
        {
            field = GetComponent<AgentField>();
            root = new GameObject("Palm Menu").transform;
            foreach (Button button in buttons)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.name = "Palm " + button.label;
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(root, false);
                go.transform.localScale = Vector3.one * ButtonSize;
                button.material = new Material(field.lineMaterial);
                var quadRenderer = go.GetComponent<Renderer>();
                quadRenderer.sharedMaterial = button.material;
                quadRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                button.root = go.transform;

                var labelObject = new GameObject("Label");
                labelObject.transform.SetParent(go.transform, false);
                // The quad is scaled, so undo that for the text.
                labelObject.transform.localScale = Vector3.one / ButtonSize;
                labelObject.transform.localPosition = new Vector3(0f, -0.85f, -0.01f);
                var text = labelObject.AddComponent<TextMeshPro>();
                text.rectTransform.sizeDelta = new Vector2(Spacing, 0.014f);
                text.fontSize = 0.07f;
                text.alignment = TextAlignmentOptions.Center;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.richText = false;
                text.text = button.label;
            }
            root.gameObject.SetActive(false);
        }

        void Update()
        {
            if (head == null)
            {
                if (Camera.main == null) return;
                head = Camera.main.transform;
                origin = head.parent;
            }
            if (subsystem == null || !subsystem.running)
            {
                SubsystemManager.GetSubsystems(subsystems);
                subsystem = subsystems.Count > 0 ? subsystems[0] : null;
            }
            if (subsystem == null) { Hide(); return; }

            // Whichever palm is turned toward the face holds the menu; the other hand touches.
            if (TryPalm(subsystem.leftHand, out Vector3 palm, out Vector3 across) && TryIndex(subsystem.rightHand, out Vector3 finger)) Show(palm, across, finger);
            else if (TryPalm(subsystem.rightHand, out palm, out across) && TryIndex(subsystem.leftHand, out finger)) Show(palm, across, finger);
            else Hide();
        }

        Vector3 World(Vector3 point) => origin != null ? origin.TransformPoint(point) : point;
        Vector3 WorldDirection(Vector3 direction) => origin != null ? origin.TransformDirection(direction) : direction;

        // True when this hand is tracked with its palm toward the eyes.
        bool TryPalm(XRHand hand, out Vector3 position, out Vector3 across)
        {
            position = across = Vector3.zero;
            if (!hand.isTracked || !hand.GetJoint(XRHandJointID.Palm).TryGetPose(out Pose pose)) return false;
            position = World(pose.position);
            // The joint's "up" points out of the back of the hand, so the palm faces the other way.
            Vector3 palmFacing = WorldDirection(pose.rotation * Vector3.down);
            across = WorldDirection(pose.rotation * Vector3.right);
            return Vector3.Dot(palmFacing, (head.position - position).normalized) > FacingDot;
        }

        bool TryIndex(XRHand hand, out Vector3 tip)
        {
            tip = Vector3.zero;
            if (!hand.isTracked || !hand.GetJoint(XRHandJointID.IndexTip).TryGetPose(out Pose pose)) return false;
            tip = World(pose.position);
            return true;
        }

        void Show(Vector3 palm, Vector3 across, Vector3 finger)
        {
            if (!root.gameObject.activeSelf) { root.gameObject.SetActive(true); shownFor = 0f; }
            shownFor += Time.unscaledDeltaTime;

            // A row above the palm, facing the user, laid out across the hand.
            Vector3 toHead = (head.position - palm).normalized;
            Vector3 right = Vector3.ProjectOnPlane(across, toHead);
            if (right.sqrMagnitude < 0.0001f) right = head.right;
            right.Normalize();
            if (Vector3.Dot(right, head.right) < 0f) right = -right; // read left to right for the user
            Vector3 centre = palm + Vector3.up * Rise;
            Quaternion facing = Quaternion.LookRotation(-toHead, Vector3.up); // quads and text face -Z

            Button touched = null;
            for (int i = 0; i < buttons.Length; i++)
            {
                Button button = buttons[i];
                Vector3 position = centre + right * ((i - (buttons.Length - 1) / 2f) * Spacing);
                button.root.SetPositionAndRotation(position, facing);
                float distance = Vector3.Distance(finger, position);
                button.material.SetColor(BaseColor, distance < TouchDistance * 2f ? Near : Idle);
                if (distance < TouchDistance && touched == null) touched = button;
            }

            // A moment after appearing before it accepts a touch, so raising the
            // hands into view does not set something off.
            if (touched == null || shownFor < 0.4f || Time.unscaledTime - lastTouch < Cooldown) return;
            lastTouch = Time.unscaledTime;
            if (Menus.Instance == null) return;
            if (touched.palette) Menus.Instance.OpenPalette();
            else Menus.Instance.Press(touched.key, true);
            foreach (AgentView view in field.Views) { if (view != null) { view.Play(Sounds.Select, 0.4f); break; } }
        }

        void Hide()
        {
            if (root.gameObject.activeSelf) root.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            foreach (Button button in buttons) if (button.material != null) Destroy(button.material);
            if (root != null) Destroy(root.gameObject);
        }
    }
}
