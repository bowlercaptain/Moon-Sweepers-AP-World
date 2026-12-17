# Moon Sweepers

Clean the Moon. All of it.

Moon Sweepers divides the Moon into **163,842 hexagonal sectors**. By default, checks track how many sectors you
have cleaned, not which IDs they have. Country flags, lunar landing sites, achievements and shop purchases are
checks too, and money, tools, containers, upgrade-tree nodes and vehicles are shuffled across the multiworld.

Count and physical checks have separate limits. The maximum cleaning goal excludes 12 initially empty sectors:

| Source | Count |
|---|---:|
| Cleaned-sector milestones | 163,830 |
| Physical sector IDs | 163,842 |
| Country flags | 195 |
| Lunar sites | 26 |
| Achievements | 33 |
| Shop purchases, including vehicle upgrade tiers | 134 |

## Items

- **Money** — $50 to $2,500 per item, paid into the shared crew wallet.
- **Tools** — optional (`shuffle_tools: true`): hand brush, nail brush, household broom, wide broom, extra wide broom.
- **Progressive containers** — three tiers per tool.
- **Progressive upgrades** — cleaning, suit, logistics and economy upgrades.
- **Vehicles** — push sweeper, ride-on sweeper, crew transport van, lunar sweeper, mega vacuum rover.
- **Progressive vehicle upgrades** — separate items per visible model/type: Tuned Motors, Big Hopper, Turbo Kit,
  Cruise Control, Suction Control, Quick Release and Floodlights. Crew Transport has no hopper/suction/unload
  upgrades. The other 17 prototype catalog entries are not treated as playable vehicles.

There are 32 vehicle-upgrade item types and 72 tiers/checks. Received tiers apply to every owned vehicle of the
matching model; early receipts remain pending in the item journal until ownership. Copies establish a minimum
tier, without reducing any existing higher levels. Existing item and location IDs are
preserved. Old seeds keep their original item pool and estimated capacity; a new seed enables this expansion.

## Shop checks versus effects

By default, `shuffle_tools: false` leaves brushes as ordinary cash purchases: they are usable immediately
when bought, and the purchase still sends its AP location. No brush unlocks are placed in the item pool;
their five slots become money filler. Containers, upgrade-tree effects and vehicles remain shuffled.
Set `shuffle_tools: true` to randomize brushes as well.

Collector Uplink is the automatically unlocked `core` node, not a purchasable check or shuffled item in
new seeds. Version-6 slot data excludes it; older seeds retain their original check, item and capacity curve.
Its numeric IDs remain reserved so existing seeds and trackers stay compatible.

Buying a shuffled shop offer pays for its **AP location only**. It does not grant the displayed
upgrade. Received items grant the gameplay effect for free, without buying or sending its shop check.
Shop levels and prices track checks purchased, independently of effects already received.

Branch prerequisites still use real received effects: Lunar Leap needs Servo Stride I; Exo Frame needs
Servo Stride III and Lunar Leap II. Containers require their base tool, and model-specific vehicle upgrades
require ownership of that model. Dependent receipts wait for a missing tool, vehicle or available garage.
Received effects themselves need not wait for connected-tree prerequisites.
Received tools appear in inventory for manual equipping. Uncatalogued gear and buildings stay vanilla.

With tools shuffled, supply-wall access is conservatively modeled in brush order: starting Toothbrush, Nail Brush, Hand Brush,
Household Broom, Wide Broom, Extra Wide Broom. Tool checks require earlier brush receipts; container checks
require the chain through their own tool. Every vehicle check also requires Nail Brush, Hand Brush and
Household Broom so the vanilla Build Tool and garage construction can be reached first. The Build Tool itself
is not randomized. With tools unshuffled, logic assumes tools and construction access can be bought with farmable
cash; vehicle-upgrade checks still require the model item. Actual container grants still wait for tool ownership.
These are logic gates, not changes to tool usability; a circular old placement needs regeneration.

The first vehicle purchase per model sends its AP location; delivery comes from receiving the vehicle item.
After both, extra copies may be bought normally. Progressive vehicle effects apply to later copies too.
Keep the whole bridge session when backing up. Old seeds retain their old additive shops; the split requires
updated plugin/world, a new seed and a fresh game save. The default-off tool option requires version-5 slot data;
older slots keep their shuffled tools.

## Goal

Clean `goal_sectors` sectors to win (default 163,830). The two check tracks have independent limits and
sample rates, which can be below or above the victory target. `sector_check_mode` selects `count`, `physical`,
`both`, or `neither`.

With `count_sector_goal: 690` and `count_sector_sample: 3`, there are **230** checks, at 3, 6, ... 690
cleaned sectors. A partial interval also awards the final milestone. `physical_sector_goal` limits the
physical IDs and `physical_sector_sample` selects every Nth ID starting with 1. A sample of 1 enables
every check in that track. A track's goal or sample of 0 inherits the original `goal_sectors` or
`sector_checks`/`sector_sample` settings respectively.

New network names are ordinal count thresholds (`3rd`, `6th`, ...) and decimal physical IDs (`1`, `4`, ...).
Version-7 slots require the updated plugin and client. Older slots retain their original names and behavior.

## Estimated progression

The starting Toothbrush puts one milestone in normal logic. Received tools, container tiers, upgrades and
vehicles each add at least one reachable milestone until the cap; quadratic growth expands the later batches.
Copies above their normal pool quantities do not add capacity. All these existing non-money items are temporarily
classified as progression. Full progression supports the cleaning goal.

Universal Tracker can show the next five milestones beyond normal capacity as yellow/difficult. These do not
count as reachable for generation or victory logic. Grinding further is allowed in-game; the model estimates
reasonable effort rather than preventing cleaning.

Buildings are not AP unlock items yet. Building/vehicle-specific cleaning-capacity estimates remain future work.

`money_multiplier` scales every money item (x1 to x100) for faster early upgrades.

## Setup

See [the setup guide](setup_en.md).
