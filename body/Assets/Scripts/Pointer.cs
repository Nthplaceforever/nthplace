using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Nthplace
{
    // Where the user is aiming, in one place: buttons (Ui), the highlighted
    // agent (AgentSelector) and the agent a pinch takes hold of (Hands) all read
    // Origin and Direction from here.
    //
    // Normally that is the gaze. While a hand is pointing (index finger out, the
    // other three curled) it is that finger instead; if both point, the one that
    // started first. The aim holds still while the finger bends to pinch, while
    // a pinch is in progress, and for a moment after the pose is lost, so a pinch
    // acts on what was being pointed at. Then it goes back to the gaze.
    //
    // While a finger aims, a faint line runs from the fingertip to the target.
    [DefaultExecutionOrder(100)] // draws the line after Ui has chosen the hot button
    public class Pointer : MonoBehaviour
    {
        // A finger's reach is the distance wrist to tip divided by the distance
        // wrist to its own knuckle: about 1.8 to 2 held straight, about 1 curled
        // into the palm, in between for a relaxed hand. Each pair of limits is
        // apart so that a pose on the edge does not flicker.
        const float IndexStart = 1.7f;     // the index reaches at least this to start pointing
        const float IndexKeep = 1.5f;      // and at least this to carry on
        const float CurlStart = 1.25f;     // middle, ring and little reach at most this to start
        const float CurlKeep = 1.4f;       // and at most this to carry on
        const float StartDelay = 0.15f;    // seconds the pose is held first, so passing shapes do not count
        const float ThumbNear = 0.045f;    // metres, thumb tip to index tip: closer is a pinch coming, so the aim holds
        const float Smoothing = 0.08f;     // seconds, time constant of the direction smoothing
        const float FreezeTime = 0.5f;     // seconds the aim outlasts the pose (or a pinch) before gaze returns
        const float FreeLength = 1.5f;     // metres of line when it meets nothing
        const float LineWidth = 0.0015f;

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly Color LineColor = new Color(0.28f, 0.33f, 0.42f);

        class Finger
        {
            public bool isLeft;
            public bool pointing;
            public bool held;              // pointing, but the aim must not follow it just now
            public float poseSince = -1f;  // when the pose was first seen; -1 while it is not
            public Vector3 knuckle, tip;   // world positions, from the last frame the pose was seen
        }

        static Pointer instance;

        readonly Finger left = new Finger { isLeft = true }, right = new Finger();
        Finger owner;                      // the finger that aims; null while the gaze does
        Vector3 aimOrigin, aimDirection, aimTip;
        float aliveAt;
        int computedFrame = -1;

        AgentField field;
        XRHandSubsystem subsystem;
        static readonly List<XRHandSubsystem> subsystems = new List<XRHandSubsystem>();
        LineRenderer line;
        Material material;

        // True while a finger is the source of the aim, false for the gaze.
        public static bool FromFinger
        {
            get
            {
                Refresh();
                return instance != null && instance.owner != null;
            }
        }

        public static Vector3 Origin
        {
            get
            {
                if (FromFinger) return instance.aimOrigin;
                return Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            }
        }

        public static Vector3 Direction
        {
            get
            {
                if (FromFinger) return instance.aimDirection;
                return Camera.main != null ? Camera.main.transform.forward : Vector3.forward;
            }
        }

        // How far along a finger's aim the highlighted agent is, for the dot and
        // the line. Zero when there is none, or when the gaze is aiming.
        public static float AgentReach
        {
            get
            {
                if (!FromFinger || InputFocus.Taken || AgentSelector.Instance == null) return 0f;
                AgentView view = AgentSelector.Instance.Hovered;
                if (view == null) return 0f;
                float reach = Vector3.Dot(view.transform.position - instance.aimOrigin, instance.aimDirection);
                return reach > 0.05f ? reach : 0f;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<Pointer>() == null)
                agentField.gameObject.AddComponent<Pointer>();
        }

        void Awake()
        {
            instance = this;
            field = GetComponent<AgentField>();
            material = new Material(field.lineMaterial);
            material.SetColor(BaseColor, LineColor);
            var go = new GameObject("Aim Line");
            go.transform.SetParent(transform, false);
            line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.widthMultiplier = LineWidth;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.enabled = false;
        }

        // Works the aim out once per frame, whoever asks first. The hands'
        // pinches are read before it, because they hold the aim still.
        static void Refresh()
        {
            Hands.Sync(); // may itself ask for the aim, and so finish this frame's work
            if (instance == null || instance.computedFrame == Time.frameCount || Camera.main == null) return;
            instance.computedFrame = Time.frameCount;
            instance.Compute(Camera.main.transform.parent);
        }

        // origin: hand positions are reported relative to the tracking origin.
        void Compute(Transform origin)
        {
            if (subsystem == null || !subsystem.running)
            {
                SubsystemManager.GetSubsystems(subsystems);
                subsystem = subsystems.Count > 0 ? subsystems[0] : null;
            }
            float now = Time.unscaledTime;
            Read(left, origin, now);
            Read(right, origin, now);

            // The aiming finger keeps its place while it points or a pinch holds
            // it, and for FreezeTime after; only then may anything replace it.
            if (owner != null)
            {
                if (owner.pointing || Hands.HoldsAim(true) || Hands.HoldsAim(false)) aliveAt = now;
                else if (now - aliveAt > FreezeTime) owner = null;
            }
            bool fresh = false;
            if (owner == null)
            {
                bool useLeft = left.pointing && !left.held;
                bool useRight = right.pointing && !right.held;
                if (useLeft && useRight) owner = left.poseSince <= right.poseSince ? left : right;
                else if (useLeft) owner = left;
                else if (useRight) owner = right;
                if (owner == null) return;
                fresh = true;
                aliveAt = now;
            }

            if (!owner.pointing || owner.held) return; // frozen
            Vector3 along = (owner.tip - owner.knuckle).normalized;
            float follow = 1f - Mathf.Exp(-Time.unscaledDeltaTime / Smoothing);
            // A new aim starts where the finger is; after that it is smoothed.
            aimDirection = fresh ? along : Vector3.Slerp(aimDirection, along, follow).normalized;
            aimOrigin = owner.knuckle;
            aimTip = owner.tip;
        }

        void Read(Finger finger, Transform origin, float now)
        {
            bool seen = false;
            if (subsystem != null)
            {
                XRHand hand = finger.isLeft ? subsystem.leftHand : subsystem.rightHand;
                float index = finger.pointing ? IndexKeep : IndexStart;
                float curl = finger.pointing ? CurlKeep : CurlStart;
                if (hand.isTracked
                    && Joint(hand, XRHandJointID.Wrist, out Vector3 wrist)
                    && Joint(hand, XRHandJointID.ThumbTip, out Vector3 thumb)
                    && Joint(hand, XRHandJointID.IndexProximal, out Vector3 knuckle)
                    && Joint(hand, XRHandJointID.IndexTip, out Vector3 tip)
                    && Reach(wrist, knuckle, tip) >= index
                    && Curled(hand, wrist, XRHandJointID.MiddleProximal, XRHandJointID.MiddleTip, curl)
                    && Curled(hand, wrist, XRHandJointID.RingProximal, XRHandJointID.RingTip, curl)
                    && Curled(hand, wrist, XRHandJointID.LittleProximal, XRHandJointID.LittleTip, curl))
                {
                    bool pinchNear = Hands.IsPinching(finger.isLeft) || Vector3.Distance(thumb, tip) < ThumbNear;
                    // A hand that is pinching, or about to, cannot start pointing.
                    if (finger.pointing || !pinchNear)
                    {
                        seen = true;
                        finger.held = pinchNear;
                        finger.knuckle = origin != null ? origin.TransformPoint(knuckle) : knuckle;
                        finger.tip = origin != null ? origin.TransformPoint(tip) : tip;
                    }
                }
            }
            if (!seen)
            {
                finger.pointing = false;
                finger.poseSince = -1f;
                return;
            }
            if (finger.poseSince < 0f) finger.poseSince = now;
            if (now - finger.poseSince >= StartDelay) finger.pointing = true;
        }

        static bool Joint(XRHand hand, XRHandJointID id, out Vector3 position)
        {
            bool found = hand.GetJoint(id).TryGetPose(out Pose pose);
            position = pose.position;
            return found;
        }

        static float Reach(Vector3 wrist, Vector3 knuckle, Vector3 tip)
        {
            float toKnuckle = Vector3.Distance(wrist, knuckle);
            return toKnuckle > 0.001f ? Vector3.Distance(wrist, tip) / toKnuckle : 0f;
        }

        static bool Curled(XRHand hand, Vector3 wrist, XRHandJointID knuckleId, XRHandJointID tipId, float limit)
        {
            return Joint(hand, knuckleId, out Vector3 knuckle) && Joint(hand, tipId, out Vector3 tip)
                && Reach(wrist, knuckle, tip) <= limit;
        }

        void LateUpdate()
        {
            bool show = FromFinger;
            if (line.enabled != show) line.enabled = show;
            if (!show) return;
            float reach = Ui.Hot != null
                ? Vector3.Dot(Ui.Hot.transform.position - aimOrigin, aimDirection)
                : AgentReach;
            if (reach <= 0f) reach = FreeLength;
            line.SetPosition(0, aimTip);
            line.SetPosition(1, aimOrigin + aimDirection * reach);
        }

        void OnDestroy()
        {
            if (material != null) Destroy(material);
        }
    }
}
