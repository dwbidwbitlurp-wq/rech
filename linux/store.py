"""Local dictation history. Open one Store per archive, in a worker thread.

Opening recovers interrupted recordings as drafts. Call prune periodically
when idle. SecretServiceError is a reason to *offer* MemoryStore, never to
silently replace the archive. Times, random IDs and sizes are not secret.
"""

from __future__ import annotations

import fcntl
import json
import os
import secrets
import sqlite3
import threading
import time
import warnings
from collections.abc import Iterator
from contextlib import closing, contextmanager
from dataclasses import dataclass
from pathlib import Path

from cryptography.exceptions import InvalidTag
from cryptography.hazmat.primitives.ciphers.aead import AESGCM


_DAY = 86400
_STATUSES = {"recording", "done", "draft", "failed"}
_ATTRIBUTES = {"application": "rech", "purpose": "linux-history-v1"}


class SecretServiceError(RuntimeError):
    """Secret Service is unavailable, locked, or lacks the archive key."""


@dataclass(frozen=True, slots=True)
class Entry:
    id: str
    text: str
    status: str
    date: float
    has_audio: bool


def _secret_key(*, create: bool) -> bytes:
    try:
        import secretstorage

        with closing(secretstorage.dbus_init()) as bus:
            collection = secretstorage.get_default_collection(bus)
            if collection.is_locked() and collection.unlock():
                raise SecretServiceError("Брелок заблокирован")
            items = list(collection.search_items(_ATTRIBUTES))
            if not items and create:
                key = secrets.token_bytes(32)
                item = collection.create_item(
                    "Речь — ключ истории", _ATTRIBUTES, key, replace=False
                )
                if item.get_secret() != key:
                    raise SecretServiceError("Не удалось подтвердить ключ истории")
                return key
            if len(items) != 1:
                raise SecretServiceError("Ключ истории отсутствует или неоднозначен")
            key = items[0].get_secret()
            if len(key) != 32:
                raise SecretServiceError("Неверный размер ключа истории")
            return key
    except SecretServiceError:
        raise
    except Exception as exc:
        raise SecretServiceError("Не удалось открыть ключ истории в Secret Service") from exc


def _data_dir() -> Path:
    base = Path(os.environ.get("XDG_DATA_HOME", ""))
    if not base.is_absolute():
        base = Path.home() / ".local" / "share"
    return base / "rech"


class Store:
    """Thread-safe encrypted history. A supplied key is for isolated tests."""

    _max_entries = 50
    _max_audio = 256 * 1024**2
    _block_overhead = 0

    def __init__(self, root=None, key=None):
        if root is None:
            if key is not None:
                raise ValueError("An explicit key requires an explicit root")
            root = _data_dir()
        root = Path(root)
        root.mkdir(mode=0o700, parents=True, exist_ok=True)
        path = root / "history.sqlite3"
        if key is not None:
            self._open(path, key)
            return

        # Serialize first launch: two workers must not create different secrets.
        directory = os.open(root, os.O_DIRECTORY | os.O_RDONLY)
        try:
            fcntl.flock(directory, fcntl.LOCK_EX)
            key = _secret_key(create=not path.exists() or path.stat().st_size == 0)
            self._open(path, key)
        finally:
            os.close(directory)

    def _open(self, path, key: bytes) -> None:
        if not isinstance(key, bytes) or len(key) != 32:
            raise ValueError("Expected a 32-byte AES key")
        self._cipher = AESGCM(key)
        self._lock = threading.Lock()
        db = self._db = sqlite3.connect(path, check_same_thread=False, isolation_level=None)
        try:
            db.execute("PRAGMA foreign_keys=ON")
            db.execute("PRAGMA temp_store=MEMORY")
            db.execute("PRAGMA synchronous=FULL")
            db.execute("PRAGMA auto_vacuum=FULL")
            with self._transaction():
                self._initialize()
                self._prune()
                for entry in self._entries():
                    if entry.status == "recording":
                        self._save(entry.id, entry.date, entry.text, "draft")
        except BaseException:
            db.close()
            raise

    @contextmanager
    def _transaction(self):
        with self._lock, self._db:
            self._db.execute("BEGIN IMMEDIATE")
            yield

    def close(self) -> None:
        with self._lock:
            self._db.close()

    def _seal(self, data: bytes, aad: bytes) -> bytes:
        nonce = secrets.token_bytes(12)
        return nonce + self._cipher.encrypt(nonce, data, aad)

    def _unseal(self, blob: bytes, aad: bytes) -> bytes:
        if len(blob) < 28:
            raise InvalidTag
        return self._cipher.decrypt(blob[:12], blob[12:], aad)

    def _initialize(self) -> None:
        db = self._db
        # Verify the key before any recovery or retention deletes, even when empty.
        version = db.execute("PRAGMA user_version").fetchone()[0]
        if version == 0:
            db.execute("CREATE TABLE vault(check_key BLOB NOT NULL)")
            db.execute("INSERT INTO vault VALUES (?)", (self._seal(b'', b'key:v1'),))
            db.execute("""CREATE TABLE entries(
                id TEXT PRIMARY KEY, created REAL NOT NULL, payload BLOB NOT NULL,
                audio_size INTEGER NOT NULL DEFAULT 0, seq INTEGER NOT NULL DEFAULT 0
            )""")
            db.execute("""CREATE TABLE blocks(
                id TEXT REFERENCES entries(id) ON DELETE CASCADE,
                seq INTEGER NOT NULL, data BLOB NOT NULL, PRIMARY KEY(id, seq)
            )""")
            db.execute("PRAGMA user_version=1")
        else:
            if version != 1:
                raise ValueError("Unsupported history format")
            check = db.execute("SELECT check_key FROM vault").fetchone()
            if not check:
                raise ValueError("Missing archive key check")
            self._unseal(check[0], b'key:v1')

    @staticmethod
    def _aad(id: str, date: float, part: str) -> bytes:
        return f"rech:v1:{id}:{date.hex()}:{part}".encode()

    def _payload(self, id: str, date: float, text: str, status: str) -> bytes:
        if not isinstance(text, str) or status not in _STATUSES:
            raise ValueError("Invalid text or status")
        data = json.dumps([text, status], ensure_ascii=False).encode()
        return self._seal(data, self._aad(id, date, "entry"))

    def _entries(self) -> list[Entry]:
        rows = self._db.execute("""SELECT id, created, payload, audio_size FROM entries
                                   ORDER BY created DESC, rowid DESC""")
        result = []
        for id, date, payload, size in rows:
            text, status = json.loads(self._unseal(payload, self._aad(id, date, "entry")))
            result.append(Entry(id, text, status, date, size > 0))
        return result

    def list(self) -> list[Entry]:
        with self._transaction():
            self._prune()
            return self._entries()

    def begin(self) -> str:
        id = secrets.token_hex(16)
        with self._transaction():
            date = float(time.time())
            payload = self._payload(id, date, "", "recording")
            self._db.execute("INSERT INTO entries(id,created,payload) VALUES (?,?,?)",
                             (id, date, payload))
            self._prune()
        return id

    def _lookup(self, id: str) -> tuple[float, int, int]:
        row = self._db.execute("SELECT created, seq, audio_size FROM entries WHERE id=?",
                               (id,)).fetchone()
        if row is None:
            raise KeyError(id)
        return row

    def append(self, id: str, pcm_bytes: bytes) -> None:
        """Commit one PCM block. Never evict a prefix of a recording to fit it."""
        if not isinstance(pcm_bytes, bytes):
            raise TypeError("Expected PCM bytes")
        if not pcm_bytes:
            return
        with self._transaction():
            date, seq, size = self._lookup(id)
            if date <= time.time() - 3 * _DAY:
                raise ValueError("Recording expired")
            # 12-byte nonce and 16-byte authentication tag per block.
            new_size = size + len(pcm_bytes) + 28 + self._block_overhead
            if new_size > self._max_audio:
                raise ValueError("Recording exceeds the audio budget")
            seq += 1
            block = self._seal(pcm_bytes, self._aad(id, date, f"pcm:{seq}"))
            self._db.execute("INSERT INTO blocks VALUES (?,?,?)", (id, seq, block))
            self._db.execute("UPDATE entries SET seq=?, audio_size=? WHERE id=?",
                             (seq, new_size, id))
            self._prune()

    def _save(self, id: str, date: float, text: str, status: str) -> None:
        payload = self._payload(id, date, text, status)
        self._db.execute("UPDATE entries SET payload=? WHERE id=?", (payload, id))

    def save(self, id: str, text: str, status: str) -> None:
        with self._transaction():
            date, _, _ = self._lookup(id)
            self._save(id, date, text, status)
            self._prune()

    def audio(self, id: str) -> Iterator[bytes]:
        """Read up to the initial end. No open cursor or lock across yield."""
        with self._transaction():
            self._prune()
            row = self._db.execute("SELECT created, seq FROM entries WHERE id=?", (id,)).fetchone()
        if row is None:
            return
        date, end = row
        seq = 0
        while seq < end:
            with self._lock:
                row = self._db.execute("""SELECT seq, data FROM blocks
                    WHERE id=? AND seq>? AND seq<=? ORDER BY seq LIMIT 1""",
                    (id, seq, end)).fetchone()
            if row is None:
                return
            seq, blob = row
            try:
                pcm = self._unseal(blob, self._aad(id, date, f"pcm:{seq}"))
            except InvalidTag:
                warnings.warn("Повреждённый блок звука пропущен", RuntimeWarning)
                continue
            yield pcm

    def delete(self, id: str) -> None:
        with self._transaction():
            self._db.execute("DELETE FROM entries WHERE id=?", (id,))

    def prune(self) -> None:
        with self._transaction():
            self._prune()

    def _prune(self) -> None:
        now = time.time()
        db = self._db
        db.execute("DELETE FROM entries WHERE created<=?", (now - 30 * _DAY,))
        db.execute("""DELETE FROM entries WHERE rowid IN (SELECT rowid FROM entries
                   ORDER BY created DESC, rowid DESC LIMIT -1 OFFSET ?)""", (self._max_entries,))
        rows = db.execute("""SELECT id, created, audio_size FROM entries WHERE audio_size>0
                             ORDER BY created DESC, rowid DESC""").fetchall()
        total = 0
        for id, date, size in rows:
            total += size
            if date <= now - 3 * _DAY or total > self._max_audio:
                db.execute("DELETE FROM blocks WHERE id=?", (id,))
                db.execute("UPDATE entries SET audio_size=0 WHERE id=?", (id,))


class MemoryStore(Store):
    """Explicit session-only mode: three entries and 64 MiB of sealed PCM."""

    _max_entries = 3
    _max_audio = 64 * 1024**2
    _block_overhead = 192  # Reserve room for SQLite rows/indexes even for tiny PCM chunks.

    def __init__(self, root=None, key=None):
        # Never pass a caller's path to SQLite, even when switching from Store.
        self._open(":memory:", secrets.token_bytes(32))
