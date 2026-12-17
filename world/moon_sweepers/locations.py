from __future__ import annotations

from BaseClasses import Location

from . import data


class MoonSweepersLocation(Location):
    game = data.GAME_NAME


VICTORY_NAME = "Victory"
VICTORY_ID = 999_999


def sector_name(index: int) -> str:
    """1-based display name for a 0-based sector/region id."""
    return f"Sector {index + 1:06d}"


def milestone_name(count: int) -> str:
    return f"Sectors Cleared: {count:06d}"


def ordinal(number: int) -> str:
    suffix = "th" if 11 <= number % 100 <= 13 else {1: "st", 2: "nd", 3: "rd"}.get(number % 10, "th")
    return f"{number}{suffix}"


def network_location_name(name: str) -> str:
    if name.startswith("Sector "):
        return str(int(name[len("Sector "):]))
    if name.startswith("Sectors Cleared: "):
        return ordinal(int(name[len("Sectors Cleared: "):]))
    return name


def build_all_names() -> dict[str, int]:
    table: dict[str, int] = {}
    for i in range(data.SECTOR_COUNT):
        table[sector_name(i)] = 1 + i
        table[milestone_name(i + 1)] = 700_000 + i
    base = 300_000
    for i, name in enumerate(data.FLAGS):
        table[f"Flag: {name}"] = base + i
    base = 400_000
    for i, name in enumerate(data.SITES):
        table[f"Site: {name}"] = base + i
    base = 500_000
    for i, name in enumerate(data.ACHIEVEMENTS):
        table[f"Achievement: {name}"] = base + i
    base = 600_000
    for i, (name, _kind, _item_id, _level) in enumerate(data.SHOP):
        table[name] = base + i
    return table


ALL_LOCATION_NAMES = build_all_names()
LOCATION_NAME_TO_ID = ALL_LOCATION_NAMES


def track_settings(world, track: str) -> tuple[int, int]:
    goal = getattr(world.options, f"{track}_sector_goal").value or world.options.goal_sectors.value
    step = getattr(world.options, f"{track}_sector_sample").value
    if not step:
        step = (world.options.sector_sample.value
                if world.options.sector_checks.value == world.options.sector_checks.option_sample else 1)
    if track == "physical" and world.legacy_sector_checks:
        goal = data.SECTOR_COUNT
    return goal, step


def sector_check_tracks(world) -> list[list[str]]:
    mode = world.options.sector_check_mode.current_key
    tracks = []
    if mode in ("count", "both"):
        goal, step = track_settings(world, "count")
        tracks.append([milestone_name(min(index + step, goal)) for index in range(0, goal, step)])
    if mode in ("physical", "both"):
        goal, step = track_settings(world, "physical")
        tracks.append([sector_name(index) for index in range(0, goal, step)])
    return tracks


def sector_check_names(world) -> list[str]:
    return [name for track in sector_check_tracks(world) for name in track]


def included_names(world) -> list[str]:
    names: list[str] = sector_check_names(world)
    if world.options.flag_checks:
        names.extend(f"Flag: {n}" for n in data.FLAGS)
    if world.options.site_checks:
        names.extend(f"Site: {n}" for n in data.SITES)
    if world.options.achievement_checks:
        names.extend(f"Achievement: {n}" for n in data.ACHIEVEMENTS)
    names.extend(name for name, _kind, _item_id, _level in world.shop_entries)
    names.append(VICTORY_NAME)
    return names
