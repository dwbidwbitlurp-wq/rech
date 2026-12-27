# Сборка и проверки

Целевая среда — Windows x64, Windows PowerShell 5.1, .NET Framework 4.8+ с `csc.exe`, Rust stable MSVC с поддержкой edition 2024, Visual Studio Build Tools с C++ x64 и Windows SDK. Для обычного использования эти средства разработки не нужны. Проверьте политику локальных сценариев PowerShell: если запуск запрещён, не отключайте защиту компьютера ради сборки.

В новом локальном каталоге после получения исходников и установки инструментов (команды для cmd.exe):

```bat
git clone --branch v2.3.1 --depth 1 https://github.com/dwbidwbitlurp-wq/rech.git
cd rech
build.cmd
```

Сборка использует локальную зависимость TinyASR и `cargo build --locked --offline --release`. Веса уже в `weights/`, без Git LFS. Перед упаковкой `package.ps1` сверяет SHA-256 сжатых и распакованных моделей, собирает установщик и проверяет копирование, отказ при существующем профиле и отклонение повреждённой модели. Архив и SHA-256 появятся в `dist/`. Повторная сборка не перезаписывает готовый архив — перенесите его или возьмите новую рабочую копию. Распакованная сборка — `dist/build-…/`; из корня без `models/` программу запускать не надо.

```bat
verify.cmd
bench.cmd
```

Для тестов голоса нужен системный голос **Microsoft Irina Desktop**. Сценарий синтезирует русскую фразу в `src/test/sample.pcm` локально, без записи с микрофона. `verify.cmd` запускает проверки архива, трёх обычных полей ввода и восстановления после аварии. При принудительном завершении тестового процесса ожидаемо сообщение `UnexpectedEof`; смотрите результат проверок и код выхода. Для одних только тестов хранилища: `src\test\compile.cmd Edge`. После `verify.cmd` можно запускать `bench.cmd`: три прогона с той же синтетической записью. [Методика](testing.md).

В тестах используются временные каталоги и собственные Windows-поля. Это не интерактивное тестирование всех редакторов, языков и игр. Код установки автозапуска не меняет настройки машины при тестировании файлов. Дата, компилятор и окружение могут влиять на двоичные файлы и ZIP: побитовая воспроизводимость не заявлена.

## Updating Windows

**EN.** The installer deliberately refuses to overwrite an existing profile. Exit Rech from the tray, make a private local backup of the app directory, and verify and extract the new ZIP. Keep `vault/`, settings and login configuration. When upgrading **2.2.0 or 2.3.0 to 2.3.1**, copy `Rech.exe`, `rech-asr.exe`, the two `.ico` files, both help files and the bundled licenses into the existing folder. Model hashes are unchanged. Do not run `Setup.exe` over the existing profile or copy history into another Windows account. Start `Rech.exe` again.

**RU.** Установщик намеренно не заменяет существующий профиль. Закройте «Речь» через трей. Сделайте локальную резервную копию каталога в личной папке. Сверьте SHA-256 и распакуйте ZIP. При переходе **с 2.2.0 или 2.3.0 на 2.3.1** замените в папке программы `Rech.exe`, `rech-asr.exe`, обе иконки `.ico`, обе инструкции и лицензии. Модели не менялись. Сохраните `vault/`, настройки и текущий автозапуск. Не переносите историю под другую учётную запись. Запустите `Rech.exe`.

## Build from source · Сборка

Use a clean checkout of `v2.3.1`. Windows x64 needs .NET Framework 4.8, PowerShell 5.1, the MSVC C++ tools, Windows SDK and Rust stable with edition 2024. Run `build.cmd`; `verify.cmd` also requires Microsoft Irina Desktop for the synthetic Russian fixture. `bench.cmd` repeats the local benchmark. `src\test\compile.cmd Looks` renders the Windows screenshots without the user's history.

On Ubuntu x64 use Rust stable, GCC, `gzip`, `dpkg-deb`, `shasum` and Bash. On a Mac use Rust stable, Xcode command-line tools and Bash. Native builds only. / Для Linux и Mac собирайте в родной системе с установленным Rust и инструментами сборки. Команда ниже создаёт `.deb` или ZIP с `.app` в `dist/`.

```sh
git clone --branch v2.3.1 --depth 1 https://github.com/dwbidwbitlurp-wq/rech.git
cd rech
bash build-unix.sh
```

No model download is required. `weights.sha256` verifies compressed inputs; `models.sha256` verifies expanded resources. See [CI](../.github/workflows/desktop.yml) for the exact runner images, dependencies and tests. Timestamps, compiler versions and signing can affect binary hashes.
