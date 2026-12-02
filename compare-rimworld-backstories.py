#!/usr/bin/env python3
"""
compare-rimworld-backstory-defs.py

Compare RimWorld v1.2 backstory translation IDs against RimWorld v1.4+
DefInjected/BackstoryDef language IDs.

Outputs ONLY useful migration records:

  - IDs that changed, e.g.
      CaveworldIlluminator23 -> CaveworldIlluminator95

  - IDs from v1.2 that are missing in v1.4, e.g.
      SomeBackstory42 -> {MISSING}

Same IDs are omitted entirely.
New v1.4-only IDs are ignored entirely.

Usage:

  ./compare-rimworld-backstory-defs.py \
    /rimworld/1.2/Data/Core/Languages/Spanish/Backstories/Backstories.xml \
    /rimworld/1.4/Data/Core/Languages/SpanishLatin/DefInjected/BackstoryDef \
    > backstory-def-migration.json
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path
from xml.etree import ElementTree as ET


TRAILING_NUMBER_RE = re.compile(r"^(?P<base>.*?)(?P<number>\d+)$")


def strip_namespace(tag: str) -> str:
    if "}" in tag:
        return tag.rsplit("}", 1)[1]

    return tag


def backstory_base_name(def_name: str) -> str:
    """
    CaveworldIlluminator23 -> CaveworldIlluminator
    CaveworldIlluminator95 -> CaveworldIlluminator
    """
    match = TRAILING_NUMBER_RE.match(def_name)

    if not match:
        return def_name

    return match.group("base")


def parse_xml(path: Path) -> ET.Element:
    try:
        return ET.parse(path).getroot()
    except ET.ParseError as e:
        raise RuntimeError(f"Could not parse XML file: {path}: {e}") from e
    except FileNotFoundError as e:
        raise RuntimeError(f"File not found: {path}") from e


def extract_v12_defs(path: Path) -> set[str]:
    """
    v1.2 format usually looks like:

      <BackstoryTranslations>
        <CaveworldIlluminator23>
          <title>...</title>
          <titleShort>...</titleShort>
          <desc>...</desc>
        </CaveworldIlluminator23>
      </BackstoryTranslations>

    So every direct child of the root is treated as a backstory def.
    """
    root = parse_xml(path)
    defs: set[str] = set()

    for node in list(root):
        def_name = strip_namespace(node.tag)

        # Avoid weird empty/container nodes, just in case.
        if list(node):
            defs.add(def_name)

    return defs


def extract_v14_defs_from_file(path: Path) -> set[str]:
    """
    v1.4 DefInjected format usually looks like:

      <LanguageData>
        <CaveworldIlluminator95.title>...</CaveworldIlluminator95.title>
        <CaveworldIlluminator95.titleShort>...</CaveworldIlluminator95.titleShort>
        <CaveworldIlluminator95.baseDesc>...</CaveworldIlluminator95.baseDesc>
      </LanguageData>

    So the def name is the part before the first dot.
    """
    root = parse_xml(path)
    defs: set[str] = set()

    for node in root.iter():
        if node is root:
            continue

        tag = strip_namespace(node.tag)

        if "." not in tag:
            continue

        def_name, _field_name = tag.split(".", 1)
        defs.add(def_name)

    return defs


def extract_v14_defs(path: Path) -> set[str]:
    if path.is_file():
        return extract_v14_defs_from_file(path)

    if not path.is_dir():
        raise RuntimeError(f"v1.4 path is neither a file nor a directory: {path}")

    defs: set[str] = set()

    for xml_path in sorted(path.glob("*.xml")):
        defs.update(extract_v14_defs_from_file(xml_path))

    return defs


def index_defs_by_base_name(defs: set[str]) -> dict[str, list[str]]:
    index: dict[str, list[str]] = {}

    for def_name in defs:
        base_name = backstory_base_name(def_name)
        index.setdefault(base_name, []).append(def_name)

    for base_name in index:
        index[base_name].sort()

    return index


def compare_defs(v12_defs: set[str], v14_defs: set[str]) -> list[dict[str, str]]:
    v14_by_base_name = index_defs_by_base_name(v14_defs)

    results: list[dict[str, str]] = []

    for old_def in sorted(v12_defs):
        backstory = backstory_base_name(old_def)
        v14_candidates = v14_by_base_name.get(backstory, [])

        if not v14_candidates:
            results.append(
                {
                    "backstory": backstory,
                    "def v1.2": old_def,
                    "def v1.4": "{MISSING}",
                }
            )
            continue

        if old_def in v14_candidates:
            # Same ID exists in v1.4. Completely worthless for this investigation.
            continue

        if len(v14_candidates) == 1:
            results.append(
                {
                    "backstory": backstory,
                    "def v1.2": old_def,
                    "def v1.4": v14_candidates[0],
                }
            )
            continue

        # Multiple v1.4 defs have the same non-numeric base name.
        # This should be rare, but don't silently lie.
        results.append(
            {
                "backstory": backstory,
                "def v1.2": old_def,
                "def v1.4": "{AMBIGUOUS}: " + ", ".join(v14_candidates),
            }
        )

    return results


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Create a RimWorld v1.2 -> v1.4 backstory def migration map."
    )

    parser.add_argument(
        "v12_backstories_xml",
        type=Path,
        help="Path to v1.2 Languages/Spanish/Backstories/Backstories.xml",
    )

    parser.add_argument(
        "v14_backstorydef_path",
        type=Path,
        help="Path to v1.4 Languages/SpanishLatin/DefInjected/BackstoryDef/",
    )

    args = parser.parse_args()

    try:
        v12_defs = extract_v12_defs(args.v12_backstories_xml)
        v14_defs = extract_v14_defs(args.v14_backstorydef_path)
        results = compare_defs(v12_defs, v14_defs)

        print(json.dumps(results, indent=2, ensure_ascii=False))
        return 0

    except RuntimeError as e:
        print(f"ERROR: {e}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
