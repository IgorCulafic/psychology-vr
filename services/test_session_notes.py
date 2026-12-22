import base64
import http.client
import json
from http.server import ThreadingHTTPServer
from pathlib import Path
import tempfile
import threading
import unittest
import zipfile

from alex_service import Bridge, ROOT, make_handler
from session_export import export_session
from session_log import read_records
from session_notes import MAX_PNG_BYTES, PNG_SIGNATURE, add_note, page_paths, remove_note, save_page


def png(payload=b'page'):
    return base64.b64encode(PNG_SIGNATURE + payload).decode()


class SessionNoteTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory(dir=ROOT / 'services/.runtime')
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        config = json.loads((ROOT / 'services/config.example.json').read_text())
        config.update(tts_provider='none', session_log_dir=str(self.root / 'logs/sessions'))
        self.bridge = Bridge(config)
        self.key = self.bridge.new_session('ivan-work-exhaustion', student_name='Ana Test')['session_id']
        self.journal = self.bridge.sessions[self.key].journal

    def test_note_is_logged_but_never_reaches_the_conversation(self):
        secret = 'Izbjegava pitanje o poslu – čudno'
        note = add_note(self.bridge, self.key, f'  {secret}\x07 ', 'dictated', 192.34)
        self.assertEqual(note['text'], secret)
        record = read_records(self.journal.path)[-1]
        self.assertEqual((record['event'], record['text'], record['source'], record['elapsed_seconds']),
                         ('student_note', secret, 'dictated', 192.3))
        readable = self.journal.path.with_suffix('.txt').read_text(encoding='utf-8')
        self.assertIn(f"Student's private note (dictated, 3:12): {secret}", readable)
        seen = []
        generate = self.bridge.generate
        def spy(*args, **kwargs):
            seen.append(json.dumps(args, ensure_ascii=False, default=str))
            return generate(*args, **kwargs)
        self.bridge.generate = spy
        self.bridge.turn(self.key, 'Kako ste?')
        session = self.bridge.sessions[self.key]
        self.assertEqual(len(seen), 1)
        self.assertNotIn(secret, seen[0])
        self.assertNotIn(secret, json.dumps([session.history, session.memory], ensure_ascii=False))

    def test_note_can_be_added_while_a_reply_is_in_progress(self):
        self.bridge.sessions[self.key].busy = True
        self.assertTrue(add_note(self.bridge, self.key, 'Pauza')['ok'])

    def test_invalid_notes_are_rejected_without_logging(self):
        before = self.journal.path.read_bytes()
        for arguments in (('',), ('  \x00 ',), (None,), ('x' * 2001,), ('ok', 'other'), ('ok', 'typed', -1),
                          ('ok', 'typed', True), ('ok', 'typed', float('nan'))):
            with self.subTest(arguments=str(arguments)[:40]), self.assertRaises(ValueError):
                add_note(self.bridge, self.key, *arguments)
        for value in ('../x', None, 'A' * 32):
            with self.subTest(value=value), self.assertRaises(ValueError):
                remove_note(self.bridge, self.key, value)
        self.assertEqual(self.journal.path.read_bytes(), before)

    def test_removal_is_appended_and_original_kept(self):
        note = add_note(self.bridge, self.key, 'Pogrešna bilješka')
        remove_note(self.bridge, self.key, note['note_id'])
        events = [r['event'] for r in read_records(self.journal.path)]
        self.assertEqual(events[-2:], ['student_note', 'student_note_removed'])

    def test_pages_are_replaced_exported_and_kept_apart_per_session(self):
        save_page(self.bridge, self.key, 1, png(b'first'))
        save_page(self.bridge, self.key, 1, png(b'second'))
        save_page(self.bridge, self.key, 2, png(b'other'))
        self.assertEqual([p.read_bytes()[8:] for p in page_paths(self.journal)], [b'second', b'other'])
        self.assertEqual([r['page'] for r in read_records(self.journal.path) if r['event'] == 'student_note_page'], [1, 2])
        self.assertEqual(list(self.journal.path.parent.glob('.notes-*')), [])
        result = export_session(self.root, self.bridge, self.key)
        with zipfile.ZipFile(self.root / result['directory'] / result['filename']) as bundle:
            self.assertEqual(len(bundle.namelist()), 4)
            self.assertEqual(sum(name.endswith('.png') for name in bundle.namelist()), 2)
        new = self.bridge.new_session('ivan-work-exhaustion', self.key, student_name='Marko')['session_id']
        result = export_session(self.root, self.bridge, new)
        with zipfile.ZipFile(self.root / result['directory'] / result['filename']) as bundle:
            self.assertFalse(any(name.endswith('.png') for name in bundle.namelist()))

    def test_invalid_pages_are_rejected(self):
        for page, data in ((0, png()), (21, png()), (True, png()), ('1', png()), (1, 'not base64!'), (1, None),
                           (1, base64.b64encode(b'GIF89a').decode()), (1, 'A' * (MAX_PNG_BYTES * 2))):
            with self.subTest(page=page, data=str(data)[:12]), self.assertRaises(ValueError):
                save_page(self.bridge, self.key, page, data)
        self.assertEqual(page_paths(self.journal), [])

    def test_http_endpoints(self):
        server = ThreadingHTTPServer(('127.0.0.1', 0), make_handler(self.bridge))
        self.addCleanup(server.server_close)
        self.addCleanup(server.shutdown)
        threading.Thread(target=server.serve_forever, daemon=True).start()
        def post(path, **body):
            connection = http.client.HTTPConnection('127.0.0.1', server.server_port, timeout=5)
            try:
                connection.request('POST', path, json.dumps(dict(body, session_id=self.key)), {'Content-Type': 'application/json'})
                response = connection.getresponse()
                return response.status, json.loads(response.read())
            finally:
                connection.close()
        status, note = post('/session/note', text='Bilješka', source='typed', elapsed_seconds=4)
        self.assertEqual(status, 200)
        self.assertEqual(post('/session/note/remove', note_id=note['note_id'])[0], 200)
        self.assertEqual(post('/session/note/page', page=1, png_base64=png())[0], 200)
        self.assertEqual(post('/session/note', text='')[0], 400)
        self.assertEqual(post('/session/note/page', page=99, png_base64=png())[0], 400)


if __name__ == '__main__':
    unittest.main()
