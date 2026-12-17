#!/usr/bin/env python3
"""Conservatively repair duplicate Stargate travelers without reserializing XML."""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
from dataclasses import dataclass, field
import hashlib
import os
from pathlib import Path
import re
import shutil
import tempfile
import time
from xml.parsers import expat


@dataclass(eq=False)
class Node:
    name: str
    start: int
    open_end: int
    attrs: dict
    parent: Node | None = None
    children: list = field(default_factory=list)
    chunks: list = field(default_factory=list)
    end: int = 0
    text_end: int = 0
    empty: bool = False

    @property
    def text(self):
        return ''.join(self.chunks).strip() if not self.children else ''


def _tree(raw):
    if raw.startswith((b'\xff\xfe', b'\xfe\xff')) or b'\x00' in raw[:200]:
        raise ValueError('only UTF-8 XML is supported')
    encoding = re.search(rb'<\?xml\b[^?]*encoding\s*=\s*[\'"]([^\'"]+)', raw[:200], re.I)
    if encoding and encoding[1].lower() not in (b'utf-8', b'utf8', b'us-ascii'):
        raise ValueError('only UTF-8 XML is supported')
    if re.search(rb'<!\s*DOCTYPE', raw, re.I):
        raise ValueError('DTD is unsupported')
    root = Node('#root', 0, 0, {})
    stack, nodes = [root], []
    parser = expat.ParserCreate()

    def tag_end(pos):
        quote = None
        for i in range(pos, len(raw)):
            c = raw[i]
            if quote:
                if c == quote:
                    quote = None
            elif c in (34, 39):
                quote = c
            elif c == 62:
                return i + 1
        raise ValueError('unterminated XML tag')

    def start(name, attrs):
        pos = parser.CurrentByteIndex
        end = tag_end(pos)
        node = Node(name, pos, end, attrs, stack[-1], empty=raw[pos:end].rstrip().endswith(b'/>'))
        stack[-1].children.append(node)
        stack.append(node)
        nodes.append(node)

    def finish(name):
        node = stack.pop()
        node.text_end = node.open_end if node.empty else parser.CurrentByteIndex
        node.end = node.open_end if node.empty else tag_end(parser.CurrentByteIndex)

    parser.StartElementHandler = start
    parser.EndElementHandler = finish
    parser.CharacterDataHandler = lambda value: stack[-1].chunks.append(value)
    try:
        parser.Parse(raw, True)
    except expat.ExpatError as exc:
        raise ValueError(f'invalid XML: {exc}') from exc
    return root, nodes


def _child(node, name):
    return next((child for child in node.children if child.name == name), None) if node else None


def _at(node, *path):
    for name in path:
        node = _child(node, name)
    return node


def _value(node, *path):
    found = _at(node, *path)
    return found.text if found else ''


def _ancestors(node):
    while node:
        yield node
        node = node.parent


def _descendants(node):
    for child in node.children:
        yield child
        yield from _descendants(child)


def _pawn(node):
    return bool(_child(node, 'social') is not None and _value(node, 'id') and _value(node, 'def'))


def _owner(node):
    return next((a for a in _ancestors(node) if _pawn(a)), None)


def _implants(pawn):
    hediffs = _at(pawn, 'healthTracker', 'hediffSet', 'hediffs')
    return [n for n in hediffs.children if n.name == 'li' and _value(n, 'def') == 'GateTravelerImplant'] if hediffs else []


def _snapshot_container(node):
    # Scope is an individual implant owned by an actual pawn, never an ancestor marker.
    if node.name != 'relationships':
        return False
    owner = _owner(node)
    return bool(owner and node.parent in _implants(owner))


def _numeric(pawn_id, race):
    suffix = pawn_id[len(race):] if pawn_id.startswith(race) else ''
    return suffix if suffix.isdecimal() else None


def _signature(pawn):
    values = (_value(pawn, 'def'), _value(pawn, 'gender').strip().casefold(),
              _value(pawn, 'faction'), _value(pawn, 'kindDef'),
              _value(pawn, 'story', 'childhood'), _value(pawn, 'story', 'adulthood'),
              _value(pawn, 'ageTracker', 'birthAbsTicks'))
    if not all(values[i] for i in (0, 2, 3, 4, 5)) or not re.fullmatch(r'-?\d+', values[6]):
        return None
    if values[4].casefold() in ('null', 'none') or values[5].casefold() in ('null', 'none'):
        return None
    return values[:-1] + (int(values[-1]),)


def _live(node):
    ancestors = list(_ancestors(node))
    if any(a.name in ('pawnsDead', 'deadPawns', 'innerPawn', 'corpse') or
           a.attrs.get('Class', '').split('.')[-1] == 'Corpse' for a in ancestors):
        return False
    if _value(node, 'destroyed').casefold() == 'true':
        return False
    health = _child(node, 'healthTracker')
    if health and any(n.name in ('healthState', 'pawnHealthState') and n.text.casefold() in ('dead', '2') for n in _descendants(health)):
        return False
    return any(a.name in ('maps', 'map', 'worldPawns', 'pawnsAlive', 'caravan', 'caravans', 'pawns') for a in ancestors)


def _pawn_number(pawn):
    if not pawn:
        return ''
    ident = _value(pawn, 'id')
    number = _numeric(ident, _value(pawn, 'def'))
    return number if number is not None else ident


def _snapshot_owner(row, fallback):
    raw_owner = _value(row, 'owner')
    if not raw_owner:
        return fallback
    try:
        return fallback if int(raw_owner) < 0 else raw_owner
    except ValueError:
        return raw_owner


def _rows(container, snapshot=False, default_owner=None):
    if not container:
        return []
    relation, target = ('relationship', 'pawn') if snapshot else ('def', 'otherPawn')
    fallback = _pawn_number(_owner(container)) if snapshot and default_owner is None else default_owner
    result = []
    for row in container.children:
        if row.name == 'li' and _child(row, relation) is not None and _child(row, target) is not None:
            try:
                ticks = int(_value(row, 'startTicks') or 0)
            except ValueError:
                ticks = 0
            row_owner = _snapshot_owner(row, fallback) if snapshot else None
            result.append((row, row_owner, _value(row, relation), _value(row, target), ticks))
    return result


def _keys(pawn, mapping, numeric, snapshot=False):
    containers = [_child(i, 'relationships') for i in _implants(pawn)] if snapshot else [_at(pawn, 'social', 'directRelations')]
    transform = numeric if snapshot else {'Thing_' + a: 'Thing_' + b for a, b in mapping.items()}
    own_number = _pawn_number(pawn) if snapshot else None
    return {
        (transform.get(row_owner, row_owner) if snapshot else None, rel, transform.get(target, target))
        for c in containers
        for _, row_owner, rel, target, _ in _rows(c, snapshot, own_number)
    }


def _sha_bytes(raw):
    return hashlib.sha256(raw).hexdigest()


def _pawn_label(pawn):
    first = _value(pawn, 'name', 'first')
    nick = _value(pawn, 'name', 'nick')
    last = _value(pawn, 'name', 'last')
    if first or last:
        middle = f'“{nick}”' if nick and nick not in (first, last) else ''
        return ' '.join(part for part in (first, middle, last) if part)
    return _value(pawn, 'name', 'name') or _value(pawn, 'name')


def _numeric_mapping(mapping, by_id):
    result = {}
    for old, new in mapping.items():
        old_num = _numeric(old, _value(by_id[old], 'def'))
        new_num = _numeric(new, _value(by_id[new], 'def'))
        if old_num is None or new_num is None:
            raise ValueError(f'unsupported pawn ID format: {old} -> {new}')
        if old_num in result and result[old_num] != new_num:
            raise ValueError('ambiguous numeric pawn IDs')
        result[old_num] = new_num
    return result


def _inventory(nodes):
    """Actual owner-scoped records, including dates and snapshot metadata."""
    result = defaultdict(list)
    for container in nodes:
        snapshot = _snapshot_container(container)
        if container.name != 'directRelations' and not snapshot:
            continue
        owner = _owner(container)
        if owner is None:
            continue
        for row, _, relation, target, _ in _rows(container, snapshot):
            metadata = ', '.join(f'{n.name}={n.text}' for n in row.children
                                 if n.name not in ('def', 'otherPawn', 'relationship', 'pawn'))
            kind = 'implant' if snapshot else 'social'
            result[_value(owner, 'id')].append((kind, relation, target, metadata))
    return dict(result)


def _analyze(raw, validate=True):
    _, nodes = _tree(raw)
    pawns = [node for node in nodes if _pawn(node)]
    by_id = {}
    for pawn in pawns:
        ident = _value(pawn, 'id')
        if ident in by_id:
            raise ValueError(f'duplicate pawn record ID: {ident}')
        by_id[ident] = pawn
    dead = [p for p in pawns if p.parent and p.parent.name == 'pawnsDead' and
            p.parent.parent and p.parent.parent.name == 'worldPawns' and _implants(p)]
    groups = defaultdict(list)
    for p in pawns:
        signature = _signature(p)
        if signature and _live(p):
            groups[signature].append(p)
    mapping, skipped = {}, []
    for ghost in dead:
        old = _value(ghost, 'id')
        signature = _signature(ghost)
        choices = groups.get(signature, []) if signature else []
        if not signature:
            skipped.append(f'{old}: missing or invalid identity fields (birth and both stories required)')
        elif len(choices) != 1:
            skipped.append(f'{old}: ambiguous live identity ({len(choices)} candidates)')
        else:
            mapping[old] = _value(choices[0], 'id')
    counts = Counter(mapping.values())
    for old, new in list(mapping.items()):
        if counts[new] > 1:
            skipped.append(f'{old}: multiple ghosts select live pawn {new}')
            del mapping[old]
    # Recheck to a fixed point: rejecting one mapping can invalidate dependent subsets.
    while mapping:
        numeric = _numeric_mapping(mapping, by_id)
        rejected = {}
        for old, new in mapping.items():
            for snapshot in (False, True):
                if _keys(by_id[old], mapping, numeric, snapshot) - _keys(by_id[new], mapping, numeric, snapshot):
                    rejected[old] = 'live pawn lacks unique outgoing ' + ('implant snapshot' if snapshot else 'social') + ' relationships'
        tokenmap = {'Thing_' + a: 'Thing_' + b for a, b in mapping.items()}
        # A newly created self relationship is unsafe, even outside the paired records.
        for owner in pawns:
            if _value(owner, 'id') in mapping:
                continue
            own_id = _value(owner, 'id')
            for _, _, _, target, _ in _rows(_at(owner, 'social', 'directRelations')):
                if target in tokenmap and tokenmap[target] == 'Thing_' + own_id:
                    rejected[target[len('Thing_'):]] = f'self-link conflict on {own_id}'
            own_number = _pawn_number(owner)
            for implant in _implants(owner):
                for _, row_owner, _, target, _ in _rows(_child(implant, 'relationships'), True, own_number):
                    canon_owner = numeric.get(row_owner, row_owner)
                    canon_target = numeric.get(target, target)
                    if canon_owner and row_owner != target and canon_owner == canon_target:
                        for endpoint in (row_owner, target):
                            if endpoint in numeric:
                                for old in mapping:
                                    if _numeric(old, _value(by_id[old], 'def')) == endpoint:
                                        rejected[old] = f'implant self-link conflict on {own_id}'
        if not rejected:
            break
        for old, reason in rejected.items():
            skipped.append(f'{old}: {reason}; ghost retained')
            del mapping[old]
    numeric = _numeric_mapping(mapping, by_id)
    tokenmap = {'Thing_' + a: 'Thing_' + b for a, b in mapping.items()}
    ghosts = [by_id[old] for old in mapping]
    removals = [(g.start, g.end, 'ghost') for g in ghosts]
    # Scope duplicate selection to a single serialized container.
    for container in nodes:
        snapshot = _snapshot_container(container)
        if container.name != 'directRelations' and not snapshot:
            continue
        if any(g.start <= container.start < g.end for g in ghosts):
            continue
        transform = numeric if snapshot else tokenmap
        groups = defaultdict(list)
        for row, row_owner, relation, target, ticks in _rows(container, snapshot):
            canon_owner = transform.get(row_owner, row_owner) if snapshot else None
            canon_target = transform.get(target, target)
            groups[(canon_owner, relation, canon_target)].append((row, row_owner, target, ticks))
        for (canon_owner, _, canon_target), rows in groups.items():
            if len(rows) < 2:
                continue
            # Only a target of this repair gets canonical-row priority.
            keep = max(
                rows,
                key=lambda row: (
                    int(snapshot and row[1] == canon_owner and canon_owner in transform.values())
                    + int(row[2] == canon_target and canon_target in transform.values()),
                    row[3],
                    -row[0].start,
                ),
            )
            for row, _, _, _ in rows:
                if row is not keep[0]:
                    removals.append((row.start, row.end, 'snapshot' if snapshot else 'social'))
    removals.sort()
    outer = []
    for removal in removals:
        if outer and removal[0] >= outer[-1][0] and removal[1] <= outer[-1][1]:
            continue
        if outer and removal[0] < outer[-1][1]:
            raise ValueError('overlapping XML removals')
        outer.append(removal)
    removals = outer
    edits = []
    for node in nodes:
        if node.children or node.empty or not node.text or any(a <= node.start < b for a, b, _ in removals):
            continue
        replacement = tokenmap.get(node.text)
        if replacement is None and node.name in ('pawn', 'owner') and node.parent and node.parent.name == 'li' and node.parent.parent and _snapshot_container(node.parent.parent):
            replacement = numeric.get(node.text)
        if replacement is not None:
            content = raw[node.open_end:node.text_end]
            left = len(content) - len(content.lstrip())
            right = len(content.rstrip())
            edits.append((node.open_end + left, node.open_end + right, replacement.encode('utf-8')))
    ops = sorted(edits + [(a, b, b'') for a, b, _ in removals])
    pieces, end = [], 0
    for a, b, value in ops:
        if a < end or b <= a:
            raise ValueError('overlapping or empty XML edit')
        pieces.extend((raw[end:a], value))
        end = b
    pieces.append(raw[end:])
    candidate = b''.join(pieces)
    _, after_nodes = _tree(candidate)
    before_inventory, after_inventory = _inventory(nodes), _inventory(after_nodes)
    after_pawns = {_value(p, 'id'): p for p in after_nodes if _pawn(p)}
    # Map pawn IDs must survive verbatim, including animals.
    for p in pawns:
        if any(a.name in ('map', 'maps') for a in _ancestors(p)) and _value(p, 'id') not in after_pawns:
            raise ValueError('map pawn ID disappeared')
    for node in after_nodes:
        if node.text in tokenmap:
            raise ValueError('removed ghost reference remains')
        if node.name in ('pawn', 'owner') and node.parent and node.parent.name == 'li' and node.parent.parent and _snapshot_container(node.parent.parent) and node.text in numeric:
            raise ValueError('removed ghost numeric snapshot remains')
    for ident, pawn in by_id.items():
        if ident in mapping:
            continue
        if ident not in after_pawns:
            raise ValueError(f'retained pawn disappeared: {ident}')
        for snapshot in (False, True):
            if _keys(pawn, mapping, numeric, snapshot) - _keys(after_pawns[ident], {}, {}, snapshot):
                raise ValueError(f'unique relationship lost for {ident}')
    if validate and _analyze(candidate, validate=False)[0] != candidate:
        raise ValueError('candidate is not idempotent')
    owner_changes = []
    for ident in sorted(set(before_inventory) | set(after_inventory)):
        before, after = before_inventory.get(ident, []), after_inventory.get(ident, [])
        if Counter(before) != Counter(after):
            owner_changes.append({'owner': ident, 'before': before, 'after': after})
    info = dict(mappings=mapping, skipped=skipped, reference_replacements=len(edits),
                social_rows_removed=sum(kind == 'social' for _, _, kind in removals),
                snapshot_rows_removed=sum(kind == 'snapshot' for _, _, kind in removals),
                ghost_records_removed=len(ghosts), owner_changes=owner_changes,
                pawn_labels={ident: _pawn_label(pawn) for ident, pawn in by_id.items()},
                affected_owners=[change['owner'] for change in owner_changes],
                input_sha256=_sha_bytes(raw), candidate_sha256=_sha_bytes(candidate))
    return candidate, info


def analyze(raw):
    """Return (candidate bytes, report data); never read or modify files."""
    return _analyze(raw)


def report(info, save):
    def escape(value):
        return str(value).replace('&', '&amp;').replace('|', '&#124;').replace('<', '&lt;').replace('\n', ' ')

    def records(rows):
        return '<br>'.join(escape(f'{kind}: {rel} → {target}' + (f' ({meta})' if meta else '')) for kind, rel, target, meta in rows) or '—'

    def label(ident):
        name = info.get('pawn_labels', {}).get(ident)
        return escape(f'{name} ({ident})' if name else ident)

    lines = ['# Save relationship repair', '', f'Input: `{save}`',
             f"Input SHA-256: `{info['input_sha256']}`", f"Candidate SHA-256: `{info['candidate_sha256']}`", '',
             '| Dead pawn | Live pawn |', '|---|---|']
    lines += [f'| {label(a)} | {label(b)} |' for a, b in sorted(info['mappings'].items())] or ['| — | — |']
    lines += ['', f"Reference replacements: {info['reference_replacements']}",
              f"Social rows removed: {info['social_rows_removed']}",
              f"Implant snapshot rows removed: {info['snapshot_rows_removed']}",
              f"Ghost records removed: {info['ghost_records_removed']}", '',
              '| Owner | Before (including dates/metadata) | After |', '|---|---|---|']
    lines += [f"| {label(c['owner'])} | {records(c['before'])} | {records(c['after'])} |" for c in info['owner_changes']] or ['| — | — | — |']
    lines += ['', '## Skipped', '']
    lines += [f'- {escape(reason)}' for reason in info['skipped']] or ['None.']
    return '\n'.join(lines) + '\n'


def _safe_paths(save, output, report_path):
    paths = [save] + [p for p in (output, report_path) if p is not None]
    for path in paths:
        # lexists also catches dangling symlinks; ancestors cannot redirect writes.
        if any(p.is_symlink() for p in (path, *path.parents)):
            raise ValueError(f'refusing symlink path: {path}')
    if len({p.resolve() for p in paths}) != len(paths):
        raise ValueError('save, output, and report paths must be distinct')
    if not save.is_file():
        raise ValueError('save must be a regular file')
    for path in paths[1:]:
        if os.path.lexists(path):
            raise ValueError(f'refusing existing artifact: {path}')
        if not path.parent.is_dir():
            raise ValueError(f'artifact parent directory does not exist: {path.parent}')


def _exclusive_write(path, data):
    flags = os.O_WRONLY | os.O_CREAT | os.O_EXCL
    if hasattr(os, 'O_NOFOLLOW'):
        flags |= os.O_NOFOLLOW
    fd = os.open(path, flags, 0o600)
    with os.fdopen(fd, 'wb') as stream:
        stream.write(data)
        stream.flush()
        os.fsync(stream.fileno())


def _same_input(path, original, initial_stat):
    if path.is_symlink():
        raise ValueError('input became a symlink; refusing apply')
    current = path.stat()
    if (current.st_dev, current.st_ino) != (initial_stat.st_dev, initial_stat.st_ino) or _sha_bytes(path.read_bytes()) != _sha_bytes(original):
        raise ValueError('input changed during repair; refusing apply')


def _apply(save, original, candidate, initial_stat):
    if candidate == original:
        return None
    _same_input(save, original, initial_stat)
    stamp = time.strftime('%Y%m%dT%H%M%SZ', time.gmtime())
    index = 0
    while True:
        suffix = f'-{index}' if index else ''
        backup = save.with_name(f'{save.name}.{stamp}{suffix}.bak')
        try:
            _exclusive_write(backup, original)
            break
        except FileExistsError:
            index += 1
    shutil.copystat(save, backup, follow_symlinks=False)
    fd, tmp = tempfile.mkstemp(prefix='.' + save.name + '.', dir=save.parent)
    try:
        with os.fdopen(fd, 'wb') as stream:
            stream.write(candidate)
            stream.flush()
            os.fsync(stream.fileno())
        shutil.copystat(backup, tmp, follow_symlinks=False)
        _same_input(save, original, initial_stat)
        os.replace(tmp, save)
        directory = os.open(save.parent, os.O_RDONLY)
        try:
            os.fsync(directory)
        finally:
            os.close(directory)
    finally:
        if os.path.exists(tmp):
            os.unlink(tmp)
    return backup


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('save', type=Path)
    parser.add_argument('--output', type=Path, help='write a candidate without replacing the save')
    parser.add_argument('--report', type=Path, help='write the Markdown report')
    parser.add_argument('--apply', action='store_true', help='atomically replace the save after creating a backup')
    parser.add_argument('--expected-sha', help='require this input SHA-256')
    args = parser.parse_args(argv)
    if args.apply and args.output:
        parser.error('--apply cannot be combined with --output')
    try:
        _safe_paths(args.save, args.output, args.report)
        initial_stat = args.save.stat()
        original = args.save.read_bytes()
        actual = _sha_bytes(original)
        if args.expected_sha and actual.lower() != args.expected_sha.lower():
            raise ValueError(f'input SHA mismatch: {actual}')
        candidate, info = analyze(original)
        rendered = report(info, args.save)
        # Recheck every destination before the first write.
        _safe_paths(args.save, args.output, args.report)
        _same_input(args.save, original, initial_stat)
        if args.output:
            _exclusive_write(args.output, candidate)
        if args.report:
            _exclusive_write(args.report, rendered.encode('utf-8'))
        backup = _apply(args.save, original, candidate, initial_stat) if args.apply else None
        print(rendered, end='')
        if args.apply:
            print(f'Backup: {backup}' if backup else 'No changes; no backup created.')
        return 0
    except (OSError, ValueError) as exc:
        parser.exit(2, f'error: {exc}\n')


if __name__ == '__main__':
    main()
