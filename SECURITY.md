# Приватность и границы защиты

## Как движутся данные

1. Глобальный обработчик Windows получает события клавиатуры для выбранной клавиши, сочетаний и отмены. Программа не составляет журнал обычного набора. Регистрация обработчика не включает микрофон.
2. При удержании выбранной клавиши используется стандартный микрофон Windows: моно PCM, 16 кГц, 16 бит. Звук идёт в локальный процесс `rech-asr.exe` через анонимный канал и в зашифрованный журнал. Ответ возвращается через локальный канал. Текст и аудио не передаются в аргументах запуска. Набор моделей читается с локального диска. Движок завершается после обработки.
3. Промежуточный текст выводится на панели, если показ включён. Для Chromium запрашиваются тип поля, служебный идентификатор и свойства защиты через Windows UI Automation, не текст, имя, адрес страницы или дерево чатов. Для обычных полей проверяются окно и фокус. Проверка не способна различить все вкладки, чаты и поля во всех приложениях. Не диктуйте пароли. Отключите автовставку там, где ошибка адресата критична.
4. Автовставка использует Windows `EM_REPLACESEL` или `SendInput`, не буфер обмена. При ручном копировании текст становится доступен другим программам. **После вставки** его может получить сервис, сайт, расширение или программа, куда вы диктуете. Это уже не контролируется «Речью».

В приложении нет службы телеметрии, серверной расшифровки, загрузчика моделей или автообновления. Установщик работает с локальными файлами. Это не гарантия отсутствия сетевой активности самой Windows, программ защиты, облачной синхронизации, сторонних приложений или ОС при сбое. Исходники открыты; независимого аудита нет.

## Хранилище

`vault` расположен рядом с `Rech.exe`. Текстовые снимки, предыдущие версии и блоки звука шифруются Windows DPAPI с областью CurrentUser. Имена файлов, размеры, время изменения, настройки языка и факт использования не скрыты. Расшифрованные данные бывают в памяти. Программы, работающие с вашими правами, могут получить к ним доступ. Защита не рассчитана на компрометацию профиля или администратора. При потере профиля Windows старые данные могут не открыться.

Успешные и отменённые диктовки сохраняются. Действуют одновременно лимит количества, возраста и размер звукового архива. Лимит 268,4 МБ касается звука, не всей папки. Нехватка места, блокировка файлов и аварийное выключение могут помешать записи или удалению. Удаление не гарантирует физического стирания данных на диске или в резервных копиях. Не используйте синхронизируемую или общедоступную папку. Сообщение об ошибке программы может содержать локальный стек вызовов в `last-error.txt`.

## Проверка архива

Скачайте архив и `SHA256SUMS.txt` из [релиза](https://github.com/dwbidwbitlurp-wq/rech/releases/tag/v2.3.1). Для проверки в PowerShell из папки загрузки:

```powershell
(Get-FileHash .\Rech-2.3.1-win-x64.zip -Algorithm SHA256).Hash
Get-Content .\SHA256SUMS.txt
```

Сравните первые 64 шестнадцатеричные цифры без учёта регистра. При несовпадении не запускайте файлы. Установщик сверяет SHA-256 копируемых компонентов. Сумма из того же источника помогает заметить повреждение или подмену одного файла, но не заменяет цифровую подпись и не защищает при взломе аккаунта издателя. В Windows нет подписи издателя. Не отключайте SmartScreen или антивирус.

При сообщении о проблемах не прикладывайте `vault`, содержимое буфера обмена, имя пользователя, запись голоса или скриншоты личной переписки. Подойдёт нейтральная тестовая фраза.

## Linux и macOS

Linux: `~/.local/share/rech` (или `$XDG_DATA_HOME/rech`), SQLite, шифрование текста и аудио AES-GCM, ключ в Secret Service. Без связки ключей резервный режим только по явному выбору: три записи в памяти, без восстановления после выхода. В X11 используются захваты выбранных сочетаний и AT-SPI для вставки. В Wayland — запись кнопкой и ручное копирование. Не выдавайте программе права root и доступ к `/dev/input`.

macOS: `~/Library/Application Support/org.rechdictation.desktop/Journal`, шифрование AES-GCM, ключ в Keychain. Приложение использует микрофон, для глобальных клавиш и вставки нужны соответствующие разрешения системы. Доступ к вводу — чувствительное разрешение, оно не требуется для записи через меню. Подпись ad-hoc не удостоверяет издателя; нотариальной проверки Apple нет.

## Privacy and verification (EN)

The app runs local inference. Its speech pipeline does not upload recordings or transcripts, contact Telegram, collect analytics, fetch models or check for updates. The OS, package manager, clipboard manager, backup service, or app receiving your text may handle it separately. Manual copying exposes text to the clipboard. Automatic insertion does not send messages; app focus checks cannot guarantee that two conversations inside one editor are distinguishable. Never dictate passwords. Deny optional permissions if you do not need shortcuts or insertion.

Windows stores encrypted text and audio using current-user DPAPI under `vault/` next to `Rech.exe`. Linux uses AES-GCM and Secret Service in `$XDG_DATA_HOME/rech` (default `~/.local/share/rech`). macOS uses AES-GCM and Keychain in `~/Library/Application Support/org.rechdictation.desktop/Journal`. Memory-only Linux mode is explicit and temporary. File sizes, timestamps, settings and some metadata are visible. A process running as you can potentially access decrypted data. Keep these directories off shared or synchronized storage. Lost keys, a full disk, locked files or sudden power loss can prevent recovery or timely cleanup. Deletion is not secure erasure. There has been no independent security audit.

Compare SHA-256 against [the release](https://github.com/dwbidwbitlurp-wq/rech/releases/tag/v2.3.1): `sha256sum Rech-*.deb` on Linux, `shasum -a 256 Rech-*.zip` on macOS or `Get-FileHash` in PowerShell. These hashes do not replace a trusted publisher signature. Windows builds are unsigned; Mac builds are ad-hoc signed and not notarized. Never disable system protections. Do not include private recordings, history, keys or screenshots of personal messages in reports.

## Start at login / Запуск при входе

On new installations, Rech uses a per-user task or Startup shortcut (Windows Setup), `SMAppService.mainApp` from Applications (macOS), or `$XDG_CONFIG_HOME/autostart/rech.desktop` (default `~/.config/autostart/rech.desktop`, Linux). No system service or background recording. Turn it off in History → Settings before removing or moving the app. System policy or a locked keyring can prevent startup.

При новой установке используются задание или ярлык текущего пользователя в Windows, штатные объекты входа macOS или файл XDG в Linux. Системная служба не устанавливается, фоновая запись не начинается. Перед удалением или переносом отключите «Запускать при входе» в настройках. Системные ограничения и заблокированная связка ключей могут помешать запуску.
