from collections.abc import Mapping

from BaseClasses import CollectionState

from . import data, items
from .items import PROGRESSION_COUNTS


MAX_POINTS = sum(PROGRESSION_COUNTS.values())
YELLOW_BAND = 5


def tool_chain(state: CollectionState, player: int, tool_id: str, *, include_tool: bool) -> bool:
    # Conservatively model supply-wall access through the preceding brush receipts.
    index = next(index for index, (_, tool) in enumerate(items.TOOL_ITEMS) if tool == tool_id)
    return all(tool == "toothbrush" or state.has(name, player)
               for name, tool in items.TOOL_ITEMS[:index + int(include_tool)])


def shop_access(state: CollectionState, player: int, kind: str, item_id: str, *, shuffle_tools: bool = True) -> bool:
    if kind == "tool":
        return not shuffle_tools or tool_chain(state, player, item_id, include_tool=False)
    if kind == "container":
        return not shuffle_tools or tool_chain(state, player, item_id, include_tool=True)
    if shuffle_tools and kind in {"vehicle", "vehicle_upgrade"}:
        if not tool_chain(state, player, "household_broom", include_tool=True):
            return False
    if kind == "vehicle_upgrade":
        model = int(item_id.split(":")[0])
        name = next(name for name, index in items.VEHICLE_ITEMS if index == model)
        return state.has(name, player)
    if kind != "tree":
        return True
    names = {node: name for name, node, _ in items.TREE_ITEMS}
    if item_id == "clean.compactor":
        return any(
            state.has(container, player) and shop_access(state, player, "container", tool, shuffle_tools=shuffle_tools)
            for container, tool in items.CONTAINER_ITEMS
        )
    return all(state.has(names[node], player, level)
               for node, level in data.SHOP_REQUIREMENTS.get(item_id, ()))


def progression_points(state: CollectionState, player: int,
                       counts: Mapping[str, int] = PROGRESSION_COUNTS) -> int:
    return sum(min(state.count(name, player), maximum) for name, maximum in counts.items())


def sector_capacity(points: int, check_count: int, maximum_points: int = MAX_POINTS) -> int:
    points = min(points, maximum_points)
    return min(check_count, max(1 + points, check_count * points * points // (maximum_points * maximum_points)))


def required_points(check_count: int, maximum_points: int = MAX_POINTS) -> list[int]:
    requirements: list[int] = []
    for points in range(maximum_points + 1):
        capacity = sector_capacity(points, check_count, maximum_points)
        requirements.extend([points] * (capacity - len(requirements)))
    return requirements
