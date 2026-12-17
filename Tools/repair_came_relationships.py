#!/usr/bin/env python3
"""Repair the Came relationship records in a RimWorld save and Stargate buffer.

The operation is deliberately allow-listed: only the eleven generated dead
world-pawn records are removed, and all references to them are first mapped to
the known original pawn IDs.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path

from lxml import etree


CAME = "733263"
ORIGINALS = {
    "Danny": "152682",
    "Cass": "1104063",
    "Mouse": "2827196",
    "Tiffy": "799371",
}
FAKES = {
    "1403466": "152682", "1404095": "152682", "1404141": "152682",
    "1403470": "1104063", "1404098": "1104063", "1404145": "1104063",
    "1403474": "2827196", "1404102": "2827196", "1404148": "2827196",
    "1404110": "799371", "1404152": "799371",
}
FAKE_NAMES = {
    "1403466": ("Daniel", "Danny", "Female"), "1404095": ("Daniel", "Danny", "Female"),
    "1404141": ("Daniel", "Danny", "Female"), "1403470": ("Cass", "Owen", "Female"),
    "1404098": ("Cass", "Owen", "Female"), "1404145": ("Cass", "Owen", "Female"),
    "1403474": ("Lori", "Mouse", "Female"), "1404102": ("Lori", "Mouse", "Female"),
    "1404148": ("Lori", "Mouse", "Female"), "1404110": ("Paulette", "Tiffy", "Female"),
    "1404152": ("Paulette", "Tiffy", "Female"),
}
EXACT = {"634046": "Spouse", "643845": "ExSpouse", "1221038": "Spouse",
         "799371": "Spouse", "72945": "Fiance", "1080830": "Fiance",
         "152682": "Spouse", "1104063": "Spouse", "2827196": "Spouse"}
# This is the real on-map Tiffy and must remain a separate pawn from the
# historical/world-pawn Tiffy 799371.
RELATIONS = {**EXACT, "1403465": "Spouse"}
CHILDREN = {"760900", "1370128", "1778817", "3363612", "3533199"}


def parse(path: Path):
    return etree.parse(str(path), etree.XMLParser(remove_blank_text=False, recover=False))


def sha256(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def replace_refs(root, mapping):
    counts = {k: 0 for k in mapping}
    for e in root.iter():
        if e.text:
            old = e.text
            new = old
            for fake, original in mapping.items():
                old_new = new
                if new == f"Thing_Human{fake}":
                    new = f"Thing_Human{original}"
                if e.tag == "pawn" and new == fake:
                    new = original
                counts[fake] += int(old_new != new)
            if new != old:
                e.text = new
    return counts


def pawn_node(root, ident):
    # Pawn records use either <thing> (map pawns) or <li> (world pawns).
    return root.xpath("//*[id=$id and kindDef]", id=f"Human{ident}")


def relation_container(root, ident):
    nodes = pawn_node(root, ident)
    return nodes[0].find(".//directRelations") if nodes else None


def row_key(row):
    return (row.findtext("otherPawn") or "", row.findtext("def") or "")


def dedup_rows(container):
    if container is None:
        return 0
    seen = set()
    removed = 0
    for row in list(container):
        key = row_key(row)
        if key in seen:
            container.remove(row)
            removed += 1
        else:
            seen.add(key)
    return removed


def names(root):
    result = {}
    for n in root.xpath("//*[id]"):
        ident = n.findtext("id")
        name = n.find("name")
        if ident and name is not None:
            result[ident.removeprefix("Human")] = {
                "first": name.findtext("first") or "",
                "nick": name.findtext("nick") or "",
                "last": name.findtext("last") or "",
                "gender": n.findtext("gender") or "Male",
            }
    return result


def ensure_row(container, ident, definition, start="126412679"):
    target = f"Thing_Human{ident}"
    rows = [r for r in container if r.findtext("otherPawn") == target]
    if rows:
        keep = max(rows, key=lambda r: int(r.findtext("startTicks") or 0))
        keep.find("def").text = definition
        for row in rows:
            if row is not keep:
                container.remove(row)
        return keep
    row = etree.Element("li")
    etree.SubElement(row, "def").text = definition
    etree.SubElement(row, "startTicks").text = start
    etree.SubElement(row, "otherPawn").text = target
    container.append(row)
    return row


def normalize_snapshot(container, allowed, names_by_id):
    """Normalize Stargate implant relationship snapshots by pawn ID."""
    if container is None:
        return 0
    removed = 0
    seen = set()
    for row in list(container):
        ident = row.findtext("pawn") or ""
        if ident not in allowed or ident in seen:
            container.remove(row)
            removed += 1
            continue
        seen.add(ident)
        row.find("relationship").text = allowed[ident]
        info = names_by_id.get(ident)
        if info is not None:
            n = row.find("name")
            for field in ("first", "nick", "last"):
                if n is not None and n.find(field) is not None:
                    n.find(field).text = info[field]
            if row.find("gender") is not None:
                row.find("gender").text = info["gender"]
    for ident, definition in allowed.items():
        if ident in seen:
            continue
        row = etree.Element("li")
        etree.SubElement(row, "pawn").text = ident
        n = etree.SubElement(row, "name", Class="NameTriple")
        info = names_by_id.get(ident, {"first": "", "nick": "", "last": "", "gender": ""})
        for field in ("first", "nick", "last"):
            etree.SubElement(n, field).text = info[field]
        etree.SubElement(row, "gender").text = info["gender"]
        etree.SubElement(row, "relationship").text = definition
        container.append(row)
    return removed


def repair_save(tree):
    root = tree.getroot()
    pawn_names = names(root)
    generated_records = {}
    for fake in FAKES:
        records = root.xpath("//worldPawns/*/li[id=$id]", id=f"Human{fake}")
        if len(records) > 1:
            raise ValueError(f"expected one generated world pawn {fake}, found {len(records)}")
        if records:
            record = records[0]
            expected = FAKE_NAMES[fake]
            actual = (record.findtext("name/first"), record.findtext("name/nick"), record.findtext("gender"))
            if actual != expected or record.find("faction") is not None and record.findtext("faction") not in (None, "null"):
                raise ValueError(f"generated pawn {fake} failed conservative identity validation: {actual}")
            if record.xpath('.//*[contains(@Class,"Implant") or contains(local-name(), "implant")]'):
                raise ValueError(f"generated pawn {fake} unexpectedly contains an implant")
            generated_records[fake] = records[0]
    if generated_records and len(generated_records) != len(FAKES):
        raise ValueError("partial generated-pawn set found; refusing ambiguous repair")
    refs = replace_refs(root, FAKES)
    removed = []
    for fake in FAKES:
        if fake in generated_records:
            generated_records[fake].getparent().remove(generated_records[fake])
            removed.append(fake)

    came = relation_container(root, CAME)
    if came is None:
        raise ValueError("Came directRelations missing")
    # The resolver's original nine relationships, retaining polygamy.
    for ident, definition in RELATIONS.items():
        ensure_row(came, ident, definition)
    # Rows not in the allow-list are stale generated resolver output.
    for row in list(came):
        ident = (row.findtext("otherPawn") or "").removeprefix("Thing_Human")
        if ident not in RELATIONS:
            came.remove(row)
    came_dupes = dedup_rows(came)
    snapshot_rows_removed = 0
    came_pawn = pawn_node(root, CAME)[0]
    for snapshot in came_pawn.xpath(".//relationships"):
        snapshot_rows_removed += normalize_snapshot(snapshot, RELATIONS, pawn_names)
    # Implant relationship snapshots on counterpart pawns also contain a
    # serialized Came row. Reconcile only that row and retain every unrelated
    # relationship in each counterpart snapshot.
    counterpart_snapshot_rows = 0
    for snapshot in root.xpath("//relationships"):
        owner = None
        for ancestor in snapshot.iterancestors():
            ident = ancestor.findtext("id")
            if ident and ident.startswith("Human"):
                owner = ident.removeprefix("Human")
                break
        if owner not in RELATIONS:
            continue
        rows = [row for row in snapshot if row.findtext("pawn") == CAME]
        for row in rows[1:]:
            snapshot.remove(row)
            counterpart_snapshot_rows += 1
        if rows:
            row = rows[0]
            row.find("relationship").text = RELATIONS[owner]
            n = row.find("name")
            came_info = pawn_names[CAME]
            if n is not None:
                for field in ("first", "nick", "last"):
                    if n.find(field) is not None:
                        n.find(field).text = came_info[field]
            if row.find("gender") is not None:
                row.find("gender").text = came_info["gender"]
        else:
            row = etree.Element("li")
            etree.SubElement(row, "pawn").text = CAME
            n = etree.SubElement(row, "name", Class="NameTriple")
            came_info = pawn_names[CAME]
            for field in ("first", "nick", "last"):
                etree.SubElement(n, field).text = came_info[field]
            etree.SubElement(row, "gender").text = came_info["gender"]
            etree.SubElement(row, "relationship").text = RELATIONS[owner]
            snapshot.append(row)
    # Null pregnancy approach keys are serializer debris. Remove each key and
    # its parallel value only for Came and the repaired counterpart pawns.
    pregnancy_nulls_removed = 0
    for ident in (CAME, *RELATIONS):
        for p in pawn_node(root, ident):
            for approach in p.xpath(".//pregnancyApproaches"):
                keys = approach.find("keys")
                values = approach.find("values")
                if keys is None or values is None:
                    continue
                key_rows, value_rows = list(keys), list(values)
                for index in range(len(key_rows) - 1, -1, -1):
                    if (key_rows[index].text or "").strip() in ("", "null"):
                        keys.remove(key_rows[index])
                        if index < len(value_rows):
                            values.remove(value_rows[index])
                        pregnancy_nulls_removed += 1

    reciprocal = 0
    for ident, definition in RELATIONS.items():
        other = relation_container(root, ident)
        if other is not None:
            reciprocal += dedup_rows(other)
            ensure_row(other, CAME, definition)

    # Ensure all five children retain a Parent edge to Came.
    children_added = 0
    for ident in CHILDREN:
        c = relation_container(root, ident)
        if c is None:
            continue
        before = len([r for r in c if r.findtext("def") == "Parent" and r.findtext("otherPawn") == f"Thing_Human{CAME}"])
        ensure_row(c, CAME, "Parent", "126412679")
        children_added += int(before == 0)

    # The counterpart is not an active <thing> in this save, so the save-side
    # consistency check is explicitly reported. Buffer data supplies the bond.
    came_hediff = pawn_node(root, CAME)[0].xpath('.//li[@Class="Hediff_PsychicBond"]')
    came_gene = pawn_node(root, CAME)[0].xpath('.//li[@Class="Gene_PsychicBonding"]')
    counterpart = pawn_node(root, "634046")
    bond_counterpart_absent = not counterpart or not counterpart[0].xpath('.//*[self::li and (@Class="Hediff_PsychicBond" or @Class="Gene_PsychicBonding")]')
    if came_hediff and came_hediff[0].findtext("target") not in (None, "null", "Thing_Human634046"):
        raise ValueError("Came PsychicBond target conflicts with original 634046")
    if came_gene and came_gene[0].findtext("bondedPawn") not in (None, "null", "Thing_Human634046"):
        raise ValueError("Came PsychicBonding gene target conflicts with original 634046")
    if came_hediff and (came_hediff[0].findtext("target") in (None, "null")):
        came_hediff[0].find("target").text = "Thing_Human634046"
    if came_gene and (came_gene[0].findtext("bondedPawn") in (None, "null")):
        came_gene[0].find("bondedPawn").text = "Thing_Human634046"
    return {"reference_replacements": refs, "removed_fake_pawns": removed,
            "came_duplicate_rows_removed": came_dupes,
            "came_snapshot_rows_removed": snapshot_rows_removed,
            "counterpart_snapshot_duplicate_rows_removed": counterpart_snapshot_rows,
            "null_pregnancy_approaches_removed": pregnancy_nulls_removed,
            "reciprocal_duplicate_rows_removed": reciprocal,
            "children_parent_rows_added": children_added,
            "bond_counterpart_bond_absent": bond_counterpart_absent}


def repair_buffer(tree, save_root):
    root = tree.getroot()
    replace_refs(root, FAKES)
    names_by_id = names(save_root)
    rels = root.xpath("//relationships")
    if not rels:
        raise ValueError("buffer relationship snapshot missing")
    rel = rels[0]
    # Keep the newest relationship per person. The source social records make
    # Tiffy's spouse and Gage's fiance the current states.
    chosen = {ident: definition for ident, definition in EXACT.items()}
    # Social history is chronological. Keep each pawn's latest row, then
    # apply the resolver's current relationship state.
    social = root.find(".//social/directRelations")
    if social is not None:
        latest = {}
        for row in list(social):
            ident = (row.findtext("otherPawn") or "").removeprefix("Thing_Human")
            if ident not in chosen:
                social.remove(row)
                continue
            previous = latest.get(ident)
            if previous is None or int(row.findtext("startTicks") or 0) >= int(previous.findtext("startTicks") or 0):
                if previous is not None:
                    social.remove(previous)
                latest[ident] = row
            else:
                social.remove(row)
        for ident, definition in chosen.items():
            row = latest.get(ident)
            if row is None:
                row = etree.Element("li")
                etree.SubElement(row, "def")
                etree.SubElement(row, "startTicks").text = "0"
                etree.SubElement(row, "otherPawn").text = f"Thing_Human{ident}"
                social.append(row)
            row.find("def").text = definition
    for row in list(rel):
        ident = row.findtext("pawn") or ""
        if ident not in chosen:
            rel.remove(row)
            continue
        row.find("relationship").text = chosen[ident]
    seen = set()
    for row in list(rel):
        ident = row.findtext("pawn")
        if ident in seen:
            rel.remove(row)
        else:
            seen.add(ident)
    for ident, definition in chosen.items():
        rows = [r for r in rel if r.findtext("pawn") == ident]
        if not rows:
            row = etree.Element("li")
            etree.SubElement(row, "pawn").text = ident
            etree.SubElement(row, "relationship")
            rel.append(row)
            rows = [row]
        row = rows[0]
        row.find("relationship").text = definition
        info = names_by_id.get(ident)
        if info:
            n = row.find("name")
            if n is None:
                n = etree.SubElement(row, "name", Class="NameTriple")
            for field in ("first", "nick", "last"):
                x = n.find(field)
                if x is None:
                    x = etree.SubElement(n, field)
                x.text = info[field]
            g = row.find("gender")
            if g is None:
                g = etree.SubElement(row, "gender")
            g.text = info["gender"]
    return {"buffer_relationship_rows": len(rel), "buffer_relationship_ids": sorted(chosen)}


def write(tree, path):
    path.parent.mkdir(parents=True, exist_ok=True)
    tree.write(str(path), encoding="UTF-8", xml_declaration=True, pretty_print=True)


def semantic(tree):
    return etree.tostring(tree, method="c14n", with_comments=False)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--save", type=Path, default=Path("/rimworld/user-config/Saves/2026-08-21.rws"))
    ap.add_argument("--buffer", type=Path, default=Path("/code/Stargate/Stargate.xml"))
    ap.add_argument("--out", type=Path, default=Path("/tmp/stargate-came-repair"))
    args = ap.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    save = parse(args.save)
    buf = parse(args.buffer)
    save_report = repair_save(save)
    buffer_report = repair_buffer(buf, parse(args.save).getroot())
    save_path = args.out / "2026-08-21.repaired.rws"
    buffer_path = args.out / "Stargate.repaired.xml"
    write(save, save_path)
    write(buf, buffer_path)
    # A second pass must be a no-op semantically, proving that the staged
    # artifact is safe to hand to the parent for review.
    save2 = parse(save_path)
    buf2 = parse(buffer_path)
    repair_save(save2)
    repair_buffer(buf2, parse(args.save).getroot())
    if semantic(save) != semantic(save2) or semantic(buf) != semantic(buf2):
        raise AssertionError("repair is not idempotent")
    report = {"source": {"save": str(args.save), "save_sha256": sha256(args.save),
                          "buffer": str(args.buffer), "buffer_sha256": sha256(args.buffer)},
              "outputs": {"save": str(save_path), "buffer": str(buffer_path)},
              **save_report, **buffer_report,
              "idempotence": "passed",
              "risks": ["Original 634046 is present off-map but has no reciprocal psychic-bond hediff or gene; only Came's known null targets were restored."]}
    (args.out / "repair-report.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main()
