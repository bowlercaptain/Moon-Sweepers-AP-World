import importlib
import sys
import types
import unittest
from pathlib import Path

try:
    from BaseClasses import CollectionState, ItemClassification, MultiWorld
    from worlds.AutoWorld import World
except ModuleNotFoundError:
    AP_AVAILABLE = False
else:
    AP_AVAILABLE = True


@unittest.skipUnless(AP_AVAILABLE, "Requires the Archipelago Python runtime")
class SectorLogicTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        package = types.ModuleType("moon_sector_test")
        package.__path__ = [str(Path(__file__).resolve().parents[1] / "world" / "moon_sweepers")]
        sys.modules["moon_sector_test"] = package
        cls.module = importlib.import_module("moon_sector_test.world")
        cls.locations = importlib.import_module("moon_sector_test.locations")
        cls.items = importlib.import_module("moon_sector_test.items")
        cls.rules = importlib.import_module("moon_sector_test.rules")

    def make_world(self, goal=690, step=3, mode="count", passthrough=None, shuffle_tools=False, extra_options=None):
        multiworld = MultiWorld(1)
        multiworld.set_seed(12345)
        multiworld.game[1] = "Moon Sweepers"
        multiworld.player_name = {1: "Tester"}
        world = self.module.MoonSweepersWorld(multiworld, 1)
        multiworld.worlds[1] = world
        values = {
            "goal_sectors": goal, "sector_sample": step, "sector_checks": "sample",
            "sector_check_mode": mode, "flag_checks": False,
            "site_checks": False, "achievement_checks": False,
            "shuffle_tools": shuffle_tools,
        }
        values.update(extra_options or {})
        world.options = world.options_dataclass(**{
            name: option.from_any(values.get(name, option.default))
            for name, option in world.options_dataclass.type_hints.items()
        })
        if passthrough is not None:
            multiworld.re_gen_passthrough = {world.game: passthrough}
        world.generate_early()
        world.create_regions()
        world.set_rules()
        multiworld.state = CollectionState(multiworld)
        return world, multiworld

    def test_issue_one_has_230_id_independent_milestones(self):
        world, multiworld = self.make_world()
        names = self.locations.sector_check_names(world)
        self.assertEqual(len(names), 230)
        self.assertEqual(names[0], "Sectors Cleared: 000003")
        self.assertEqual(names[-1], "Sectors Cleared: 000690")
        self.assertEqual(len(multiworld.get_locations(1)), 230 + 134 + 1)
        self.assertTrue(all(not name.startswith("Sector ") for name in names))

    def test_multidata_exports_union_of_used_locations_without_mutating_catalog(self):
        from worlds.AutoWorld import data_package_checksum

        world, _ = self.make_world(goal=7, step=3)
        package = world.get_data_package_data()
        original_names = package["location_name_to_id"]
        original_groups = package["location_name_groups"]
        count_name = "Sectors Cleared: 000003"
        physical_name = "Sector 000001"
        shop_name = world.shop_entries[0][0]
        used_names = {count_name, physical_name, shop_name}
        ids = {name: original_names[name] for name in used_names}
        other_package = {"unchanged": True}
        multidata = {
            "slot_info": {
                1: types.SimpleNamespace(game=world.game),
                2: types.SimpleNamespace(game=world.game),
                3: types.SimpleNamespace(game="Another Game"),
            },
            "locations": {
                1: {ids[count_name]: (), ids[shop_name]: ()},
                2: {ids[physical_name]: (), ids[shop_name]: ()},
                3: {original_names["Sector 000002"]: ()},
            },
            "datapackage": {world.game: package, "Another Game": other_package},
        }

        world.modify_multidata(multidata)
        exported = multidata["datapackage"][world.game]
        compact_ids = {self.locations.network_location_name(name): id for name, id in ids.items()}
        self.assertEqual(exported["location_name_to_id"], compact_ids)
        self.assertEqual(set(exported["location_name_groups"]["Everywhere"]), set(compact_ids))
        self.assertEqual(exported["item_name_to_id"], package["item_name_to_id"])
        self.assertIs(multidata["datapackage"]["Another Game"], other_package)
        self.assertIs(package["location_name_to_id"], original_names)
        self.assertIs(package["location_name_groups"], original_groups)
        self.assertIn("Sector 000002", original_names)
        without_checksum = {key: value for key, value in exported.items() if key != "checksum"}
        self.assertEqual(exported["checksum"], data_package_checksum(without_checksum))
        self.assertNotEqual(exported["checksum"], package["checksum"])
        world.modify_multidata(multidata)
        self.assertEqual(multidata["datapackage"][world.game], exported)

    def test_multidata_rejects_missing_location_mapping(self):
        world, _ = self.make_world(goal=1, step=1)
        multidata = {
            "slot_info": {1: types.SimpleNamespace(game=world.game)},
            "locations": {1: {987654321: ()}},
            "datapackage": {world.game: world.get_data_package_data()},
        }
        with self.assertRaisesRegex(ValueError, "987654321"):
            world.modify_multidata(multidata)

    def test_multidata_retains_all_locations_for_full_count_mode(self):
        world, _ = self.make_world(goal=1, step=1)
        used_ids = set(range(700_000, 700_000 + 163_830))
        multidata = {
            "slot_info": {1: types.SimpleNamespace(game=world.game)},
            "locations": {1: dict.fromkeys(used_ids)},
            "datapackage": {world.game: world.get_data_package_data()},
        }
        world.modify_multidata(multidata)
        names = multidata["datapackage"][world.game]["location_name_to_id"]
        self.assertEqual(len(names), 163_830)
        self.assertEqual(set(names.values()), used_ids)
        self.assertIn("163830th", names)
        self.assertNotIn("1", names)

    def test_ordinal_names_and_numeric_ids(self):
        examples = {1: "1st", 2: "2nd", 3: "3rd", 11: "11th", 12: "12th", 13: "13th",
                    21: "21st", 69: "69th", 111: "111th", 112: "112th", 113: "113th",
                    121: "121st", 420: "420th"}
        for value, expected in examples.items():
            with self.subTest(value=value):
                self.assertEqual(self.locations.network_location_name(self.locations.milestone_name(value)), expected)
                self.assertEqual(self.locations.network_location_name(self.locations.sector_name(value - 1)), str(value))

    def test_both_tracks_have_independent_limits_and_sampling(self):
        world, multiworld = self.make_world(goal=100, mode="both", extra_options={
            "count_sector_goal": 7, "count_sector_sample": 3,
            "physical_sector_goal": 10, "physical_sector_sample": 4,
        })
        tracks = self.locations.sector_check_tracks(world)
        self.assertEqual(tracks, [
            [self.locations.milestone_name(n) for n in (3, 6, 7)],
            [self.locations.sector_name(n - 1) for n in (1, 5, 9)],
        ])
        self.assertEqual(len(multiworld.get_locations(1)), 6 + 134 + 1)
        slot = world.fill_slot_data()
        self.assertEqual((slot["slot_data_version"], slot["goal_sectors"]), (7, 100))
        self.assertEqual((slot["count_sector_goal"], slot["count_sector_sample"]), (7, 3))
        self.assertEqual((slot["physical_sector_goal"], slot["physical_sector_sample"]), (10, 4))
        restored, _ = self.make_world(passthrough=slot)
        self.assertEqual(self.locations.sector_check_tracks(restored), tracks)

    def test_neither_mode_retains_independent_victory_and_shop(self):
        world, multiworld = self.make_world(goal=100, mode="neither", extra_options={
            "count_sector_goal": 7, "physical_sector_goal": 10,
        })
        self.assertEqual(self.locations.sector_check_names(world), [])
        self.assertEqual(len(multiworld.get_locations(1)), 134 + 1)
        state = CollectionState(multiworld)
        self.assertFalse(multiworld.get_location("Victory", 1).can_reach(state))
        for name, maximum in world.progression_counts.items():
            for _ in range(maximum):
                state.collect(world.create_item(name), prevent_sweep=True)
        self.assertTrue(multiworld.get_location("Victory", 1).can_reach(state))

    def test_old_slot_keeps_verbose_names_and_legacy_settings(self):
        world, _ = self.make_world(goal=7, step=3)
        slot = dict(world.fill_slot_data())
        slot["slot_data_version"] = 6
        restored, _ = self.make_world(passthrough=slot)
        self.assertFalse(restored.separate_sector_tracks)
        package = restored.get_data_package_data()
        name = "Sectors Cleared: 000003"
        multidata = {
            "slot_info": {1: types.SimpleNamespace(game=restored.game)},
            "locations": {1: {package["location_name_to_id"][name]: ()}},
            "datapackage": {restored.game: package},
        }
        restored.modify_multidata(multidata)
        self.assertIn(name, multidata["datapackage"][restored.game]["location_name_to_id"])

    def test_remainder_and_goals_smaller_than_sample_have_final_check(self):
        for goal, step, expected in [(7, 3, [3, 6, 7]), (1, 1000, [1])]:
            with self.subTest(goal=goal, step=step):
                world, _ = self.make_world(goal, step)
                self.assertEqual(self.locations.sector_check_names(world),
                                 [self.locations.milestone_name(count) for count in expected])

    def test_all_mode_awards_each_count_despite_sample_setting(self):
        world, _ = self.make_world(goal=5, step=3)
        world.options.sector_checks.value = world.options.sector_checks.option_all
        self.assertEqual(self.locations.sector_check_names(world),
                         [self.locations.milestone_name(count) for count in range(1, 6)])

    def test_one_white_and_five_yellow_without_early_victory(self):
        world, multiworld = self.make_world()
        state = CollectionState(multiworld)
        self.assertEqual(self.rules.progression_points(state, 1), 0)
        names = self.locations.sector_check_names(world)
        reachable = [name for name in names if multiworld.get_location(name, 1).can_reach(state)]
        self.assertEqual(reachable, names[:1])
        state.collect(world.create_item(self.items.GRINDING_ITEM), prevent_sweep=True)
        reachable = [name for name in names if multiworld.get_location(name, 1).can_reach(state)]
        self.assertEqual(reachable, names[:6])
        self.assertFalse(multiworld.get_location("Victory", 1).can_reach(state))

    def test_each_progression_copy_expands_capacity_until_cap(self):
        for count in (1, 2, 50, 230, 690, 163842):
            capacities = [self.rules.sector_capacity(points, count)
                          for points in range(self.rules.MAX_POINTS + 1)]
            self.assertEqual(capacities[0], 1)
            self.assertEqual(capacities[-1], count)
            self.assertEqual(len(self.rules.required_points(count)), count)
            for before, after in zip(capacities, capacities[1:]):
                self.assertGreaterEqual(after, min(before + 1, count))

    def test_all_upgrade_copies_are_progression_and_unlock_goal(self):
        world, multiworld = self.make_world()
        state = CollectionState(multiworld)
        counts = world.progression_counts
        maximum_points = sum(counts.values())
        for name, maximum in counts.items():
            item = world.create_item(name)
            self.assertEqual(item.classification, ItemClassification.progression)
            for _ in range(maximum):
                state.collect(item, prevent_sweep=True)
        self.assertEqual(self.rules.progression_points(state, 1, counts), maximum_points)
        self.assertTrue(multiworld.get_location("Victory", 1).can_reach(state))
        self.assertTrue(all(multiworld.get_location(name, 1).can_reach(state)
                            for name in self.locations.sector_check_names(world)))
        state.collect(world.create_item("Progressive Upgrade: Wide Heads"), prevent_sweep=True)
        self.assertEqual(self.rules.progression_points(state, 1, counts), maximum_points)
        self.assertEqual(world.create_item("$50").classification, ItemClassification.filler)

    def test_new_physical_mode_is_capped_but_old_slot_retains_full_map(self):
        world, _ = self.make_world(mode="physical")
        names = self.locations.sector_check_names(world)
        self.assertEqual((len(names), names[0], names[-1]), (230, "Sector 000001", "Sector 000688"))
        legacy, multiworld = self.make_world(passthrough={
            "goal_sectors": 690, "sector_checks": "sample", "sector_sample": 3,
            "flag_checks": False, "site_checks": False, "achievement_checks": False,
        })
        names = self.locations.sector_check_names(legacy)
        self.assertTrue(legacy.legacy_sector_checks)
        self.assertEqual(len(names), 54614)
        self.assertTrue(multiworld.get_location(names[-1], 1).can_reach(CollectionState(multiworld)))

    def test_tracker_rebuilds_original_options_and_milestones(self):
        world, _ = self.make_world(goal=7, step=3)
        slot = world.fill_slot_data()
        restored, _ = self.make_world(goal=500, step=10, mode="physical",
                                      passthrough=world.interpret_slot_data(slot))
        self.assertFalse(restored.legacy_sector_checks)
        self.assertEqual(self.locations.sector_check_names(world), self.locations.sector_check_names(restored))

    def test_old_count_seed_keeps_old_pool_and_capacity(self):
        world, _ = self.make_world()
        slot = dict(world.fill_slot_data())
        slot.pop("vehicle_upgrades")
        slot["slot_data_version"] = 2
        restored, multiworld = self.make_world(passthrough=slot)
        restored.create_items()
        self.assertFalse(restored.vehicle_upgrades_enabled)
        state = CollectionState(multiworld)
        for name, maximum in self.items.BASE_PROGRESSION_COUNTS.items():
            for _ in range(maximum):
                state.collect(restored.create_item(name), prevent_sweep=True)
        self.assertTrue(multiworld.get_location("Victory", 1).can_reach(state))
        self.assertFalse(any(location.name.startswith("Buy Vehicle Upgrade:")
                             for location in multiworld.get_locations(1)))
        self.assertFalse(any(item.name.startswith("Progressive Vehicle Upgrade:")
                             for item in multiworld.itempool))

    def test_vehicle_models_types_and_existing_ids_remain_distinct(self):
        world, _ = self.make_world()
        slot = world.fill_slot_data()
        self.assertEqual(slot["item_grants"]["Progressive Upgrade: Capsule Tether"], ["tree", "logi.tether"])
        self.assertEqual(slot["item_grants"]["Progressive Vehicle Upgrade: Push Sweeper - Tuned Motors"],
                         ["vehicle_upgrade", "0:0"])
        self.assertEqual(slot["item_grants"]["Progressive Vehicle Upgrade: Ride-On Sweeper - Tuned Motors"],
                         ["vehicle_upgrade", "1:0"])
        self.assertEqual(sum(slot["vehicle_upgrades"].values()), 72)
        self.assertNotIn("4:1", slot["vehicle_upgrades"])
        self.assertEqual(slot["item_grants"]["Vehicle: Crew Transport Van"], ["vehicle", 4])
        self.assertEqual(slot["item_grants"]["Vehicle: Lunar Sweeper"], ["vehicle", 20])
        self.assertEqual(slot["item_grants"]["Vehicle: Mega Vacuum Rover"], ["vehicle", 21])
        self.assertEqual(self.items.ITEM_NAME_TO_ID["$50"], 36)
        self.assertEqual(self.items.ITEM_NAME_TO_ID["Vehicle: Crew Transport Van"], 33)
        self.assertEqual(self.locations.LOCATION_NAME_TO_ID["Buy Vehicle: Crew Transport Van"], 600060)

    def test_shop_checks_require_real_items_not_other_purchased_checks(self):
        world, multiworld = self.make_world(shuffle_tools=True)
        state = CollectionState(multiworld)
        can_reach = lambda name: multiworld.get_location(name, 1).can_reach(state)
        self.assertTrue(can_reach("Buy Upgrade: Servo Stride 1"))
        self.assertTrue(can_reach("Buy Upgrade: Servo Stride 3"))
        self.assertFalse(can_reach("Buy Upgrade: Lunar Leap 1"))
        self.assertFalse(can_reach("Buy Upgrade: Exo Frame 1"))
        state.collect(world.create_item("Progressive Upgrade: Servo Stride"), prevent_sweep=True)
        self.assertTrue(can_reach("Buy Upgrade: Lunar Leap 1"))
        self.assertFalse(can_reach("Buy Upgrade: Exo Frame 1"))
        for _ in range(2):
            state.collect(world.create_item("Progressive Upgrade: Servo Stride"), prevent_sweep=True)
            state.collect(world.create_item("Progressive Upgrade: Lunar Leap"), prevent_sweep=True)
        self.assertTrue(can_reach("Buy Upgrade: Exo Frame 1"))
        self.assertFalse(can_reach("Buy Container: Wide Broom 1"))
        state.collect(world.create_item("Progressive Container: Wide Broom"), prevent_sweep=True)
        self.assertFalse(can_reach("Buy Upgrade: Dust Compactor 1"))
        state.collect(world.create_item("Tool: Wide Broom"), prevent_sweep=True)
        self.assertFalse(can_reach("Buy Container: Wide Broom 1"))
        for name in ("Tool: Nail Brush", "Tool: Hand Brush", "Tool: Household Broom"):
            state.collect(world.create_item(name), prevent_sweep=True)
        self.assertTrue(can_reach("Buy Container: Wide Broom 1"))
        self.assertTrue(can_reach("Buy Upgrade: Dust Compactor 1"))
        self.assertFalse(can_reach("Buy Vehicle Upgrade: Push Sweeper - Tuned Motors 1"))
        state.collect(world.create_item("Vehicle: Push Sweeper"), prevent_sweep=True)
        self.assertTrue(can_reach("Buy Vehicle Upgrade: Push Sweeper - Tuned Motors 1"))

    def test_supply_wall_tool_checks_follow_the_brush_chain(self):
        world, multiworld = self.make_world(shuffle_tools=True)
        state = CollectionState(multiworld)
        for name, tool in self.items.TOOL_ITEMS:
            if tool == "toothbrush":
                continue
            with self.subTest(tool=tool):
                self.assertTrue(multiworld.get_location(f"Buy {name}", 1).can_reach(state))
                for later_name, _ in self.items.TOOL_ITEMS[self.items.TOOL_ITEMS.index((name, tool)) + 1:]:
                    self.assertFalse(multiworld.get_location(f"Buy {later_name}", 1).can_reach(state))
                state.collect(world.create_item(name), prevent_sweep=True)

    def test_every_vehicle_check_waits_for_the_construction_tool_chain(self):
        world, multiworld = self.make_world(shuffle_tools=True)
        state = CollectionState(multiworld)
        for name, _ in self.items.VEHICLE_ITEMS:
            state.collect(world.create_item(name), prevent_sweep=True)
        vehicle_checks = [location for location in multiworld.get_locations(1)
                          if location.name.startswith(("Buy Vehicle:", "Buy Vehicle Upgrade:"))]
        for name in ("Tool: Nail Brush", "Tool: Hand Brush", "Tool: Household Broom"):
            self.assertTrue(all(not location.can_reach(state) for location in vehicle_checks))
            state.collect(world.create_item(name), prevent_sweep=True)
        self.assertTrue(all(location.can_reach(state) for location in vehicle_checks))
        self.assertFalse(multiworld.get_location("Buy Container: Extra Wide Broom 1", 1).can_reach(state))

    def test_nail_brush_cannot_be_its_own_vehicle_prerequisite(self):
        world, multiworld = self.make_world(shuffle_tools=True)
        state = CollectionState(multiworld)
        blocked = multiworld.get_location("Buy Vehicle Upgrade: Push Sweeper - Tuned Motors 1", 1)
        blocked.place_locked_item(world.create_item("Tool: Nail Brush"))
        for name, maximum in self.items.PROGRESSION_COUNTS.items():
            if name != "Tool: Nail Brush":
                for _ in range(maximum):
                    state.collect(world.create_item(name), prevent_sweep=True)
        self.assertFalse(blocked.can_reach(state))
        self.assertTrue(multiworld.get_location("Buy Tool: Nail Brush", 1).can_reach(state))

    def test_legacy_shop_logic_is_not_silently_replaced(self):
        world, _ = self.make_world()
        slot = dict(world.fill_slot_data())
        self.assertTrue(slot["independent_shop"])
        self.assertEqual(slot["slot_data_version"], 7)
        slot.pop("independent_shop")
        slot["slot_data_version"] = 3
        legacy, multiworld = self.make_world(passthrough=slot)
        self.assertFalse(legacy.independent_shop)
        self.assertTrue(multiworld.get_location("Buy Upgrade: Exo Frame 1", 1)
                        .can_reach(CollectionState(multiworld)))

    def test_tools_are_vanilla_by_default_without_removing_their_checks(self):
        world, multiworld = self.make_world()
        self.assertEqual(world.options.shuffle_tools.default, 0)
        world.create_items()
        self.assertFalse(any(item.name.startswith("Tool: ") for item in multiworld.itempool))
        self.assertFalse(any(name.startswith("Tool: ") for name in world.progression_counts))
        self.assertEqual(len(multiworld.itempool), len(multiworld.get_unfilled_locations(1)))
        state = CollectionState(multiworld)
        for name, kind, _, _ in self.module.data.SHOP:
            if kind in {"tool", "container", "vehicle"}:
                self.assertTrue(multiworld.get_location(name, 1).can_reach(state), name)
        self.assertFalse(multiworld.get_location("Buy Vehicle Upgrade: Push Sweeper - Tuned Motors 1", 1)
                         .can_reach(state))
        state.collect(world.create_item("Vehicle: Push Sweeper"), prevent_sweep=True)
        self.assertTrue(multiworld.get_location("Buy Vehicle Upgrade: Push Sweeper - Tuned Motors 1", 1)
                        .can_reach(state))
        self.assertFalse(multiworld.get_location("Buy Upgrade: Dust Compactor 1", 1).can_reach(state))
        state.collect(world.create_item("Progressive Container: Extra Wide Broom"), prevent_sweep=True)
        self.assertTrue(multiworld.get_location("Buy Upgrade: Dust Compactor 1", 1).can_reach(state))
        self.assertFalse(world.fill_slot_data()["shuffle_tools"])

    def test_tool_shuffle_pool_and_tracker_round_trip(self):
        for shuffled in (False, True):
            with self.subTest(shuffle_tools=shuffled):
                world, multiworld = self.make_world(shuffle_tools=shuffled)
                world.create_items()
                tools = [item for item in multiworld.itempool if item.name.startswith("Tool: ")]
                self.assertEqual(len(tools), 5 if shuffled else 0)
                self.assertTrue(all(item.advancement for item in tools))
                restored, _ = self.make_world(passthrough=world.fill_slot_data(), shuffle_tools=not shuffled)
                self.assertEqual(bool(restored.options.shuffle_tools), shuffled)
                self.assertEqual(restored.progression_counts, world.progression_counts)

    def test_old_independent_shop_slots_keep_randomized_tools(self):
        world, _ = self.make_world()
        slot = dict(world.fill_slot_data())
        slot["slot_data_version"] = 4
        slot.pop("shuffle_tools")
        restored, multiworld = self.make_world(passthrough=slot)
        restored.create_items()
        self.assertTrue(restored.options.shuffle_tools)
        self.assertEqual(len([item for item in multiworld.itempool if item.name.startswith("Tool: ")]), 5)
        self.assertFalse(multiworld.get_location("Buy Vehicle: Push Sweeper", 1).can_reach(CollectionState(multiworld)))
        self.assertEqual(restored.fill_slot_data()["slot_data_version"], 4)

    def test_collector_uplink_is_excluded_from_new_seeds_but_keeps_its_ids(self):
        world, multiworld = self.make_world()
        world.create_items()
        name = "Progressive Upgrade: Collector Uplink"
        location = "Buy Upgrade: Collector Uplink 1"
        slot = world.fill_slot_data()
        self.assertNotIn(location, [check.name for check in multiworld.get_locations(1)])
        self.assertNotIn(name, [item.name for item in multiworld.itempool])
        self.assertNotIn(name, world.progression_counts)
        self.assertNotIn(name, slot["item_grants"])
        self.assertNotIn("tree:core:1", slot["purchase_locations"])
        self.assertEqual(self.items.ITEM_NAME_TO_ID[name], 13)
        self.assertEqual(self.locations.LOCATION_NAME_TO_ID[location], 600023)
        restored, restored_multiworld = self.make_world(passthrough=slot)
        self.assertNotIn(location, [check.name for check in restored_multiworld.get_locations(1)])
        self.assertEqual(restored.progression_counts, world.progression_counts)

    def test_version_five_seed_keeps_collector_uplink_for_tracker_compatibility(self):
        world, _ = self.make_world()
        slot = dict(world.fill_slot_data())
        slot["slot_data_version"] = 5
        restored, multiworld = self.make_world(passthrough=slot)
        restored.create_items()
        name = "Progressive Upgrade: Collector Uplink"
        self.assertIsNotNone(multiworld.get_location("Buy Upgrade: Collector Uplink 1", 1))
        self.assertEqual(len([item for item in multiworld.itempool if item.name == name]), 1)
        self.assertEqual(restored.progression_counts[name], 1)
        self.assertEqual(restored.fill_slot_data()["slot_data_version"], 5)
        self.assertEqual(restored.fill_slot_data()["item_grants"][name], ["tree", "core"])
        self.assertEqual(restored.fill_slot_data()["purchase_locations"]["tree:core:1"],
                         "Buy Upgrade: Collector Uplink 1")

    def test_minimal_seed_pool_fits_and_does_not_include_grinding_item(self):
        world, multiworld = self.make_world(goal=1, step=1000)
        world.create_items()
        self.assertEqual(len(multiworld.itempool), len(multiworld.get_unfilled_locations(1)))
        self.assertNotIn(self.items.GRINDING_ITEM, [item.name for item in multiworld.itempool])

    def test_real_restrictive_fill_is_beatable_across_goal_sizes(self):
        from Fill import distribute_items_restrictive

        settings = [(690, 3, "count"), (500, 10, "count"), (1, 1000, "count"), (690, 3, "physical")]
        for goal, step, mode, shuffled in [(*setting, shuffled) for setting in settings for shuffled in (False, True)]:
            with self.subTest(goal=goal, step=step, mode=mode, shuffle_tools=shuffled):
                world, multiworld = self.make_world(goal, step, mode, shuffle_tools=shuffled)
                world.create_items()
                distribute_items_restrictive(multiworld)
                self.assertFalse(multiworld.get_unfilled_locations(1))
                self.assertTrue(multiworld.can_beat_game())
                if goal == 690 and mode == "count":
                    sector_spheres = [
                        sphere for sphere in multiworld.get_spheres()
                        if any(location.name.startswith("Sectors Cleared:") for location in sphere)
                    ]
                    self.assertGreater(len(sector_spheres), 1)


if __name__ == "__main__":
    unittest.main()
