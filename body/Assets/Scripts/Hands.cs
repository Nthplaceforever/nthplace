using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;

namespace Nthplace
{
    // What the user's hands do. The pinch is detected here and nowhere else, and
    // one pinch does one thing:
    //
    //   Press     a pinch that starts on a button presses it at once, and does
    //             nothing more, however long it is held or far it drifts.
    //   Select    any other pinch, held still: the agent aimed at is selected
    //             the moment the fingers are seen to open.
    //             For both, AgentSelector asks (Tapped) and acts on what is
    //             aimed at: by a pointing finger, otherwise by looking (Pointer).
    //   Moving    pinch while aiming at an agent and move the hand: the agent
    //             follows, further for a far agent, and can be pushed away or
    //             pulled closer. Let go and it stays there, and is remembered.
    //             A move never selects or presses.
    //   Both      both hands pinched for a second: everything comes back in
    //             front. Pinches that overlap never select, and a pinch that
    //             joins another never presses.
    //   Markers   a dot on each thumb tip and index fingertip, so it is plain
    //             when the headset is tracking the hands. The dots brighten
    //             while a pinch is held.
    //
    // A pinch held longer than TapLimit is a resting hand: letting go does
    // nothing, and it does not get in the other hand's way. A hand that loses
    // tracking is still pinching for a moment (Grace), and so is one whose
    // fingers flicker open, unless letting go would select.
    //
    // Ctrl+Home puts the agent being aimed at back where the layout had it.
    public class Hands : MonoBehaviour
    {
        const float PinchOn = 0.018f;      // metres between thumb tip and index tip
        const float PinchOff = 0.035f;
        const float TapLimit = 1.5f;       // seconds; letting go of a longer pinch does nothing (a resting hand)
        const float Grace = 0.12f;         // seconds a pinch survives lost tracking, or open fingers if not selecting
        const float DragStart = 0.03f;     // metres of hand movement that turn a pinch on an agent into a move
        const float BothTime = 1f;         // seconds both hands stay pinched to bring everything back
        const float GrabAngle = 15f;       // how close to an agent the user must aim to grab it
        const float MarkerSize = 0.011f;
        const string PosePrefix = "nthplace.place.";

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly Color Idle = new Color(0.5f, 0.52f, 0.58f);
        static readonly Color Pinched = new Color(0.75f, 0.86f, 1f);

        class Hand
        {
            public Transform thumb, index;
            public Material material;
            public bool tracked;
            public bool closed;            // fingers together in this frame
            public bool pinching;          // a pinch is in progress, riding out short gaps
            public bool started;           // the pinch began in this frame
            public bool moved;             // the hand has gone DragStart or further during this pinch
            public bool canTap;
            public bool onButton;          // a button was hot when the pinch began
            public float startedAt;
            public float openedAt = -1f;   // when the fingers opened or tracking dropped; -1 while closed
            public Vector3 startPoint;
            public Vector3 pinchPoint;     // world position, midway between the two fingertips, while closed
        }

        AgentField field;
        Transform head, origin;
        XRHandSubsystem subsystem;
        static readonly List<XRHandSubsystem> subsystems = new List<XRHandSubsystem>();
        readonly Hand left = new Hand(), right = new Hand();

        static Hands instance;
        int steppedFrame = -1, tappedFrame = -1;

        // True on the frame a pinch presses or selects (see the top of this file):
        // its first frame on a button, else the frame it is let go. The hands
        // are read first if this frame's Update has not got to them yet.
        public static bool Tapped
        {
            get
            {
                if (instance == null) return false;
                instance.Step();
                return instance.tappedFrame == Time.frameCount;
            }
        }

        // Reads this frame's hands now, if that has not happened yet.
        public static void Sync()
        {
            if (instance != null) instance.Step();
        }

        // For Pointer, which has called Sync: is this hand pinching, and is its
        // pinch one that holds the aim still? A resting hand's is not, unless it
        // is moving an agent.
        public static bool IsPinching(bool isLeft) => instance != null && instance.Side(isLeft).pinching;

        public static bool HoldsAim(bool isLeft)
        {
            if (instance == null) return false;
            Hand hand = instance.Side(isLeft);
            return hand.pinching && (!Resting(hand) || (instance.moving && instance.dragHand == hand));
        }

        Hand Side(bool isLeft) => isLeft ? left : right;

        // The agent being moved by hand right now, if any. Anything else that
        // positions agents (the team's orbit) leaves this one alone.
        public static AgentView Held { get; private set; }

        float bothSince = -1f;             // when both hands began pinching together
        bool bothDone;

        // The pinch that may move an agent, and the move once it is under way.
        Hand dragHand;
        AgentView dragView;
        bool moving;                      // the hand has moved far enough for the agent to follow
        Vector3 startHand, startOffset;    // hand position, and head-to-agent offset, when the pinch began

        // Where the user has put agents (by name), relative to the content root,
        // and where the layout had them before that.
        readonly Dictionary<string, Pose> placed = new Dictionary<string, Pose>();
        readonly Dictionary<string, Pose> layout = new Dictionary<string, Pose>();
        readonly HashSet<string> loaded = new HashSet<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<Hands>() == null)
                agentField.gameObject.AddComponent<Hands>();
        }

        void Awake()
        {
            instance = this;
            field = GetComponent<AgentField>();
            MakeMarkers(left, "Left");
            MakeMarkers(right, "Right");
        }

        void MakeMarkers(Hand hand, string side)
        {
            hand.material = new Material(field.lineMaterial);
            hand.thumb = MakeMarker(side + " Thumb Tip", hand.material);
            hand.index = MakeMarker(side + " Index Tip", hand.material);
        }

        Transform MakeMarker(string markerName, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = markerName;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * MarkerSize;
            var markerRenderer = go.GetComponent<Renderer>();
            markerRenderer.sharedMaterial = material;
            markerRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.SetActive(false);
            return go.transform;
        }

        void Update()
        {
            Step();
            if (head == null) return;

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.ctrlKey.isPressed && keyboard.homeKey.wasPressedThisFrame)
            {
                AgentView view = LookedAt();
                if (view != null) Forget(view);
            }
        }

        // Reads the hands and acts on them, once per frame, whether Update or
        // Tapped asks first.
        void Step()
        {
            if (steppedFrame == Time.frameCount) return;
            if (head == null)
            {
                if (Camera.main == null) return;
                head = Camera.main.transform;
                origin = head.parent; // hand positions are reported relative to the tracking origin
            }
            steppedFrame = Time.frameCount;
            Read(left, true);
            Read(right, false);
            // Two hands pinching at once is its own gesture, never two taps.
            // A resting hand does not count.
            if (left.closed && right.closed && !Resting(left) && !Resting(right))
                left.canTap = right.canTap = false;
            PressAtStart(left);
            PressAtStart(right);
            UpdateMove();

            // Both hands pinched and held for a second: bring everything back in
            // front. It works with no button in sight and no keyboard.
            if (left.pinching && right.pinching && !moving)
            {
                // Neither may be resting when the count starts; once started it
                // runs on, however old the first pinch gets.
                if (bothSince < 0f) { if (!Resting(left) && !Resting(right)) bothSince = Time.unscaledTime; }
                else if (!bothDone && Time.unscaledTime - bothSince > BothTime)
                {
                    bothDone = true;
                    LetGo(); // these pinches have done their one thing
                    if (Recenter.Instance != null) Recenter.Instance.Now();
                    Ui.Sound(Sounds.Select, 0.5f);
                    field.Flash("Everything is back in front of you.", 2.5f);
                }
            }
            else { bothSince = -1f; bothDone = false; }
        }

        void Read(Hand hand, bool isLeft)
        {
            if (subsystem == null || !subsystem.running)
            {
                SubsystemManager.GetSubsystems(subsystems);
                subsystem = subsystems.Count > 0 ? subsystems[0] : null;
            }
            bool wasTracked = hand.tracked;
            hand.tracked = false;
            hand.closed = false;
            if (subsystem != null)
            {
                XRHand xrHand = isLeft ? subsystem.leftHand : subsystem.rightHand;
                if (xrHand.isTracked
                    && xrHand.GetJoint(XRHandJointID.ThumbTip).TryGetPose(out Pose thumb)
                    && xrHand.GetJoint(XRHandJointID.IndexTip).TryGetPose(out Pose index))
                {
                    hand.tracked = true;
                    Vector3 thumbWorld = origin != null ? origin.TransformPoint(thumb.position) : thumb.position;
                    Vector3 indexWorld = origin != null ? origin.TransformPoint(index.position) : index.position;
                    hand.thumb.position = thumbWorld;
                    hand.index.position = indexWorld;
                    float gap = Vector3.Distance(thumbWorld, indexWorld);
                    hand.closed = gap < (hand.pinching ? PinchOff : PinchOn);
                    if (hand.closed) hand.pinchPoint = (thumbWorld + indexWorld) * 0.5f;
                }
            }
            Track(hand, wasTracked);
            if (hand.thumb.gameObject.activeSelf != hand.tracked)
            {
                hand.thumb.gameObject.SetActive(hand.tracked);
                hand.index.gameObject.SetActive(hand.tracked);
            }
            hand.material.SetColor(BaseColor, hand.pinching ? Pinched : Idle);
            float size = MarkerSize * (hand.pinching ? 1.5f : 1f);
            hand.thumb.localScale = hand.index.localScale = Vector3.one * size;
        }

        // Nothing on a button can be moved, so there is nothing to wait for. The
        // pinch is then used up: letting go of it does nothing.
        void PressAtStart(Hand hand)
        {
            if (!hand.started || !hand.onButton || !hand.canTap) return;
            hand.canTap = false;
            tappedFrame = Time.frameCount;
        }

        // Turns this frame's reading into the pinch: when it starts, whether the
        // hand has moved, and, once it is over, whether it selects.
        void Track(Hand hand, bool wasTracked)
        {
            float now = Time.unscaledTime;
            hand.started = false;
            if (hand.closed)
            {
                if (!hand.pinching)
                {
                    hand.pinching = hand.started = true;
                    hand.startedAt = now;
                    hand.startPoint = hand.pinchPoint;
                    hand.moved = false;
                    hand.onButton = Ui.Hot != null;
                    // A hand that comes into view already pinched cannot tap.
                    hand.canTap = wasTracked;
                }
                hand.openedAt = -1f;
                if (Vector3.Distance(hand.pinchPoint, hand.startPoint) >= DragStart) hand.moved = true;
            }
            else if (hand.pinching)
            {
                if (hand.openedAt < 0f) hand.openedAt = now;
                // Only fingers seen to open make a tap; a hand that vanished does
                // not. A tap needs no waiting. Anything else rides out the gap, so
                // a move survives a flicker and a button is not pressed twice.
                bool tap = hand.tracked && hand.canTap && !hand.moved && hand.openedAt - hand.startedAt <= TapLimit;
                if (!tap && now - hand.openedAt < Grace) return;
                hand.pinching = false;
                if (tap) tappedFrame = Time.frameCount;
            }
        }

        // Pinched for so long that it no longer means anything by itself.
        static bool Resting(Hand hand) => hand.pinching && Time.unscaledTime - hand.startedAt > TapLimit;

        void UpdateMove()
        {
            if (dragHand != null && !dragHand.pinching)
            {
                if (moving && dragView != null)
                {
                    Remember(dragView);
                    dragView.Play(Sounds.Select, 0.4f);
                }
                LetGo();
                dragHand = null;
            }

            // Only a pinch that is just starting can take hold of an agent.
            Hand starter = left.started ? left : right.started ? right : null;
            // A resting hand that is moving nothing gives way to the other one.
            if (starter != null && dragHand != null && !moving && Resting(dragHand))
            {
                LetGo();
                dragHand = null;
            }

            if (dragHand == null)
            {
                if (starter == null) return;
                dragHand = starter;
                dragView = starter.onButton ? null : LookedAt(); // a pinch on a button never moves the agent behind
                if (dragView == null) return;
                startHand = starter.startPoint;
                startOffset = dragView.transform.position - head.position;
                return;
            }

            if (dragView == null) { LetGo(); return; } // nothing to move, or it has been removed

            if (!dragHand.closed || !dragHand.moved) return; // still, or in a gap in the pinch
            if (!moving)
            {
                moving = true;
                Held = dragView;
                dragView.Play(Sounds.Hover, 0.5f);
            }

            // Swing the agent around the head by the angle the hand has swung, and
            // push or pull it by how far the hand has moved toward or away.
            Vector3 handFrom = startHand - head.position;
            Vector3 handNow = dragHand.pinchPoint - head.position;
            if (handFrom.sqrMagnitude < 0.0001f || handNow.sqrMagnitude < 0.0001f) return;
            Quaternion swing = Quaternion.FromToRotation(handFrom, handNow);
            float reach = handNow.magnitude / handFrom.magnitude;
            float distance = Mathf.Clamp(startOffset.magnitude * reach * reach, 0.45f, 4f);
            Vector3 position = head.position + (swing * startOffset).normalized * distance;
            dragView.transform.SetPositionAndRotation(position, FacingUser(position));
        }

        // Gives up the agent, without remembering anything.
        void LetGo()
        {
            dragView = null;
            moving = false;
            Held = null;
        }

        // Terminals face -Z, so +Z points from the user to the terminal.
        Quaternion FacingUser(Vector3 position)
        {
            Vector3 away = position - head.position;
            return away.sqrMagnitude < 0.0001f ? Quaternion.identity : Quaternion.LookRotation(away, Vector3.up);
        }

        AgentView LookedAt()
        {
            AgentView best = null;
            float bestAngle = GrabAngle;
            Vector3 from = Pointer.Origin, along = Pointer.Direction; // gaze, or a pointing finger
            foreach (AgentView view in field.Views)
            {
                // A collapsed team moves by its lead; its workers' saved places are left alone.
                if (view == null || TeamLinks.Folded(view.AgentName)) continue;
                float angle = TerminalSwitch.AimAngle(view, from, along);
                if (angle < bestAngle) { bestAngle = angle; best = view; }
            }
            return best;
        }

        // Whatever lays the agents out (the arc, sizing, settings) runs before
        // this, so a placed agent is put back where the user left it every frame.
        void LateUpdate()
        {
            foreach (AgentView view in field.Views)
            {
                if (view == null || (moving && view == dragView)) continue;
                string agent = view.AgentName;
                if (agent == GuideOrb.GuideName) continue; // GuideOrb places it
                if (loaded.Add(agent)) Load(agent);
                if (!placed.TryGetValue(agent, out Pose pose))
                {
                    layout[agent] = new Pose(view.transform.localPosition, view.transform.localRotation);
                    continue;
                }
                view.transform.localPosition = pose.position;
                view.transform.localRotation = pose.rotation;
            }
        }

        void Remember(AgentView view)
        {
            var pose = new Pose(view.transform.localPosition, view.transform.localRotation);
            placed[view.AgentName] = pose;
            Vector3 p = pose.position;
            Quaternion q = pose.rotation;
            var numbers = new[] { p.x, p.y, p.z, q.x, q.y, q.z, q.w };
            var text = new string[numbers.Length];
            for (int i = 0; i < numbers.Length; i++) text[i] = numbers[i].ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            PlayerPrefs.SetString(PosePrefix + view.AgentName, string.Join(" ", text));
            PlayerPrefs.Save();
        }

        void Forget(AgentView view)
        {
            if (!placed.Remove(view.AgentName)) return;
            PlayerPrefs.DeleteKey(PosePrefix + view.AgentName);
            PlayerPrefs.Save();
            if (layout.TryGetValue(view.AgentName, out Pose pose))
            {
                view.transform.localPosition = pose.position;
                view.transform.localRotation = pose.rotation;
            }
            view.Play(Sounds.Deselect, 0.4f);
        }

        void Load(string agent)
        {
            string[] parts = PlayerPrefs.GetString(PosePrefix + agent, "").Split(' ');
            if (parts.Length != 7) return;
            var v = new float[7];
            for (int i = 0; i < 7; i++)
                if (!float.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i])) return;
            placed[agent] = new Pose(new Vector3(v[0], v[1], v[2]), new Quaternion(v[3], v[4], v[5], v[6]));
        }

        void OnDestroy()
        {
            if (left.material != null) Destroy(left.material);
            if (right.material != null) Destroy(right.material);
        }
    }
}
