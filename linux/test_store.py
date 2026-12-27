"""Synthetic history only; never contact the session bus or use a real profile."""

import os
import secrets
import subprocess
import sys
import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from unittest.mock import Mock, patch

from cryptography.exceptions import InvalidTag

import store
from store import MemoryStore, SecretServiceError, Store


class StoreTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.key = secrets.token_bytes(32)
        env = patch.dict(os.environ, XDG_DATA_HOME=temp.name, HOME=temp.name)
        env.start()
        self.addCleanup(env.stop)
        bus = patch.dict(sys.modules, secretstorage=None)
        bus.start()
        self.addCleanup(bus.stop)

    def open(self):
        journal = Store(self.root, self.key)
        self.addCleanup(journal.close)
        return journal

    def test_roundtrip(self):
        s = self.open()
        i = s.begin()
        entry, = s.list()
        self.assertIsInstance(entry.date, float)
        self.assertEqual((entry.id, entry.status, entry.has_audio), (i, 'recording', False))
        blocks = [b'SYNTHETIC_AUD_001', b'SYNTHETIC_AUD_002']
        for block in blocks:
            s.append(i, block)
        text = 'Синтетический текст №42'
        s.save(i, text, 'done')
        s.close()
        for path in self.root.iterdir():
            data = path.read_bytes()
            for private in [*blocks, text.encode(), self.key, b'recording', b'done']:
                self.assertNotIn(private, data)
        s = self.open()
        self.assertEqual(s.list(), [store.Entry(i, text, 'done', entry.date, True)])
        self.assertEqual(list(s.audio(i)), blocks)
        s.delete(i)
        s.delete(i)
        self.assertEqual(list(s.audio(i)), [])
        self.assertFalse(s.list())
        with self.assertRaises(KeyError):
            s.append(i, b'gone')

    def test_process_exit(self):
        script = """
import os, sys
from store import Store
s = Store(sys.argv[1], sys.stdin.buffer.read())
i = s.begin()
s.append(i, b'one')
s.save(i, 'partial', 'recording')
s.append(i, b'two')
os._exit(0)
"""
        subprocess.run([sys.executable, '-B', '-c', script, str(self.root)],
                       cwd=Path(__file__).parent, input=self.key, check=True, timeout=10)
        s = self.open()
        e, = s.list()
        self.assertEqual((e.text, e.status), ('partial', 'draft'))
        self.assertEqual(list(s.audio(e.id)), [b'one', b'two'])
        s.save(e.id, 'retry', 'failed')
        with self.assertRaises(ValueError):
            s.save(e.id, 'invalid', 'bad')
        self.assertEqual(s.list()[0].status, 'failed')

    def test_wrong_key_does_not_change_archive(self):
        s = self.open()
        i = s.begin()
        s.save(i, 'sample', 'done')
        s.close()
        with self.assertRaises(InvalidTag):
            Store(self.root, secrets.token_bytes(32))
        self.assertEqual(self.open().list()[0].text, 'sample')

    def test_block_substitution(self):
        s = self.open()
        i = s.begin()
        for data in (b'a', b'b', b'c'):
            s.append(i, data)
        s._db.execute('UPDATE blocks SET data=(SELECT data FROM blocks WHERE seq=1) WHERE seq=2')
        with self.assertWarns(RuntimeWarning):
            self.assertEqual(list(s.audio(i)), [b'a', b'c'])

    def test_ages_and_count(self):
        s = self.open()
        start = 1_700_000_000
        with patch('store.time.time', return_value=start) as now:
            ids = [s.begin() for _ in range(52)]
            self.assertEqual([e.id for e in s.list()], ids[:1:-1])
            s.append(ids[-1], b'block')
            now.return_value += 72 * 3600
            s.prune()
            self.assertFalse(s.list()[0].has_audio)
            self.assertEqual(list(s.audio(ids[-1])), [])
            now.return_value = start + 30 * 86400
            self.assertEqual(s.list(), [])

    def test_failed_write_rolls_back_whole_block(self):
        s = self.open()
        i = s.begin()
        s.append(i, b'first')
        with patch.object(s, '_prune', side_effect=OSError('synthetic failure')):
            with self.assertRaises(OSError):
                s.append(i, b'not committed')
        s.append(i, b'last')
        self.assertEqual(list(s.audio(i)), [b'first', b'last'])

    def test_budget(self):
        s = self.open()
        s._max_audio = 90
        first = s.begin()
        s.append(first, bytes(32))
        second = s.begin()
        s.append(second, bytes(32))
        self.assertEqual([e.has_audio for e in s.list()], [True, False])
        with self.assertRaises(ValueError):
            s.append(second, bytes(32))
        self.assertEqual(list(s.audio(second)), [bytes(32)])
        self.assertFalse(list(s.audio(first)))

    def test_threads_and_paused_iterator(self):
        s = self.open()
        i = s.begin()
        chunks = [bytes([n]) for n in range(64)]
        with ThreadPoolExecutor(max_workers=5) as pool:
            list(pool.map(lambda chunk: s.append(i, chunk), chunks))
        self.assertCountEqual(s.audio(i), chunks)
        reader = s.audio(i)
        next(reader)
        s.delete(i)
        self.assertEqual(list(reader), [])

    def test_explicit_memory_mode(self):
        with self.assertRaises(SecretServiceError):
            Store()
        self.assertFalse(list((self.root / 'rech').iterdir()))
        s = MemoryStore()
        self.addCleanup(s.close)
        for n in range(4):
            i = s.begin()
            s.append(i, b'pcm')
            s.save(i, str(n), 'done')
        self.assertEqual([e.text for e in s.list()], ['3', '2', '1'])
        self.assertEqual(list(s.audio(i)), [b'pcm'])
        self.assertFalse(list((self.root / 'rech').iterdir()))

    def test_locked_keyring(self):
        service = Mock()
        collection = service.get_default_collection.return_value
        collection.is_locked.return_value = True
        collection.unlock.return_value = True  # Unlock prompt dismissed.
        with patch.dict(sys.modules, secretstorage=service):
            with self.assertRaises(SecretServiceError):
                Store()
        collection.create_item.assert_not_called()
        self.assertFalse(list((self.root / 'rech').iterdir()))

    def test_fake_keyring_and_xdg(self):
        service = Mock()
        collection = service.get_default_collection.return_value
        collection.is_locked.return_value = False
        collection.search_items.return_value = []
        item = collection.create_item.return_value
        item.get_secret.side_effect = lambda: collection.create_item.call_args.args[2]
        with patch.dict(sys.modules, secretstorage=service):
            s = Store()
            i = s.begin()
            s.close()
            self.assertTrue((self.root / 'rech' / 'history.sqlite3').exists())
            with self.assertRaises(SecretServiceError):
                Store()
            collection.search_items.return_value = [item]
            s = Store()
            self.addCleanup(s.close)
            self.assertEqual(s.list()[0].id, i)
            collection.create_item.assert_called_once()


if __name__ == '__main__':
    unittest.main()
