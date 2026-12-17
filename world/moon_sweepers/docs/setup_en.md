# Moon Sweepers setup guide

## Requirements

- Moon Sweepers (Steam app 5335510), current build (Unity 6000.6 / IL2CPP metadata v108).
- [BepInEx 6.0.0-be.791, Unity.IL2CPP win-x64](https://builds.bepinex.dev/projects/bepinex_be/791).
- The [MoonSweepers.ModEngine patcher](https://www.nexusmods.com/moonsweepers/mods/9) (BepInEx cannot read
  metadata v108 without it).
- Python 3.12 with this apworld installed in Archipelago's `worlds/` folder.

## Install

1. Extract BepInEx into the game root.
2. Extract the patcher so the DLL is at
   `<game>\BepInEx\patchers\MoonSweepers.ModEngine\MoonSweepers.ModEngine.dll`.
3. Put `MoonSweepers.AP.dll` in `<game>\BepInEx\plugins\MoonSweepers.AP\`.
4. Run the game once. BepInEx logs `Chainloader startup complete`; interop is regenerated automatically.

## Play

1. Generate a seed with `Moon Sweepers` as the game.
2. Start `MoonSweepersClient` from the Archipelago Launcher, or run:
   `python -m worlds.moon_sweepers.client --connect <host>:<port> --name <slot> --bridge <game>\BepInEx\config\moon_ap --nogui`
3. Start or load the save for that slot. The plugin writes `status.json` in the active session folder and queues existing checks.
4. Sectors you finish, flags you raise, sites you survey, achievements and shop purchases are sent as checks.
   Money and upgrades arrive as items and are applied automatically.

New seeds default to count-based sector milestones. `count_sector_goal: 690` and `count_sector_sample: 3`
award 230 checks at 3, 6, ... 690 cleaned sectors, regardless of sector IDs. Initially empty sectors do not
advance these checks. `sector_check_mode` can also be `physical`, `both`, or `neither`; physical checks use
their own `physical_sector_goal` and `physical_sector_sample`. `goal_sectors` independently controls victory.
The updated world and plugin are both required for version-7 slots; older slots keep their original behavior.

One milestone starts in normal logic, with at least one more per received progression item copy until the cap
and quadratic growth later. Universal Tracker can show the next five milestones as yellow/difficult without
making them reachable for generation. The tracker restores the original slot's options automatically.

New seeds include model-specific vehicle upgrade items/checks for the five visible vehicles. Early receipts
stay in the item journal and apply when that model is owned; they establish minimum tiers without charging
the wallet. Install both components and regenerate to enable these new locations. Keep `items.jsonl` in backups.

Slot-data version 4 introduced the split between shop checks and upgrade effects. Purchasing a shuffled offer
spends money and sends its location only; receiving its item grants the effect for free without sending a check.
Shop tiers follow purchased locations, while native branch prerequisites, container tools and vehicle ownership
follow real received effects. Dependent receipts remain pending until their tool/vehicle/garage is available.
Equip received tools from inventory. Uncatalogued gear and buildings retain vanilla behavior.
After buying a model's vehicle check and receiving its vehicle item, extra copies can be purchased normally.
Install both updated components, generate a new seed and use a fresh save; pre-version-4 seeds retain additive shops.

Version-5 seeds add `shuffle_tools: false` by default. Brushes are ordinary cash purchases and immediately
usable; buying one still sends its AP check. The five brush items are replaced with money filler.
Containers, tree effects and vehicles remain shuffled; actual container grants still wait for tool ownership.
Set `shuffle_tools: true` to shuffle base tools. Install both updated components and regenerate;
version-4 and older seeds retain shuffled tools.

With tools shuffled, logic conservatively follows the supply-wall brush chain through Nail Brush, Hand Brush, Household Broom,
Wide Broom and Extra Wide Broom. Tool checks require earlier brush receipts, and container checks require their
own tool and the earlier brushes. All vehicle checks additionally require the first three brush items, ensuring
access to the unshuffled Build Tool and garage construction. Updating the world cannot repair item placements
in an already-generated circular seed; regenerate to apply this correction.
With tools unshuffled, logic assumes brushes and the Build Tool can be bought with farmable cash;
model-specific vehicle upgrades still require their vehicle item.

## Bridge folder

The client selects `sessions\<session-id>\` using the server's seed name, team and numeric slot, and writes
`active.json` in the shared bridge root. Changing server address or port does not change the session. Reconnects
resume the same state; other seeds or slots have separate queues and offsets. The plugin follows the active
session automatically.

The plugin and client exchange four files in that session folder:

- `checks.jsonl` — plugin → client (checks and goal).
- `items.jsonl` — client → plugin (received items).
- `slot.json` — client → plugin (goal, grants, purchase names).
- `status.json` — plugin → client (progress).

If the game folder is not writable by the client, point `BepInEx\config\moon_ap_path.txt` at a writable folder
(for example the repository's `bridge/` folder) and pass the same folder to `--bridge`.

To switch slots, save and return to the main menu, reconnect the client, then load the corresponding save.
Bridge sessions do not switch game saves for you. Offsets belong to the AP identity, not to individual saves.

When upgrading, install both the new plugin and world. Old bridge files at the root are preserved but not imported:
their seed identity is unknown. Use a fresh save for a new run, or deliberately migrate backed-up state when resuming
an old run to avoid replaying already-received items.
