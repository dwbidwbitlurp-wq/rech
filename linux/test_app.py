# SPDX-License-Identifier: GPL-3.0-or-later
"""CI-only: installed package, private X server and synthetic PulseAudio sink."""
import os
import subprocess
import sys
import threading
import time
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, '/usr/lib/rech')
import app
from engine import microphone, transcribe, Take
from store import MemoryStore


def test():
    assert subprocess.check_output(['pactl', 'get-default-source']).strip() == b'VirtualMic.monitor'
    for code in ('ru_RU', 'uk-UA', 'be', 'kk', 'ky', 'uz', 'hy', 'az', 'tg', 'tk'):
        assert app.russian('system', code)
    for code in ('en-RU', 'de_DE', 'zh', 'C'):
        assert not app.russian('system', code)
    store = MemoryStore()
    pcm = Path(sys.argv[1]).read_bytes()
    take = Take(store, 'en', lambda _: None)
    take.run(lambda _: (pcm[i:i+4800] for i in range(0, len(pcm), 4800)))
    assert take.saved and take.final and not take.error, take.error
    assert 'test' in take.text.lower(), take.text
    assert b''.join(store.audio(take.id)) == pcm
    print('PASS en:', take.text, flush=True)
    assert transcribe(store.audio(take.id), 'en', lambda _: None)
    with patch('engine.ENGINE', '/missing/decoder'):
        failed = Take(store, 'en', lambda _: None)
        failed.run(lambda _: [pcm[:10000]])
        assert failed.error and b''.join(store.audio(failed.id)) == pcm[:10000]
    desktop = app.Desktop()
    assert desktop.register(None)
    with patch.object(app, 'worker'):
        desktop.activate()
    desktop.opened(store)
    def pump():
        for _ in range(30):
            while app.Gtk.events_pending():
                app.Gtk.main_iteration_do(False)
            time.sleep(.005)
    pump()
    for theme, key, ui in [('light', 'F9', 'ru'), ('dark', 'F8', 'en')]:
        desktop.prefs.update(theme=theme, key=key, ui=ui)
        app.write(app.CONFIG, app.json.dumps(desktop.prefs))
        assert app.load() == desktop.prefs
        desktop.build()
        desktop.bind()
        assert desktop.hot and desktop.keys.label == key
        desktop.hud.take = take
        desktop.hud.caption.set_text(take.text)
        desktop.hud.show_all()
        pump()
        desktop.hud.hide()
    desktop.prefs['speech'] = 'en'
    desktop.start(False)
    pump()
    with subprocess.Popen(['paplay', '--device=VirtualMic', '../en.wav']) as audio:
        while audio.poll() is None:
            pump()
    active = desktop.take
    desktop.release()
    deadline = time.monotonic() + 40
    while desktop.busy and time.monotonic() < deadline:
        pump()
    assert active and active.final and active.saved and not active.error
    assert 'test' in active.text.lower(), active.text
    print('PASS virtual mic:', active.text)
    desktop.keys.close()
    store.close()
    print('PASS GTK, settings, recovery')


if __name__ == '__main__':
    test()
