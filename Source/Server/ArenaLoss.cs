using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Alta.Character;
using Alta.Inventory;
using Alta.Networking;
using Alta.PlayerStates;
using HarmonyLib;
using UnityEngine;

namespace ShadeDuelistMod
{
    // One registration per live duel. No player IDs, save files or area searches.
    internal sealed class ArenaLoss
    {
        static readonly Dictionary<Player, ArenaLoss> active = new Dictionary<Player, ArenaLoss>();
        static bool installed;
        internal static bool Available => installed;
        Player player;
        PlayerCharacter character;
        bool requested, dead, dropped;
        int armorRemoved;
        float requestedAt;
        int restoredFrame = -1;
        NetworkEntity restoredLeft, restoredRight;
        readonly HashSet<Pickup> carried = new HashSet<Pickup>();
        readonly Dictionary<Pickup, uint> released = new Dictionary<Pickup, uint>();
        internal bool DeleteDeathDrops = true;
        internal bool CleanupComplete { get; private set; } = true;

        internal static void Install(HarmonyLib.Harmony harmony)
        {
            if (installed) return;
            try
            {
                // Keep the game's own drop, save and respawn order. Only the
                // local bool on the registered player's death stack is changed.
                var death = AccessTools.DeclaredMethod(typeof(DeadState), "OnActivate");
                var drop = AccessTools.DeclaredMethod(typeof(DeadState), "DropPickups");
                var hands = AccessTools.DeclaredMethod(typeof(DownedState), "LoadInteractablesOnStateExit");
                if (death == null || drop == null || hands == null ||
                    AccessTools.Field(typeof(DownedState), "wasRevived") == null ||
                    AccessTools.Field(typeof(DownedState), "leftInteractorEntity") == null ||
                    AccessTools.Field(typeof(DownedState), "rightInteractorEntity") == null)
                    throw new MissingMemberException("ATT death inventory layout changed");
                harmony.Patch(hands, postfix: Hook(nameof(HandsRestored)));
                harmony.Patch(drop, transpiler: Hook(nameof(TrackUndock)), postfix: Hook(nameof(DropFinished)));
                harmony.Patch(death, transpiler: Hook(nameof(ChooseDeathPolicy)));
                installed = true;
            }
            catch (Exception e) { Core.Warn("ARENA_LOSS_DISABLED " + e.Message); }
        }

        static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(ArenaLoss), name);

        static IEnumerable<CodeInstruction> ChooseDeathPolicy(IEnumerable<CodeInstruction> instructions)
        {
            int count = 0;
            foreach (var op in instructions)
            {
                yield return op;
                var m = op.operand as MethodInfo;
                if (m == null || m.Name != "get_DropAllOnDeath" || m.ReturnType != typeof(bool) ||
                    m.DeclaringType.FullName != "Alta.Utilities.ServerSettings") continue;
                ++count;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ArenaLoss), nameof(DeathPolicy)));
            }
            if (count != 1) throw new InvalidOperationException("Unexpected ATT death setting reads");
        }

        static IEnumerable<CodeInstruction> TrackUndock(IEnumerable<CodeInstruction> instructions)
        {
            int count = 0;
            foreach (var op in instructions)
            {
                yield return op;
                var m = op.operand as MethodInfo;
                if (m == null || m.Name != "UndockAll" || m.DeclaringType != typeof(PickupDock) ||
                    m.ReturnType != typeof(Pickup)) continue;
                ++count;
                // A stacked dock can return a newly created pouch. Use its
                // actual return value, never a guess based on item type or range.
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ArenaLoss), nameof(Undocked)));
            }
            if (count != 1) throw new InvalidOperationException("Unexpected ATT death dock releases");
        }

        bool Connected()
        {
            if (!NetworkSceneManager.IsServer || player == null || player.IsBeingDestroyed ||
                !Player.AllPlayers.Contains(player) || character == null || player.PlayerController != character ||
                character.Entity == null || character.Entity.IsBeingDestroyed || player.StateManager == null) return false;
            var c = player.ConnectionToRemotePlayer;
            return player.IsLocalPlayer || (c != null && c.IsApproved && !c.IsDisposed);
        }

        static ArenaLoss For(PlayerStateBase state)
        {
            ArenaLoss a;
            return installed && state.Player != null && active.TryGetValue(state.Player, out a) &&
                a.DeleteDeathDrops && a.Connected() && a.player.StateManager.CurrentState == state ? a : null;
        }

        internal bool Begin(Player challenger, out string reason)
        {
            reason = null;
            if (!CleanupComplete) { reason = "A duel is already active."; return false; }
            if (!installed && DeleteDeathDrops) { reason = "Arena loss hooks unavailable."; return false; }
            player = challenger;
            character = player != null ? player.PlayerController as PlayerCharacter : null;
            if (!Connected() || !character.IsAlive || character.IsDowned ||
                character.Health == null || character.Health.Health <= 0 || active.ContainsKey(player))
            {
                reason = "Challenger unavailable or already engaged.";
                Cancel();
                return false;
            }
            try { Snapshot(); }
            catch (Exception e) { reason = "Cannot inspect carried gear: " + e.Message; Cancel(); return false; }
            active.Add(player, this);
            Player.OnPlayerRemoved += Removed;
            CleanupComplete = false;
            return true;
        }

        void Removed(Player who) { if (ReferenceEquals(who, player)) Cancel(); }

        // Refresh immediately before release. Anything put away or handed to
        // someone else during the duel is absent from the final snapshot.
        void Snapshot()
        {
            carried.Clear();
            var left = character.LeftController.Interactor.InteractingWith as Pickup;
            var right = character.RightController.Interactor.InteractingWith as Pickup;
            if (left != null) carried.Add(left);
            if (right != null) carried.Add(right);
            foreach (var part in character.Entity.Prefab.Embedded)
            {
                if (part == null) continue;
                var dock = part.GetComponent<PickupDock>();
                if (dock != null && dock.HasDockedPickup) carried.Add(dock.DockedPickup);
            }
        }

        static void HandsRestored(DownedState __instance, bool ___wasRevived,
            NetworkEntity ___leftInteractorEntity, NetworkEntity ___rightInteractorEntity)
        {
            // DownedState can unload both hand objects and restore new roots
            // immediately before DeadState starts. Revival never authorizes a loss.
            if (___wasRevived) return;
            var a = For(__instance);
            if (a == null) return;
            a.restoredFrame = Time.frameCount;
            a.restoredLeft = ___leftInteractorEntity;
            a.restoredRight = ___rightInteractorEntity;
        }

        static bool DeathPolicy(bool normal, DeadState state)
        {
            var a = For(state);
            if (a == null) return normal;
            a.dead = true;
            try
            {
                a.Snapshot();
                if (a.restoredFrame == Time.frameCount)
                {
                    a.RememberHand(a.restoredLeft);
                    a.RememberHand(a.restoredRight);
                }
            }
            catch (Exception e) { Core.Warn("ARENA_LOSS_SNAPSHOT " + e.Message); }
            return true;
        }

        void RememberHand(NetworkEntity root)
        {
            if (root == null || root.IsBeingDestroyed) return;
            var p = root.CommonPickup ?? root.GetComponent<Pickup>();
            if (p != null) carried.Add(p);
        }

        static Pickup Undocked(Pickup item, DeadState state)
        {
            var a = For(state);
            if (item != null && a != null && a.dead) a.carried.Add(item);
            return item;
        }

        static void DropFinished(DeadState __instance)
        {
            var a = For(__instance);
            if (a == null || !a.dead) return;
            foreach (var p in a.carried)
            {
                try
                {
                    if (!Loose(p)) continue;
                    a.released.Add(p, p.Entity.Identifier);
                    p.InteractionStarted += a.Claimed;
                    p.Docked += a.Stored;
                }
                catch (Exception e) { Core.Warn("ARENA_LOSS_UNVERIFIED " + e.Message); }
            }
            // 0.4.8: take the armor here, inside the game's own death step. Right after this the game saves
            // the player, and the respawned body is loaded from that save. Armor removed any later (0.4.7
            // and older did it on the next update) was already in the save and came back on respawn.
            a.armorRemoved = a.StripArmor();
            Core.Log("ARENA_LOSS_ARMOR_TAKEN pieces=" + a.armorRemoved + " (before the death save)");
            a.dropped = true;
        }

        // A pickup claimed or stored after release is excluded permanently,
        // even if someone lets it go again before the next server update.
        void Claimed(Interactable item, Interactor hand) { if (item is Pickup p) Forget(p); }
        void Stored(Interactor hand, Pickup item, PickupDock dock) { Forget(item); }
        void Forget(Pickup p)
        {
            if (p == null || !released.Remove(p)) return;
            p.InteractionStarted -= Claimed;
            p.Docked -= Stored;
        }

        static bool Loose(Pickup p)
        {
            if (p == null || p.IsDocked || p.IsInteractedWith || p.IsEnvironmental || p.IsCraftedChild) return false;
            var e = p.Entity;
            return e != null && e.IsInitialized && !e.IsBeingDestroyed && e.Parent == null &&
                (e.PrefabRoot == null || e.PrefabRoot == e) && !(e is Player) && e.GetComponent<PlayerController>() == null;
        }

        internal bool Defeated => !CleanupComplete && Connected() &&
            (dead || player.StateManager.CurrentStateType == PlayerStateType.Dead ||
             (character.IsDowned && player.StateManager.CurrentStateType == PlayerStateType.Downed));

        internal void FinishLoss()
        {
            if (requested || !Defeated) return;
            requested = true;
            requestedAt = Time.realtimeSinceStartup;
            // ATT's own early-respawn path. A stock zero-duration downed
            // window can already have completed this transition synchronously.
            if (!dead && character.IsAlive && character.IsDowned &&
                player.StateManager.CurrentStateType == PlayerStateType.Downed)
                character.Health.OnKilled();
        }

        internal void Tick()
        {
            if (CleanupComplete) return;
            if (!Connected()) { Cancel(); return; }
            if (!requested) return;
            if (player.StateManager.CurrentStateType != PlayerStateType.Dead || character.IsAlive)
            {
                if (Time.realtimeSinceStartup - requestedAt >= 2f)
                {
                    Core.Warn("ARENA_LOSS_UNCONFIRMED No inventory cleanup.");
                    Cancel();
                }
                return;
            }
            int removed = 0;
            try
            {
                if (!DeleteDeathDrops) return;
                if (!dead || !dropped) { Core.Warn("ARENA_LOSS_UNCONFIRMED No verified death drops."); return; }
                foreach (var p in new List<Pickup>(released.Keys))
                {
                    try
                    {
                        uint id;
                        if (!Connected() || !released.TryGetValue(p, out id) || !Loose(p) || p.Entity.Identifier != id) continue;
                        var e = p.Entity;
                        Forget(p);
                        e.SceneDestroy();
                        if (e == null || e.IsBeingDestroyed) ++removed;
                    }
                    catch (Exception ex) { Core.Warn("ARENA_LOSS_RELEASE " + ex.Message); }
                }
                Core.Log("ARENA_LOSS Cleared " + removed + " confirmed death drops and " + armorRemoved + " worn armor pieces.");
            }
            finally { Cancel(); }
        }

        // Worn armor is lost with the rest. Player Armor (optional) keeps each worn piece as a real item in
        // a dock on a harness entity under the player, which ATT's own death drop never touches. Each piece
        // is released the way a hand would take it off (so Player Armor sees it go) and then destroyed.
        int StripArmor()
        {
            int n = 0;
            try
            {
                // Children is a live view; copy it first so destroying pieces cannot break the walk.
                foreach (var child in new List<NetworkEntity>(character.Entity.Children))
                {
                    if (child == null) continue;
                    PickupDock[] docks = null;
                    foreach (var c in child.GetComponents<MonoBehaviour>())
                    {
                        if (c == null || c.GetType().FullName != "PlayerArmorMod.ArmorHarness") continue;
                        var f = c.GetType().GetField("Docks");
                        docks = f != null ? f.GetValue(c) as PickupDock[] : null;
                        break;
                    }
                    if (docks == null) continue;
                    foreach (var dock in docks)
                    {
                        if (dock == null || !dock.HasDockedPickup) continue;
                        try
                        {
                            var piece = dock.UndockAll();
                            var e = piece != null ? piece.Entity : null;
                            if (e == null || e.IsBeingDestroyed) continue;
                            e.SceneDestroy();
                            ++n;
                        }
                        catch (Exception ex) { Core.Warn("ARENA_LOSS_ARMOR " + ex.Message); }
                    }
                }
            }
            catch (Exception ex) { Core.Warn("ARENA_LOSS_ARMOR " + ex.Message); }
            return n;
        }

        internal void Cancel()
        {
            Player.OnPlayerRemoved -= Removed;
            ArenaLoss registered;
            if (!ReferenceEquals(player, null) && active.TryGetValue(player, out registered) && registered == this)
                active.Remove(player);
            foreach (var p in new List<Pickup>(released.Keys)) Forget(p);
            released.Clear();
            carried.Clear();
            restoredFrame = -1;
            restoredLeft = restoredRight = null;
            player = null;
            character = null;
            dead = dropped = requested = false;
            armorRemoved = 0;
            CleanupComplete = true;
        }
    }
}