#!/usr/bin/env python3
# ==== extract-backstories.py ====
"""
extract-backstories.py
Extract RimWorld backstory IDs and their ENGLISH descriptions, emitting a
Markdown document to STDOUT showing each BackstoryID and its description.

The English description is read from the `<!-- EN: ... -->` comment that
immediately precedes the localized <desc>/<baseDesc> element. The localized
(e.g. Spanish) text itself is never displayed.

Supports both formats:
  - v1.2 Backstories.xml (direct children of root, <desc> field)
  - v1.4+ DefInjected/BackstoryDef (Def.field tags, .baseDesc/.desc field)

Usage:
  ./extract-backstories.py \
    /rimworld/1.2/Data/Core/Languages/Spanish/Backstories/Backstories.xml \
    > backstories.md

  ./extract-backstories.py \
    /rimworld/1.4/Data/Core/Languages/SpanishLatin/DefInjected/BackstoryDef \
    > backstories.md
"""
from __future__ import annotations

import argparse
import sys
from pathlib import Path
from xml.etree import ElementTree as ET

DESC_FIELDS = ("desc", "baseDesc")
EN_PREFIX = "EN:"


def strip_namespace(tag: str) -> str:
    if "}" in tag:
        return tag.rsplit("}", 1)[1]
    return tag


def parse_xml(path: Path) -> ET.Element:
    # Preserve comments so we can read the `<!-- EN: ... -->` English text.
    parser = ET.XMLParser(target=ET.TreeBuilder(insert_comments=True))
    try:
        return ET.parse(path, parser=parser).getroot()
    except ET.ParseError as e:
        raise RuntimeError(f"Could not parse XML file: {path}: {e}") from e
    except FileNotFoundError as e:
        raise RuntimeError(f"File not found: {path}") from e


def is_comment(node) -> bool:
    return callable(node.tag) and node.tag is ET.Comment


def en_comment_text(node) -> str | None:
    """Return the English text from an `<!-- EN: ... -->` comment, else None."""
    if not is_comment(node):
        return None
    text = (node.text or "").strip()
    if text.startswith(EN_PREFIX):
        return text[len(EN_PREFIX):].strip()
    return None


def extract_from_v12_file(path: Path) -> dict[str, str]:
    """
    v1.2 format:
      <BackstoryTranslations>
        <AbandonedChild23>
          <!-- EN: ... -->
          <desc>...spanish...</desc>
        </AbandonedChild23>
      </BackstoryTranslations>
    The English text comes from the `<!-- EN: ... -->` comment immediately
    preceding the <desc> element.
    """
    root = parse_xml(path)
    out: dict[str, str] = {}
    for node in list(root):
        if is_comment(node):
            continue
        if not list(node):
            continue
        def_name = strip_namespace(node.tag)
        desc = ""
        prev_en: str | None = None
        for child in node:
            en = en_comment_text(child)
            if en is not None:
                prev_en = en
                continue
            if is_comment(child):
                continue
            if strip_namespace(child.tag) in DESC_FIELDS:
                desc = prev_en or ""
                break
            prev_en = None
        out[def_name] = desc
    return out


def extract_from_v14_file(path: Path) -> dict[str, str]:
    """
    v1.4 DefInjected format:
      <LanguageData>
        <CaveworldIlluminator95.title>...</CaveworldIlluminator95.title>
        <!-- EN: ... -->
        <CaveworldIlluminator95.baseDesc>...spanish...</CaveworldIlluminator95.baseDesc>
      </LanguageData>
    The English text comes from the `<!-- EN: ... -->` comment immediately
    preceding the .desc/.baseDesc element.
    """
    root = parse_xml(path)
    out: dict[str, str] = {}
    prev_en: str | None = None
    for node in list(root):
        en = en_comment_text(node)
        if en is not None:
            prev_en = en
            continue
        if is_comment(node):
            continue
        tag = strip_namespace(node.tag)
        if "." not in tag:
            prev_en = None
            continue
        def_name, field_name = tag.split(".", 1)
        out.setdefault(def_name, "")
        if field_name in DESC_FIELDS:
            out[def_name] = prev_en or ""
        prev_en = None
    return out


def looks_like_v14(path: Path) -> bool:
    try:
        root = parse_xml(path)
    except RuntimeError:
        return False
    for node in root.iter():
        if node is root or is_comment(node):
            continue
        if "." in strip_namespace(node.tag):
            return True
    return False


def extract_from_file(path: Path) -> dict[str, str]:
    if looks_like_v14(path):
        return extract_from_v14_file(path)
    return extract_from_v12_file(path)


def extract(path: Path) -> dict[str, str]:
    if path.is_file():
        return extract_from_file(path)
    if not path.is_dir():
        raise RuntimeError(f"Path is neither a file nor a directory: {path}")
    out: dict[str, str] = {}
    for xml_path in sorted(path.glob("*.xml")):
        for def_name, desc in extract_from_file(xml_path).items():
            if desc or def_name not in out:
                out[def_name] = desc
    return out


def render_markdown(backstories: dict[str, str]) -> str:
    lines: list[str] = ["# Backstories", ""]
    for def_name in sorted(backstories):
        desc = backstories[def_name] or "_(no description)_"
        lines.append(f"## {def_name}")
        lines.append("")
        lines.append(desc)
        lines.append("")
    return "\n".join(lines)


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Extract RimWorld backstory IDs and descriptions as Markdown."
    )
    parser.add_argument(
        "version_path",
        type=Path,
        help="Path to a Backstories.xml file or a DefInjected/BackstoryDef directory.",
    )
    args = parser.parse_args()
    try:
        backstories = extract(args.version_path)
        print(render_markdown(backstories))
        return 0
    except RuntimeError as e:
        print(f"ERROR: {e}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
