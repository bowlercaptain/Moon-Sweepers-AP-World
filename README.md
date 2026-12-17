# Moon Sweepers — Archipelago world

> **AI disclosure:** AI was used to help develop this Archipelago mod.

An Archipelago multiworld for **Moon Sweepers** (DragDrop Games, Steam app 5335510). Cleaning-count milestones
award checks, along with 195 flags, 26 lunar sites, 33 achievements and 134 shop purchases. Count and physical
checks have independent limits and sampling. Money, tools, containers, upgrade-tree nodes
and vehicles are shuffled across the multiworld; base tools are optional and unshuffled by default.

- Current status, evidence and known gaps: [FINDINGS.md](FINDINGS.md)
- Game-side install: [INSTALL.md](INSTALL.md)
- World page: [world/moon_sweepers/docs/en_Moon Sweepers.md](world/moon_sweepers/docs/en_Moon%20Sweepers.md)

## Layout

```
MoonSweepersAP/
  INSTALL.md                    game + client installation (start here)
  FINDINGS.md                   evidence, architecture, status, gaps
  release/                      built plugin DLL, packaged apworld, bundle zip
  plugin/MoonSweepers.AP/       BepInEx IL2CPP plugin (C#)
  world/moon_sweepers/          the .apworld (Python)
    client.py                   CommonContext client + file bridge
    web_world.py                launcher option groups and tutorial
    docs/                       template yaml, world page, setup guide
  tools/                        extraction and data-generation scripts
  research/                     catalog, literals, API dump, extracted grids
  bridge/                       runtime bridge (git-ignored)
```

## Install summary

1. BepInEx 6.0.0-be.791 (Unity.IL2CPP win-x64) into the game root.
2. [MoonSweepers.ModEngine patcher](https://www.nexusmods.com/moonsweepers/mods/9) into
   `BepInEx\patchers\MoonSweepers.ModEngine\`.
3. `MoonSweepers.AP.dll` into `BepInEx\plugins\MoonSweepers.AP\`.
4. Copy `world/moon_sweepers` into Archipelago's `worlds/` folder.
5. Start the game once, then connect **Moon Sweepers Client** from the launcher.

Full instructions, including the bridge-folder override and troubleshooting: [INSTALL.md](INSTALL.md).

## Options

| Option | Meaning |
|---|---|
| `sector_check_mode` | `count` (default), `physical`, `both`, or `neither` |
| `count_sector_goal` / `physical_sector_goal` | count milestone and physical ID limits; `0` inherits `goal_sectors` |
| `count_sector_sample` / `physical_sector_sample` | independent steps; `1` means all, `0` inherits legacy settings |
| `sector_checks` / `sector_sample` | legacy sampling settings, used by a track whose sample is `0` |
| `flag_checks` / `site_checks` / `achievement_checks` | include those checks |
| `goal_sectors` | independent victory target (default 163,830) |
| `money_multiplier` | x1, x2, x3, x4, x5, x10, x20 or x100 on every money item |
| `shuffle_tools` | default `false`: buy/use brushes normally; `true`: shuffle brush unlock items |

The launcher's **Options Creator** reads these from `web_world.py`; the built-in YAML template is at
`world/moon_sweepers/docs/Moon Sweepers.yaml`.

For example, `count_sector_goal: 690` with `count_sector_sample: 3` creates **230 count checks**, awarded
at 3, 6, ... 690 cleaned sectors regardless of where you sweep. A partial interval adds the final count
goal; physical sampling starts at ID 1. Initially empty sectors do not award count-mode checks.

Normal logic starts with one reachable milestone. Each received non-money item copy adds at least one more
until the cap, with quadratic growth later. All existing upgrade/tool/vehicle copies are progression for this
estimated logic; extra copies above their normal caps do not count. Universal Tracker shows the next five
milestones beyond normal capacity as difficult/yellow, without using them to guarantee generation.
Building unlocks are not implemented.

New seeds embed only the Moon Sweepers location names used by their players in the server datapackage.
The full catalog remains available to the APWorld and tracker, and location IDs do not change. Multiple
Moon Sweepers players share the union of their locations; all item names remain available. Existing seeds
retain their original datapackage. New network names are decimal physical IDs (such as `1`) and ordinal
count thresholds (such as `21st`); the full internal catalog retains its existing names for old trackers.
Version-7 slots require the updated plugin and client. Very large seeds can still produce large datapackages.

## Shops and received items

With the default `shuffle_tools: false`, brushes are ordinary cash purchases and immediately usable.
Purchasing one still sends its AP location. The five brush items are replaced with money filler, not pre-granted.
Containers, upgrade-tree effects and vehicles remain shuffled.

New seeds exclude Collector Uplink, the automatically unlocked `core` node, from both shop checks and
the item pool. Slot-data version 6 preserves its IDs and restores the original pool/check for older seeds.

New seeds separate **purchased AP checks** from **received upgrade effects**. Buying a shuffled shop tier
spends the normal price and sends that location, but does not grant its upgrade. Receiving an item grants
its effect for free and never completes its shop location. Shop tiers and prices follow purchased checks,
even when the matching items arrive in another order.

Native branch prerequisites use actual received upgrades: for example, Exo Frame still needs Servo Stride III
and Lunar Leap II. Containers wait for their real base tool, and vehicle upgrade tabs remain locked until
the model is owned. Received effects may bypass connected-tree prerequisites; unavailable tools/vehicles
keep their dependent grants pending. When tools are shuffled, received tools can be equipped from inventory
without replacing a belt slot.
Uncatalogued gear and buildings retain vanilla behavior.

With `shuffle_tools: true`, generation conservatively respects the supply-wall tool chain: Toothbrush (starting), Nail Brush, Hand Brush,
Household Broom, Wide Broom, Extra Wide Broom. Each tool's check requires the preceding brush items; container
checks require that chain including their own tool. All vehicle purchase and upgrade checks require Nail Brush,
Hand Brush and Household Broom, ensuring access to the vanilla Build Tool and construction of a garage.
With tools unshuffled, logic assumes those tools and the Build Tool can be bought with farmable cash;
vehicle upgrades still require their vehicle item, and actual container effects still wait for tool ownership.
The Build Tool is not a shuffled item. The shuffled-tool chain is a conservative model of the reported supply-wall gates, not a
restriction added to tool use. Fixing an already-generated circular placement requires a new seed.

The first vehicle purchase per model is an AP check. After buying that check and receiving the model's vehicle
item, further copies can be purchased normally. Vehicle delivery waits for an available garage.
Keep the session's entire bridge folder in backups: purchased checks and pending receipts are separate ledgers.
The tool option uses slot-data version 5 and requires **both updated components, a new seed and a fresh save**.
Version-4 seeds keep independent shops with shuffled tools; older seeds retain additive shops and their legacy grant limitations.

Vehicle upgrades are separate progressive items for each of the five visible models: Tuned Motors, Big Hopper,
Turbo Kit, Cruise Control, Suction Control, Quick Release and Floodlights. The three hopper/suction/unload types
do not apply to Crew Transport. There are 32 item types and 72 upgrade-tier checks.
Receipts establish a minimum tier for every owned vehicle of that model, including vehicles acquired later.
Pending tiers are reconstructed from the session's item journal across restarts; existing higher tiers are not
reduced. Keep the journal when backing up a run. Grants preserve the wallet.
New vehicle-upgrade checks require a fresh seed; old seeds retain their original pool and capacity curve.

## Build

```powershell
dotnet build plugin/MoonSweepers.AP/MoonSweepers.AP.csproj -c Release
```

The project targets .NET 6 and references the BepInEx + interop assemblies from the game folder. Set `GameDir` if
the game is not at `C:\Steam\steamapps\common\Moon Sweepers`.

To package the copied release world, run from the repository root:

```powershell
python -m zipfile -c release\moon_sweepers.apworld release\moon_sweepers
python -m zipfile -c release\MoonSweepers-AP-0.1.0.zip release\moon_sweepers release\INSTALL.md release\MoonSweepers.AP.dll release\moon_sweepers.apworld
```

The `.apworld` must contain the `moon_sweepers` folder itself, not just its contents. Package a clean release
tree without generated `__pycache__` directories or `.pyc` files.

## Tests

From an Archipelago source checkout or Python environment with its core modules available:

```powershell
python -m unittest discover -s tests -p "test_*.py" -v
dotnet run --project tests\SectorBridgeTests.csproj -- plugin\MoonSweepers.AP\bin\Release\MoonSweepers.AP.dll "E:\gamez\Steams\steamapps\common\Moon Sweepers"
```

The Python sector tests use real Archipelago classes and skip if that runtime is unavailable. The standalone
C# checks load the built plugin and the specified game's BepInEx/interop assemblies; they do not launch the game.

## Reproduce the research

```powershell
python tools/moon_textassets.py "<game>\MoonSweepers_Data\resources.assets" research/textassets
python tools/moon_literals.py
python tools/moon_catalog.py
python tools/gen_world_data.py
```

UnityPy 1.25.4 is required for the asset extraction scripts.
