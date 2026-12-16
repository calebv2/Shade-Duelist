using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Hearthring;
using UnityEngine;

namespace ShadeDuelistMod
{
    // The game's own sounds are Wwise emitters and player voices come from the voice mods, so the
    // AudioSource mute in ArenaAcoustics never reached them. This closes the hall both ways: an emitter
    // or a voice is heard only when it and the listener are in the same hall, or both outdoors.
    // Same technique as House Mod's quiet plots (drop the emitter's listener route; the event, its
    // control handle and its end callback stay alive).
    internal static class ArenaSound
    {
        sealed class Emitter { internal Vector3 Position; internal bool Muted; }
        delegate bool SourcePosition(int userId, out Vector3 position, out Quaternion rotation);

        static readonly Dictionary<AkGameObj, Emitter> emitters = new Dictionary<AkGameObj, Emitter>();
        static readonly List<AkGameObj> expired = new List<AkGameObj>();
        static HarmonyLib.Harmony harmony;
        static SourcePosition tavernSource;
        static bool ready, voiceTried, active;
        static int zone;
        static float nextTick;

        /// <summary>The rule itself: zones are 0 outdoors, or a hall's number.</summary>
        internal static bool Separated(int listenerZone, int sourceZone) { return listenerZone != sourceZone; }
        static bool ShouldMute(Vector3 position) { return active && Finite(position) && Separated(zone, ArenaAcoustics.Zone(position)); }
        static bool Finite(Vector3 v) { return !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z)); }

        internal static void Install(HarmonyLib.Harmony h)
        {
            harmony = h;
            try
            {
                Patch("SetPosition", new[] { typeof(Vector3) }, "Positioned", false);
                Patch("SetPositionAndOrientation", new[] { typeof(Vector3), typeof(Vector3), typeof(Vector3) }, "Positioned", false);
                Patch("AttachToTransform", new[] { typeof(Transform) }, "Attached", false);
                Patch("Register", Type.EmptyTypes, "Registered", false);
                Patch("OnDestroy", Type.EmptyTypes, "Unregistered", true);
                ready = true;
                Core.Log("ARENA_SOUND_READY");
            }
            catch (Exception e) { ready = false; Core.Warn("ARENA_SOUND_UNAVAILABLE " + e.Message); }
        }

        static void Patch(string name, Type[] arguments, string callback, bool before)
        {
            var method = AccessTools.DeclaredMethod(typeof(AkGameObj), name, arguments);
            if (method == null) throw new MissingMethodException("AkGameObj." + name);
            var hook = new HarmonyMethod(typeof(ArenaSound), callback);
            harmony.Patch(method, prefix: before ? hook : null, postfix: before ? null : hook);
        }

        // Voice mods: add a playback mute after the provider's own checks. Looked up on the first
        // update, when every mod has loaded.
        static void InstallVoice()
        {
            voiceTried = true;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string provider = assembly.GetName().Name;
                if (provider != "TavernVoice" && provider != "CircuitsVoiceChat") continue;
                try
                {
                    var remote = assembly.GetType(provider + ".RemoteVoice", true);
                    var update = AccessTools.DeclaredMethod(remote, "Update", new[] { typeof(bool) });
                    var userId = AccessTools.DeclaredField(remote, "userId");
                    if (update == null || update.IsStatic || userId == null || userId.IsStatic || userId.FieldType != typeof(int))
                        throw new MissingMethodException(provider + " playback API changed.");
                    bool tavern = provider == "TavernVoice";
                    if (tavern)
                    {
                        var runtime = assembly.GetType(provider + ".VoiceRuntime", true);
                        var source = AccessTools.DeclaredMethod(runtime, "SourcePosition", new[] { typeof(int), typeof(Vector3).MakeByRefType(), typeof(Quaternion).MakeByRefType() });
                        if (source == null) throw new MissingMethodException(provider + " voice-position API changed.");
                        tavernSource = (SourcePosition)Delegate.CreateDelegate(typeof(SourcePosition), source);
                    }
                    harmony.Patch(update, prefix: new HarmonyMethod(typeof(ArenaSound), tavern ? "TavernPlaybackPrefix" : "CircuitPlaybackPrefix") { priority = Priority.Last });
                    Core.Log("ARENA_SOUND_VOICE_READY provider=" + provider);
                }
                catch (Exception e) { Core.Warn("ARENA_SOUND_VOICE_UNAVAILABLE provider=" + provider + " " + e.Message); }
            }
        }

        static void TavernPlaybackPrefix(int ___userId, ref bool __0)
        {
            Vector3 position; Quaternion rotation;
            if (!__0 && active && tavernSource != null && tavernSource(___userId, out position, out rotation) && ShouldMute(position)) __0 = true;
        }

        static void CircuitPlaybackPrefix(int ___userId, ref bool __0)
        {
            Player player;
            if (__0 || !active || !Player.SafeGetPlayer(___userId, out player)) return;
            var controller = player.PlayerController;
            if (controller != null && controller.Head != null && ShouldMute(controller.Head.position)) __0 = true;
        }

        internal static void Update()
        {
            if (!ready) return;
            if (!voiceTried) InstallVoice();
            float now = Time.realtimeSinceStartup;
            if (now < nextTick) return;
            nextTick = now + .15f;
            bool was = active;
            var player = PlayerController.Current;
            var camera = player == null ? null : player.Camera;
            active = ArenaAcoustics.Count > 0 && camera != null;
            zone = active ? ArenaAcoustics.Zone(camera.transform.position) : 0;
            if (active || was) UpdateEmitters();
        }

        static void Positioned(AkGameObj __instance, Vector3 __0)
        {
            if (!ready) return;
            Emitter emitter;
            if (!emitters.TryGetValue(__instance, out emitter)) { emitter = new Emitter(); emitters.Add(__instance, emitter); }
            emitter.Position = __0;
            if (active || emitter.Muted) Apply(__instance, emitter);
        }

        static void Attached(AkGameObj __instance, Transform __0) { if (__0 != null) Positioned(__instance, __0.position); }

        static void Registered(AkGameObj __instance, AKRESULT __result)
        {
            if (!ready || __result != AKRESULT.AK_Success) return;
            Emitter emitter;
            if (__instance.IsAttachedToTransform) Attached(__instance, __instance.TransformAttachedTo);
            else if (active && emitters.TryGetValue(__instance, out emitter)) Apply(__instance, emitter);
        }

        // The native pool unregisters the emitter on release; its listener routing goes with it.
        static void Unregistered(AkGameObj __instance) { emitters.Remove(__instance); }

        static void UpdateEmitters()
        {
            foreach (var entry in emitters)
            {
                if (entry.Key == null) expired.Add(entry.Key);
                else Apply(entry.Key, entry.Value);
            }
            foreach (var emitter in expired) emitters.Remove(emitter);
            expired.Clear();
        }

        static void Apply(AkGameObj source, Emitter state)
        {
            try
            {
                var attached = source.TransformAttachedTo;
                if (source.IsAttachedToTransform && attached != null) state.Position = attached.position;
                // Emitters with their own explicit listener routes are left alone.
                if (!source.IsUsingDefaultListeners) { state.Muted = false; return; }
                bool mute = source.ListenerList.Count == 0 && ShouldMute(state.Position);
                if (state.Muted == mute || !AkSoundEngine.IsInitialized() || !AkSoundEngine.IsGameObjectRegistered(source.gameObject)) return;
                if (mute)
                {
                    if (AkSoundEngine.SetListeners(source.gameObject, null, 0u) == AKRESULT.AK_Success) state.Muted = true;
                }
                else if (AkSoundEngine.ResetListenersToDefault(source.gameObject) == AKRESULT.AK_Success)
                {
                    foreach (var listener in source.ListenerList)
                        if (listener != null) AkSoundEngine.AddListener(source.gameObject, listener.gameObject);
                    state.Muted = false;
                }
            }
            catch (Exception e) { ready = false; Core.Warn("ARENA_SOUND_STOPPED " + e.Message); }
        }
    }
}
