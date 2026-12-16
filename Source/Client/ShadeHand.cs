using System;
using System.Collections.Generic;
using UnityEngine;

namespace ShadeDuelistMod
{
    // Mirrored native hands are measured in their own palm frames. Closing the
    // fingers never rotates the wrist, alters joint offsets, or stretches bones.
    internal sealed class ShadeHand
    {
        struct Joint
        {
            internal Transform Bone;
            internal Quaternion Rest, ClosedRoot;
            internal Vector3 Axis;
            internal float Relax, Curl;
            internal int Part, Digit;
        }
        readonly List<Joint> joints = new List<Joint>();
        readonly Dictionary<Transform, Quaternion> rest = new Dictionary<Transform, Quaternion>();
        readonly Dictionary<Transform, Transform> followers = new Dictionary<Transform, Transform>();
        readonly Dictionary<Transform, Quaternion> followerRest = new Dictionary<Transform, Quaternion>();
        readonly ShadeThumbGrip thumb = new ShadeThumbGrip();
        Transform hand;
        bool right;
        internal Vector3 PalmOffset { get; private set; }
        internal Quaternion PalmFrame { get; private set; }
        internal Vector3 PalmPosition { get { return hand != null ? hand.TransformPoint(PalmOffset) : Vector3.zero; } }
        internal Quaternion PalmRotation { get { return hand != null ? hand.rotation * PalmFrame : Quaternion.identity; } }

        internal void Bind(Transform wrist, IDictionary<string, Transform> bones, Transform renderers, bool rightHand)
        {
            Restore(); joints.Clear(); rest.Clear(); followers.Clear(); followerRest.Clear();
            hand = wrist; right = rightHand; PalmOffset = Vector3.zero; PalmFrame = Quaternion.identity;
            if (hand == null) return;
            string side = right ? "R" : "L";
            Transform middle = ShadeBones.Find(bones, "middleRoot_" + side + "_jnt");
            Transform index = ShadeBones.Find(bones, "indexRoot_" + side + "_jnt");
            Transform little = ShadeBones.Find(bones, "littleRoot_" + side + "_jnt");
            if (middle == null || index == null || little == null) return;
            Vector3 forward = hand.InverseTransformPoint(middle.position);
            Vector3 across = hand.InverseTransformDirection(index.position - little.position);
            Vector3 normal = Vector3.Cross(forward, across).normalized * (right ? 1f : -1f);
            // ATT's paired wrist-local hand positions are centrally mirrored.
            // Mirror the approved right-hand contact calibration as well, so
            // the left handle seats against the same finger and thumb pads.
            PalmOffset = forward * .9f + normal * .055f + (right ? new Vector3(-.015f, 0, .015f) : new Vector3(.015f, 0, -.015f));
            PalmFrame = Quaternion.LookRotation(forward.normalized, normal);
            string[] digits = { "index", "middle", "ring", "little" };
            Vector3[] profiles = { new Vector3(17, 91, 47.5f), new Vector3(30, 83, 65), new Vector3(25, 78, 60), new Vector3(12, 53, 40) };
            float[] relax = { 7, 14, 9 };
            for (int digit = 0; digit < 4; digit++)
                for (int part = 0; part < 3; part++)
                {
                    string name = digits[digit] + (part == 0 ? "Root" : part == 1 ? "_01" : "_02") + "_" + side + "_jnt";
                    Transform bone = ShadeBones.Find(bones, name);
                    if (bone == null || bone.childCount == 0 || bone.parent == null) continue;
                    Quaternion native = bone.localRotation, closedRoot = native;
                    Vector3 axisWorld = hand.TransformDirection(across.normalized), axis = bone.InverseTransformDirection(axisWorld).normalized;
                    Vector3 before = bone.GetChild(0).position;
                    bone.localRotation = native * Quaternion.AngleAxis(1, axis);
                    if (Vector3.Dot(bone.GetChild(0).position - before, hand.TransformDirection(normal)) < 0) axisWorld = -axisWorld;
                    bone.localRotation = native;
                    axis = bone.InverseTransformDirection(axisWorld).normalized;
                    if (part == 0)
                    {
                        Vector3 nativeDirection = native * bone.GetChild(0).localPosition;
                        Vector3 desired = bone.parent.InverseTransformDirection(hand.TransformDirection(forward.normalized));
                        closedRoot = Quaternion.FromToRotation(nativeDirection, desired) * native;
                        axis = Quaternion.Inverse(closedRoot) * bone.parent.InverseTransformDirection(axisWorld);
                    }
                    joints.Add(new Joint { Bone = bone, Rest = native, ClosedRoot = closedRoot, Axis = axis,
                        Part = part, Digit = digit, Relax = relax[part] * (1 + digit * .12f), Curl = profiles[digit][part] });
                    rest[bone] = native;
                }
            foreach (var pair in bones)
                if (pair.Value != null && pair.Key.EndsWith("_" + side + "_jnt", StringComparison.OrdinalIgnoreCase)
                    && (pair.Key.StartsWith("thumb", StringComparison.OrdinalIgnoreCase) || pair.Key.StartsWith("index", StringComparison.OrdinalIgnoreCase)
                        || pair.Key.StartsWith("middle", StringComparison.OrdinalIgnoreCase) || pair.Key.StartsWith("ring", StringComparison.OrdinalIgnoreCase)
                        || pair.Key.StartsWith("little", StringComparison.OrdinalIgnoreCase))) rest[pair.Value] = pair.Value.localRotation;
            thumb.Bind(hand, ShadeBones.Find(bones, "thumbRoot_" + side + "_jnt"), ShadeBones.Find(bones, "thumb_01_" + side + "_jnt"),
                ShadeBones.Find(bones, "thumb_02_" + side + "_jnt"), ShadeBones.Find(bones, "thumbEnd_" + side + "_jnt"), forward, across, right?1f:-1f);
            if (renderers == null) return;
            var byName = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in rest) byName[ShadeBones.Name(pair.Key)] = pair.Key;
            foreach (var skin in renderers.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var visible in skin.bones)
                {
                    Transform source;
                    if (visible == null || rest.ContainsKey(visible) || followers.ContainsKey(visible)
                        || !byName.TryGetValue(ShadeBones.Name(visible), out source)) continue;
                    followers[visible] = source; followerRest[visible] = visible.localRotation;
                }
        }

        internal void Apply(float relaxed, float grip)
        {
            Restore(); relaxed = Mathf.Clamp01(relaxed); grip = Mathf.Clamp01(grip);
            foreach (var j in joints)
            {
                if (j.Bone == null) continue;
                float g = 1 - Mathf.Pow(1 - grip, 1 + j.Digit * .04f);
                float knuckle = Mathf.SmoothStep(0, 1, 1 - Mathf.Pow(1 - g, 1.6f));
                float closure = j.Part == 0 ? knuckle : j.Part == 1 ? Mathf.SmoothStep(0, 1, g)
                    : Mathf.SmoothStep(0, 1, Mathf.Clamp01((g - .10f) / .90f));
                Quaternion baseRotation = j.Part == 0 ? Quaternion.Slerp(j.Rest, j.ClosedRoot, knuckle) : j.Rest;
                float angle = Mathf.Lerp(j.Relax * relaxed, j.Curl, closure);
                j.Bone.localRotation = baseRotation * Quaternion.AngleAxis(angle, j.Axis);
            }
            // The greeting hand receives zero grip; both hands can close on
            // a real handle using their mirrored thumb planes.
            if (grip>0) thumb.Apply(PalmOffset, new Vector3(.30f, .80f, .60f), new Vector3(-.020f, .040f, .018f), grip);
            foreach (var pair in followers)
                if (pair.Key != null && pair.Value != null)
                    pair.Key.localRotation = followerRest[pair.Key] * Quaternion.Inverse(rest[pair.Value]) * pair.Value.localRotation;
        }

        internal void Restore()
        {
            foreach (var pair in rest) if (pair.Key != null) pair.Key.localRotation = pair.Value;
            foreach (var pair in followerRest) if (pair.Key != null) pair.Key.localRotation = pair.Value;
        }
    }
}
