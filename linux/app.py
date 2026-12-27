# SPDX-License-Identifier: GPL-3.0-or-later
"""GTK client. One instance per desktop session, no service or network."""
import json
import math
import os
import stat
import sys
import tempfile
import threading
import time
from pathlib import Path

import gi
gi.require_version('Gtk', '3.0')
gi.require_version('Gdk', '3.0')
from gi.repository import Gdk, Gio, GLib, Gtk, Pango

from engine import LANGUAGES, Take, transcribe
from keys import Hotkeys, Target
from store import Store, MemoryStore

OPTIONS = dict(ui=('system', 'ru', 'en'), speech=LANGUAGES, theme=('dark', 'light'),
               key=('Caps Lock', 'F8', 'F9', 'manual'), insert=('yes', 'no'))
CONFIG = Path(GLib.get_user_config_dir()) / 'rech/settings.json'
START = Path(GLib.get_user_config_dir()) / 'autostart/rech.desktop'

# Recognize only our exact entries. Even a single added Hidden=true or
# X-GNOME-Autostart-enabled=false makes the file user-managed.
LEGACY = """[Desktop Entry]
Type=Application
Name=Rech
Name[ru]=Речь
Comment=Offline dictation
Comment[ru]=Локальная диктовка
Exec=/usr/bin/rech
Icon=rech
Terminal=false
Categories=AudioVideo;Audio;Utility;
StartupNotify=false
"""
LOGIN = LEGACY.replace('Exec=/usr/bin/rech', 'Exec=/usr/bin/rech --login')


def entry():
    try:
        if START.parent.is_symlink():
            return 'external'
        info = START.lstat()
        if (stat.S_ISREG(info.st_mode) and info.st_uid == os.getuid()
                and info.st_size <= len(LOGIN.encode())):
            data = START.read_bytes()
            for known in (LOGIN, LEGACY):
                if data == known.encode():
                    return known
    except FileNotFoundError:
        return None
    except OSError:
        pass
    return 'external'


def russian(pref, locale):
    if pref != 'system':
        return pref == 'ru'
    code = locale.lower().split('.')[0].replace('-', '_').split('_')[0]
    return code in 'ru uk be kk ky uz hy az tg tk'.split()


def load():
    try:
        prefs = json.loads(CONFIG.read_text())
    except (OSError, ValueError):
        prefs = None
    if not isinstance(prefs, dict):
        prefs = {'autostart': False}
    result = {k: prefs[k] if prefs.get(k) in choices else choices[0]
              for k, choices in OPTIONS.items()}
    result['autostart'] = prefs.get('autostart', True) is True and entry() in (LOGIN, LEGACY)
    return result


def write(path, content, *, create=False):
    if path.parent.is_symlink() or not path.is_absolute():
        raise OSError('Unsafe configuration directory')
    path.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
    f = tempfile.NamedTemporaryFile(dir=path.parent, delete=False)
    published = False
    try:
        with f:
            f.write(content.encode())
            f.flush()
            os.fsync(f.fileno())
        if create:
            os.link(f.name, path)  # publish atomically, never replace an existing entry
        else:
            os.replace(f.name, path)
            published = True
    finally:
        if not published:
            Path(f.name).unlink(missing_ok=True)


def initialize():
    # Commit the first-run marker before publishing the desktop entry. Never
    # infer a fresh installation from a missing autostart entry alone.
    prefs = load()
    current = entry()
    if not os.path.lexists(CONFIG):
        # 2.3.0 could have a journal but no preferences file.
        previous = Path(GLib.get_user_data_dir()) / 'rech/history.sqlite3'
        prefs['autostart'] = current in (LOGIN, LEGACY) or (current is None and not previous.exists())
        write(CONFIG, json.dumps(prefs), create=True)
        if current is None and prefs['autostart']:
            write(START, LOGIN, create=True)
    if current == LEGACY and prefs['autostart'] and entry() == LEGACY:
        write(START, LOGIN)
    return prefs


def save(prefs):
    current = entry()
    if prefs['autostart'] and current == 'external':
        raise FileExistsError
    write(CONFIG, json.dumps(prefs))
    if prefs['autostart']:
        if current is None:
            write(START, LOGIN, create=True)
    elif current in (LOGIN, LEGACY) and entry() == current:
        START.unlink(missing_ok=True)


def button(text, call):
    b = Gtk.Button(label=text)
    b.connect('clicked', lambda *_: call())
    return b


def box(vertical=False, space=8):
    return Gtk.Box(orientation=Gtk.Orientation.VERTICAL if vertical else Gtk.Orientation.HORIZONTAL,
                   spacing=space)


def worker(fn, finish):
    def run():
        try:
            result = fn()
        except Exception:
            result = None  # do not log personal data or include raw exception details
        GLib.idle_add(finish, result)
    threading.Thread(target=run, daemon=True).start()


class Strip(Gtk.Window):
    def __init__(self):
        super().__init__(type=Gtk.WindowType.POPUP)
        self.set_accept_focus(False)
        self.set_focus_on_map(False)
        self.set_keep_above(True)
        self.set_skip_taskbar_hint(True)
        self.set_decorated(False)
        self.set_resizable(False)
        self.set_name('hud')
        self.set_visual(self.get_screen().get_rgba_visual() or self.get_visual())
        self.set_app_paintable(True)
        self.connect('size-allocate', self.position)
        body = box()
        body.set_name('pill')
        self.add(body)
        self.wave = Gtk.DrawingArea()
        self.wave.set_size_request(58, 18)
        self.wave.connect('draw', self.draw_wave)
        self.wave.add_tick_callback(self.frame)
        self.caption = Gtk.Label()
        self.caption.set_ellipsize(Pango.EllipsizeMode.START)
        self.caption.set_max_width_chars(55)
        body.pack_start(self.wave, False, False, 0)
        body.pack_start(self.caption, True, True, 0)
        self.samples, self.stamp = [.0] * 13, 0
        self.take = None

    def position(self, *_):
        display = self.get_display()
        monitor = display.get_primary_monitor() or display.get_monitor(0)
        rect = monitor.get_workarea()
        w, h = self.get_size()
        self.move(rect.x + (rect.width - w) // 2, rect.y + rect.height - h - 36)

    def frame(self, widget, clock):
        if self.take:
            now = clock.get_frame_time()
            if now - self.stamp >= 50000:
                self.samples = self.samples[1:] + [self.take.level]
                self.stamp = now
            widget.queue_draw()
        return True

    def draw_wave(self, area, cr):
        color = area.get_style_context().get_color(Gtk.StateFlags.NORMAL)
        cr.set_source_rgba(color.red, color.green, color.blue, .95)
        cr.set_line_width(2.6)
        cr.set_line_cap(1)
        phase = min(1., (GLib.get_monotonic_time() - self.stamp) / 50000)
        for i in range(12):
            value = (1 - phase) * self.samples[i] + phase * self.samples[i + 1]
            height = .6 + value * 7 * math.sin((i + 1) * math.pi / 13)
            y = area.get_allocated_height() / 2
            cr.move_to(4 + 4.5 * i, y - height)
            cr.line_to(4 + 4.5 * i, y + height)
            cr.stroke()


class Desktop(Gtk.Application):
    def __init__(self):
        super().__init__(application_id='org.rechdictation.desktop', flags=Gio.ApplicationFlags.HANDLES_COMMAND_LINE)
        self.add_main_option('login', 0, GLib.OptionFlags.NONE, GLib.OptionArg.NONE,
                             'Start in background at login', None)
        self.prefs = load()
        self.take = self.target = self.keys = self.store = self.window = None
        self.busy = self.temporary = self.exiting = False
        self.hot = False
        self.key_started = False

    def tr(self, ru, en):
        return ru if russian(self.prefs['ui'], GLib.get_language_names()[0]) else en

    def do_command_line(self, command):
        if command.get_options_dict().contains('login'):
            if not self.window and self.prefs['autostart'] and entry() == LOGIN:
                self.open_history(background=True)
        else:
            self.activate()
        return 0

    def do_activate(self):
        if self.window:
            self.window.present()
            return
        try:
            self.prefs = initialize()
        except OSError:
            self.prefs = load()
        self.open_history(background=False)

    def open_history(self, background):
        self.window = Gtk.ApplicationWindow(application=self)
        self.window.set_default_size(488, 520)
        self.window.set_border_width(18)
        self.window.set_icon_name('rech')
        self.window.connect('delete-event', self.quit_safe)
        self.window.connect('key-press-event', self.key_event)
        self.hud = Strip()
        self.css = Gtk.CssProvider()
        Gtk.StyleContext.add_provider_for_screen(self.window.get_screen(), self.css,
                                                  Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
        self.build(background)
        if background:
            self.bind()
            # Without a global shortcut (e.g. Wayland), normal app activation
            # over the session bus still opens this instance. Never leave an
            # unreachable hidden application if neither mechanism is present.
            if not self.hot and self.get_dbus_connection() is None:
                self.window.destroy()
                self.window = None
                return
            GLib.timeout_add_seconds(30, self.login_timeout)
        self.message(self.tr('Открываю историю…', 'Opening history…'))
        worker(Store, self.opened)
        GLib.timeout_add_seconds(900, self.maintain)

    def login_timeout(self):
        if not self.store and not self.window.get_visible():
            self.quit()
        return False

    def opened(self, store):
        if store is None:
            if not self.window.get_visible():
                self.quit()
                return
            t = self.tr
            prompt = Gtk.MessageDialog(transient_for=self.window, modal=True,
                                       message_type=Gtk.MessageType.WARNING,
                                       text=t('История недоступна', 'History unavailable'))
            prompt.format_secondary_text(t('Проверьте связку ключей. Можно продолжить без записи на диск. '
                                           'Три последних черновика исчезнут при выходе.',
                                           'Check your keyring. You can continue in memory only. '
                                           'The last three drafts will disappear on exit.'))
            prompt.add_button(t('Выйти', 'Exit'), Gtk.ResponseType.CANCEL)
            prompt.add_button(t('Без сохранения', 'Session only'), Gtk.ResponseType.OK)
            answer = prompt.run()
            prompt.destroy()
            if answer != Gtk.ResponseType.OK:
                self.quit()
                return
            self.temporary, store = True, MemoryStore()
        self.store = store
        if not self.keys:
            self.bind()
        self.refresh()
        self.message('')

    def bind(self):
        if self.keys:
            self.keys.close()
        self.keys = Hotkeys(lambda: self.start(True), self.hot_release, self.cancel, self.window.present)
        self.keys.preference = self.prefs['key']
        self.hot = self.prefs['key'] != 'manual' and self.keys.install()
        self.hint.set_text((self.tr('Удерживать ', 'Hold ') + self.keys.label) if self.hot else
                           self.tr('Ручная запись', 'Manual recording'))

    def build(self, background=False):
        t = self.tr
        dark = self.prefs['theme'] == 'dark'
        bg, card, fg, dim = (('#17181a', '#25272a', '#f3f4f5', '#b9bdc6') if dark else
                             ('#eff1f4', '#ffffff', '#202226', '#525963'))
        Gtk.Settings.get_default().set_property('gtk-application-prefer-dark-theme', dark)
        self.css.load_from_data(f'''
        window, scrolledwindow, viewport, #feed {{background: {bg}; color: {fg};}}
        #card, #pill {{background: {card}; border-radius: 14px; padding: 14px; color:{fg};}}
        button {{background: {card}; color:{fg}; border: 0; border-radius: 9px;
                 box-shadow:none; text-shadow:none; padding: 5px 11px;}}
        button:hover {{background: alpha({dim},0.22);}}
        #muted {{color:{dim};font-size: 0.9em;}}
        #record {{background:{fg}; color:{bg}; font-weight:600;}}
        #hud {{background:transparent;}} #pill {{padding:8px 14px; border-radius:22px;}}
        #heading {{font-size: 1.32em; font-weight:700;}}
        '''.encode())
        if self.window.get_child():
            self.window.get_child().destroy()
        self.window.set_title(t('Речь', 'Rech'))
        layout = box(True, 12)
        self.window.add(layout)
        top = box()
        heading = Gtk.Label(label=t('Записи', 'History'), xalign=0)
        heading.set_name('heading')
        top.pack_start(heading, True, True, 0)
        self.settings = button(t('Настройки', 'Settings'), self.configure)
        top.add(self.settings)
        self.record = button(t('Запись', 'Record'), self.toggle)
        self.record.set_name('record')
        top.add(self.record)
        layout.add(top)
        self.hint = Gtk.Label(xalign=0)
        self.hint.set_name('muted')
        layout.add(self.hint)
        self.notice = Gtk.Label(xalign=0, selectable=True, wrap=True)
        self.notice.set_max_width_chars(60)
        layout.add(self.notice)
        scroll = Gtk.ScrolledWindow()
        scroll.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        self.feed = box(True, 9)
        self.feed.set_name('feed')
        scroll.add(self.feed)
        layout.pack_start(scroll, True, True, 0)
        layout.show_all()
        if not background:
            self.window.show()
        self.refresh()

    def message(self, text):
        if self.temporary:
            text = self.tr('Только в памяти · 3 записи', 'Memory only · 3 recordings') + '\n' + text
        self.notice.set_text(text)
        self.notice.set_visible(bool(text))

    def configure(self):
        if self.busy:
            return
        t = self.tr
        dialog = Gtk.Dialog(title=t('Настройки', 'Settings'), transient_for=self.window, modal=True)
        dialog.add_button(t('Отмена', 'Cancel'), Gtk.ResponseType.CANCEL)
        dialog.add_button(t('Применить', 'Apply'), Gtk.ResponseType.OK)
        grid = Gtk.Grid(row_spacing=10, column_spacing=22, margin=18)
        dialog.get_content_area().add(grid)
        rows = [
            ('key', t('Удерживать', 'Hold to dictate'), ['Caps Lock', 'F8', 'F9', t('Вручную', 'Manual')]),
            ('speech', t('Диктовка', 'Speech'), ['Русский', 'English', 'Українська', t('Авто', 'Auto')]),
            ('ui', t('Интерфейс', 'Interface'), [t('Как в системе', 'System'), 'Русский', 'English']),
            ('theme', t('Тема', 'Theme'), [t('Тёмная', 'Dark'), t('Светлая', 'Light')]),
            ('insert', t('Вставка в поле', 'Insert into field'), [t('Да', 'Yes'), t('Нет', 'No')])]
        fields = {}
        for i, (key, title, labels) in enumerate(rows):
            menu = Gtk.ComboBoxText()
            for option, name in zip(OPTIONS[key], labels):
                menu.append(option, name)
            menu.set_active_id(self.prefs[key])
            grid.attach(Gtk.Label(label=title, xalign=0), 0, i, 1, 1)
            grid.attach(menu, 1, i, 1, 1)
            fields[key] = menu
        auto = Gtk.CheckButton(label=t('Запускать при входе', 'Start at login'))
        current = entry()
        was_active = self.prefs['autostart'] and current in (LOGIN, LEGACY)
        auto.set_active(was_active)
        auto.set_sensitive(current != 'external')
        if current == 'external':
            auto.set_tooltip_text(t('Автозапуск управляется вне приложения', 'Managed outside Rech'))
        grid.attach(auto, 0, len(rows), 2, 1)
        dialog.show_all()
        self.busy = True
        if dialog.run() == Gtk.ResponseType.OK:
            new = {k: v.get_active_id() for k, v in fields.items()}
            new['autostart'] = auto.get_active() and (not was_active or entry() == current)
            try:
                save(new)
                self.prefs = new
                self.build()
                self.bind()
                self.message('')
            except OSError:
                self.message(t('Не записаны настройки', 'Could not save settings'))
        dialog.destroy()
        self.busy = False
        self.refresh()
        if self.exiting:
            self.quit()

    def refresh(self):
        t = self.tr
        self.settings.set_sensitive(bool(self.store) and not self.busy)
        self.record.set_sensitive(bool(self.store) and (not self.busy or self.take is not None))
        self.record.set_label(t('Стоп', 'Stop') if self.take else t('Запись', 'Record'))
        self.feed.set_sensitive(not self.busy)
        if self.busy or not self.store:
            return
        for item in self.feed.get_children():
            item.destroy()
        try:
            entries = self.store.list()
        except Exception:
            self.message(t('История недоступна', 'Cannot read history'))
            return
        if not entries:
            self.feed.add(Gtk.Label(label=t('Здесь появятся записи и черновики', 'Your recordings and drafts will appear here'), margin=20))
        for entry in entries:
            card = box(True)
            card.set_name('card')
            bar = box()
            date = time.strftime('%d.%m · %H:%M', time.localtime(entry.date))
            if entry.status != 'done':
                date += t(' · Черновик', ' · Draft')
            stamp = Gtk.Label(label=date, xalign=0)
            stamp.set_name('muted')
            bar.pack_start(stamp, True, True, 0)
            if entry.has_audio:
                bar.add(button(t('Повторить', 'Retry'), lambda e=entry: self.retry(e)))
            if entry.text:
                bar.add(button(t('Копия', 'Copy'), lambda e=entry: Gtk.Clipboard.get(Gdk.SELECTION_CLIPBOARD).set_text(e.text, -1)))
            bar.add(button('×', lambda e=entry: self.remove(e)))
            card.add(bar)
            if entry.text:
                title = Gtk.Label(label=entry.text, wrap=True, selectable=True, xalign=0)
                title.set_max_width_chars(54)
                title.set_line_wrap_mode(Pango.WrapMode.WORD_CHAR)
                card.add(title)
            self.feed.add(card)
        self.feed.show_all()

    def remove(self, entry):
        if self.busy:
            return
        t = self.tr
        ask = Gtk.MessageDialog(transient_for=self.window, modal=True, text=t('Удалить текст и звук?', 'Delete text and audio?'))
        ask.add_button(t('Отмена', 'Cancel'), Gtk.ResponseType.CANCEL)
        ask.add_button(t('Удалить', 'Delete'), Gtk.ResponseType.OK)
        self.busy = True
        if ask.run() == Gtk.ResponseType.OK:
            try:
                self.store.delete(entry.id)
            except Exception:
                self.message(t('Не удалось удалить', 'Delete failed'))
        ask.destroy()
        self.busy = False
        self.refresh()

    def retry(self, entry):
        if self.busy:
            return
        def decode():
            text = transcribe(self.store.audio(entry.id), self.prefs['speech'], lambda text: None)
            if text:
                # Preserve a previous transcript if a new language changes it.
                key = self.store.begin() if entry.text and entry.text != text else entry.id
                self.store.save(key, text, 'done')
            return text
        self.busy = True
        self.refresh()
        self.message(self.tr('Расшифровка…', 'Transcribing…'))
        worker(decode, self.retried)

    def retried(self, text):
        self.busy = False
        self.refresh()
        self.message('' if text else self.tr('Нет результата. Оригинал сохранён.', 'No result. Original kept.'))
        if self.exiting:
            self.quit()

    def toggle(self):
        if self.take:
            self.release()
        else:
            self.start(False)

    def start(self, hot):
        if self.busy or not self.store:
            return
        self.busy = True
        self.key_started = hot
        self.target = Target() if hot and self.prefs['insert'] == 'yes' else None
        take = Take(self.store, self.prefs['speech'], lambda s: GLib.idle_add(self.partial, take, s))
        self.hud.take = self.take = take
        self.hud.caption.set_text('')
        self.hud.samples = [0.] * 13
        self.hud.show_all()
        self.message(self.tr('Идёт запись…', 'Recording…'))
        self.refresh()
        GLib.timeout_add(260, self.check, take)
        worker(take.run, self.done)

    def partial(self, take, text):
        if self.take is take:
            self.hud.caption.set_text(' '.join(text.split())[-100:])
            self.message(text[-240:])

    def check(self, take):
        if self.take is not take or not self.target:
            return False
        return self.target.check()

    def hot_release(self):
        if self.key_started:
            self.release()

    def release(self):
        if self.take:
            self.take.stop.set()
            self.message(self.tr('Расшифровка…', 'Transcribing…'))

    def cancel(self):
        if self.take:
            self.take.draft = True
            self.release()

    def key_event(self, _window, event):
        if event.keyval == Gdk.KEY_Escape:
            self.cancel()

    def done(self, take):
        t = self.tr
        self.hud.hide()
        self.hud.caption.set_text('')
        self.hud.take = self.take = None
        self.busy = False
        self.refresh()
        if not take or not take.saved:
            self.exiting = False
            self.message(t('Ошибка сохранения. Скопируйте текст: ', 'Save failed. Copy this text: ') + (take.text if take else ''))
            self.window.present()
        elif take.draft:
            self.message(t('Черновик сохранён', 'Draft saved'))
        elif take.error or not take.final:
            self.message(t('Проверьте микрофон. Доступный звук можно расшифровать снова.',
                           'Check the microphone. You can retry any available audio.'))
            self.window.present()
        elif self.target and not self.target.insert(take.text):
            self.message(t('Поле не подтверждено. Текст в истории.', 'Field not verified. Text is in history.'))
            self.window.present()
        else:
            self.message('')
        self.target = None
        if self.exiting:
            self.quit()

    def maintain(self):
        if self.store and not self.busy:
            self.refresh()  # list() enforces retention
        return True

    def quit_safe(self, *_):
        if self.busy:
            self.exiting = True
            self.cancel()
        else:
            self.quit()
        return True

    def do_shutdown(self):
        if self.keys:
            self.keys.close()
        if self.store:
            self.store.close()
        Gtk.Application.do_shutdown(self)


if __name__ == '__main__':
    os.umask(0o077)
    sys.exit(Desktop().run(sys.argv))
