"""Behavioral tests use the nested structures serialized by RimWorld."""
import contextlib
import importlib.util
import io
import os
from pathlib import Path
import sys
import tempfile
import unittest

TOOL = Path(__file__).resolve().parents[2] / 'Tools' / 'repair_save_relationships.py'
spec = importlib.util.spec_from_file_location('repair_save_relationships', TOOL)
repair = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = repair
spec.loader.exec_module(repair)


def social(target, relation='Friend', ticks=1):
    return f'<li><def>{relation}</def><otherPawn>Thing_{target}</otherPawn><startTicks>{ticks}</startTicks></li>'


def snapshot(target, relation='Friend', metadata='old', owner=None, ticks=None):
    owner_xml = f'<owner>{owner}</owner>' if owner is not None else ''
    ticks_xml = f'<startTicks>{ticks}</startTicks>' if ticks is not None else ''
    return f'<li>{owner_xml}<relationship>{relation}</relationship><pawn>{target}</pawn>{ticks_xml}<label>{metadata}</label></li>'


def pawn(ident, name='Renamed', birth='100', child='Child18', adult='Farmer8', gender='',
         race='Human', relations='', snapshots='', implant=True, extra='', dead=False):
    gender_xml = f'<gender>{gender}</gender>' if gender else ''
    health = '<li><def>GateTravelerImplant</def><relationships>' + snapshots + '</relationships></li>' if implant else ''
    return (f'<li Class="Pawn"><def>{race}</def><id>{ident}</id><name>{name}</name>{gender_xml}'
            f'<faction>Faction_12</faction><kindDef>Colonist</kindDef><story><childhood>{child}</childhood>'
            f'<adulthood>{adult}</adulthood></story><ageTracker><birthAbsTicks>{birth}</birthAbsTicks></ageTracker>'
            f'<social><directRelations>{relations}</directRelations></social><healthTracker>'
            f'<healthState>{"Dead" if dead else "Mobile"}</healthState><hediffSet><hediffs>{health}</hediffs></hediffSet>'
            f'</healthTracker>{extra}</li>')


def save(dead='', alive='', maps='', extra=''):
    return (f'<save><world><worldPawns><pawnsDead>{dead}</pawnsDead><pawnsAlive>{alive}</pawnsAlive>'
            f'</worldPawns></world><maps><li><things>{maps}</things></li></maps>{extra}</save>').encode()


def pair():
    return save(pawn('Human1', name='Before'), pawn('Human2', name='After'))


class SaveRelationshipRepairTests(unittest.TestCase):
    def test_two_renamed_ghosts_and_real_nested_signature(self):
        raw = save(
            pawn('Human733263', 'OldName', '-10306251053', 'Pyromaniac18', 'LivestockFarmer8',
                 relations=social('Human634046', 'Parent'), snapshots=snapshot('634046', 'Parent')) +
            pawn('Human634046', 'OtherOld', '-62953312', 'StoryWriter67', 'Logger95', 'Female'),
            pawn('Human3675077', 'NewName', '-10306251053', 'Pyromaniac18', 'LivestockFarmer8',
                 relations=social('Human3675078', 'Parent'), snapshots=snapshot('3675078', 'Parent', 'live')) +
            pawn('Human3675078', 'OtherNew', '-62953312', 'StoryWriter67', 'Logger95', 'female'),
            maps=pawn('Dog9', race='Dog', birth='', child='', adult='',
                      relations=social('Human733263', 'Bond'), snapshots=snapshot('733263', 'Bond')))
        candidate, info = repair.analyze(raw)
        self.assertEqual(info['mappings'], {'Human733263': 'Human3675077', 'Human634046': 'Human3675078'})
        self.assertEqual(info['ghost_records_removed'], 2)
        self.assertEqual(info['reference_replacements'], 2)
        self.assertIn(b'<pawn>3675077</pawn>', candidate)
        self.assertEqual(repair.analyze(candidate)[0], candidate)
        rendered = repair.report(info, Path('fixture.rws'))
        self.assertIn('OldName (Human733263)', rendered)
        self.assertIn('NewName (Human3675077)', rendered)
        self.assertIn('Dog9', rendered)
        self.assertIn('Thing_Human733263', rendered)
        self.assertIn('Thing_Human3675077', rendered)
        self.assertIn('startTicks=1', rendered)

    def test_ambiguity_multiple_ghosts_and_incomplete_identity(self):
        cases = [
            save(pawn('Human1'), pawn('Human2') + pawn('Human3')),
            save(pawn('Human1') + pawn('Human3'), pawn('Human2')),
            save(pawn('Human1', birth=''), pawn('Human2', birth='')),
            save(pawn('Human1', child=''), pawn('Human2', child='')),
            save(pawn('Human1', name='Same'), pawn('Human2', name='Same', birth='101')),
            save(pawn('Human1', name='Same'), pawn('Human2', name='Same', adult='Different')),
        ]
        for raw in cases:
            with self.subTest(raw=raw[:120]):
                candidate, info = repair.analyze(raw)
                self.assertEqual(info['mappings'], {})
                self.assertEqual(candidate, raw)
                self.assertTrue(info['skipped'])

    def test_only_own_implant_qualifies_and_corpse_is_not_live(self):
        raw = save(pawn('Human1', implant=False), pawn('Human2'),
                   extra='<GateTravelerImplant><def>GateTravelerImplant</def></GateTravelerImplant>')
        self.assertEqual(repair.analyze(raw)[1]['mappings'], {})
        for corpse in ('<li Class="Corpse">' + pawn('Human2') + '</li>',
                       '<li><innerPawn>' + pawn('Human2') + '</innerPawn></li>',
                       pawn('Human2', dead=True), pawn('Human2', extra='<destroyed>true</destroyed>')):
            self.assertEqual(repair.analyze(save(pawn('Human1'), maps=corpse))[1]['mappings'], {})

    def test_outgoing_unique_social_and_snapshot_prevent_merge(self):
        for kwargs in ({'relations': social('Human9', 'Parent')},
                       {'snapshots': snapshot('9', 'Parent')}):
            raw = save(pawn('Human1', **kwargs), pawn('Human2'))
            candidate, info = repair.analyze(raw)
            self.assertEqual(candidate, raw)
            self.assertEqual(info['mappings'], {})
            self.assertIn('unique outgoing', '\n'.join(info['skipped']))

    def test_fixed_point_rejects_dependent_mapping(self):
        ghost1 = pawn('Human1', relations=social('Human3'))
        ghost3 = pawn('Human3', birth='300', snapshots=snapshot('99'))
        live2 = pawn('Human2', relations=social('Human4'))
        live4 = pawn('Human4', birth='300')
        _, info = repair.analyze(save(ghost1 + ghost3, live2 + live4))
        self.assertEqual(info['mappings'], {})
        self.assertEqual(len(info['skipped']), 2)

    def test_self_link_mapping_rejected(self):
        raw = save(pawn('Human1'), pawn('Human2', relations=social('Human1')))
        self.assertEqual(repair.analyze(raw)[1]['mappings'], {})

    def test_container_scoped_dedup_newest_ticks_and_distinct_parents(self):
        rows = (social('Human8', 'Friend', 90) + social('Human8', 'Friend', 2) +
                social('Human8', 'Parent', 1) + social('Human9', 'Parent', 1))
        raw = save(maps=pawn('Human5', relations=rows) + pawn('Human6', relations=social('Human8', ticks=3)))
        candidate, info = repair.analyze(raw)
        self.assertEqual(info['social_rows_removed'], 1)
        self.assertIn(b'<startTicks>90</startTicks>', candidate)
        self.assertNotIn(b'<startTicks>2</startTicks>', candidate)
        self.assertEqual(candidate.count(b'<def>Parent</def>'), 2)
        self.assertEqual(candidate.count(b'<def>Friend</def>'), 2)

    def test_canonical_live_rows_win_metadata_and_surviving_edit_counts(self):
        rows = social('Human1', ticks=999) + social('Human2', ticks=2)
        snaps = snapshot('1', metadata='stale') + snapshot('2', metadata='canonical')
        raw = save(pawn('Human1'), pawn('Human2'), maps=pawn('Human9', birth='900', relations=rows, snapshots=snaps))
        candidate, info = repair.analyze(raw)
        self.assertEqual(info['reference_replacements'], 0)  # Retargeted rows were removed.
        self.assertEqual(info['social_rows_removed'], 1)
        self.assertEqual(info['snapshot_rows_removed'], 1)
        self.assertIn(b'<startTicks>2</startTicks>', candidate)
        self.assertIn(b'<label>canonical</label>', candidate)
        self.assertNotIn(b'stale', candidate)

    def test_directed_snapshot_owners_are_preserved_and_rewritten(self):
        # Distinct children pointing Parent -> parent (9) on parent's implant must not be deduplicated.
        snaps = snapshot('9', 'Parent', 'child3', owner='3') + snapshot('9', 'Parent', 'child4', owner='4')
        raw = save(maps=pawn('Human9', birth='900', snapshots=snaps))
        candidate, info = repair.analyze(raw)
        self.assertEqual(candidate, raw)
        self.assertEqual(info['snapshot_rows_removed'], 0)

        # Ghost with an extra directed owner snapshot prevents merging into a live pawn missing it.
        ghost_snaps = snapshot('1', 'Parent', owner='3') + snapshot('1', 'Parent', owner='4')
        live_snaps = snapshot('2', 'Parent', owner='3')
        blocked = save(pawn('Human1', snapshots=ghost_snaps), pawn('Human2', snapshots=live_snaps))
        candidate, info = repair.analyze(blocked)
        self.assertEqual(candidate, blocked)
        self.assertEqual(info['mappings'], {})

        # When live pawn has both directed rows, merge succeeds and rewrites ghost <owner> on other implants.
        live_complete = live_snaps + snapshot('2', 'Parent', owner='4')
        parent_snaps = (snapshot('9', 'Parent', 'ghost_child', owner='1', ticks=999) +
                        snapshot('9', 'Parent', 'live_child', owner='2', ticks=2) +
                        snapshot('9', 'Parent', 'other_child', owner='3') +
                        snapshot('9', 'Friend', 'rewritten_owner', owner='1'))
        merged_raw = save(pawn('Human1', snapshots=ghost_snaps),
                          pawn('Human2', snapshots=live_complete),
                          maps=pawn('Human9', birth='900', snapshots=parent_snaps))
        candidate, info = repair.analyze(merged_raw)
        self.assertEqual(info['mappings'], {'Human1': 'Human2'})
        self.assertEqual(info['snapshot_rows_removed'], 1)
        self.assertEqual(info['reference_replacements'], 1)
        self.assertIn(b'<label>live_child</label>', candidate)
        self.assertNotIn(b'<label>ghost_child</label>', candidate)
        self.assertIn(b'<owner>3</owner><relationship>Parent</relationship><pawn>9</pawn>', candidate)
        self.assertIn(b'<owner>2</owner><relationship>Friend</relationship><pawn>9</pawn><label>rewritten_owner</label>', candidate)
        self.assertEqual(repair.analyze(candidate)[0], candidate)

    def test_directed_snapshot_self_link_and_legacy_owner_equivalence(self):
        # A reverse-direction row (owner=3 -> pawn=1) on Human2's implant is NOT a self-link when Human1 -> Human2.
        raw = save(pawn('Human1'), pawn('Human2', snapshots=snapshot('1', 'Parent', owner='3')))
        candidate, info = repair.analyze(raw)
        self.assertEqual(info['mappings'], {'Human1': 'Human2'})
        self.assertIn(b'<owner>3</owner><relationship>Parent</relationship><pawn>2</pawn>', candidate)

        # A row (owner=1 -> pawn=2) becomes a self-link (2 -> 2) and must reject the mapping.
        self_link = save(pawn('Human1'), pawn('Human2'),
                         maps=pawn('Human9', birth='900', snapshots=snapshot('2', 'Friend', owner='1')))
        self.assertEqual(repair.analyze(self_link)[1]['mappings'], {})

        # Legacy omitted/-1 owner matches explicit implant owner across ghost and live pawns,
        # and <owner>-1</owner> on surviving implants is preserved verbatim.
        legacy_raw = save(pawn('Human1', snapshots=snapshot('9', 'Parent', owner='-1')),
                          pawn('Human2', snapshots=snapshot('9', 'Parent', owner='2')),
                          maps=pawn('Human9', birth='900', snapshots=snapshot('1', 'Parent', owner='-1')))
        candidate, info = repair.analyze(legacy_raw)
        self.assertEqual(info['mappings'], {'Human1': 'Human2'})
        self.assertIn(b'<owner>-1</owner><relationship>Parent</relationship><pawn>2</pawn>', candidate)

    def test_byte_spans_comments_cdata_entities_bom_crlf_and_empty_elements(self):
        untouched = '<empty attr="a > b"/><!-- <li> -->\r\n<text><![CDATA[é < >]]></text><empty2/>'
        raw = b'\xef\xbb\xbf' + save(pawn('Human1'), pawn('Human2'), extra=untouched +
                               '<ref>Thing_Human&#49;</ref><prefix>Thing_Human10</prefix>') + b'\r\n'
        candidate, info = repair.analyze(raw)
        self.assertTrue(candidate.startswith(b'\xef\xbb\xbf'))
        self.assertTrue(candidate.endswith(b'\r\n'))
        self.assertIn(untouched.encode(), candidate)
        self.assertIn(b'<ref>Thing_Human2</ref>', candidate)
        self.assertIn(b'<prefix>Thing_Human10</prefix>', candidate)
        self.assertEqual(info['reference_replacements'], 1)
        self.assertEqual(repair.analyze(b'<save><x/><y/></save>')[0], b'<save><x/><y/></save>')

    def test_rejects_dtd_encoding_and_malformed_xml(self):
        for raw in (b'<!DOCTYPE save><save/>', b'<?xml version="1.0" encoding="ISO-8859-1"?><save/>',
                    '<save/>'.encode('utf-16'), b'<save>'):
            with self.subTest(raw=raw), self.assertRaises(ValueError):
                repair.analyze(raw)

    def call(self, *args):
        with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
            return repair.main(list(map(str, args)))

    def test_cli_dry_run_candidate_report_backup_mode_and_noop(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'save.rws'
            raw = pair()
            path.write_bytes(raw)
            path.chmod(0o640)
            if hasattr(os, 'setxattr'):
                try:
                    os.setxattr(path, 'user.repair_test', b'kept')
                except OSError:
                    pass
            self.call(path)
            self.assertEqual(path.read_bytes(), raw)
            output, report = Path(directory) / 'candidate', Path(directory) / 'report.md'
            self.call(path, '--output', output, '--report', report, '--expected-sha', repair._sha_bytes(raw))
            self.assertEqual(path.read_bytes(), raw)
            self.assertIn('Human1', report.read_text())
            self.call(path, '--apply', '--expected-sha', repair._sha_bytes(raw))
            backups = list(Path(directory).glob('*.bak'))
            self.assertEqual(len(backups), 1)
            self.assertEqual(backups[0].read_bytes(), raw)
            self.assertEqual(path.read_bytes(), output.read_bytes())
            self.assertEqual(path.stat().st_mode & 0o777, 0o640)
            if hasattr(os, 'listxattr') and 'user.repair_test' in os.listxattr(backups[0]):
                self.assertEqual(os.getxattr(path, 'user.repair_test'), b'kept')
            self.call(path, '--apply')
            self.assertEqual(list(Path(directory).glob('*.bak')), backups)

    def test_cli_guards_all_paths_before_writing(self):
        with tempfile.TemporaryDirectory() as directory:
            base = Path(directory)
            path = base / 'save.rws'
            path.write_bytes(pair())
            fresh = base / 'fresh'
            occupied = base / 'occupied'
            occupied.write_bytes(b'keep')
            dangling = base / 'dangling'
            dangling.symlink_to(base / 'absent')
            for args in (('--output', path), ('--output', fresh, '--report', fresh),
                         ('--output', fresh, '--report', occupied), ('--output', dangling),
                         ('--output', fresh, '--expected-sha', '0' * 64)):
                with self.subTest(args=args), self.assertRaises(SystemExit):
                    self.call(path, *args)
                self.assertFalse(fresh.exists())
                self.assertEqual(occupied.read_bytes(), b'keep')
            self.assertEqual(path.read_bytes(), pair())

    def test_backup_name_collision_uses_exclusive_unique_file(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'save.rws'
            path.write_bytes(pair())
            stamp = repair.time.strftime('%Y%m%dT%H%M%SZ', repair.time.gmtime())
            collision = path.with_name(path.name + '.' + stamp + '.bak')
            collision.symlink_to(Path(directory) / 'absent')
            self.call(path, '--apply')
            self.assertTrue(collision.is_symlink())
            backups = [p for p in Path(directory).glob('*.bak') if not p.is_symlink()]
            self.assertEqual(len(backups), 1)
            self.assertEqual(backups[0].read_bytes(), pair())


if __name__ == '__main__':
    unittest.main()
