# Guerilla Warfare

**A BepInEx 5 plugin for Ages of Conflict: World War Simulator** - v1.2.0

Occupied land breeds partisan resistance. Every people under occupation fights back in its own
way: raiding garrisons, bleeding the occupier's treasury, wearing down its army and its will to
hold on - until the occupier goes home, the resistance is broken, or both sides are too tired to
continue.

Fully symmetric: when you attack the AI, its people become guerrillas; when the AI attacks you,
your people get the same defence. There is no "player partisan" and "AI partisan".

## Features

- **Guerrilla resistance per (victim, occupier) pair.** Intensity grows with the share of the
  country under occupation, occupied cities and wartime. Periodic raids can liberate tiles,
  drain gold, damage combat efficiency and raise war weariness.
- **Three outcomes**
  - **Victory**: war weariness forces the occupier to make peace; occupied land is returned
    (`ReturnChance`, default 100%).
  - **Defeat**: partisan morale hits zero; the uprising is suppressed for a while. In peacetime
    the occupied land is ceded to the occupier, and there is a chance the nation is turned into
    the occupier's puppet.
  - **Stalemate**: after a long struggle with no progress, a truce is signed and the contested
    land is split - whole connected regions go home or stay, half each.
- **Country Events**: every event appears as a map popup and in the **World Chronicle** with its
  own icon (uprising, raid, sabotage, resistance broken, puppet independence, homeland revived,
  land ceded, stalemate, weariness milestones, faltering morale).
- **Morale**: partisans can lose even while the homeland still exists - suppression, a strong
  army, a rich occupier and failed raids all wear them down.
- **Fallen homeland**: if the nation is destroyed while a resistance is still active, its remnants
  keep fighting - sabotaging the occupier's economy (including the game's own economic slump),
  draining its combat efficiency and holding on. If the occupier later collapses, the homeland
  can **secede and rise again**. Nations that were already annexed or defeated without an active
  resistance never spawn a new insurgency.
- **Annexation is nerfed**: the occupier's AI cannot pay to integrate occupied land while a
  resistance is active there.
- **Puppet unrest**: puppets with low loyalty or autonomy build unrest, burden their liege, and
  can declare an **independence war** and be released.
- **Patchy lands**: contested occupied tiles are drawn as growing patches of the rightful owner's
  colour over the occupier's territory, animated and stable per conflict.

## Installation

1. Install **BepInEx 5 (x64)** for Ages of Conflict.
2. Drop `GuerillaWarfare.dll` into `BepInEx/plugins/`.
3. Start the game. The config is created at `BepInEx/config/aoc.guerillawarfare.cfg`
   (or edit it from the in-game mod menu, F8).

To disable without deleting: rename `GuerillaWarfare.dll` to `GuerillaWarfare.dl` and restart.

## Configuration highlights

| Key | Default | Meaning |
|---|---|---|
| `ExhaustionToDefeat` | 100 | Weariness needed to force the occupier out (lower = faster guerrilla wins) |
| `ExhaustionDecay` / `RaidMemory` | 0.4 / 12 | Weariness the occupier recovers when no raid has succeeded for a while |
| `ReturnChance` | 1.00 | Share of occupied land returned on a guerrilla victory (0-1) |
| `StalemateAfter` | 90 | Seconds before a stalemate can be declared |
| `MoraleSuppressionDrain` | 4.0 | Morale lost per second while the occupier suppresses revolts |
| `PuppetOnDefeatChance` | 0.35 | Chance a broken resistance's nation becomes a puppet |
| `ShowTint` / `PatchSize` | true / 6 | Patchy lands on/off and patch scale |
| `CountryEvents` | true | Popups + World Chronicle entries |

The full list is in `aoc.guerillawarfare.cfg` with descriptions for every key.

## Compatibility

- Tested with **Ages of Conflict v4.5.2**, **BepInEx 5.4.23.6**, 64-bit Windows, alongside a large
  modpack.
- The plugin patches game UI/history/map methods via Harmony and uses reflection into game
  internals. It should be compatible with most mods, but another mod that patches the same
  methods (especially the World Chronicle, map display or nation integration) could conflict.

## Notes

This is an independent fan mod, not affiliated with the developers of Ages of Conflict.
