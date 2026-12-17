from __future__ import annotations

from collections.abc import Mapping
from typing import TYPE_CHECKING, Any, ClassVar

from BaseClasses import ItemClassification, Region
from worlds.AutoWorld import World, data_package_checksum

from . import data, items, locations, rules, web_world
from . import options as moon_options

if TYPE_CHECKING:
    from NetUtils import MultiData


class MoonSweepersWorld(World):
    """Clean the Moon. All of it.

    Cleaned-sector milestones, landmarks, achievements and shop purchases award checks.
    Received tools, upgrades and vehicles expand the expected cleaning capacity."""

    game = data.GAME_NAME
    web = web_world.MoonSweepersWebWorld()
    options_dataclass = moon_options.MoonSweepersOptions
    options: moon_options.MoonSweepersOptions
    origin_region_name = "Moon"
    ut_can_gen_without_yaml = True
    glitches_item_name = items.GRINDING_ITEM
    legacy_sector_checks = False
    vehicle_upgrades_enabled = True
    independent_shop = True
    tool_shuffle_supported = True
    legacy_core_upgrade = False
    separate_sector_tracks = True

    item_name_to_id: ClassVar[dict[str, int]] = items.ITEM_NAME_TO_ID
    location_name_to_id: ClassVar[dict[str, int]] = locations.LOCATION_NAME_TO_ID
    item_name_groups = {
        "Tools": {name for name, _ in items.TOOL_ITEMS},
        "Containers": {name for name, _ in items.CONTAINER_ITEMS},
        "Upgrades": {name for name, _, _ in items.TREE_ITEMS},
        "Vehicles": {name for name, _ in items.VEHICLE_ITEMS},
        "Vehicle Upgrades": {name for name, _, _ in items.VEHICLE_UPGRADE_ITEMS},
        "Money": {name for name, _, _ in data.FILLER},
    }

    def generate_early(self) -> None:
        passthrough = getattr(self.multiworld, "re_gen_passthrough", {}).get(self.game)
        if passthrough is None:
            return
        self.legacy_sector_checks = "sector_check_mode" not in passthrough
        self.vehicle_upgrades_enabled = "vehicle_upgrades" in passthrough
        self.independent_shop = (passthrough.get("slot_data_version", 0) >= 4
                                 and bool(passthrough.get("independent_shop")))
        self.tool_shuffle_supported = passthrough.get("slot_data_version", 0) >= 5
        self.legacy_core_upgrade = passthrough.get("slot_data_version", 0) < 6
        self.separate_sector_tracks = passthrough.get("slot_data_version", 0) >= 7
        for name in ("sector_check_mode", "sector_checks", "sector_sample", "goal_sectors",
                     "count_sector_goal", "count_sector_sample", "physical_sector_goal", "physical_sector_sample",
                     "money_multiplier", "flag_checks", "site_checks", "achievement_checks", "shuffle_tools"):
            if not self.separate_sector_tracks and name in {
                "count_sector_goal", "count_sector_sample", "physical_sector_goal", "physical_sector_sample",
            }:
                continue
            option = getattr(self.options, name)
            default = True if name == "shuffle_tools" else "physical" if name == "sector_check_mode" else option.value
            value = passthrough.get(name, default)
            if name == "shuffle_tools" and not self.tool_shuffle_supported:
                value = True
            if self.legacy_sector_checks and name == "goal_sectors":
                option.value = value
                continue
            setattr(self.options, name, type(option).from_any(value))

    @staticmethod
    def interpret_slot_data(slot_data: dict[str, Any]) -> dict[str, Any]:
        return slot_data

    def modify_multidata(self, multidata: MultiData) -> None:
        used_ids = {
            location_id
            for slot, info in multidata["slot_info"].items()
            if info.game == self.game
            for location_id in multidata["locations"].get(slot, {})
        }
        package = multidata["datapackage"][self.game]
        original_names = package["location_name_to_id"]
        def exported_name(name: str) -> str:
            return locations.network_location_name(name) if self.separate_sector_tracks else name

        missing_ids = {
            location_id for location_id in used_ids
            if (name := self.location_id_to_name.get(location_id)) is None
            or original_names.get(exported_name(name), original_names.get(name)) != location_id
        }
        if missing_ids:
            raise ValueError(f"Missing Moon Sweepers datapackage locations: {sorted(missing_ids)}")

        used_names = {exported_name(self.location_id_to_name[location_id]) for location_id in used_ids}
        if len(used_names) != len(used_ids):
            raise ValueError("Duplicate Moon Sweepers datapackage location names")
        reduced = {key: value for key, value in package.items() if key != "checksum"}
        reduced["location_name_to_id"] = dict(sorted(
            (exported_name(self.location_id_to_name[location_id]), location_id) for location_id in used_ids
        ))
        reduced["location_name_groups"] = {
            group: sorted(exported_name(name) for name in names if exported_name(name) in used_names)
            for group, names in package["location_name_groups"].items()
        }
        reduced = dict(sorted(reduced.items()))
        reduced["checksum"] = data_package_checksum(reduced)
        multidata["datapackage"][self.game] = reduced

    @property
    def progression_counts(self) -> Mapping[str, int]:
        counts = items.PROGRESSION_COUNTS if self.vehicle_upgrades_enabled else items.BASE_PROGRESSION_COUNTS
        return {name: maximum for name, maximum in counts.items()
                if (self.options.shuffle_tools or not name.startswith("Tool: "))
                and (self.legacy_core_upgrade or name != "Progressive Upgrade: Collector Uplink")}

    @property
    def shop_entries(self) -> list[tuple[str, str, str, int]]:
        return [entry for entry in data.SHOP
                if (self.vehicle_upgrades_enabled or entry[1] != "vehicle_upgrade")
                and (self.legacy_core_upgrade or entry[1:3] != ("tree", "core"))]

    def create_regions(self) -> None:
        moon = Region("Moon", self.player, self.multiworld)
        names = locations.included_names(self)
        tracks = locations.sector_check_tracks(self)
        sector_names = [name for track in tracks for name in track]
        if not self.legacy_sector_checks:
            sector_set = set(sector_names)
            names = [name for name in names if name not in sector_set]
            counts = self.progression_counts
            maximum_points = sum(counts.values())
            regions: dict[int, Region] = {}
            for track in tracks:
                requirements = rules.required_points(len(track), maximum_points)
                for ordinal, (name, required) in enumerate(zip(track, requirements), 1):
                    if required not in regions:
                        region = Region(f"Cleaning Capacity {required}", self.player, self.multiworld)
                        self.multiworld.regions.append(region)
                        moon.connect(
                            region,
                            rule=lambda state, needed=required: (
                                rules.progression_points(state, self.player, counts) >= needed
                                or state.has(items.GRINDING_ITEM, self.player)
                            ),
                        )
                        regions[required] = region
                    region = regions[required]
                    region.add_locations({name: self.location_name_to_id[name]}, locations.MoonSweepersLocation)
                    region.locations[-1].access_rule = lambda state, number=ordinal, track_count=len(track): (
                        not state.has(items.GRINDING_ITEM, self.player)
                        or number <= rules.sector_capacity(
                            rules.progression_points(state, self.player, counts), track_count, maximum_points
                        ) + rules.YELLOW_BAND
                    )
        address = {name: (None if name == locations.VICTORY_NAME else self.location_name_to_id[name]) for name in names}
        moon.add_locations(address, locations.MoonSweepersLocation)
        self.multiworld.regions.append(moon)

        victory = self.multiworld.get_location(locations.VICTORY_NAME, self.player)
        victory.place_locked_item(items.MoonSweepersItem("Victory", ItemClassification.progression, None, self.player))

    def create_item(self, name: str) -> items.MoonSweepersItem:
        return items.create_item(self, name)

    def create_items(self) -> None:
        items.create_items(self)

    def get_filler_item_name(self) -> str:
        return items.get_random_filler_item_name(self)

    def set_rules(self) -> None:
        self.multiworld.completion_condition[self.player] = lambda state: state.has("Victory", self.player)
        if self.independent_shop:
            for name, kind, item_id, _ in self.shop_entries:
                self.multiworld.get_location(name, self.player).access_rule = (
                    lambda state, kind=kind, item_id=item_id:
                    rules.shop_access(state, self.player, kind, item_id, shuffle_tools=bool(self.options.shuffle_tools))
                )
        if not self.legacy_sector_checks:
            count = (self.options.goal_sectors.value if self.separate_sector_tracks
                     else len(locations.sector_check_names(self)))
            counts = self.progression_counts
            self.multiworld.get_location(locations.VICTORY_NAME, self.player).access_rule = lambda state: (
                rules.sector_capacity(rules.progression_points(state, self.player, counts),
                                      count, sum(counts.values())) >= count
            )

    def fill_slot_data(self) -> Mapping[str, Any]:
        grants: dict[str, list] = {}
        for name, tool_id in items.TOOL_ITEMS:
            grants[name] = ["tool", tool_id]
        for name, tool_id in items.CONTAINER_ITEMS:
            grants[name] = ["tree", f"container.{tool_id}"]
        for name, node_id, _max_level in items.TREE_ITEMS:
            if node_id == "core" and not self.legacy_core_upgrade:
                continue
            grants[name] = ["tree", node_id]
        for name, index in items.VEHICLE_ITEMS:
            grants[name] = ["vehicle", index if self.vehicle_upgrades_enabled else data.VEHICLE_INDICES.index(index)]
        if self.vehicle_upgrades_enabled:
            for name, upgrade_id, _ in items.VEHICLE_UPGRADE_ITEMS:
                grants[name] = ["vehicle_upgrade", upgrade_id]

        purchases: dict[str, str] = {}
        for name, kind, item_id, level in self.shop_entries:
            if kind == "vehicle" and not self.vehicle_upgrades_enabled:
                item_id = str(data.VEHICLE_INDICES.index(int(item_id)))
            purchases[f"{kind}:{item_id}:{level}"] = name
        slot: dict[str, Any] = {
            "slot_data_version": (7 if self.separate_sector_tracks else 6 if not self.legacy_core_upgrade else
                                 5 if self.tool_shuffle_supported else 4) if self.independent_shop
            else 3 if self.vehicle_upgrades_enabled else 2,
            "independent_shop": self.independent_shop,
            "sector_count": data.SECTOR_COUNT,
            "goal_sectors": self.options.goal_sectors.value,
            "money_multiplier": self.options.money_multiplier.value,
            "sector_checks": self.options.sector_checks.current_key,
            "sector_check_mode": self.options.sector_check_mode.current_key,
            "sector_sample": self.options.sector_sample.value,
            "flag_checks": bool(self.options.flag_checks),
            "site_checks": bool(self.options.site_checks),
            "achievement_checks": bool(self.options.achievement_checks),
            "victory_location": locations.VICTORY_NAME,
            "purchase_locations": purchases,
            "item_grants": grants,
            "money_items": {name: value for name, value, _weight in data.FILLER},
            "flags": list(data.FLAGS) if self.options.flag_checks else [],
            "sites": list(data.SITES) if self.options.site_checks else [],
            "achievements": list(data.ACHIEVEMENTS) if self.options.achievement_checks else [],
        }
        if self.vehicle_upgrades_enabled:
            slot["vehicle_upgrades"] = {upgrade_id: maximum
                                        for _, upgrade_id, maximum in items.VEHICLE_UPGRADE_ITEMS}
        if self.tool_shuffle_supported:
            slot["shuffle_tools"] = bool(self.options.shuffle_tools)
        if self.separate_sector_tracks:
            for track in ("count", "physical"):
                goal, step = locations.track_settings(self, track)
                slot[f"{track}_sector_goal"] = goal
                slot[f"{track}_sector_sample"] = step
        return slot
