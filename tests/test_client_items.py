import importlib.util
import asyncio
import json
import logging
import sys
import tempfile
import types
import unittest
from pathlib import Path
from unittest.mock import patch


def load_client():
    class CommonContext:
        def __init__(self, server_address, password):
            self.server_seed_name = None
            self.team = None
            self.slot = None
            self.finished_game = False

        def on_package(self, cmd, args):
            pass

    common = types.ModuleType("CommonClient")
    common.CommonContext = CommonContext
    common.get_base_parser = None
    common.gui_enabled = False
    common.handle_url_arg = None
    common.logger = logging.getLogger("moon-client-test")
    common.server_loop = None
    net = types.ModuleType("NetUtils")
    net.ClientStatus = types.SimpleNamespace(CLIENT_GOAL=30)
    modules = {
        "colorama": types.ModuleType("colorama"),
        "Utils": types.ModuleType("Utils"),
        "CommonClient": common,
        "NetUtils": net,
    }
    spec = importlib.util.spec_from_file_location(
        "moon_client_test", Path(__file__).resolve().parents[1] / "world" / "moon_sweepers" / "client.py"
    )
    module = importlib.util.module_from_spec(spec)
    with patch.dict(sys.modules, modules):
        spec.loader.exec_module(module)
    return module


class ClientItemTests(unittest.IsolatedAsyncioTestCase):
    def setUp(self):
        self.module = load_client()
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.ctx = self.module.MoonContext(None, None, Path(self.temp.name))
        self.ctx.server_seed_name = "seed A"
        self.ctx.team = 0
        self.ctx.slot = 1
        self.ctx.auth = "Player"
        self.ctx._activate_bridge()
        self.ctx.item_names = {
            "Moon Sweepers": {1: "Tool: Toothbrush", 36: "$50"},
            "Other Game": {36: "Other game item"},
        }

    def queued(self):
        path = self.ctx.bridge / "items.jsonl"
        return [json.loads(line) for line in path.read_text().splitlines()] if path.exists() else []

    async def test_resolves_items_using_receiver_game(self):
        self.ctx.items_received = [
            types.SimpleNamespace(item=1, player=0),
            types.SimpleNamespace(item=36, player=2),
        ]
        await self.ctx._push_items()
        self.assertEqual(self.queued(), [
            {"index": 0, "item": "Tool: Toothbrush", "player": 0},
            {"index": 1, "item": "$50", "player": 2},
        ])
        self.assertEqual(self.ctx.items_sent, 2)

    async def test_unresolved_item_stays_pending_until_data_is_available(self):
        self.ctx.items_received = [
            types.SimpleNamespace(item=36, player=2),
            types.SimpleNamespace(item=999, player=2),
        ]
        with self.assertLogs("moon-client-test", level="WARNING"):
            await self.ctx._push_items()
        self.assertEqual(self.ctx.items_sent, 1)
        self.assertEqual([item["item"] for item in self.queued()], ["$50"])
        self.ctx.item_names["Moon Sweepers"][999] = "$100"
        await self.ctx._push_items()
        self.assertEqual(self.ctx.items_sent, 2)
        self.assertEqual([item["item"] for item in self.queued()], ["$50", "$100"])

    async def test_seed_team_and_slot_are_isolated_and_resume(self):
        first = self.ctx.bridge
        self.ctx.items_received = [types.SimpleNamespace(item=36, player=2)]
        await self.ctx._push_items()
        self.ctx.check_offset = 27
        self.ctx._write_offsets()
        (first / "item_offset.txt").write_text("42")
        (first / "checked.txt").write_text("Sector 000001\n")
        (first / "goal_sent.txt").write_text("1")
        original_queue = (first / "items.jsonl").read_bytes()

        for seed, team, slot in [("seed B", 0, 1), ("seed A", 0, 2), ("seed A", 1, 1)]:
            self.ctx.server_seed_name, self.ctx.team, self.ctx.slot = seed, team, slot
            self.ctx._activate_bridge()
            self.assertNotEqual(first, self.ctx.bridge)
            self.assertEqual((self.ctx.items_sent, self.ctx.check_offset), (0, 0))
            self.assertFalse(self.ctx.goal_sent)
            await self.ctx._push_items()
            self.assertEqual(len(self.queued()), 1)

        self.ctx.server_seed_name, self.ctx.team, self.ctx.slot = "seed A", 0, 1
        self.ctx._activate_bridge()
        self.assertEqual(self.ctx.bridge, first)
        self.assertEqual((self.ctx.items_sent, self.ctx.check_offset), (1, 27))
        self.assertTrue(self.ctx.goal_sent)
        await self.ctx._push_items()
        self.assertEqual((first / "items.jsonl").read_bytes(), original_queue)
        self.assertEqual((first / "item_offset.txt").read_text(), "42")
        self.assertEqual((first / "checked.txt").read_text(), "Sector 000001\n")

    async def test_reconnect_and_short_history_do_not_replay_items(self):
        self.ctx.items_received = [types.SimpleNamespace(item=36, player=2)]
        await self.ctx._push_items()
        queue = (self.ctx.bridge / "items.jsonl").read_bytes()
        self.ctx.server_address = "a different host:38281"
        self.ctx.on_package("Connected", {"slot_data": {"goal_sectors": 100}})
        self.ctx._activate_bridge()
        self.ctx._write_slot_data()
        await self.ctx._push_items()
        self.assertEqual((self.ctx.bridge / "items.jsonl").read_bytes(), queue)
        resumed = self.module.MoonContext(None, None, self.ctx.bridge_root)
        resumed.server_seed_name, resumed.team, resumed.slot = "seed A", 0, 1
        resumed.auth = "Player"
        resumed.items_received = self.ctx.items_received
        resumed.item_names = self.ctx.item_names
        resumed._activate_bridge()
        await resumed._push_items()
        self.assertEqual(resumed.items_sent, 1)
        self.assertEqual((resumed.bridge / "items.jsonl").read_bytes(), queue)
        self.ctx.items_sent = 2
        with self.assertLogs("moon-client-test", level="WARNING"):
            await self.ctx._push_items()
        self.assertEqual(self.ctx.items_sent, 2)
        self.assertEqual((self.ctx.bridge / "items.jsonl").read_bytes(), queue)

    async def test_legacy_files_untouched_and_configuration_published_for_new_slot(self):
        root = self.ctx.bridge_root
        (root / "items.jsonl").write_text("legacy queue")
        (root / "client_items.txt").write_text("999")
        self.ctx.slot_data = {"goal_sectors": 100}
        self.ctx._write_slot_data()
        first = self.ctx.bridge
        self.ctx.slot = 2
        self.ctx.on_package("Connected", {"slot_data": {"goal_sectors": 200}})
        self.ctx._activate_bridge()
        self.ctx._write_slot_data()
        descriptor = json.loads((root / "active.json").read_text())
        config = json.loads((self.ctx.bridge / "slot.json").read_text())
        self.assertEqual(descriptor["session"], self.ctx.bridge.name)
        self.assertEqual((config["seed_name"], config["team"], config["slot"]), ("seed A", 0, 2))
        self.assertEqual(config["goal_sectors"], 200)
        self.assertEqual(json.loads((first / "slot.json").read_text())["goal_sectors"], 100)
        self.assertEqual((root / "items.jsonl").read_text(), "legacy queue")
        self.assertEqual((root / "client_items.txt").read_text(), "999")
        self.assertEqual(self.ctx.items_sent, 0)

    async def test_missing_identity_does_not_publish_or_use_legacy_state(self):
        self.ctx.server_seed_name = None
        with self.assertRaises(ValueError):
            self.ctx._activate_bridge()
        self.assertFalse((self.ctx.bridge_root / "active.json").exists())

    async def test_switch_during_check_send_does_not_advance_another_session(self):
        self.ctx.name_to_id = {"Sector 000001": 1, "Sector 000002": 2}
        first = self.ctx.bridge
        (first / "checks.jsonl").write_text(
            '{"location":"Sector 000001"}\n{"location":"Sector 000002"}\n'
        )
        sent = []

        async def send_and_switch(locations):
            sent.extend(locations)
            self.ctx.slot = 2

        self.ctx.check_locations = send_and_switch
        await self.ctx._poll_checks()
        self.assertEqual(sent, [1])
        self.assertFalse((first / "client_offset.txt").exists())
        self.assertFalse(self.ctx._bridge_is_current())

    async def test_goal_is_resent_when_returning_to_completed_session(self):
        (self.ctx.bridge / "goal_sent.txt").write_text("1")
        self.ctx.bridge_identity = None
        self.ctx._activate_bridge()
        sent = []

        async def send(messages):
            sent.extend(messages)

        self.ctx.send_msgs = send
        await self.ctx._poll_checks()
        await self.ctx._poll_checks()
        self.assertEqual(sent, [{"cmd": "StatusUpdate", "status": 30}])

    async def test_bridge_loop_activates_and_reads_checks(self):
        self.ctx.name_to_id = {"Sector 000001": 1}
        (self.ctx.bridge / "checks.jsonl").write_text('{"location":"Sector 000001"}\n')
        sent = []

        async def check(locations):
            sent.extend(locations)

        self.ctx.check_locations = check
        self.ctx.items_received = []
        self.ctx.exit_event = asyncio.Event()
        self.ctx.bridge_identity = None
        self.ctx.location_names = {"Moon Sweepers": {1: "Sector 000001"}}
        task = asyncio.create_task(self.ctx.bridge_loop())
        try:
            await asyncio.sleep(0.05)
            self.assertTrue((self.ctx.bridge_root / "active.json").exists())
            self.assertEqual(sent, [1])
            self.assertGreater(self.ctx.check_offset, 0)
        finally:
            self.ctx.exit_event.set()
            task.cancel()
            with self.assertRaises(asyncio.CancelledError):
                await task


if __name__ == "__main__":
    unittest.main()
