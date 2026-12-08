"""Orders the active mods of a selection into a load order.

The order is a fixed head (Prepatcher, Harmony, Core, DLC, Multiplayer, Multiplayer Compatibility), then a
topological sort of modDependencies, loadBefore and loadAfter of every About.xml and of the optional RimSort
community rules. A tie goes by TieBreakTier, then by name. The load-last mods load after every other mod except
the translation mods. The translation mods load last.
"""

import heapq
import json
from collections import defaultdict
from dataclasses import dataclass
from enum import Enum, IntEnum
from pathlib import Path
from typing import Any

from mod_catalog import ModSelection
from mod_meta import CORE_PACKAGE_ID, DLC_PACKAGE_IDS


class TieBreakTier(IntEnum):
    """Breaks a tie between two mods that no rule orders. The lower tier loads first."""

    HEAD = 0
    EARLY_FRAMEWORK = 1
    NORMAL = 2
    LOAD_LAST = 3
    TRANSLATION = 4


class VisitState(Enum):
    """Marks a mod in the depth-first search of find_cycle."""

    OPEN = "open"
    DONE = "done"


@dataclass(frozen=True)
class CommunityRule:
    """Holds the rule of one mod in the RimSort community rules. Every packageId is in lower case."""

    load_before: frozenset[str] = frozenset()
    load_after: frozenset[str] = frozenset()
    is_load_bottom: bool = False

    @classmethod
    def parse(cls, raw_rule: dict[str, Any]) -> "CommunityRule":
        """Reads one value of the "rules" object of communityRules.json."""
        return cls(
            load_before=frozenset(package_id.lower() for package_id in raw_rule.get("loadBefore") or {}),
            load_after=frozenset(package_id.lower() for package_id in raw_rule.get("loadAfter") or {}),
            is_load_bottom=bool(raw_rule.get("loadBottom", {}).get("value")),
        )


def read_community_rules(path: Path | None) -> dict[str, CommunityRule]:
    """Returns the rules of a RimSort communityRules.json by lower-case packageId, or no rules for a missing file."""
    if path is None or not path.is_file():
        return {}
    raw_rules = json.loads(path.read_text(encoding="utf-8-sig"))["rules"]
    return {package_id.lower(): CommunityRule.parse(raw_rule) for package_id, raw_rule in raw_rules.items()}


class LoadOrderBuilder:
    """Orders the active mods of a selection. An edge a -> b means that a loads before b."""

    # The fixed head of the load order, in this order, for the mods that are active.
    HEAD = (
        "zetrith.prepatcher",
        "brrainz.harmony",
        CORE_PACKAGE_ID,
        *DLC_PACKAGE_IDS,
        "rwmt.multiplayer",
        "rwmt.multiplayercompatibility",
    )
    # Framework mods that load early when no rule orders them.
    EARLY_FRAMEWORK_IDS = frozenset(
        {
            "unlimitedhugs.hugslib",
            "oskarpotocki.vanillafactionsexpanded.core",
            "imranfish.xmlextensions",
            "ccl.patchoperation.highlander",
            "adaptive.storage.framework",
            "jecrell.jecstools",
            "erdelf.humanoidalienraces",
        }
    )

    def __init__(self, selection: ModSelection, rules: dict[str, CommunityRule], load_last: frozenset[str]) -> None:
        self.selection = selection
        self.rules = rules
        self.load_last = load_last
        self.edges: dict[str, set[str]] = defaultdict(set)
        self.notes: list[str] = []
        self._add_head_edges()
        self._add_about_edges()
        self._add_rule_edges()
        self._add_last_edges()

    def order(self) -> tuple[list[str], list[str]]:
        """Returns the load order, and the NOTE lines with a CYCLE line when a cycle blocks some mods."""
        active = self.selection.active
        nodes = [package_id for package_id in self.HEAD if package_id in active]
        nodes += sorted(package_id for package_id in active if package_id not in self.HEAD)
        order = self._sort(nodes)
        if len(order) == len(nodes):
            return order, list(self.notes)
        blocked = [node for node in nodes if node not in order]
        cycle = find_cycle(blocked, self.edges)
        cycle_line = "CYCLE: " + (" -> ".join(cycle) if cycle else "?") + f" (blocked {len(blocked)})"
        return order + sorted(blocked), [*self.notes, cycle_line]

    def _add_edge(self, first: str, then: str) -> None:
        if first in self.selection.active and then in self.selection.active and first != then:
            self.edges[first].add(then)

    def _is_load_last_or_translation(self, package_id: str) -> bool:
        return package_id in self.load_last or self.selection.is_translation(package_id)

    def _add_head_edges(self) -> None:
        for index, first in enumerate(self.HEAD):
            for then in self.HEAD[index + 1 :]:
                self._add_edge(first, then)
        explicit_before: dict[str, set[str]] = defaultdict(set)
        for package_id, mod in self.selection.selected.items():
            explicit_before[package_id].update(mod.about.load_before + mod.about.force_load_before)
        for package_id, rule in self.rules.items():
            explicit_before[package_id].update(rule.load_before)
        for package_id in self.selection.active - set(self.HEAD):
            wanted = explicit_before.get(package_id, set())
            cut = min((self.HEAD.index(head) for head in self.HEAD if head in wanted), default=len(self.HEAD))
            if cut < len(self.HEAD):
                self.notes.append(f"NOTE: {package_id} explicitly loads before {self.HEAD[cut]}; placed above it")
            for head in self.HEAD[:cut]:
                self._add_edge(head, package_id)

    def _add_about_edges(self) -> None:
        for package_id, mod in self.selection.selected.items():
            for dependency in mod.about.dependency_ids:
                self._add_edge(dependency, package_id)
            for other in mod.about.load_before + mod.about.force_load_before:
                self._add_edge(package_id, other)
            for other in mod.about.load_after + mod.about.force_load_after:
                self._add_edge(other, package_id)

    def _add_rule_edges(self) -> None:
        for package_id, rule in self.rules.items():
            if package_id not in self.selection.active:
                continue
            for other in rule.load_before:
                self._add_edge(package_id, other)
            for other in rule.load_after:
                self._add_edge(other, package_id)
            if rule.is_load_bottom:
                self._add_bottom_edges(package_id)

    def _add_bottom_edges(self, bottom: str) -> None:
        # A load-last mod and a translation mod load after a bottom mod too (see _add_last_edges).
        for other in self.selection.active:
            if self._is_load_last_or_translation(other) or self._is_load_bottom(other):
                continue
            self._add_edge(other, bottom)

    def _is_load_bottom(self, package_id: str) -> bool:
        rule = self.rules.get(package_id)
        return rule is not None and rule.is_load_bottom

    def _add_last_edges(self) -> None:
        for last in self.load_last & self.selection.active:
            for other in self.selection.active:
                if not self._is_load_last_or_translation(other):
                    self._add_edge(other, last)
        for translation in filter(self.selection.is_translation, self.selection.active):
            for other in self.selection.active:
                if not self.selection.is_translation(other):
                    self._add_edge(other, translation)

    def _find_tie_break_priority(self, package_id: str) -> tuple[TieBreakTier, int, str]:
        if package_id in self.HEAD:
            return (TieBreakTier.HEAD, self.HEAD.index(package_id), "")
        if package_id in self.EARLY_FRAMEWORK_IDS:
            return (TieBreakTier.EARLY_FRAMEWORK, 0, package_id)
        if package_id in self.load_last:
            return (TieBreakTier.LOAD_LAST, 0, package_id)
        if self.selection.is_translation(package_id):
            return (TieBreakTier.TRANSLATION, 0, package_id)
        mod = self.selection.selected.get(package_id)
        return (TieBreakTier.NORMAL, 0, (mod.display_name if mod else package_id).lower())

    def _sort(self, nodes: list[str]) -> list[str]:
        # Kahn's algorithm. The heap picks the free mod with the lowest priority tuple.
        incoming = {node: 0 for node in nodes}
        for targets in self.edges.values():
            for target in targets:
                incoming[target] += 1
        heap = [(self._find_tie_break_priority(node), node) for node in nodes if incoming[node] == 0]
        heapq.heapify(heap)
        order = []
        while heap:
            _, node = heapq.heappop(heap)
            order.append(node)
            for target in self.edges.get(node, ()):
                incoming[target] -= 1
                if incoming[target] == 0:
                    heapq.heappush(heap, (self._find_tie_break_priority(target), target))
        return order


def find_cycle(blocked: list[str], edges: dict[str, set[str]]) -> list[str] | None:
    """Returns one cycle among the blocked mods, first node repeated at the end, for the CYCLE line."""
    remaining = set(blocked)
    state: dict[str, VisitState] = {}
    path: list[str] = []

    def visit(node: str) -> list[str] | None:
        state[node] = VisitState.OPEN
        path.append(node)
        for target in sorted(edges.get(node, ())):
            if target not in remaining:
                continue
            if state.get(target) is VisitState.OPEN:
                return [*path[path.index(target) :], target]
            if target not in state:
                cycle = visit(target)
                if cycle:
                    return cycle
        state[node] = VisitState.DONE
        path.pop()
        return None

    for start in blocked:
        if start not in state:
            cycle = visit(start)
            if cycle:
                return cycle
    return None
