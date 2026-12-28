using System.Collections.Generic;
using HawkNetworking;
using UnityEngine;

namespace CheatsMenu
{
    /// <summary>
    /// Finds room for a big spawn. Vanilla puts the pivot max(6, size.z) in front of the player and size.y up, where the size
    /// is the world-axis box: a long boat spawned facing east counts as narrow and lands on the player, and nothing looks at the
    /// ground, so on a slope it starts inside the hill. This runs right after vanilla's own placement, in the same frame, and
    /// moves vehicles and anything over <see cref="BigSize"/> to a spot where the whole box is free, in front of the
    /// player if possible, just above the ground or the water. Small props stay where vanilla puts them.
    /// </summary>
    internal static class SpawnPlacement
    {
        private const float BigSize = 3f;       // m, the longest side from which a prop is placed here
        private const float MinGap = 2.5f, MaxGap = 6f;   // m between the player and the near end; more for a wide hull, which rolls
        private const float MinPivot = 6f;      // m from the player to the pivot, as in vanilla
        private const float Above = 0.3f;       // m over the surface, so it settles instead of dropping
        private const float MaxDrop = 40f;      // m to look down for a surface; with none it falls, as in vanilla

        // Lowest first; at each height ahead, then to the sides, then behind; and each of those a little farther out.
        private static readonly float[] Rises = { 0f, 1.5f, 3f, 5f, 8f, 12f, 18f, 25f };
        private static readonly float[] Turns = { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };
        private static readonly float[] Extra = { 0f, 4f, 8f };

        /// <summary>Moves a big spawn to a free spot. False when there's none near the player (it stays at vanilla's spot).</summary>
        internal static bool Place(HawkNetworkBehaviour spawned, PlayerController requester)
        {
            if (!spawned || !requester) return true;
            var player = requester.GetPlayerTransform();
            if (!player) return true;
            var root = spawned.transform;
            if (!Measure(root, out var centre, out var half, out int mask)) return true;
            if (!spawned.GetComponent<PlayerVehicle>() && Mathf.Max(half.x, half.y, half.z) * 2f < BigSize) return true;

            var ch = requester.GetPlayerCharacter();
            var move = ch ? ch.GetPlayerCharacterMovement() : null;
            var feet = move ? move.GetCenterFeetPosition() : Vector3.zero;
            if (feet == Vector3.zero) feet = player.position;
            var eyes = feet + Vector3.up * 1.5f;
            var ahead = Vector3.ProjectOnPlane(player.forward, Vector3.up);   // a knocked-out player's forward can point anywhere
            var facing = ahead.sqrMagnitude > 0.01f ? Quaternion.LookRotation(ahead) : Quaternion.identity;
            float dist = Mathf.Max(MinPivot, Mathf.Clamp(2f + half.x, MinGap, MaxGap) + half.z - centre.z);

            foreach (float rise in Rises)
                foreach (float turn in Turns)
                    foreach (float extra in Extra)
                    {
                        var rot = facing * Quaternion.Euler(0f, turn, 0f);
                        var mid = feet + rot * new Vector3(centre.x, 0f, dist + extra + centre.z);
                        mid.y = feet.y + Above + rise + half.y;
                        if (!Fits(root, ch, eyes, ref mid, half, rot, mask)) continue;
                        Move(root, mid - rot * centre, rot);
                        return true;
                    }
            return false;
        }

        // The box around the solid colliders in the vehicle's own axes (centre relative to the pivot), and the layers they hit.
        private static bool Measure(Transform root, out Vector3 centre, out Vector3 half, out int mask)
        {
            centre = half = Vector3.zero;
            mask = 0;
            bool any = false;
            var box = new Bounds();
            var layers = new HashSet<int>();
            var was = root.rotation;
            root.rotation = Quaternion.identity;   // Collider.bounds is along the world's axes
            Physics.SyncTransforms();
            try
            {
                foreach (var c in root.GetComponentsInChildren<Collider>())
                {
                    if (!c.enabled || c.isTrigger) continue;   // a disabled one reports an empty box at the world's origin
                    if (any) box.Encapsulate(c.bounds); else { box = c.bounds; any = true; }
                    layers.Add(c.gameObject.layer);
                }
                centre = box.center - root.position;
                half = box.extents;
            }
            finally
            {
                root.rotation = was;
                Physics.SyncTransforms();
            }
            for (int l = 0; l < 32; l++)
                foreach (int mine in layers)
                    if (!Physics.GetIgnoreLayerCollision(mine, l)) { mask |= 1 << l; break; }
            return any;
        }

        // Free at this spot, in sight of the player (a box wholly under the terrain touches nothing, but the hill is in the way),
        // and, once lowered onto the ground or the water, not on top of a player or a vehicle.
        private static bool Fits(Transform root, PlayerCharacter ch, Vector3 eyes, ref Vector3 mid, Vector3 half, Quaternion rot, int mask)
        {
            if (!Free(root, mid, half, rot, mask)) return false;
            var way = mid - eyes;
            foreach (var h in Physics.RaycastAll(eyes, way.normalized, way.magnitude, mask, QueryTriggerInteraction.Ignore))
                if (!h.collider.transform.IsChildOf(root) && !(ch && h.collider.transform.IsChildOf(ch.transform))) return false;

            float bottom = mid.y - half.y, surface = float.NegativeInfinity;
            Collider under = null;
            foreach (var h in Physics.BoxCastAll(mid, half * 0.98f, Vector3.down, rot, MaxDrop, mask, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.transform.IsChildOf(root)) continue;
                float y = bottom - h.distance;
                if (y > surface) { surface = y; under = h.collider; }
            }
            if (Teleport.WaterAt(mid.x, mid.z, surface, out float water, out _) && water <= mid.y + half.y) { surface = water; under = null; }
            if (float.IsNegativeInfinity(surface)) return true;   // nothing below: it falls, as in vanilla
            if (under && (under.GetComponentInParent<PlayerCharacter>() || under.GetComponentInParent<PlayerVehicle>())) return false;
            mid.y = surface + Above + half.y;
            return Free(root, mid, half, rot, mask);
        }

        private static bool Free(Transform root, Vector3 mid, Vector3 half, Quaternion rot, int mask)
        {
            foreach (var c in Physics.OverlapBox(mid, half, rot, mask, QueryTriggerInteraction.Ignore))
                if (!c.transform.IsChildOf(root)) return false;
            return true;
        }

        internal static void Move(Transform root, Vector3 position, Quaternion rotation)
        {
            root.SetPositionAndRotation(position, rotation);
            foreach (var body in root.GetComponentsInChildren<Rigidbody>())
            {
                if (body.isKinematic) continue;
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            Physics.SyncTransforms();
        }
    }
}
