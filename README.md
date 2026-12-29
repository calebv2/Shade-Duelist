# Shade Duelist & the Hearthring

A Township Tale (PC VR, MelonLoader) mod that adds **the Shade**, a shadow swordsman who duels with sword and
shield, and **the Hearthring**, a sealed twelve-sided duelling hall where players challenge him one at a time for
loot.

You get into the Hearthring through a portal. **This mod is meant to be paired with
[Portal Gun & Portal Doorways](https://github.com/calebv2/Portal-Gun).** The hall has no outside entrance;
a pair of linked portal doorways takes players from your town to the arrival room.

## Requirements

| Mod | Where | Needed for |
|---|---|---|
| MelonLoader | server + every PC | everything |
| SyncLib | server + every PC | the Hearthring hall prefab |
| [Portal Gun](https://github.com/calebv2/Portal-Gun) | server + every PC | getting into the hall |
| Player Armor 0.11.9 or newer | server + every PC (optional) | armor on the Shade; armor lost on a defeat |
| Blight Ripper Armor add-on | server + every PC (optional) | the Shade's default armor set |
| Usable Darksteel | server + every PC (optional) | the look of his default Darksteel longsword |
| Custom Ingots | server (optional) | the default loot table (Death Steel, Pink Diamond, Ember Steel ingots) |

Without Player Armor the Shade simply wears no armor. Without Custom Ingots, set your own loot (see
[Loot](#loot)): the default table names ingots that only exist with it.

## Install

1. Download the latest release.
2. Close the game and the server.
3. Server: rename `ShadeDuelist-Server.dll` to `ShadeDuelist.dll` and put it in the server's `Mods` folder.
4. Every player: rename `ShadeDuelist-Client.dll` to `ShadeDuelist.dll` and put it in their `Mods` folder.

Server and client must run the same version. The hall and the fight moves are checked when a player connects,
and a player on another version cannot enter the hall until they update.

## Setting up the Hearthring with portals

1. Pick an open, flat spot away from town for the hall. Stand where the arrival point should be, facing the
   way the hall should open, and run `shade arena place <your name> [1-5]` (the number is the default
   difficulty, 3 if left out).
2. Walk into the arrival room and place one portal doorway there, for example
   `spawn "<your name>" PortalDoorA`.
3. Go back to town and place the second doorway with the same letter: `spawn "<your name>" PortalDoorA`.
   Doors with the same letter link to each other.
4. Players walk through the town door into the arrival room. After a win, the round pad in the reward room
   sends them back to their respawn point (stand on it for 3 seconds).

See the Portal Gun README for door placement rules (upright, unit scale, clear space in front).

## How a trial works

- One challenger at a time walks into the airlock. The outer gate shuts, the ring gate opens and the Shade is
  waiting.
- **Win:** the reward room opens with two chests. **Each level has its own weekly loot:** a win pays once per
  level every 7 days, so winning level I never holds back loot at level V. Fighting a level again during its
  wait is a **practice rerun**: same duel, same risk, no loot. The board tells you when a level is on its wait.
- **Lose:** you die in the ring. Everything you carried and every Player Armor piece you wore is lost.
- Leaving the airlock or the ring cancels the trial.
- **Viewing booths:** doorways on each side of the arrival room lead to booths with barred windows into the ring.
  Spectators can watch and hear the duel but never take part.
- The hall is sealed: walls can't be climbed, sound doesn't pass in or out, and Pet Companion pets are sent
  back to storage inside.
- Rope arrows from the Zipline Arrow mod don't hold anywhere in the hall or the booths, so nobody can hang
  above the ring out of the Shade's reach.

### Difficulty board

On the right wall of the arrival room, opposite the rules sign, is the **difficulty board** with five rows:
I Novice, II Apprentice, III Standard, IV Veteran, V Master.

- Hold either hand on a row for a moment to pick it. The server tells you the level and what a win pays, and
  that row lights up for you alone.
- Picks are per player. Someone else touching the board only changes their own level. A player who never
  touches it fights at the hall's default level.
- The level locks when the airlock seals. Touching the board after that changes nothing.
- Higher levels make the Shade tougher (27 to 68 clean hits), faster, quicker to react, better at guarding and parrying, and harder hitting. They also pay more loot.

## Loot

The loot table is `UserData/ShadeDuelist/hearthring-loot.json` on the server. It is written with the defaults the
first time the hall needs it, and read again whenever you save it, so no restart is needed. Each entry is one item
with a total for each level, I to V, shared over both chests (the left chest takes any odd one):

```json
{
  "rewards": [
    { "item": "Gold Ingot", "perLevel": [1, 2, 4, 6, 8] },
    { "item": "Woodcut Wedge", "material": "Walnut", "perLevel": [12, 24, 50, 76, 100] },
    { "item": "Crystal Gem Blue", "perLevel": [24, 50, 100, 150, 200] }
  ]
}
```

- `item` is the item's name as Prefabulator or the spawn command shows it.
- `material` is optional, for items that take a material (wedges, planks and so on). Ingots are their own items:
  use `Gold Ingot`, not `Iron Ingot` with a gold material.
- Big counts spill over into more docks. Each chest has ten docks.
- `shade arena loot` lists the loot at every level and says whether the server can make it. A broken file closes
  the hall with the reason until it's fixed.

Default table (needs Custom Ingots):

| Level | Death Steel Ingot | Redwood Woodcut Wedge | Crystal Gem Blue | Pink Diamond Ingot | Ember Steel Ingot |
|---|---|---|---|---|---|
| I Novice | 0 | 12 | 24 | 1 | 1 |
| II Apprentice | 1 | 24 | 50 | 2 | 2 |
| III Standard | 2 | 50 | 100 | 4 | 4 |
| IV Veteran | 3 | 76 | 150 | 6 | 6 |
| V Master | 4 | 100 | 200 | 8 | 8 |

## Fighting the Shade

- **His guard only counts while he's guarding.** A hit that lands while he winds up, swings, recovers or staggers
  always counts.
- **Clean hits beat flailing.** Hits less than 0.8 s apart count for less, so a flurry takes his health no faster
  than proper swings.
- **A braced shield stops his blows, but not forever.** Swing while his blow lands and part of it gets past your
  shield (30% at level I, up to 50% at level V). Blocking also wears your guard down: block too many blows in a row
  and the next one breaks through in full. Ease off for a few seconds to recover it.
- **Hiding behind a shield draws a ground pound.** He jumps and drives his blade into the floor, and the shockwave goes
  under any shield. You have about a second: get more than 3 m away before he lands.
- **A weapon is a weaker guard.** It only turns his light blows, and only when swung hard into his
  blade. Heavy blows (Crown, Leap, Dash cut, Whirl, Rush) go through a weapon guard.
- **He reads you.** He steps around a raised shield, goes under a high guard and over a low one, follows
  side-steppers, runs down players who keep away, blocks most arrows from the front, and lets out a burst of
  energy that throws back anyone who keeps getting behind him.
- **Long weapons don't outreach him.** Against a longsword or spear he presses in close, and a hit from beyond
  his own reach gets answered with a thrust or a gap closer instead of a flinch.
- **His hits slow you**, like the game's own mobs.
- **Armor is not immunity.** At least 40% of each of his blows gets through.

## Leaderboard

With `discord.json` set, the server keeps one Discord message (an embed) as the Hearthring leaderboard and edits it after
every win that changes the standings. Each difficulty level has its own list: the five fastest winners, each with their
best time and their number of wins at that level (practice wins count). It shows names, levels, times and win counts, never loot. It is
built from `hearthring-fights.csv`, so wins from before the leaderboard existed are on it too.

## Shades outside the arena

Shades can also be placed anywhere in the world. A placed Shade guards his post, wakes when a challenger comes
close, and rises again at his post a while after he falls.

## Commands (server console)

| Command | What it does |
|---|---|
| `shade arena status` | Where the hall is and what it's doing. |
| `shade arena place <player> [1-5]` | Put the hall at that player's spot (they stand on the arrival point). |
| `shade arena remove` | Remove the hall while every room and booth is empty. |
| `shade arena appearance <id>` | Give the arena Shade the look and gear of a saved Shade post (0 = default). |
| `shade arena loot` | The loot table at every level, with a check that each level works. |
| `shade arena history [count]` | The latest fights. |
| `shade arena leaderboard [post]` | The leaderboard; `post` puts up a fresh Discord message. |
| `shade place <player> [1-5]` | A new Shade where that player stands, facing where they look. |
| `shade list` | Every post: id, where, mode, health, gear. |
| `shade remove <id>` / `shade move <id> <player>` | Delete a post or move it to a player. |
| `shade set <id> <key> <value>` | `difficulty` 1-5, `health` 0.25-5 (x), `damage` 0-5 (x), `respawn` 10-3600 s, `leash` 4-40 m, `aggro` 2-20 m, `mirror` on/off, `name`, `enabled` on/off, `outfit` challenger/none. |
| `shade sword <id> <item> [metal] [look]` | His weapon: `longsword`, `katana`, `shortsword`, any item name or prefab hash, `default`, `none`. Look: `steel`, `dark`, `shadow`. |
| `shade shield <id> <item> [metal] [look]` | His shield: `shield`, `small`, `rusty`, any item, `default`, `none`. |
| `shade gear <id> <player>` | Copy what a player holds: right hand = weapon, left hand = shield. |
| `shade armor <id> <player or set> [material]` | Player Armor on him: copy an online player, or a set name (`metal`, `leather`, `woodland`, `blight ripper`, ...). Looks only. |
| `shade outfit <id> <player>` | Dress him (as a shadow) in that player's outfit. |
| `shade respawn <id or all>` | Bring him back now. |
| `shade enable` / `shade disable` | All Shades on or off. |
| `shade requiremod on/off` | Whether only players with the client mod can wake and fight him. |
| `shade refdamage <n>` | How much native weapon damage counts as one standard hit (default 2). |
| `shade reload`, `shade status` | Reload posts, show mod status. |
| `shade ghosts`, `shade clearghosts` | List or clean up stray frozen ghost bodies. |

## Files (server, `UserData/ShadeDuelist`)

| File | What it holds |
|---|---|
| `hearthring.json` | Where the hall is and its default level. |
| `hearthring-loot.json` | The loot table. |
| `hearthring-wins.json` | Who has won at each level, when each wait ends, and unclaimed rewards. Delete it (server stopped) to reset everyone. |
| `hearthring-fights.csv` | One line per duel: time, player, result, level, health left, hits. |
| `posts.json` | Placed Shades outside the arena. |
| `discord.json` | Optional: `{ "webhook": "https://discord.com/api/webhooks/..." }` posts each duel's start and result, and keeps one leaderboard message up to date. No file, no posts. |
| `discord.json` `leaderboard` | Optional second address in the same file: the leaderboard goes there instead (its own channel). |
| `leaderboard.json` | Which Discord message is the leaderboard. Delete it to have a new one posted. |

Players can tune the Shade's look in `UserData/ShadeDuelist.cfg` (body colour, glow, rim, view distance, eye
colour, blade trail).

## Building

Needs Unity 2020.3.23f1 (for its C# compiler) and an A Township Tale PC install with MelonLoader and SyncLib.

```powershell
.\Build.ps1 -Game "C:\path\to\A Township Tale"
```

This builds `Output\Client\ShadeDuelist.dll` and `Output\Server\ShadeDuelist.dll`. The hall's geometry is the
asset bundle in `Bundle\hearthring`, embedded in both DLLs. The difficulty board's face is
`Bundle\difficulty-board.png`, painted by `Arena\DifficultyBoard.ps1`.
