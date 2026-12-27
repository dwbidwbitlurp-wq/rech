"""Run with python3 test_keys.py. Requires Xvfb with XTEST and python3-xlib.

Always spawn a private X server. Never inject events into the inherited DISPLAY.
"""

import ctypes as C
import os
import select
import subprocess
import time
import unittest
from contextlib import contextmanager
from types import SimpleNamespace
from unittest.mock import Mock, call, patch

from keys import GLib, Hotkeys, Target


@contextmanager
def private_x():
    read, write = os.pipe()
    try:
        proc = subprocess.Popen(['Xvfb', '-displayfd', str(write), '-noreset',
                                 '-nolisten', 'tcp', '-screen', '0', '640x480x24'],
                                pass_fds=(write,))
    except BaseException:
        os.close(read)
        raise
    finally:
        os.close(write)
    try:
        if not select.select([read], [], [], 10)[0]:
            raise TimeoutError('Xvfb did not start')
        number = os.read(read, 64).strip()
        if not number.isdigit() or proc.poll() is not None:
            raise RuntimeError('No private Xvfb display')
        name = ':' + number.decode('ascii')
        with patch.dict(os.environ, DISPLAY=name, XDG_SESSION_TYPE='x11',
                        WAYLAND_DISPLAY='', WAYLAND_SOCKET='', GDK_BACKEND='x11',
                        XAUTHORITY=os.devnull):
            yield name
    finally:
        os.close(read)
        proc.terminate()
        try:
            proc.wait(timeout=3)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait()


def pump(ms):
    ctx = GLib.MainContext.default()
    until = time.monotonic() + ms / 1000
    while time.monotonic() < until:
        while ctx.pending():
            ctx.iteration(False)
        time.sleep(.002)


class Safety(unittest.TestCase):
    def fake_x(self):
        x = SimpleNamespace(KeyPress=2, KeyRelease=3, LockMask=2, ControlMask=4,
                            GrabModeAsync=1, AnyModifier=32768)
        codes = {'Caps_Lock': 66, 'F8': 74, 'F9': 75}
        xk = SimpleNamespace(XK_Escape=9, XK_Num_Lock=77, XK_Scroll_Lock=78,
                             string_to_keysym=codes.get)
        d = Mock()
        d.query_extension.return_value = None
        d.keysym_to_keycode.side_effect = lambda symbol: symbol
        d.keycode_to_keysym.side_effect = lambda code, level: code
        d.get_keyboard_mapping.return_value = [[66, 0, 66]]
        d.get_modifier_mapping.return_value = [[], [66, 0], [], [], [77], [], [], []]
        d.pending_events.return_value = 0
        lib = Mock()
        lib.XkbOpenDisplay.return_value = 123
        xlib = SimpleNamespace(X=x, XK=xk, display=SimpleNamespace(Display=lambda: d),
                               error=SimpleNamespace(CatchError=lambda: Mock(get_error=lambda: None)))
        for scope in (patch.dict(os.environ, {'DISPLAY': ':123'}, clear=True),
                      patch.dict('sys.modules', Xlib=xlib),
                      patch('keys.C.CDLL', return_value=lib),
                      patch('keys.GLib.io_add_watch', return_value=0)):
            scope.start()
            self.addCleanup(scope.stop)
        log = []
        keys = Hotkeys(*(lambda e=e: log.append(e)
                         for e in ('down', 'up', 'cancel', 'history')))
        self.addCleanup(keys.close)
        return keys, d, lib, log

    def test_caps_restore_only_consumed_presses(self):
        keys, d, lib, log = self.fake_x()
        self.assertTrue(keys.install())
        self.assertEqual(keys.label, 'Caps Lock')
        self.assertEqual({c.args[:2] for c in d.screen().root.grab_key.call_args_list},
                         {(66, m) for m in (0, 2, 4, 6, 16, 18, 20, 22)})

        def send(kind, state, code=66):
            d.pending_events.side_effect = iter((1, 0))
            d.next_event.return_value = SimpleNamespace(type=kind, detail=code, state=state,
                                                        time=42, send_event=False)
            keys._drain()
            d.pending_events.side_effect = None

        for before in (0, 2):
            restore = call(123, 0x100, 2, before)
            for action, expected in [('tap', []), ('hold', ['down', 'up']),
                                     ('history', ['history']), ('esc', ['down', 'cancel']),
                                     ('early esc', [])]:
                with self.subTest(before=before, action=action):
                    log.clear()
                    lib.XkbLockModifiers.reset_mock()
                    send(2, before | 16 | (4 if action == 'history' else 0))
                    if action != 'history':
                        lib.XkbLockModifiers.assert_not_called()
                    if action in ('hold', 'esc'):
                        pump(225)
                        self.assertEqual(log, ['down'])
                    if action in ('esc', 'early esc'):
                        send(2, 0, 9)
                    writes = [] if action == 'tap' else [restore]
                    self.assertEqual(lib.XkbLockModifiers.call_args_list, writes)
                    send(3, before ^ 2)
                    self.assertEqual(lib.XkbLockModifiers.call_args_list, writes * 2)
                    self.assertEqual(log, expected)
        keys.close()
        lib.XCloseDisplay.assert_called_once_with(123)

    def test_caps_fallback(self):
        keys, d, lib, _ = self.fake_x()
        mapping = d.get_modifier_mapping.return_value
        for lock, other in [([], [66]), ([66], [66]), ([66, 67], [])]:
            mapping[1], mapping[3] = lock, other
            self.assertTrue(keys.install())
            self.assertEqual(keys.label, 'F8')
            keys.close()
        mapping[1] = [66]
        d.get_keyboard_mapping.return_value = [[66, 9]]
        self.assertTrue(keys.install())
        self.assertEqual(keys.label, 'F8')
        keys.close()
        lib.XkbOpenDisplay.assert_not_called()
        d.get_keyboard_mapping.return_value = [[66]]
        lib.XkbOpenDisplay.return_value = None
        self.assertTrue(keys.install())
        self.assertEqual(keys.label, 'F8')
        lib.XkbLockModifiers.assert_not_called()

    def test_partial_grab_conflict(self):
        keys, d, lib, _ = self.fake_x()
        root = d.screen().root

        def grab(code, mask, *args, onerror):
            if code in (66, 74) and mask == 22:  # only Ctrl + Num + Lock taken
                onerror.get_error = lambda: 'BadAccess'

        root.grab_key.side_effect = grab
        self.assertTrue(keys.install())
        self.assertEqual(keys.label, 'F9')
        self.assertEqual(root.ungrab_key.call_args_list, [call(66, 32768), call(74, 32768)])
        lib.XCloseDisplay.assert_called_once_with(123)
        lib.XkbLockModifiers.assert_not_called()

    def test_failed_restore_falls_back(self):
        keys, d, lib, log = self.fake_x()
        self.assertTrue(keys.install())
        lib.XkbLockModifiers.return_value = 0
        keys._press(SimpleNamespace(state=0))
        pump(225)
        self.assertEqual(keys.label, 'F8')
        self.assertEqual(log, [])
        lib.XCloseDisplay.assert_called_once_with(123)
        d.close.assert_called_once_with()

    def test_glib_repeat_and_disconnect(self):
        events, log = [], []
        keys = Hotkeys(*(lambda e=e: log.append(e)
                         for e in ('down', 'up', 'cancel', 'history')))
        self.addCleanup(keys.close)
        keys._X = SimpleNamespace(KeyPress=2, KeyRelease=3, ControlMask=4)
        keys._key, keys._esc = 74, 9
        d = keys._display = Mock()
        d.pending_events.side_effect = lambda: len(events)
        d.next_event.side_effect = lambda: events.pop(0)

        def key(kind, stamp):
            events.append(SimpleNamespace(type=kind, detail=74, time=stamp,
                                          send_event=False, state=0))
            keys._drain()

        key(2, 1)
        pump(230)
        self.assertEqual(log, ['down'])
        key(3, 300)
        key(2, 300)
        pump(50)
        self.assertEqual(log, ['down'])
        key(3, 400)
        pump(50)
        self.assertEqual(log, ['down', 'up'])
        key(2, 500)
        pump(230)
        keys._ready(None, GLib.IO_HUP)
        self.assertEqual(log, ['down', 'up', 'down', 'cancel'])

    def test_manual(self):
        for env in ({}, {'DISPLAY': ':123', 'XDG_SESSION_TYPE': 'wayland'},
                    {'DISPLAY': ':123', 'WAYLAND_DISPLAY': 'wayland-0'}):
            with patch.dict(os.environ, env, clear=True):
                keys = Hotkeys(*([self.fail] * 4))
                self.assertFalse(keys.install())
                keys.close()
                t = Target()
                self.assertFalse(t.check())
                self.assertFalse(t.insert('тест'))

    def target(self):
        t = Target.__new__(Target)
        t._cleanup = None
        t._lost = False
        t._caret = 5
        t._field = Mock()
        t._position = Mock(return_value=5)
        t._same_window = Mock(return_value=True)
        return t, t._field.get_editable_text_iface.return_value.insert_text

    def test_focus_loss_is_sticky(self):
        for cause in ('window', 'field'):
            t, insert = self.target()
            self.assertTrue(t.check())
            if cause == 'window':
                t._same_window.return_value = False
            else:
                t._position.return_value = None
            self.assertFalse(t.check())
            t._position.return_value = 5
            t._same_window.return_value = True
            self.assertFalse(t.insert('тест'))
            insert.assert_not_called()

    def test_password(self):
        t, insert = self.target()
        del t._position
        t._A = Mock()
        t._frame = Mock()
        t._pid = t._field.get_process_id.return_value = 123
        t._field.get_role.return_value = t._A.Role.PASSWORD_TEXT
        self.assertFalse(t.insert('тест'))
        t._field.get_text_iface.assert_not_called()
        insert.assert_not_called()

    def test_insert_once(self):
        t, insert = self.target()
        self.assertTrue(t.insert('тест'))
        self.assertFalse(t.insert('тест'))
        insert.assert_called_once_with(5, 'тест', 8)


def locked_modifiers(caps):
    # The effective mask can include a physically depressed key. Read the
    # locked bits separately while the key is still down.
    class State(C.Structure):  # XkbStateRec from XKBstr.h
        _fields_ = [('group', C.c_ubyte), ('locked_group', C.c_ubyte),
                    ('base_group', C.c_ushort), ('latched_group', C.c_ushort),
                    ('mods', C.c_ubyte), ('base_mods', C.c_ubyte),
                    ('latched_mods', C.c_ubyte), ('locked_mods', C.c_ubyte),
                    ('compat_state', C.c_ubyte), ('grab_mods', C.c_ubyte),
                    ('compat_grab_mods', C.c_ubyte), ('lookup_mods', C.c_ubyte),
                    ('compat_lookup_mods', C.c_ubyte), ('ptr_buttons', C.c_ushort)]

    get = caps._lib.XkbGetState
    get.argtypes = [C.c_void_p, C.c_uint, C.POINTER(State)]
    get.restype = C.c_int
    state = State()
    if get(caps._display, caps.CORE_KEYBOARD, C.byref(state)) != 0:
        raise RuntimeError('XkbGetState failed')
    return state.locked_mods


class X11(unittest.TestCase):
    def test_hold(self):
        from Xlib import X, XK, display
        from Xlib.ext import xtest
        with private_x() as name:
            d = display.Display(name)
            log = []
            def callbacks():
                return Hotkeys(*(lambda e=e: log.append(e)
                                 for e in ('down', 'up', 'cancel', 'history')))
            caps, keys, other, conflict = [callbacks() for _ in range(4)]

            def send(symbol, pressed):
                code = d.keysym_to_keycode(XK.string_to_keysym(symbol))
                self.assertNotEqual(code, 0)
                xtest.fake_input(d, X.KeyPress if pressed else X.KeyRelease, code)
                d.sync()
                pump(40)

            try:
                self.assertTrue(d.has_extension('XTEST'))
                self.assertTrue(caps.install())
                self.assertEqual(caps.label, 'Caps Lock')

                def check_caps(on, held=False):
                    self.assertEqual(bool(locked_modifiers(caps._caps) & X.LockMask), on)
                    if not held:
                        self.assertEqual(bool(d.screen().root.query_pointer().mask & X.LockMask), on)

                for on in (False, True):
                    with self.subTest(caps_on=on):
                        check_caps(on)
                        send('Caps_Lock', True)
                        pump(1050)
                        check_caps(on, held=True)
                        self.assertEqual(log, ['down'])
                        send('Caps_Lock', False)
                        check_caps(on)
                        self.assertEqual(log, ['down', 'up'])
                        log.clear()
                        send('Control_L', True)
                        send('Caps_Lock', True)
                        send('Caps_Lock', False)
                        send('Control_L', False)
                        check_caps(on)
                        self.assertEqual(log, ['history'])
                        log.clear()
                        send('Caps_Lock', True)
                        pump(230)
                        send('Escape', True)
                        send('Escape', False)
                        send('Caps_Lock', False)
                        check_caps(on)
                        self.assertEqual(log, ['down', 'cancel'])
                        log.clear()
                        send('Caps_Lock', True)
                        send('Caps_Lock', False)
                        check_caps(not on)
                        self.assertEqual(log, [])

                # The first client owns Caps; subsequent clients fall back.
                self.assertTrue(keys.install())
                self.assertEqual(keys.label, 'F8')
                self.assertTrue(other.install())
                self.assertEqual(other.label, 'F9')
                self.assertFalse(conflict.install())
                other.close()
                send('F8', True)
                send('F8', False)
                pump(230)
                self.assertEqual(log, [])
                send('F8', True)
                self.assertEqual(log, [])
                pump(1050)  # across normal Xvfb auto-repeat delay
                self.assertEqual(log, ['down'])
                send('F8', False)
                pump(100)
                self.assertEqual(log, ['down', 'up'])
                log.clear()
                send('Control_L', True)
                send('F8', True)
                send('F8', False)
                send('Control_L', False)
                self.assertEqual(log, ['history'])
                send('F8', True)
                pump(250)
                send('Escape', True)
                send('Escape', False)
                send('F8', False)
                self.assertEqual(log, ['history', 'down', 'cancel'])
                keys.close()
                send('F8', True)
                pump(250)
                send('F8', False)
                self.assertEqual(log, ['history', 'down', 'cancel'])
            finally:
                for hook in (caps, keys, other, conflict):
                    hook.close()
                d.close()


if __name__ == '__main__':
    unittest.main()
