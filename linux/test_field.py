# SPDX-License-Identifier: GPL-3.0-or-later
"""GitHub Actions only: NO_AT_BRIDGE=0 /usr/bin/python3 -I test_field.py
Inside dbus-run-session -- xvfb-run -a bash test_package.sh, after installation.
"""
import json
import os
from pathlib import Path
import re
import socket
import subprocess
import sys
import time


LEFT, RIGHT = 'Лёд🙂', '雪мир'
INSERT = 'Привет, Ґанок! 🌍 e\u0301'
INITIAL = [LEFT + RIGHT, 'second', 'dummy']
NAMES = ['rech-middle', 'rech-other', 'rech-password']


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def guard():
    # Before importing GTK, Xlib or the installed application, including in workers.
    env = os.environ
    require(env.get('GITHUB_ACTIONS') == 'true' and env.get('RUNNER_OS') == 'Linux'
            and sys.flags.isolated, 'Requires GitHub Actions Linux and python3 -I')
    display = env.get('DISPLAY', '')
    auth = env.get('XAUTHORITY', '')
    require(re.fullmatch(r':[1-9][0-9]{1,4}', display)
            and re.fullmatch(r'/tmp/xvfb-run\.[^/]+/Xauthority', auth)
            and env.get('GDK_BACKEND') == 'x11' and env.get('XDG_SESSION_TYPE') == 'x11'
            and not env.get('WAYLAND_DISPLAY') and not env.get('WAYLAND_SOCKET'),
            'Requires the X11 environment of xvfb-run -a and test_package.sh')
    require(env.get('NO_AT_BRIDGE') == '0' and not env.get('AT_SPI_BUS_ADDRESS')
            and re.fullmatch(r'unix:(?:path|abstract)=/tmp/dbus-[\w-]+(?:,guid=[\da-f]+)?',
                             env.get('DBUS_SESSION_BUS_ADDRESS', '')),
            'Requires dbus-run-session and NO_AT_BRIDGE=0')
    pid = int(Path(f'/tmp/.X{display[1:]}-lock').read_text())
    server = Path(f'/proc/{pid}')
    args = (server / 'cmdline').read_bytes().split(b'\0')
    require(server.stat().st_uid == os.getuid()
            and (server / 'exe').resolve() == Path('/usr/bin/Xvfb')
            and args[1] == display.encode() and b'-auth' in args
            and args[args.index(b'-auth') + 1] == os.fsencode(auth),
            'Refusing display: Xvfb server, display and authority must match')


def widget(channel):
    import gi
    gi.require_version('Gtk', '3.0')
    from gi.repository import Gtk, GLib

    window = Gtk.Window(title='Rech CI fixture')
    box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
    window.add(box)
    fields = []
    for i, initial in enumerate(INITIAL):
        entry = Gtk.Entry()
        entry.set_visibility(i != 2)
        entry.set_text(initial)
        entry.get_accessible().set_name(NAMES[i])
        box.add(entry)
        fields.append(entry)
    window.show_all()
    # No window manager under xvfb-run. Focus only our own mapped window.
    window.get_window().focus(0)

    def request(fd, condition):
        data = channel.recv(32)
        if not data:
            Gtk.main_quit()
            return False
        if data != b'state':
            entry = fields[int(data)]
            entry.grab_focus_without_selecting()
            entry.set_position(len(LEFT))
        state = dict(text=[e.get_text() for e in fields],
                     focus=[i for i, e in enumerate(fields) if e.has_focus()],
                     caret=[e.get_position() for e in fields],
                     selected=[bool(e.get_selection_bounds()) for e in fields])
        channel.sendall(json.dumps(state).encode())
        return True

    # Let the initial focus-in (which may select all text) finish before
    # accepting a caret command from the driver.
    def start():
        if not window.has_toplevel_focus():
            return True
        GLib.io_add_watch(channel.fileno(), GLib.IO_IN | GLib.IO_HUP, request)
        return False

    GLib.timeout_add(20, start)
    Gtk.main()


def exercise(channel, pid):
    sys.path.insert(0, '/usr/lib/rech')
    import keys
    require(Path(keys.__file__).resolve() == Path('/usr/lib/rech/keys.py'),
            f'Wrong keys module: {keys.__file__}')
    import gi
    gi.require_version('Atspi', '2.0')
    from gi.repository import Atspi, GLib
    from Xlib import X, display

    print(f'Testing {keys.__file__} on {os.environ["DISPLAY"]}, GTK pid={pid}', flush=True)
    require(Atspi.init() in (0, 1), 'AT-SPI initialization failed')
    desktop = Atspi.get_desktop(0)
    require(desktop is not None, 'No AT-SPI desktop')
    context = GLib.MainContext.default()
    x = display.Display()
    expected = INITIAL.copy()

    def state(command='state'):
        channel.sendall(str(command).encode())
        reply = channel.recv(4096)
        require(reply, 'GTK fixture exited')
        return json.loads(reply)

    def until(description, probe):
        print(f'Waiting: {description}', flush=True)
        deadline = time.monotonic() + 6
        while time.monotonic() < deadline:
            while context.pending():
                context.iteration(False)
            ready, detail = probe()
            if ready:
                return
            time.sleep(.025)
        raise TimeoutError(f'{description}: {detail}')

    def focus(index):
        before = state(index)
        require(before['text'] == expected, f'Unexpected GTK contents: {before}')

        def ready():
            info = state()
            if (info['focus'] != [index] or info['selected'][index]
                    or info['caret'][index] != len(LEFT)):
                return False, f'GTK focus/caret: {info}'
            win = x.get_input_focus().focus
            if not hasattr(win, 'id'):
                return False, 'No X11 focus'
            prop = win.get_full_property(x.intern_atom('_NET_WM_PID'), X.AnyPropertyType)
            if prop is None or list(prop.value) != [pid]:
                return False, 'X11 focus does not belong to GTK child'
            # Independently confirm the bridge sees the intended control, even
            # in negative cases. Do not query password text through AT-SPI.
            for i in range(desktop.get_child_count()):
                app = desktop.get_child_at_index(i)
                if app is None or app.get_process_id() != pid:
                    continue
                app.clear_cache()
                stack = [app]
                while stack:
                    node = stack.pop()
                    if node.get_name() == NAMES[index]:
                        role = node.get_role()
                        focused = node.get_state_set().contains(Atspi.StateType.FOCUSED)
                        roles = ((Atspi.Role.PASSWORD_TEXT,) if index == 2 else
                                 (Atspi.Role.TEXT, Atspi.Role.ENTRY))
                        return focused and role in roles, f'role={role}, focused={focused}'
                    stack.extend(node.get_child_at_index(j) for j in range(node.get_child_count()))
            return False, f'GTK field missing on AT-SPI bus (apps={desktop.get_child_count()})'

        until(f'Focus on {NAMES[index]}', ready)

    def capture():
        target = keys.Target()
        require(target.check(), f'Target rejected focused GTK field: {state()}')
        return target

    def verify(case, result, want, index):
        info = state()
        require(result is want and info['text'] == expected and info['focus'] == [index],
                f'{case}: insert={result}, expected={want}, GTK={info}, expected text={expected}')
        print(f'PASS {case}: insert={result}, GTK text and focus verified', flush=True)

    try:
        focus(0)
        target = capture()
        expected[0] = LEFT + INSERT + RIGHT
        verify('Unicode at exact midpoint', target.insert(INSERT), True, 0)
        verify('single use', target.insert(INSERT), False, 0)

        focus(0)
        target = capture()
        focus(1)
        verify('focus moved within window', target.insert(INSERT), False, 1)

        focus(0)
        target = capture()
        focus(1)
        # Do not call check() while away: the event itself must invalidate it.
        until('AT-SPI focus-out notification', lambda: (target._lost, 'target still valid'))
        focus(0)
        verify('focus returned to same caret', target.insert(INSERT), False, 0)

        focus(2)
        target = keys.Target()
        verify('password', target.insert(INSERT), False, 2)
        require(not keys.Target().check(), 'Password entry accepted by check()')
        focus(0)
        capture()
        print('PASS normal field available again', flush=True)
    finally:
        x.close()


def supervise():
    # Keep the deadline outside both GI processes: even a blocked native call
    # cannot prevent cleanup. Only signal our own unreaped children.
    cmd = [sys.executable, '-I', __file__]
    print('Starting GTK fixture and AT-SPI driver (45 s timeout)', flush=True)
    children = []
    a, b = socket.socketpair(type=socket.SOCK_SEQPACKET)
    with a, b:
        try:
            gtk = subprocess.Popen(cmd + ['gtk'], stdin=a)
            children.append(gtk)
            a.close()
            driver = subprocess.Popen(cmd + [str(gtk.pid)], stdin=b)
            children.append(driver)
            b.close()
            code = driver.wait(timeout=45)
            require(code == 0, f'Field test failed: driver={code}, GTK={gtk.poll()}')
            require(gtk.wait(timeout=3) == 0, 'GTK fixture failed')
        finally:
            for child in reversed(children):
                if child.poll() is None:
                    child.terminate()
                    try:
                        child.wait(timeout=2)
                    except subprocess.TimeoutExpired:
                        child.kill()
                        child.wait(timeout=2)


if __name__ == '__main__':
    guard()
    if len(sys.argv) == 1:
        supervise()
    else:
        with socket.socket(fileno=0) as channel:
            if sys.argv[1] == 'gtk':
                widget(channel)
            else:
                exercise(channel, int(sys.argv[1]))
