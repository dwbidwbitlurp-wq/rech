# SPDX-License-Identifier: GPL-3.0-or-later
"""CI-only: installed package, private X server and synthetic PulseAudio sink."""
import os
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from unittest.mock import patch

# GLib caches the config directory at first use, before Gtk is initialized.
if __name__ == '__main__' and '--check-login' not in sys.argv:
    config = tempfile.TemporaryDirectory()
    os.environ['XDG_CONFIG_HOME'] = config.name

sys.path.insert(0, '/usr/lib/rech')
import app
from engine import microphone, transcribe, Take
from store import MemoryStore


def check_login():
    desktop = app.Desktop()
    results = []

    def inspect():
        results.append(desktop.hot == (sys.argv[-1] != 'manual') and not desktop.window.get_visible()
                       and desktop.take is None and desktop.store is not None)
        desktop.activate()  # same primary instance, normal manual launch
        results.append(desktop.window.get_visible())
        desktop.quit()
        return False

    with patch.object(app, 'Store', MemoryStore):
        app.GLib.timeout_add(300, inspect)
        assert desktop.run(['rech', '--login']) == 0
    return results


def test_autostart():
    path = app.START
    assert path == Path(config.name) / 'autostart/rech.desktop'
    assert app.CONFIG == Path(config.name) / 'rech/settings.json'
    with patch.object(app.GLib, 'get_user_data_dir', return_value=config.name):
        previous = app.CONFIG.parent / 'history.sqlite3'
        previous.parent.mkdir()
        previous.touch()
        assert not app.initialize()['autostart'] and not path.exists()
        previous.unlink()
        app.CONFIG.unlink()
    prefs = app.initialize()
    assert prefs['key'] == 'Caps Lock' and prefs['autostart']
    assert 'Exec=/usr/bin/rech --login' in path.read_text().splitlines()
    assert not path.stat().st_mode & 0o077
    app.save(dict(prefs, autostart=False))
    assert not app.initialize()['autostart'] and not path.exists()
    app.write(path, app.LOGIN)
    assert not app.initialize()['autostart']  # stale entry cannot override opt-out
    app.save(dict(prefs, autostart=False))
    app.save(prefs)
    assert path.read_text() == app.LOGIN
    path.unlink()
    assert not app.initialize()['autostart'] and not path.exists()
    app.write(app.CONFIG, '{"key":"F8"}')  # upgrade, not a new user
    old = app.initialize()
    assert old['key'] == 'F8' and not old['autostart'] and not path.exists()
    app.write(path, app.LEGACY)
    assert app.initialize()['autostart'] and path.read_text() == app.LOGIN
    for text in ('[Desktop Entry]\nExec=other\n', app.LOGIN + 'Hidden=true\n',
                 app.LOGIN + 'X-GNOME-Autostart-enabled=false\n'):
        app.CONFIG.unlink()
        app.write(path, text)
        external = app.initialize()
        assert not external['autostart']
        app.save(external)
        try:
            app.save(prefs)
        except FileExistsError:
            pass
        else:
            raise AssertionError('accepted an external launcher')
        assert path.read_text() == text
    path.unlink()
    with patch.object(app.os, 'replace', side_effect=OSError):
        before = app.CONFIG.read_bytes()
        try:
            app.save(prefs)
        except OSError:
            pass
        else:
            raise AssertionError('expected atomic save failure')
        assert app.CONFIG.read_bytes() == before and not path.exists()
        assert list(app.CONFIG.parent.iterdir()) == [app.CONFIG]
    app.save(prefs)


def test():
    assert subprocess.check_output(['pactl', 'get-default-source']).strip() == b'VirtualMic.monitor'
    for code in ('ru_RU', 'uk-UA', 'be', 'kk', 'ky', 'uz', 'hy', 'az', 'tg', 'tk'):
        assert app.russian('system', code)
    for code in ('en-RU', 'de_DE', 'zh', 'C'):
        assert not app.russian('system', code)
    test_autostart()
    for key in ('manual', 'Caps Lock'):
        app.save(dict(app.load(), key=key))
        subprocess.run([sys.executable, '-I', __file__, '--check-login', key],
                       check=True, timeout=10)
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
    assert desktop.window.get_visible()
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
    if '--check-login' in sys.argv:
        assert check_login() == [True, True]
        print('PASS login: hidden, idle, manual reopen:', sys.argv[-1], flush=True)
    else:
        with config:
            test()
