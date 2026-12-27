# SPDX-License-Identifier: GPL-3.0-or-later
"""Local binary PCM pipe. The recorder journals independently of inference."""
import os
import queue
import select
import struct
import subprocess
import threading
import time
from pathlib import Path


LANGUAGES = ('ru', 'en', 'uk', 'auto')
ENGINE = Path(__file__).resolve().with_name('rech-asr')
MAX_BYTES = 1800 * 32000


def transfer(fd, n, data=None):
    deadline = time.monotonic() + 30
    buf = bytearray()
    while n:
        left = deadline - time.monotonic()
        if left <= 0:
            raise TimeoutError()
        r, w, _ = select.select([fd] if data is None else [],
                                [] if data is None else [fd], [], left)
        if r:
            chunk = os.read(fd, n)
            if not chunk:
                raise EOFError()
            buf.extend(chunk)
            n -= len(chunk)
        elif w:
            n -= os.write(fd, data[-n:])
    return buf


def transcribe(frames, language, partial):
    if language not in LANGUAGES:
        raise ValueError('language')
    with subprocess.Popen([ENGINE, 'live', language], stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, bufsize=0) as child:
        try:
            fd = child.stdin.fileno()
            os.set_blocking(fd, False)
            stream = iter(frames)
            while True:
                pcm = next(stream, b'')
                if len(pcm) % 2 or len(pcm) > 128000:
                    raise ValueError('frame')
                packet = struct.pack('<I', len(pcm)) + pcm
                transfer(fd, len(packet), packet)
                out = child.stdout.fileno()
                n, = struct.unpack('<i', transfer(out, 4))
                if n == -1 and pcm:
                    continue
                if not 0 <= n <= 4194304:
                    raise ValueError('reply')
                text = transfer(out, n).decode('utf-8').strip()
                if not pcm:
                    if child.wait(timeout=5):
                        raise ValueError('decoder')
                    return text
                if text:
                    partial(text)
        finally:
            if child.poll() is None:
                child.kill()


def microphone(stop):
    # PulseAudio or the Pulse interface to PipeWire. Never persist plaintext PCM.
    args = ['/usr/bin/parec', '--client-name=Rech', '--stream-name=Dictation',
            '--raw', '--rate=16000', '--format=s16le', '--channels=1', '--latency-msec=70']
    with subprocess.Popen(args, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                          stdin=subprocess.DEVNULL, bufsize=0) as source:
        try:
            fd = source.stdout.fileno()
            last = time.monotonic()
            while not stop.is_set():
                if not select.select([fd], [], [], .08)[0]:
                    if time.monotonic() - last > 5:
                        raise TimeoutError('microphone')
                    continue
                data = os.read(fd, 6400)
                if not data or len(data) % 2:
                    raise EOFError('microphone')
                last = time.monotonic()
                yield data
        finally:
            if source.poll() is None:
                source.terminate()
                try:
                    source.wait(timeout=1)
                except subprocess.TimeoutExpired:
                    source.kill()


class Take:
    def __init__(self, store, language, display):
        self.store, self.language, self.display = store, language, display
        self.stop = threading.Event()
        self.draft = False
        self.frames = queue.Queue(maxsize=256)
        self.text = self.error = ''
        self.saved = True
        self.final = False
        self.last_save = 0
        self.level = 0.0

    def _partial(self, text):
        if text != self.text:
            self.text = text
            self.display(text)
        if time.monotonic() - self.last_save > 1:
            self._save('recording')
            self.last_save = time.monotonic()

    def _save(self, status):
        try:
            self.store.save(self.id, self.text, status)
        except Exception:
            self.saved = False

    def _decode(self):
        try:
            result = transcribe(iter(self.frames.get, None), self.language, self._partial)
            if result:
                self.text, self.final = result, True
        except Exception:
            self.error = self.error or 'decoder'

    def run(self, source=microphone):
        self.id = self.store.begin()
        worker = threading.Thread(target=self._decode, daemon=True)
        worker.start()
        journal = bytearray()
        total = 0
        stalled = False

        def flush():
            if journal:
                self.store.append(self.id, bytes(journal))
                journal.clear()

        try:
            for pcm in source(self.stop):
                journal.extend(pcm)
                total += len(pcm)
                peak = max(map(abs, memoryview(pcm).cast('h')[::8]), default=0)
                self.level = min(1., (peak / 12500) ** .65)
                if len(journal) >= 16000:
                    flush()
                if not stalled and worker.is_alive():
                    try:
                        self.frames.put_nowait(pcm)
                    except queue.Full:
                        # Never splice past a missing segment. Preserve audio for retry.
                        stalled = True
                        self.error = 'decoder'
                if total >= MAX_BYTES:
                    self.draft = True
                    break
        except Exception:
            self.error = 'mic'
        finally:
            try:
                flush()
            except Exception:
                self.saved = False
            while worker.is_alive():
                try:
                    self.frames.put(None, timeout=.2)
                    break
                except queue.Full:
                    continue
            worker.join()
        status = 'draft' if self.draft else ('done' if self.final and not self.error else 'failed')
        self._save(status)
        return self
