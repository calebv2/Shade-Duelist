using System;
using UnityEngine;
using UnityEngine.Events;

namespace Hearthring
{
    public enum ArenaPhase { Ready, Sealing, Admitting, Locking, Fighting, Cleared }

    /// <summary>One self-contained, local encounter. Connect the fighter's defeat to CompleteFight.</summary>
    [DisallowMultipleComponent]
    public sealed class ArenaController : MonoBehaviour
    {
        [Serializable]
        public sealed class LiftGate
        {
            public Transform leaf;
            [Min(2.75f)] public float travel = 2.98f;
            [NonSerialized] public float fraction;
            public void Pose(float u)
            {
                fraction = Mathf.Clamp01(u);
                float t = Mathf.SmoothStep(0f, 1f, fraction);
                leaf.localPosition = new Vector3(0, t * travel, 0);
            }
            public bool Move(bool up, float step)
            {
                float target = up ? 1f : 0f;
                if (fraction != target) Pose(Mathf.MoveTowards(fraction, target, step));
                return fraction == target;
            }
        }

        [Header("Placement")]
        public Transform playerStart, fighterSpawn, teleporterSocket;
        public Transform portalDoor, leftChest, rightChest;
        [Tooltip("After victory, reset once both the arena and reward room are empty.")]
        public bool resetAfterDeparture = true;
        public Transform PlayerStart => playerStart;
        public Transform FighterSpawn => fighterSpawn;
        public Transform TeleporterSocket => teleporterSocket;
        [Header("Gates")]
        public LiftGate outer, inner, exit;
        [Min(.15f)] public float travelSeconds = .92f;
        [Tooltip("Seconds the room must stay occupied with the gate threshold clear.")]
        [Range(0,4)] public float gatherSeconds = .6f;
        [Header("Player detection")]
        [Tooltip("Put this tag on the player collider or one of its ancestors.")]
        public string playerTag = "Player";
        public LayerMask playerLayers = ~0;
        [Tooltip("Optional player root for rigs that have no tagged collider. The root should follow the player's feet.")]
        public Transform trackedPlayer;
        [Header("Encounter callbacks")]
        public UnityEvent onAirlockSealed = new UnityEvent();
        public UnityEvent onAdmissionCancelled = new UnityEvent();
        public UnityEvent onFightStarted = new UnityEvent();
        public UnityEvent onFightCleared = new UnityEvent();
        public UnityEvent onArenaReset = new UnityEvent();
        public ArenaPhase Phase { get; private set; }

        // Server integrations supply one feet transform per connected player.
        // Null preserves the ordinary tagged-collider behaviour in Unity.
        [NonSerialized] public System.Collections.Generic.List<Transform> participants;
        [NonSerialized] public Func<Transform,bool> canEnter;
        [NonSerialized] public Func<bool> opponentReady;
        [NonSerialized] public bool manualTick;
        bool sealedEntry;
        Collider[] contacts = new Collider[32];
        float clearTime;
        Transform admitted;
        public Transform Challenger => admitted;
        void Awake() { Prepare(); }

        void Prepare()
        {
            clearTime = 0;
            admitted = null;
            sealedEntry = false;
            TooManyPlayers = false;
            Phase = ArenaPhase.Ready;
            outer.Pose(1); inner.Pose(0); exit.Pose(0);
        }

        /// <summary>Reset after the players have been returned to the start or removed.</summary>
        [ContextMenu("Reset arena")]
        public void ResetArena()
        {
            if (!Application.isPlaying) return;
            Prepare();
            onArenaReset.Invoke();
        }

        /// <summary>Only accepted after the airlock has closed on the arena side.</summary>
        [ContextMenu("Complete active fight")]
        public void CompleteFight()
        {
            if (!Application.isPlaying || Phase != ArenaPhase.Fighting) return;
            Phase = ArenaPhase.Cleared;
            onFightCleared.Invoke();
        }

        // A rig may have a capsule, head and two hands. Count its outermost
        // tagged ancestor once, even when several of those shapes overlap.
        Transform Identity(Transform t)
        {
            Transform owner = null;
            for (; t; t=t.parent)
            {
                if (t == trackedPlayer) return trackedPlayer;
                if (t.CompareTag(playerTag)) owner = t;
            }
            return owner;
        }

        // Returns 0, 1 or 2 (two or more), without allocations after warm-up.
        // Spectators in a gallery or its doorway never count for any region.
        int CountPlayers(Vector3 center, Vector3 half, out Transform first, bool ring = false)
        {
            first = null;
            if (participants != null)
            {
                var region=new Bounds(center,2*(half+new Vector3(.30f,.18f,.30f)));
                foreach(var t in participants)
                {
                    if(!t)continue;
                    var feet=transform.InverseTransformPoint(t.position);
                    if(!region.Contains(feet)||ArenaAcoustics.InGallery(feet)||(ring&&!ArenaAcoustics.InShell(feet)))continue;
                    if(first && t!=first)return 2;
                    first=t;
                }
                return first?1:0;
            }
            if (trackedPlayer)
            {
                var pos = transform.InverseTransformPoint(trackedPlayer.position);
                if (new Bounds(center, 2 * (half + new Vector3(.32f, .15f, .32f))).Contains(pos) && !ArenaAcoustics.InGallery(pos) && (!ring || ArenaAcoustics.InShell(pos))) first = trackedPlayer;
            }
            var scale = transform.lossyScale;
            var extents = Vector3.Scale(half, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            int count;
            do
            {
                count = Physics.OverlapBoxNonAlloc(transform.TransformPoint(center), extents, contacts,
                    transform.rotation, playerLayers, QueryTriggerInteraction.Ignore);
                if (count < contacts.Length) break;
                Array.Resize(ref contacts, contacts.Length * 2);
            } while (true);
            for (int i=0; i<count; ++i)
            {
                var owner=Identity(contacts[i].transform);
                if (!owner) continue;
                // A player outside a diagonal wall can still overlap the query box.
                var middle = transform.InverseTransformPoint(contacts[i].bounds.center);
                if (ArenaAcoustics.InGallery(middle) || (ring && !ArenaAcoustics.InShell(middle))) continue;
                if (first && first != owner) return 2;
                first=owner;
            }
            return first ? 1 : 0;
        }
        bool AtDoor(float z) => CountPlayers(new Vector3(0,1.45f,z), new Vector3(1.65f,1.6f,.52f), out _) > 0;
        int InLock(out Transform who) => CountPlayers(new Vector3(0,1.55f,-9f), new Vector3(2.15f,1.7f,1.5f), out who);
        bool InRing() => CountPlayers(new Vector3(0,1.6f,0), new Vector3(7.15f,1.8f,6.55f), out var who, true) == 1 && who == admitted;
        public bool TooManyPlayers { get; private set; }
        float elapsed;
        bool Gathered(bool ready)
        {
            clearTime = ready ? clearTime + elapsed : 0f;
            if (!ready || clearTime < gatherSeconds) return false;
            clearTime = 0;
            return true;
        }

        void FixedUpdate() { if(!manualTick) Tick(Time.fixedDeltaTime); }

        void CancelAdmission()
        {
            clearTime=0;
            sealedEntry=false;
            admitted=null;
            Phase=ArenaPhase.Ready;
            inner.Pose(0);
            onAdmissionCancelled.Invoke();
        }

        public void Tick(float seconds)
        {
            elapsed=Mathf.Clamp(seconds,0,.15f);
            float step = elapsed / Mathf.Max(.15f, travelSeconds);
            Transform who = null;
            int occupants = 0;
            if (Phase != ArenaPhase.Fighting && Phase != ArenaPhase.Cleared)
                occupants = InLock(out who);
            TooManyPlayers = occupants > 1;
            switch (Phase)
            {
                case ArenaPhase.Ready:
                    outer.Move(true, step);
                    if (who != admitted || occupants != 1)
                    {
                        admitted = occupants == 1 ? who : null;
                        clearTime = 0;
                    }
                    if (Gathered(outer.fraction == 1 && occupants == 1 && !AtDoor(-10.8f) && (canEnter==null || canEnter(who))))
                        Phase = ArenaPhase.Sealing;
                    break;
                case ArenaPhase.Sealing:
                    // Backing out or a second player in the threshold reopens this side.
                    if (occupants != 1 || who != admitted || (outer.fraction>0 && AtDoor(-10.8f)))
                    {
                        CancelAdmission();
                        outer.Move(true, step);
                    }
                    else if (outer.Move(false, step))
                    {
                        if(!sealedEntry){sealedEntry=true;onAirlockSealed.Invoke();}
                        if(Phase==ArenaPhase.Sealing && (opponentReady==null || opponentReady()))
                            Phase=ArenaPhase.Admitting;
                    }
                    break;
                case ArenaPhase.Admitting:
                    if (occupants>1 && !AtDoor(-7.2f)) { CancelAdmission(); break; }
                    if (inner.Move(true, step) && Gathered(occupants == 0 && !AtDoor(-7.2f) && InRing()))
                        Phase = ArenaPhase.Locking;
                    break;
                case ArenaPhase.Locking:
                    if (occupants>1 && !AtDoor(-7.2f)) { CancelAdmission(); break; }
                    if (AtDoor(-7.2f) || occupants > 0 || !InRing())
                    {
                        Phase = ArenaPhase.Admitting;
                        inner.Move(true, step);
                    }
                    else if (inner.Move(false, step))
                    {
                        Phase = ArenaPhase.Fighting;
                        onFightStarted.Invoke();
                    }
                    break;
                case ArenaPhase.Cleared:
                    if (!exit.Move(true, step) || !resetAfterDeparture) break;
                    // Waiting players in the start room do not keep the previous round alive.
                    bool empty = CountPlayers(new Vector3(0,2.3f,0),new Vector3(7.25f,2.5f,7.25f),out _,true) == 0
                        && CountPlayers(new Vector3(0,2,9.9f),new Vector3(2.94f,2.25f,2.78f),out _) == 0
                        && InLock(out _) == 0;
                    clearTime = empty ? clearTime + elapsed : 0;
                    if (clearTime > 1.25f) ResetArena();
                    break;
            }
        }
    }
}