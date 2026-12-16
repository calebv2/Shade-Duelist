using UnityEngine;

namespace ShadeDuelistMod
{
    // The thumb opposes the fingers at its base, then flexes at MCP and IP.
    // Solve the closed pose in the hand frame; never spin the wrist or forearm.
    internal sealed class ShadeThumbGrip
    {
        Transform root, mcp, ip, tip, hand;
        Quaternion rootRest, mcpRest, ipRest;
        Vector3 forward, across, normal;

        internal void Bind(Transform handBone, Transform thumbRoot,
            Transform thumbMcp, Transform thumbIp, Transform thumbTip,
            Vector3 palmForward, Vector3 palmAcross, float normalSign=1)
        {
            hand = handBone;
            root = thumbRoot; mcp = thumbMcp; ip = thumbIp; tip = thumbTip;
            if (root == null || mcp == null || ip == null || tip == null) return;
            rootRest = root.localRotation;
            mcpRest = mcp.localRotation;
            ipRest = ip.localRotation;
            forward = palmForward.normalized;
            across = Vector3.ProjectOnPlane(palmAcross, forward).normalized;
            normal = Vector3.Cross(forward, across).normalized * normalSign;
        }

        internal void Apply(Vector3 palmCenter, Vector3 baseDirection,
            Vector3 contactOffset, float closure)
        {
            if (hand == null || root == null || mcp == null || ip == null || tip == null) return;
            root.localRotation = rootRest;
            mcp.localRotation = mcpRest;
            ip.localRotation = ipRest;
            closure = Mathf.Clamp01(closure);
            if (closure <= 0) return;

            Vector3 localAim = forward * baseDirection.x + across * baseDirection.y + normal * baseDirection.z;
            Vector3 worldAim = hand.TransformDirection(localAim.normalized);
            root.rotation = Quaternion.FromToRotation(mcp.position - root.position, worldAim) * root.rotation;

            Vector3 localTarget = palmCenter + forward * contactOffset.x
                + across * contactOffset.y + normal * contactOffset.z;
            Vector3 target = hand.TransformPoint(localTarget);
                        // MCP and IP must flex in the same plane and the same direction.
            // Derive the pole from the opposed metacarpal and contact ray.
            Vector3 incoming = (mcp.position - root.position).normalized;
            Vector3 reach = (target - mcp.position).normalized;
            Vector3 plane = Vector3.Cross(incoming, reach);
            Vector3 pole = plane.sqrMagnitude > .000001f
                ? -Vector3.Cross(plane.normalized, reach).normalized
                : hand.TransformDirection(-forward);
            ShadeMath.Reach(mcp, ip, tip, target, pole);

            Quaternion closedRoot = root.localRotation;
            Quaternion closedMcp = mcp.localRotation;
            Quaternion closedIp = ip.localRotation;
            root.localRotation = Quaternion.Slerp(rootRest, closedRoot, closure);
            mcp.localRotation = Quaternion.Slerp(mcpRest, closedMcp, closure);
            ip.localRotation = Quaternion.Slerp(ipRest, closedIp, closure);
        }
    }
}

