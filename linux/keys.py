"""Main-thread X11 shortcuts and conservative, clipboard-free AT-SPI insertion.

Requires PyGObject (GLib), python3-xlib and, for insertion, gir1.2-atspi-2.0.
Never use Xwayland as a substitute for compositor permission.
"""

import ctypes as C
import os
import weakref

from gi.repository import GLib


def _x11():
    session = os.environ.get('XDG_SESSION_TYPE', '').lower()
    return (bool(os.environ.get('DISPLAY')) and session in ('', 'x11')
            and not os.environ.get('WAYLAND_DISPLAY')
            and not os.environ.get('WAYLAND_SOCKET')
            and os.environ.get('GDK_BACKEND', '').split(',')[0] != 'wayland')


def _disconnect(display):
    try:
        display.close()
    except Exception:
        pass  # The X server may already have disconnected.


class _CapsLock:
    """Xlib owns this separate connection; never share python-xlib's socket."""
    CORE_KEYBOARD = 0x0100  # XkbUseCoreKbd

    def __init__(self, mask):
        x = self._lib = C.CDLL('libX11.so.6')
        ptr = C.POINTER(C.c_int)
        x.XkbOpenDisplay.argtypes = [C.c_char_p, ptr, ptr, ptr, ptr, ptr]
        x.XkbOpenDisplay.restype = C.c_void_p
        x.XkbLockModifiers.argtypes = [C.c_void_p, C.c_uint, C.c_uint, C.c_uint]
        x.XkbLockModifiers.restype = C.c_int
        x.XSync.argtypes = [C.c_void_p, C.c_int]
        x.XSync.restype = C.c_int
        x.XCloseDisplay.argtypes = [C.c_void_p]
        x.XCloseDisplay.restype = C.c_int
        self._mask = mask
        major, minor = C.c_int(1), C.c_int(0)
        self._display = x.XkbOpenDisplay(None, None, None, C.byref(major),
                                         C.byref(minor), None)
        if not self._display:
            raise OSError('XKB unavailable')

    def restore(self, state):
        if not self._lib.XkbLockModifiers(self._display, self.CORE_KEYBOARD,
                                          self._mask, state & self._mask):
            raise OSError('Cannot restore Caps Lock')
        self._lib.XSync(self._display, False)

    def close(self):
        if self._display:
            self._lib.XCloseDisplay(self._display)
            self._display = None


def _classic_caps(d, code, symbol, mapping, lock):
    # Reject alternate actions/levels and shared or reassigned modifier slots.
    if set(d.get_keyboard_mapping(code, 1)[0]) - {0} != {symbol}:
        return False
    slots = [(1 << i, set(group) - {0}) for i, group in enumerate(mapping) if code in group]
    return slots == [(lock, {code})]


class Hotkeys:
    """Hold Caps Lock (fallback F8/F9), Ctrl+same for history, Esc during hold.

    Use passive grabs, not a root keyboard event stream or keymap polling.
    While a grab is active X sends other keys to the grabbing client too;
    only Esc and the grabbed key are handled. No global grab of Esc.
    """
    HOLD_MS = 185
    RELEASE_MS = 25  # core X11 auto-repeat pairs KeyRelease with KeyPress

    def __init__(self, down, up, cancel, history):
        self._down, self._up = down, up
        self._cancel, self._history = cancel, history
        self.label = 'Caps Lock'
        self._caps = None
        self._caps_failed = False
        self._caps_before = None
        self._display = None
        self._watch = self._threshold = self._release = 0
        self._state = 'idle'

    def install(self):
        if self._display is not None:
            return True
        if not _x11():
            return False
        try:
            from Xlib import X, XK, display, error
            d = self._display = display.Display()
            if getattr(d.query_extension('XWAYLAND'), 'present', False):
                self.close()
                return False
            self._X = X
            self._esc = d.keysym_to_keycode(XK.XK_Escape)
            root = d.screen().root
            # Respect the server's actual lock modifiers (including NumLock).
            locks = {0, X.LockMask}
            codes = {d.keysym_to_keycode(XK.XK_Num_Lock),
                     d.keysym_to_keycode(XK.XK_Scroll_Lock)} - {0}
            mapping = d.get_modifier_mapping()
            for i, group in enumerate(mapping):
                if i >= 3 and codes.intersection(group):
                    locks |= {mask | (1 << i) for mask in locks}
            names = ('F8', 'F9') if self._caps_failed else ('Caps_Lock', 'F8', 'F9')
            preference = getattr(self, 'preference', 'Caps Lock')
            if preference in ('F8', 'F9'):
                names = (preference,)
            for name in names:
                symbol = XK.string_to_keysym(name)
                code = d.keysym_to_keycode(symbol)
                # Never grab an unrelated physical key with the symbol on another level.
                if not code or d.keycode_to_keysym(code, 0) != symbol:
                    continue
                if name == 'Caps_Lock':
                    try:
                        if not _classic_caps(d, code, symbol, mapping, X.LockMask):
                            continue
                        self._caps = _CapsLock(X.LockMask)
                    except (AttributeError, OSError):
                        continue
                failed = error.CatchError()
                for mask in locks:
                    for mod in (0, X.ControlMask):
                        root.grab_key(code, mask | mod, False, X.GrabModeAsync,
                                      X.GrabModeAsync, onerror=failed)
                d.sync()  # BadAccess (another owner) is asynchronous
                if failed.get_error() is None:
                    self.label, self._key = name.replace('_', ' '), code
                    self._watch = GLib.io_add_watch(
                        d.fileno(), GLib.PRIORITY_DEFAULT,
                        GLib.IO_IN | GLib.IO_ERR | GLib.IO_HUP | GLib.IO_NVAL,
                        self._ready)
                    self._drain()  # sync() may have buffered a press
                    return self._display is not None
                if self._caps:
                    self._caps.close()
                    self._caps = None
                root.ungrab_key(code, X.AnyModifier)
                d.sync()
        except Exception:
            pass
        self.close()
        return False

    def _stop_timers(self):
        if self._threshold:
            GLib.source_remove(self._threshold)
            self._threshold = 0
        if self._release:
            GLib.source_remove(self._release)
            self._release = 0

    def _restore_caps(self):
        if self._caps_before is None:
            return True
        try:
            self._caps.restore(self._caps_before)
            return True
        except OSError:
            # Do not keep intercepting Caps if XKB stops accepting writes.
            self._caps_failed = True
            self.close()
            self.install()
            return False

    def close(self):
        if self._caps:
            _disconnect(self._caps)
            self._caps = None
            self._caps_before = None
        active = self._state == 'active'
        self._state = 'idle'
        self._stop_timers()
        if self._watch:
            GLib.source_remove(self._watch)
            self._watch = 0
        if self._display is not None:
            d, self._display = self._display, None
            _disconnect(d)  # releases all this connection's grabs
        if active:
            self._cancel()

    def _ready(self, _fd, condition):
        if condition & (GLib.IO_ERR | GLib.IO_HUP | GLib.IO_NVAL):
            self._watch = 0
            self.close()
            return False
        self._drain()
        return self._display is not None

    def _drain(self):
        d = self._display
        while self._display is d and d is not None:
            try:
                if not d.pending_events():
                    break
                event = d.next_event()
            except Exception:
                self.close()
                break
            X = self._X
            if event.type not in (X.KeyPress, X.KeyRelease) or event.send_event:
                continue
            if event.detail == self._key:
                if event.type == X.KeyPress:
                    self._press(event)
                elif self._state != 'idle' and not self._release:
                    # Classic Caps Lock does not repeat. Restore before a fast
                    # second tap, not on the delayed F-key repeat timer.
                    if self._caps:
                        self._finish()
                        continue
                    self._released_at = event.time
                    self._release = GLib.timeout_add(self.RELEASE_MS, self._finish)
            elif (event.type == X.KeyPress and event.detail == self._esc
                  and self._state in ('pending', 'active')):
                active = self._state == 'active'
                self._state = 'ignored'
                if active:
                    self._cancel()
                else:
                    self._restore_caps()

    def _press(self, event):
        if self._release:
            GLib.source_remove(self._release)
            self._release = 0
            if event.time == self._released_at:
                return  # repeat, including pairs split across socket reads
            self._finish()
        if self._state != 'idle' or self._display is None:
            return
        if self._caps:
            # KeyPress.state precedes the server's own lock action. A plain
            # tap never writes XKB state, in either direction.
            self._caps_before = event.state & self._X.LockMask
        if event.state & self._X.ControlMask:
            self._state = 'ignored'
            if self._restore_caps():
                self._history()
        else:
            self._state = 'pending'
            self._threshold = GLib.timeout_add(self.HOLD_MS, self._start)

    def _start(self):
        self._threshold = 0
        self._drain()
        if (self._state == 'pending' and not self._release and not self._threshold
                and self._restore_caps()):
            self._state = 'active'
            self._down()
        return False

    def _finish(self):
        # XKB can unlock on release when Caps was already on at press.
        if self._state != 'pending' and not self._restore_caps():
            return False
        self._caps_before = None
        self._release = 0
        active = self._state == 'active'
        self._stop_timers()
        self._state = 'idle'
        if active:
            self._up()
        return False


def _cleanup_target(display, listener):
    if listener is not None:
        try:
            listener.deregister('object:state-changed:focused')
        except Exception:
            pass
    _disconnect(display)


def _focus_changed(event, ref):
    target = ref()
    if target is not None and not event.detail1 and event.source == target._field:
        target._lost = True


def _window_pid(d, window, X):
    atom = d.intern_atom('_NET_WM_PID', only_if_exists=True)
    if not atom:
        return None
    for _ in range(16):
        value = window.get_full_property(atom, X.AnyPropertyType)
        if value is not None and value.format == 32 and len(value.value) == 1:
            return int(value.value[0])
        tree = window.query_tree()
        if tree.parent == tree.root or not tree.parent:
            break
        window = tree.parent
    return None


def _focused_field(atspi, pid):
    """Search only the focused X client's active frame, with bounded work."""
    S = atspi.StateType
    desktop = atspi.get_desktop(0)
    for i in range(min(128, desktop.get_child_count())):
        app = desktop.get_child_at_index(i)
        if app is None or app.get_process_id() != pid:
            continue
        for j in range(min(32, app.get_child_count())):
            frame = app.get_child_at_index(j)
            if not frame.get_state_set().contains(S.ACTIVE):
                continue
            todo = [frame]
            for _ in range(512):
                if not todo:
                    break
                node = todo.pop()
                states = node.get_state_set()
                if states.contains(S.FOCUSED):
                    return frame, node
                if not states.contains(S.SHOWING) or states.contains(S.MANAGES_DESCENDANTS):
                    continue
                count = node.get_child_count()
                if count > 128:
                    continue
                for k in reversed(range(count)):
                    todo.append(node.get_child_at_index(k))
    return None, None


class Target:
    """Single-use reference to an editable, non-password accessibility object.

    Never type into the current window as a fallback. Loss of focus is sticky,
    even if the user later returns to the same window and caret position.
    """
    def __init__(self):
        self._lost = True
        self._cleanup = None
        self._field = None
        if not _x11():
            return
        try:
            import gi
            gi.require_version('Atspi', '2.0')
            from gi.repository import Atspi
            from Xlib import X, display, error
            self._A, self._X = Atspi, X
            d = self._d = display.Display()
            self._cleanup = weakref.finalize(self, _cleanup_target, d, None)
            if getattr(d.query_extension('XWAYLAND'), 'present', False):
                self._invalidate()
                return
            self._window = d.get_input_focus().focus
            if not hasattr(self._window, 'id'):
                self._invalidate()
                return
            failed = error.CatchError()
            self._window.change_attributes(event_mask=X.FocusChangeMask, onerror=failed)
            d.sync()
            if failed.get_error() is not None:
                self._invalidate()
                return
            self._pid = _window_pid(d, self._window, X)
            if (not self._pid or self._pid == os.getpid()
                    or Atspi.init() not in (0, 1)):
                self._invalidate()
                return
            self._frame, self._field = _focused_field(Atspi, self._pid)
            if self._field is None:
                self._invalidate()
                return
            listener = Atspi.EventListener.new(_focus_changed, weakref.ref(self))
            if not listener.register('object:state-changed:focused'):
                self._invalidate()
                return
            self._cleanup.detach()
            self._cleanup = weakref.finalize(self, _cleanup_target, d, listener)
            self._lost = False
            self._caret = self._position()
            if self._caret is None or not self._same_window():
                self._invalidate()
        except Exception:
            self._invalidate()

    def _invalidate(self):
        self._lost = True
        if self._cleanup:
            self._cleanup()
        return False

    def _same_window(self):
        d, X = self._d, self._X
        if d.get_input_focus().focus != self._window:
            return False
        while d.pending_events():
            event = d.next_event()
            # Passive shortcut grabs change logical keyboard routing only.
            if event.type == X.FocusOut and event.mode not in (X.NotifyGrab, X.NotifyUngrab):
                return False
        return not self._lost

    def _position(self):
        A, obj = self._A, self._field
        S = A.StateType
        self._frame.clear_cache()
        obj.clear_cache()
        if (not self._frame.get_state_set().contains(S.ACTIVE)
                or obj.get_process_id() != self._pid
                or obj.get_role() not in (A.Role.ENTRY, A.Role.TEXT)):
            return None  # in particular, never access PASSWORD_TEXT
        states = obj.get_state_set()
        if not all(states.contains(s) for s in (S.FOCUSED, S.EDITABLE, S.VISIBLE,
                                                S.SHOWING, S.ENABLED, S.SENSITIVE)):
            return None
        if states.contains(S.DEFUNCT) or states.contains(S.READ_ONLY):
            return None
        attrs = obj.get_attributes()
        if any('password' in str(value).lower() for value in attrs.values()):
            return None
        text = obj.get_text_iface()
        if text is None or obj.get_editable_text_iface() is None or text.get_n_selections() != 0:
            return None
        pos = text.get_caret_offset()
        return pos if pos >= 0 else None

    def check(self):
        try:
            if (not self._lost and self._position() == self._caret
                    and self._same_window()):
                return True
        except Exception:
            pass
        return self._invalidate()

    def insert(self, text):
        try:
            if (self._lost or not isinstance(text, str) or not 0 < len(text) <= 8000
                    or '\x00' in text):
                return False
            editable = self._field.get_editable_text_iface()
            size = len(text.encode('utf-8'))
            if not self.check():
                return False
            self._lost = True
            return bool(editable.insert_text(self._caret, text, size))
        except Exception:
            return False
        finally:
            self._invalidate()
