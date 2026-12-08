from dataclasses import dataclass

from Options import Choice, DefaultOnToggle, OptionGroup, PerGameCommonOptions, Range, Toggle


class SectorChecks(Choice):
    """How frequently sectors award checks, up to goal_sectors.

    all: every cleared sector.
    sample: every Nth cleared sector, plus the goal if it is not a multiple of N.
    With physical mode, these select individual sector IDs instead."""

    display_name = "Sector Checks"
    option_all = 0
    option_sample = 1
    default = 0


class SectorCheckMode(Choice):
    """Count: award checks in order as sectors are cleaned, regardless of their IDs.
    Physical: check specific sector IDs within the first goal_sectors IDs.
    Old seeds without this option retain their original full-map ID checks."""

    display_name = "Sector Check Mode"
    option_count = 0
    option_physical = 1
    default = 0


class SectorSample(Range):
    """When sector_checks is sample, award a check every N sectors."""

    display_name = "Sector Sample Step"
    range_start = 1
    range_end = 1000
    default = 10


class FlagChecks(DefaultOnToggle):
    """Raising one of the 195 country flags is a check."""

    display_name = "Flag Checks"


class SiteChecks(DefaultOnToggle):
    """Surveying one of the 26 lunar lander/rover/crash sites is a check."""

    display_name = "Lunar Site Checks"


class AchievementChecks(DefaultOnToggle):
    """Unlocking one of the 33 Steam achievements is a check."""

    display_name = "Achievement Checks"


class MoneyMultiplier(Choice):
    """Scale every money item by this multiplier. Higher values mean faster early upgrades."""

    display_name = "Money Multiplier"
    option_x1 = 1
    option_x2 = 2
    option_x3 = 3
    option_x4 = 4
    option_x5 = 5
    option_x10 = 10
    option_x20 = 20
    option_x100 = 100
    default = 1


class ShuffleTools(Toggle):
    """Put the five purchasable brushes in the item pool instead of granting them when bought.

    Off: tools are ordinary cash purchases and immediately usable; buying one still sends its AP check.
    Containers, upgrade-tree effects and vehicles remain shuffled."""

    display_name = "Shuffle Tools"


class GoalSectors(Range):
    """Clean this many sectors to finish the seed. The 12 initially empty sectors do not count."""

    display_name = "Goal: Sectors Cleaned"
    range_start = 1
    range_end = 163830
    default = 500


OPTION_GROUPS = [
    OptionGroup("Checks", [SectorCheckMode, SectorChecks, SectorSample, FlagChecks, SiteChecks, AchievementChecks]),
    OptionGroup("Items", [ShuffleTools]),
    OptionGroup("Goal", [GoalSectors, MoneyMultiplier]),
]


@dataclass
class MoonSweepersOptions(PerGameCommonOptions):
    shuffle_tools: ShuffleTools
    sector_check_mode: SectorCheckMode
    sector_checks: SectorChecks
    sector_sample: SectorSample
    flag_checks: FlagChecks
    site_checks: SiteChecks
    achievement_checks: AchievementChecks
    goal_sectors: GoalSectors
    money_multiplier: MoneyMultiplier
