using System;
using System.Collections.Generic;
using System.Linq;
using Alta.Chunks;
using Alta.Inventory;
using Alta.Loot;
using Alta.Networking;
using ATT.Saving;
using MelonLoader;
using UnityEngine;

namespace ShadeDuelistMod {
 internal sealed class ArenaRewards {
  const uint StorageChestHash = 63826;

  sealed class Stack {
   internal readonly Item Item;
   internal readonly PhysicalMaterial Material;
   internal readonly string Slot;
   internal readonly int Left, Right;

   internal Stack(string slot, string name, string material, int left, int right) {
    Slot = slot;
    Left = left;
    Right = right;
    // Resolve from the live registries, so items added by other mods (custom ingots and so on) work too.
    var items = Alta.Inventory.Item.All.Where(i => i && i.name == name).ToArray();
    if (items.Length != 1) {
     var like = Alta.Inventory.Item.All.Where(i => i && i.name != null && i.name.IndexOf(((name ?? "").Trim().Split(' ')[0]), StringComparison.OrdinalIgnoreCase) >= 0)
      .Select(i => i.name).Distinct().Take(6).ToArray();
     throw new InvalidOperationException("Expected one item named \"" + name + "\", found " + items.Length +
      (like.Length > 0 ? " (did you mean: " + string.Join(", ", like) + "?)" : "") + ".");
    }
    Item = items[0];
    var prefab = Item.Prefab;
    var pickup = prefab ? prefab.GetComponent<Pickup>() : null;
    if (!pickup || pickup.Item != Item) throw new InvalidOperationException("Inconsistent item or pickup registration for " + name + ".");
    if (!Item.IsStackable) throw new InvalidOperationException(name + " does not stack, so it cannot go in a chest dock.");
    if (string.IsNullOrEmpty(material)) return;
    var materials = PhysicalMaterial.All.Where(m => m && m.name == material).ToArray();
    if (materials.Length != 1) throw new InvalidOperationException("Expected one material named \"" + material + "\", found " + materials.Length + ".");
    Material = materials[0];
    if (!pickup.PhysicalMaterial) throw new InvalidOperationException(name + " has no material; leave \"material\" out for it.");
    var ingot = Item.Components.OfType<Ingot>().FirstOrDefault();
    if (ingot && ingot.PhysicalMaterial != Material)
     throw new InvalidOperationException(name + " is always " + (ingot.PhysicalMaterial ? ingot.PhysicalMaterial.name : "its own metal") +
      "; use the ingot item made of " + material + " instead.");
   }

   internal bool Matches(Pickup pickup) {
    if (!pickup || pickup.Item != Item) return false;
    return Material == null || (pickup.PhysicalMaterial && pickup.PhysicalMaterial.PhysicalMaterial == Material);
   }
  }

  sealed class Container {
   internal NetworkEntity Root;
   internal PickupDock[] Docks;
   internal readonly Dictionary<PickupDock, Stack> Contents = new Dictionary<PickupDock, Stack>();
  }

  // A spawned chest's docks are embedded entities, and ATT renames those to "<entity id> - <prefab name>"
  // ("0 - Bottom Dock 3"). Only the prefab still carries the bare name. Matching the bare name on the
  // spawned chest is what made every reward fail in 0.3.2 ("Sequence contains no matching element").
  internal static bool IsSlot(PickupDock dock, string slot) {
   return dock && SlotName(dock.name) == slot;
  }
  internal static string SlotName(string name) {
   if (name == null) return null;
   int cut = name.LastIndexOf(" - ", StringComparison.Ordinal);
   return cut >= 0 ? name.Substring(cut + 3) : name;
  }
  static string lastDetail;
  static void Detail(Exception e) {
   var text = e.ToString();
   if (text == lastDetail) return;
   lastDetail = text;
   MelonLogger.Warning("ARENA_CHESTS_DETAIL " + text);
  }

  readonly List<Container> active = new List<Container>(2);
  NetworkEntity pending;
  bool supplied;

  // Loot by difficulty level. Totals over both chests for levels I-V; each chest takes half (the left one any
  // odd one). The table is UserData/ShadeDuelist/hearthring-loot.json, written with these defaults the first time
  // and read again whenever the file changes, so a server owner can set their own loot without a restart.
  internal static readonly int[] DeathSteel = { 0, 1, 2, 3, 4 }, Wedges = { 12, 24, 50, 76, 100 }, Crystals = { 24, 50, 100, 150, 200 },
   PinkDiamond = { 1, 2, 4, 6, 8 }, EmberSteel = { 1, 2, 4, 6, 8 };

  internal sealed class Reward {
   public string item = "", material;
   public int[] perLevel = new int[0];
   public Reward() { }
   internal Reward(string item, string material, int[] perLevel) { this.item = item; this.material = material; this.perLevel = (int[])perLevel.Clone(); }
  }
  internal sealed class LootFile {
   public string help = "Hearthring loot. perLevel = total over both chests for difficulty I, II, III, IV, V. " +
    "item = the item's name (as Prefabulator or the spawn command shows it). material is optional: a material name " +
    "(Redwood, Gold, ...) for items that take one; ingots are their own items ('Gold Ingot'). At most ten docks per chest. " +
    "Saved changes apply to the next win; check them with: shade arena loot";
   public List<Reward> rewards = new List<Reward>();
  }
  static LootFile Defaults() {
   var d = new LootFile();
   d.rewards.Add(new Reward("Death Steel Ingot", "Death Steel", DeathSteel));
   d.rewards.Add(new Reward("Woodcut Wedge", "Redwood", Wedges));
   d.rewards.Add(new Reward("Crystal Gem Blue", null, Crystals));
   d.rewards.Add(new Reward("Pink Diamond Ingot", "Pink Diamond", PinkDiamond));
   d.rewards.Add(new Reward("Ember Steel Ingot", "Ember Steel", EmberSteel));
   return d;
  }
  internal static string LootPath { get { return System.IO.Path.Combine(ShadeFiles.Folder, "hearthring-loot.json"); } }
  static LootFile cached;
  static DateTime cachedStamp;
  static string cachedError;
  internal static List<Reward> Table() {
   var path = LootPath;
   try {
    if (!System.IO.File.Exists(path)) {
     ShadeFiles.WriteAtomic(path, Newtonsoft.Json.JsonConvert.SerializeObject(Defaults(), Newtonsoft.Json.Formatting.Indented));
     MelonLogger.Msg("ARENA_LOOT_FILE written with the default loot: " + path);
    }
    var stamp = System.IO.File.GetLastWriteTimeUtc(path);
    if (cached == null && cachedError == null || stamp != cachedStamp) {
     cachedStamp = stamp;
     cached = null;
     cachedError = null;
     try {
      var file = Newtonsoft.Json.JsonConvert.DeserializeObject<LootFile>(System.IO.File.ReadAllText(path));
      if (file == null || file.rewards == null) throw new InvalidOperationException("no \"rewards\" list");
      foreach (var r in file.rewards) {
       if (r == null || string.IsNullOrEmpty(r.item)) throw new InvalidOperationException("a reward has no \"item\"");
       if (r.perLevel == null || r.perLevel.Length != ArenaLevels.Count) throw new InvalidOperationException(r.item + ": \"perLevel\" needs " + ArenaLevels.Count + " numbers");
       if (r.perLevel.Any(n => n < 0 || n > 10000)) throw new InvalidOperationException(r.item + ": counts must be 0 to 10000");
      }
      cached = file;
      MelonLogger.Msg("ARENA_LOOT_FILE loaded " + file.rewards.Count + " rewards from " + path);
     } catch (Exception e) {
      cachedError = "hearthring-loot.json: " + e.Message;
      MelonLogger.Warning("ARENA_LOOT_FILE " + cachedError);
     }
    }
   } catch (Exception e) {
    if (cached == null) cachedError = "hearthring-loot.json: " + e.Message;
   }
   if (cached == null) throw new InvalidOperationException(cachedError ?? "hearthring-loot.json could not be read");
   return cached.rewards;
  }

  static Stack[] Resolve(int level, out NetworkPrefab chest) {
   chest = PrefabManager.GetPrefab(StorageChestHash);
   if (!chest || chest.name != "Storage Chest" || !chest.GetComponentInChildren<Chest>(true) ||
       chest.GetComponentInChildren<LootModule>(true) || chest.GetComponentInChildren<GeneratedLoot>(true) ||
       chest.GetComponentInChildren<Alta.Inventory.Lock>(true))
    throw new InvalidOperationException("Expected unlocked native Storage Chest 63826 without loot generation.");
   if (!ArenaLevels.Valid(level)) throw new InvalidOperationException("Unknown difficulty level " + level + ".");
   // Docks in a fixed order (bottom row first), each reward taking the next docks that accept it.
   var docks = chest.GetComponentsInChildren<PickupDock>(true).Where(d => d && d.Settings && !d.Settings.IsStackingDisabled)
    .OrderBy(d => SlotName(d.name).StartsWith("Bottom", StringComparison.Ordinal) ? 0 : 1)
    .ThenBy(d => { int n; var parts = SlotName(d.name).Split(' '); return int.TryParse(parts[parts.Length - 1], out n) ? n : 99; })
    .ToList();
   var stacks = new List<Stack>();
   foreach (var r in Table()) {
    int total = r.perLevel[level - 1], left = (total + 1) / 2, right = total / 2;
    if (total <= 0) continue;
    var probe = new Stack(null, r.item, r.material, 0, 0);
    int cap = probe.Item.DockedStackSize;
    if (cap <= 0) throw new InvalidOperationException(r.item + " cannot be stacked in a dock.");
    for (int k = 0; k * cap < left; k++) {
     var dock = docks.FirstOrDefault(d => d.CheckAllowed(probe.Item) == PickupDock.AllowedResult.Ok);
     if (!dock) throw new InvalidOperationException("Not enough chest docks for the level " + level + " loot (stuck at " + r.item + "; each chest has " +
      chest.GetComponentsInChildren<PickupDock>(true).Length + " docks, a dock holds " + cap + " " + r.item + ").");
     docks.Remove(dock);
     stacks.Add(new Stack(SlotName(dock.name), r.item, r.material, Math.Min(cap, left - k * cap), Math.Max(0, Math.Min(cap, right - k * cap))));
    }
   }
   return stacks.ToArray();
  }

  // What a win pays at a level, for the chat ("2 Death Steel Ingot, 50 Redwood Woodcut Wedge and 100 Crystal Gem Blue").
  internal static string Summary(int level) {
   try {
    var parts = Table().Where(r => r.perLevel[level - 1] > 0)
     .Select(r => r.perLevel[level - 1] + " " + (string.IsNullOrEmpty(r.material) || r.item.StartsWith(r.material, StringComparison.OrdinalIgnoreCase) ? "" : r.material + " ") + r.item).ToArray();
    if (parts.Length == 0) return "nothing";
    return parts.Length == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Length - 1).ToArray()) + " and " + parts[parts.Length - 1];
   } catch (Exception e) { return "(loot table error: " + e.Message + ")"; }
  }

  // Console: the loot at every level, and whether the server can actually make it.
  internal static string Report() {
   var lines = new List<string> { "Hearthring loot (" + LootPath + "):" };
   for (int level = 1; level <= ArenaLevels.Count; level++) {
    string state;
    try { NetworkPrefab chest; Resolve(level, out chest); state = "ok"; } catch (Exception e) { state = "PROBLEM: " + e.Message; }
    lines.Add("  " + ArenaLevels.Label(level) + ": " + Summary(level) + " [" + state + "]");
   }
   return string.Join("\n", lines.ToArray());
  }

  // Lines for the log and probes: what each chest gets at a level.
  internal static string Describe(int level) {
   NetworkPrefab chest;
   return string.Join(", ", Resolve(level, out chest).Select(st => st.Item.name + " " + st.Slot + " " + st.Left + "+" + st.Right).ToArray());
  }

  internal bool Validate(out string reason) {
   try {
    NetworkPrefab chest;
    for (int level = 1; level <= ArenaLevels.Count; level++) Resolve(level, out chest);
    reason = null;
    return true;
   } catch (Exception e) {
    reason = e.Message;
    return false;
   }
  }

  internal bool Spawn(Transform left, Transform right, int level, out string reason) {
   if (supplied) {
    reason = "This fight already supplied its rewards.";
    return false;
   }
   if (!NetworkSceneManager.IsServer || SpawnHelper.Manager == null) {
    reason = "Arena rewards require the active ATT server.";
    return false;
   }
   Clear();
   if (active.Count != 0 || pending) {
    reason = "Previous reward cleanup is incomplete.";
    return false;
   }
   try {
    if (!left || !right || left == right)
     throw new InvalidOperationException("Both reward chest markers are required.");
    var leftChunk = LocationChunkHelper.GetBestContaining(left.position);
    var rightChunk = LocationChunkHelper.GetBestContaining(right.position);
    if (!leftChunk || !leftChunk.IsFullyLoaded || !rightChunk || !rightChunk.IsFullyLoaded)
     throw new InvalidOperationException("The reward room must be inside fully loaded ATT chunks.");
    NetworkPrefab chest;
    var stacks = Resolve(level, out chest);
    Fill(chest, stacks, left, leftChunk, true);
    Fill(chest, stacks, right, rightChunk, false);
    supplied = true;
    reason = null;
    return true;
   } catch (Exception e) {
    reason = e.Message;
    Detail(e);
    Clear();
    return false;
   }
  }

  void Fill(NetworkPrefab chest, Stack[] stacks, Transform marker, Chunk chunk, bool left) {
   var box = new Container();
   active.Add(box);
   // Capture the instance before initialization so even a partial native spawn
   // can be rolled back. The hinge is on local -Z, so +Z faces the aisle.
   SpawnHelper.Spawn(chest, SpawnData.DontGenerate, chunk, entity => {
    box.Root = entity;
    entity.transform.SetPositionAndRotation(marker.position, marker.rotation);
    entity.Prefab.SaveMode = SaveMode.Ignore;
   }, entity => entity.Prefab.SaveMode = SaveMode.Ignore);
   if (!box.Root || box.Root.IsBeingDestroyed || box.Root.Prefab.SaveMode != SaveMode.Ignore)
    throw new InvalidOperationException("Could not create a temporary Storage Chest.");
   box.Docks = box.Root.GetComponentsInChildren<PickupDock>(true);
   if (box.Docks.Any(d => d.QuantityStored != 0 || d.DockedPickup))
    throw new InvalidOperationException("A new Storage Chest unexpectedly contained loot.");
   foreach (var stack in stacks) {
    var dock = box.Docks.SingleOrDefault(d => IsSlot(d, stack.Slot));
    if (!dock) throw new InvalidOperationException("The spawned Storage Chest has no " + stack.Slot + ".");
    var count = left ? stack.Left : stack.Right;
    if (count <= 0) continue;
    // Equivalent to SpawnUnchunked but retain a handle if initialization throws.
    pending = SpawnHelper.Manager.SpawnInternal(stack.Item.Prefab.Hash);
    pending.InitializeWithChildrenAsServer(SpawnData.DontGenerate);
    var pickup = pending.CommonPickup;
    if (pickup && pickup.Item == stack.Item && pickup.PhysicalMaterial && stack.Material != null && pickup.PhysicalMaterial.PhysicalMaterial != stack.Material)
     pickup.PhysicalMaterial.SetMaterial(stack.Material);
    if (!stack.Matches(pickup))
     throw new InvalidOperationException("Unexpected spawned item or material for " + stack.Item.name + ".");
    var result = pickup.DockInto(null, dock, count, true);
    if (result != PickupDock.AllowedResult.Ok || pickup.Dock != dock || dock.DockedPickup != pickup ||
        dock.QuantityStored != count || dock.MaxQuantityCurrentlyPossible < count || !stack.Matches(pickup))
     throw new InvalidOperationException("Could not store " + count + " " + stack.Item.name + " in " + stack.Slot + " (" + result + ").");
    box.Contents.Add(dock, stack);
    pending = null;
   }
   // ATT temporarily removes this filter when replacing the remaining stack
   // after a withdrawal. It blocks deposits into occupied AND empty slots.
   foreach (var dock in box.Docks) dock.DockFilter += RejectDeposit;
  }

  static void RejectDeposit(Interactor interactor, Pickup pickup, ref bool allowed) {
   allowed = false;
  }

  internal void Clear() {
   // A failed fill has not yielded to gameplay. Only pending can still be loose.
   if (pending && !pending.IsBeingDestroyed) {
    try {
     if (!pending.CommonPickup || !pending.CommonPickup.Dock) pending.SceneDestroy();
     pending = null;
    } catch (Exception e) { MelonLogger.Warning("Arena reward cleanup failed: " + e.Message); }
   } else pending = null;
   for (int i = active.Count - 1; i >= 0; --i) {
    var box = active[i];
    try {
     if (box.Root && !box.Root.IsBeingDestroyed) {
      if (box.Docks != null) foreach (var dock in box.Docks) {
       if (!dock || dock.QuantityStored <= 0 || !dock.DockedPickup) continue;
       // Never follow the original pickup. Even taking ONE from a stack
       // transfers that entity to the player and leaves a new image in the dock.
       if (dock.DockedPickup.Dock != dock) {
        dock.ClearDocked();
        continue;
       }
       Stack stack;
       if (!supplied || (box.Contents.TryGetValue(dock, out stack) && stack.Matches(dock.DockedPickup)))
        dock.DestroyAmountToEmpty();
       else {
        // Defensive only if another mod bypassed the server-side dock filter.
        dock.UndockAll();
        if (dock.HasDockedPickup) throw new InvalidOperationException("An unrelated item is still docked.");
       }
      }
      box.Root.SceneDestroy();
     }
     active.RemoveAt(i);
    } catch (Exception e) { MelonLogger.Warning("Arena chest cleanup failed: " + e.Message); }
   }
   if (active.Count == 0) supplied = false;
  }
 }
}
