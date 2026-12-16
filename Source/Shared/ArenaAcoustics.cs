using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Hearthring
{
    /// <summary>
    /// The ring, vestibule, two rooms and two galleries share one acoustic space. A Unity
    /// AudioSource (even a 2D one) is heard only when it and the active
    /// AudioListener are on the same side of every enabled arena boundary.
    /// </summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(1000)]
    public sealed class ArenaAcoustics : MonoBehaviour
    {
        const float Margin = .16f;
        const float ScanInterval = .15f;

        // One registry for all instances prevents two arenas from undoing
        // one another's mutes. Only restore sources that we muted ourselves.
        static readonly List<ArenaAcoustics> arenas = new List<ArenaAcoustics>();
        static readonly HashSet<AudioSource> sources = new HashSet<AudioSource>();
        static readonly HashSet<AudioSource> silenced = new HashSet<AudioSource>();
        static AudioListener[] listeners;
        static float nextScan;

        Matrix4x4 toLocal;
        bool listenerInside;

        /// <summary>Test a world position against the shell and both spectator galleries, in the prefab's local space.</summary>
        public bool Contains(Vector3 worldPoint) => Inside(transform.InverseTransformPoint(worldPoint));

        /// <summary>Which hall a world point is in (1, 2, ...), or 0 for outdoors.</summary>
        public static int Zone(Vector3 worldPoint)
        {
            for (int i = 0; i < arenas.Count; i++)
                if (arenas[i] && Inside(arenas[i].transform.InverseTransformPoint(worldPoint))) return i + 1;
            return 0;
        }
        public static int Count => arenas.Count;

        // One acoustic space: spectators in a gallery hear the duel.
        static bool Inside(Vector3 p) => InShell(p) || InGallery(p);

        internal static bool InShell(Vector3 p)
        {
            if (p.y < -Margin || p.y > 7.7f + Margin) return false;
            float x = Mathf.Abs(p.x), z = Mathf.Abs(p.z);
            if (p.y <= 4.1f + Margin && x <= 2.9f + Margin)
            {
                if (p.z >= -16.2f - Margin && p.z <= -10.8f + Margin) return true;
                if (p.z >= -10.8f - Margin && p.z <= -7.2f + Margin && x <= 2.1f + Margin) return true;
                if (p.z >= 7.2f - Margin && p.z <= 12.6f + Margin) return true;
            }
            // Fold the twelve wall normals into one octant. The largest
            // dot product is the distance along the nearest face normal.
            float major = Mathf.Max(x, z), minor = Mathf.Min(x, z);
            float face = Mathf.Max(major, .8660254f * major + .5f * minor);
            float roof = 7.7f - .5f * Mathf.Max(0, face - 2.4f);
            return face <= 7.2f + Margin && p.y <= roof + Margin;
        }

        /// <summary>
        /// The two spectator galleries beside the airlock, with the doorways
        /// that join them to the start room. They never overlap the shell.
        /// </summary>
        internal static bool InGallery(Vector3 p)
        {
            if (p.y < -Margin || p.y > 3f + Margin) return false;
            float x = Mathf.Abs(p.x);
            if (x > 5.3f + Margin || p.z < -14.6f - Margin) return false;
            // The opening through the start room wall, beyond the room's own margin.
            if (x > 2.9f + Margin && x < 3.322f && p.y <= 2.45f + Margin &&
                p.z >= -14.25f - Margin && p.z <= -12.95f + Margin) return true;
            // Between the start room wall and the outer face of the window bay.
            return x >= 3.322f - Margin && .5f * x - .8660254f * p.z >= 7.72f - Margin;
        }

        void OnEnable()
        {
            arenas.Add(this);
            if (arenas.Count == 1) SceneManager.sceneLoaded += SceneLoaded;
            Rescan();
        }

        void OnDisable()
        {
            arenas.Remove(this);
            if (arenas.Count == 0) Release();
            else Refresh();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Release()
        {
            SceneManager.sceneLoaded -= SceneLoaded;
            foreach (var source in silenced) if (source) source.mute = false;
            silenced.Clear();
            sources.Clear();
            arenas.Clear();
            listeners = null;
        }

        void LateUpdate()
        {
            if (arenas[0] != this) return;
            if (Time.unscaledTime >= nextScan) Rescan();
            else Refresh();
        }

        static void SceneLoaded(Scene scene, LoadSceneMode mode) => Rescan();

        /// <summary>
        /// Call after positioning a new source, before Play or PlayOneShot,
        /// to isolate it immediately without waiting for automatic discovery.
        /// </summary>
        public static void RegisterSource(AudioSource source)
        {
            if (!source || arenas.Count == 0) return;
            sources.Add(source);
            Apply(source, PrepareListener());
        }

        /// <summary>Refresh immediately after adding a listener or a group of sources.</summary>
        public static void Rescan()
        {
            if (arenas.Count == 0) return;
            nextScan = Time.unscaledTime + ScanInterval;
            listeners = FindObjectsOfType<AudioListener>(true);
            sources.RemoveWhere(s => !s);
            silenced.RemoveWhere(s => !s);
            foreach (var source in FindObjectsOfType<AudioSource>(true)) sources.Add(source);
            Refresh();
        }

        static bool PrepareListener()
        {
            foreach (var ear in listeners)
            {
                if (!ear || !ear.isActiveAndEnabled) continue;
                Vector3 position = ear.transform.position;
                foreach (var arena in arenas)
                {
                    arena.toLocal = arena.transform.worldToLocalMatrix;
                    arena.listenerInside = Inside(arena.toLocal.MultiplyPoint3x4(position));
                }
                return true;
            }
            return false;
        }

        static void Refresh()
        {
            bool listening = PrepareListener();
            foreach (var source in sources) if (source) Apply(source, listening);
        }

        static void Apply(AudioSource source, bool listening)
        {
            if (listening)
            {
                Vector3 position = source.transform.position;
                foreach (var arena in arenas)
                {
                    if (arena.listenerInside == Inside(arena.toLocal.MultiplyPoint3x4(position))) continue;
                    if (!source.mute)
                    {
                        source.mute = true;
                        silenced.Add(source);
                    }
                    return;
                }
            }
            if (silenced.Remove(source)) source.mute = false;
        }
    }
}