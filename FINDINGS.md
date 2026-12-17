# Moon Sweepers + Archipelago — findings and status

Date: 2026-10-30. Status: **working prototype**. Game build: Unity 6000.6.0f1, IL2CPP metadata v108,
namespace `MoonCleaners`; Steam app 5335510.

## Verdict

December 17 datapackage update: the original static catalog exported 328,073 location names regardless of
seed options. A minimal seed with 583 Moon Sweepers checks produced a roughly 9.08 MB network datapackage,
larger than the Dome Keeper mod's configured 8 MiB WebSocket input buffer. That is a strong explanation
for a reproduced disconnect, but a Dome Keeper playtest with the reduced package is still needed.
New seeds embed the union of locations actually used by all Moon Sweepers slots; item names remain intact,
and the full static catalog and original IDs remain available to the APWorld. Checksums and location groups
are rebuilt for the reduced package. Existing seeds are unchanged, and exceptionally large seeds may still
produce large packages. Three isolated multiworld generations covering count, physical and mixed teams
exported the exact used-location union; their Moon Sweepers network packets were 25,965, 16,323 and
33,697 bytes respectively (compact JSON). An isolated server delivered the mixed team's package and accepted
all five slots, including with the previously installed APWorld; each Moon Sweepers slot could also scout and
send a check. A synthetic full-count test retained all 163,830 requested milestone IDs.

December 17 compact-name and independent-track update: version-7 slots use decimal physical IDs (`1`)
and ordinal count thresholds (`1st`, `11th`, `21st`) in the network datapackage. Stable numeric IDs and
the verbose internal catalog remain unchanged. Count and physical tracks can be enabled independently,
with separate limits and sample steps; victory remains a separate cleaning goal. An actual two-player
generation with every count milestone (163,830), every physical ID (163,842) and 134 shop checks exported
327,806 Moon Sweepers locations. An isolated server delivered the verified 5,247,453-byte datapackage
and accepted both players and checks from both tracks. This is below the installed Dome Keeper mod's
8 MiB input buffer, but a live Dome Keeper connection is still required to confirm compatibility.
New version-7 seeds require the updated plugin and APWorld. The candidate was installed locally after
the isolated test; a live Dome Keeper connection is still needed.

December 7 design update: new seeds default to **cleaned-sector count milestones**, capped at the cleaning goal.
Goal 690 / sample 3 now creates 230 sector checks, addressing issue #1. Physical-ID checks remain a YAML mode;
old seeds retain their original full-map IDs. The historical maximum counts below include initially empty
sectors; new cleaning goals exclude those 12 sectors.

December 7 vehicle update: 32 separate progressive vehicle-upgrade items cover 72 tiers/checks for the five
visible models, increasing new-seed shop checks from 63 to 135. A live isolated grant advanced Push Sweeper
Tuned Motors II -> III, left Ride-On Motors I and Capsule Tether unchanged, and preserved the exact wallet.
An unowned Lunar Sweeper upgrade remained pending and restored from the journal.
The actual model indexes are 0/1/4/20/21, not 0/1/2/3/4; legacy slot mappings are translated without changing IDs.
Old count-mode seeds retain their original pool and progression curve. The 17 other prototype entries remain
excluded because they are not established as playable.

December 7 replacement-shop update: new version-4 seeds separate purchased locations from received effects.
Shop purchases charge and report a check without granting the upgrade; receipts grant effects for free without
reporting checks. Native branch prerequisites read real upgrade state, while shop levels read purchased checks.
Containers wait for their tool and vehicle upgrades wait for their model; receipts persist in the item journal.
Uncatalogued gear/buildings stay vanilla. Extra vehicles become vanilla purchases after the model's check and
vehicle item. Both updated components, a new seed and a fresh save are required; older seeds remain additive.

Isolated native tests passed for paid tree checks without effects, free tree/tool/container receipts without
checks, pending containers, stale/insufficient-funds rejection, failed-write refunds, duplicate-cash prevention,
and native upgrade snapshot restoration. Exact native Dust Compactor prerequisites are any container tier I;
other measured branch thresholds are recorded in `SHOP_REQUIREMENTS`. The original wallet and upgrade/vehicle
snapshots were restored. The final vehicle-upgrade test could not run because that save had no Push Sweeper.
Visual menu interaction, base-vehicle delivery and the new mode's vehicle-upgrade path still need live testing.
The standalone harness passes and all 23 Python tests pass, including restrictive fill and beatability.

December 7 supply-wall correction: a live v4 seed placed Nail Brush behind a vehicle-upgrade check, but the
player could not reach vehicle construction before the early brush chain and vanilla Build Tool. The user
selected a conservative native-chain logic fix rather than changing tool use. Tool checks now require all
earlier brush receipts; containers require the chain through their own tool; all vehicle checks require
Nail Brush, Hand Brush and Household Broom. The Build Tool remains unshuffled and gameplay is unchanged.
Native price and zero-funds purchase probes did not expose the UI gates: every missing tool quoted a price
and returned "Not enough money" at zero funds. The exact UI conditions therefore remain unverified; the
model deliberately follows the reported chain conservatively. One probe unequipped the Toothbrush; the
subsequent probe explicitly restored belt assignments. Wallets were restored, and the diagnostic was removed.
All three new regressions fail against the pre-fix release; all 26 Python tests pass with corrected rules,
including real restrictive fill and beatability. Existing circular placements require regeneration.

December 7 usability update: the conservative chain still produced a fair but unacceptable Nail Brush at
158 sectors. New version-5 seeds therefore default to `shuffle_tools: false`: all five base brushes are
ordinary cash purchases that grant/equip normally, while ownership polling reports their AP checks, including
native level-zero ownership. The five removed pool items become money filler; containers/tree/vehicles remain
shuffled. Tool receipts and their construction dependencies are removed from logic and its progression
denominator in this mode. `shuffle_tools: true` retains randomized tools and conservative chain rules.
Version-4 and older slots retain shuffled tools rather than silently changing an existing run.
Plugin build and actual-DLL harness pass; all29 Python tests pass, including both tool modes, old-slot
restoration, eight real restrictive-fill/beatability cases, and victory without absent tool items.
The native-tool passthrough's actual menu purchase/check still needs live acceptance.

December 7 Collector Uplink correction: `core` has no native price and is described as automatically
unlocked, but was erroneously included as a purchasable check and progression item. Version-6 seeds
exclude both and remove its contribution to estimated cleaning capacity, leaving 134 shop checks.
The static catalog entries and numeric IDs stay reserved; tracker reconstruction of older slots retains
their original check, item pool and capacity. The current version-5 room's location was cleared using
the server's `/send_location` command and verified in a fresh connection and the saved room state.
All 31 Python tests pass, including the new exclusion and old-slot compatibility regressions.

**Feasible, implemented, and running.** Moon Sweepers exposes **163,842 individual sector completions**. With
country flags, lunar sites, achievements and shop purchases the maximal seed has **164,159 locations** — still far
beyond any other Archipelago world I can find. The 200k figure from the first pass was wrong: the "Region Bounty"
is an upgrade-tree node (`eco.bounty`), not a second tier of checks. A live probe of `MoonWorld.regionStates`
confirmed 163,842 regions at level 7, of which 12 start empty.

## Confirmed counts

| Source | Count | Evidence |
|---|---:|---|
| Sectors | 163,842 | in-game text (`There are 163,842 sectors`) + `RegionGrid_L7` |
| Country flags | 195 | `flags.txt` |
| Lunar sites | 26 | `sites.txt` |
| Achievements | 33 | `ACH_*` literals |
| Shop purchases | 63 | 5 tools + 18 container tiers + 35 tree levels + 5 vehicles |
| **Total** | **164,159** | |

Live probe output from a loaded save:

```
MOONAP regions=163842 level=7 even=True states=163842 bank=163842
       initial=163842 remaining=163842 completed=0 touched=0 empty=12 wallet=0
MOONAP state histogram 0=163830 2=12
```

December 2 retesting corrected the initial interpretation: state **1** means a player-cleaned sector and state
**2** means an initially empty sector. Both satisfy `MoonWorld.IsRegionComplete(id)`; state 0 does not.
The original polling only recognized state 2, so actual cleaning produced no checks. The plugin now consults
`IsRegionComplete` for nonzero states on load and for changed states thereafter. The 12 initially empty sectors
remain included as locations.

## What works (verified live)

- **Sector checks** — polling `MoonWorld.regionStates` and diffing each 0.5 s; completed transitions send
  `Sector 000001` … `Sector 163842`.
- **Existing checks** — on world load the plugin sends completed and initially empty sectors, owned shop
  upgrade levels and already-unlocked achievements, deduplicated against the active bridge session.
- **Achievement checks** — polling `MoonAchievements.unlocked`.
- **Legacy purchase checks** — polling `PlayerUpgradeState` for tools, containers and tree nodes; Harmony postfix on
  `TryBuyVehicle` for new vehicles. December 2 tracing showed that ordinary local purchases can call
  `TryPurchaseTreeNode` without `CrewPurchase`, so the original hook missed them. Polling also recovers earlier
  owned upgrade levels. Only catalogued purchases have checks: for example, `gear.belt` is not in the current
  world's shop catalog.
- **Money items** — `world.wallets.set_Item` with a verified resulting balance. December 2 retesting found that
  `DevAddMoney` can silently do nothing; the original apparent success did not establish that API's reliability.
- **Tree upgrades** — direct `MoonWorld.PlayerUpgradeState(player).tree` edit + `SetPlayerUpgradeState` +
  `CommitUpgrade` (verified: `clean.width` 1 → 2 and persisted).
- **Containers** — same path via `.containers` (verified: `hand_brush` tier 1 → 2).
- **Tools** — same path via `.tools` + `TryAssignTool` (verified: "Equipped in slot 1").
- **Vehicles** — `TryBuyVehicle`.
- **Goal** — `CompletedRegionCount >= goal_sectors` writes a goal event; the client sends `CLIENT_GOAL`.
- **End-to-end** — December 2 retest: 46 missed cleaned sectors recovered, then Toothbrush container 1 and
  Wide Heads 1 each reported from ordinary purchases. All 48 resulting money items changed the wallet;
  the client's check offset reached EOF and no duplicate location reports were present.

## Why the purchase APIs needed a fallback

`TryPurchaseTool` / `TryPurchaseTreeNode` / `TryPurchaseContainer` are gated by shop state and money
("This tool is unavailable", "Not enough money"). `CrewPurchase` is also gated. The reliable path is
`MoonWorld.PlayerUpgradeState(player)` — the authoritative `UpgradeState` with `tools`, `containers` and `tree`
sorted dictionaries — followed by `SetPlayerUpgradeState`, `CommitUpgrade`, and `TryAssignTool` for tools.
New independent item grants use that path without charging or auto-equipping tools. Legacy tool, container and
tree purchase checks follow saved upgrade state; version-4 checks instead intercept shop purchases and never
infer checks from gameplay levels.

## Architecture

```
MoonSweepersAP/
  plugin/MoonSweepers.AP/       BepInEx IL2CPP plugin (C#)
  world/moon_sweepers/          the .apworld (Python)
    client.py                   CommonContext client, file bridge to the plugin
    web_world.py                launcher metadata (option groups, tutorial)
    docs/                       template yaml, world page, setup guide
  bridge/                       runtime bridge (git-ignored)
  tools/                        extraction and data-generation scripts
  research/                     extracted catalog and API dump
```

The plugin and Python client exchange four files in a bridge folder:

- `checks.jsonl` — plugin → client (checks, goal)
- `items.jsonl` — client → plugin (received items, in order)
- `slot.json` — client → plugin (goal, grants, purchase names, money values)
- `status.json` — plugin → client (live progress)

This keeps all AP protocol code in Python. The plugin only watches game state and calls the game's own methods.
`BepInEx\config\moon_ap_path.txt` can redirect the bridge to a writable folder (used here because the shell's
Python child processes are sandboxed to the workspace).

## Generation and scale

- Max seed (164,159 locations): **~170–180 s**, output zip **~1.2 MB**.
- Small sampled seed (481 locations): **~1 s**.
- Two-player max seed: ~170 s, 164,640 items.
- Historical timing above predates cleaning-capacity and real-item shop gates; current generation uses those rules.

## Modding path

BepInEx 6.0.0-be.791 (Unity.IL2CPP win-x64) plus the community **MoonSweepers.ModEngine** preloader patcher
(Nexus mod 9). The patcher generates interop from the live runtime because stock Cpp2IL stops at metadata v106;
it also fixes the Unity 6000.6 `Il2CppClass` layout and repairs broken method references. Harmony and
`ClassInjector` work; the plugin uses Harmony and direct IL2CPP calls.

## Known gaps

- Legacy seeds retain the old additive grant path and its unreliable `DevAddMoney` refund/failed-grant
  handling. New independent-shop seeds do not charge for received effects and keep unavailable grants pending.
  Deliberate debt charging was superseded by the replacement-shop design, not implemented as a feature.
- Scouted shop labels, newer nodes such as `gear.belt`, and a `sector_checks: none` option are not implemented.
- Shop payment and the game's save are not an atomic transaction. A crash or save rollback can leave checked
  purchases and wallet progress out of sync. The check journal recovers purchases if its `checked.txt` mirror
  fails, but bridge identity remains per AP seed/team/slot, not per game save.
- Progression uses an estimated cleaning capacity rather than real building/vehicle dependencies. Existing
  non-money pool items are progression, with one initial milestone, a minimum one-check gain per item until
  the cap, and quadratic growth. Universal Tracker's synthetic grinding item exposes the next five milestones
  as yellow without letting generation or the victory rule use the yellow allowance.
- Flags and sites are polled with `FindObjectsOfType<MoonLandmarkFlag/MoonLunarSite>`; only active instances are
  seen. A distance/inactive flag may be missed until it streams in. A registry hook is the next improvement.
- No per-save AP state file yet; checks are deduped in memory and in `checked.txt`. A save rollback or second
  save on the same bridge will resend checks (the server dedupes).
- Legacy tool grants may overwrite belt slot 1. Independent-shop grants leave equipping to the player.
- The client currently needs `--bridge` when the game folder is not writable by Python; the launcher component
  does not pass that automatically yet.
- Co-op: one AP slot sees all crew sector completions. A second AP slot for a second player is not wired.

## Files

- [moon_catalog.json](research/moon_catalog.json)
- [moon_literals.txt](research/moon_literals.txt)
- [api_dump.txt](research/api_dump.txt)
- [sites.txt](research/textassets/sites.txt), [flags.txt](research/textassets/flags.txt)
- [RegionGrid_L7.bin](research/textassets/RegionGrid_L7.bin), [L6](research/textassets/RegionGrid_L6.bin)
- Extraction scripts: `tools/moon_*.py`, `tools/gen_world_data.py`, `tools/dump_api.ps1`
