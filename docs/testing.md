# 2.3.1 · Test results / Что проверено

[EN](../README.md) · [RU](../README.ru.md) · [Workflow](../.github/workflows/desktop.yml) · [Raw Windows data / Замеры](measurements-2.3.txt)

| Release package | Compressed MB | Files MB¹ | Successful job |
| :-- | --: | --: | :-- |
| Windows x64 | 36.81 | 42.79 | [Windows Server 2022](https://github.com/dwbidwbitlurp-wq/rech/actions/runs/52118542897/job/161157788092) |
| Ubuntu x64 | 36.67 | 42.66 | [Ubuntu 22.04](https://github.com/dwbidwbitlurp-wq/rech/actions/runs/52118542897/job/161157788064) |
| Mac · Apple Silicon | 36.91 | 42.98 | [macOS 15 arm64](https://github.com/dwbidwbitlurp-wq/rech/actions/runs/52118542897/job/161157787673) |
| Mac · Intel | 37.05 | 43.28 | [macOS 15 x86_64](https://github.com/dwbidwbitlurp-wq/rech/actions/runs/52118542897/job/161157788082) |

¹ 1 MB = 1,000,000 bytes. Sum of unpacked files including models, before user data, filesystem overhead and system dependencies. Windows ZIP includes Setup. / МБ десятичные, размер файлов с моделями до добавления истории, без служебных расходов диска и системных зависимостей. В ZIP для Windows учтён установщик.

## 2.3.0 Windows · RAM and timing / ОЗУ и время

Three runs, one 11.82 s synthetic Russian clip in real time. Samples combine resident working sets of the UI test process and the short-lived decoder; shared pages may be counted twice. This differs from per-process private memory. Idle installed tray sample: **45.6 MB** working set / **30.5 MB** private bytes, no decoder. No RAM extrapolation to Linux or Mac.

Три повтора на одном ПК, синтетическая русская фраза длиной 11,82 с. Сумма резидентной памяти тестового интерфейса и декодера может дважды учитывать общие страницы. Это не столбец частной памяти одного процесса в диспетчере задач. Отдельный замер установленного приложения в трее: **45,6 МБ** резидентной и **30,5 МБ** выделенной частной памяти; процесс распознавания завершён. На Mac и Linux ОЗУ не замеряли.

| Metric / Показатель | 1 | 2 | 3 |
| :-- | --: | --: | --: |
| Dictation median / Медиана при диктовке, MB | 110.0 | 110.6 | 110.3 |
| Peak during dictation / Пик при диктовке, MB | 124.8 | 124.6 | 124.3 |
| History median / История, MB | 45.6 | 45.8 | 45.7 |
| Retry peak / Пик повторной расшифровки, MB | 127.2 | 126.2 | 129.3 |
| First caption / Первый текст, ms | 953 | 957 | 960 |
| Finish after last block / Завершение, ms | 75 | 76 | 75 |
| Retry / Повтор целиком, ms | 1222 | 448 | 451 |
| Off-screen redraws/s / Перерисовок в секунду вне экрана | 64.1 | 64.2 | 64.4 |

Windows uses DWM, GTK uses the frame clock, Mac uses Core Animation. Off-screen redraws are not a measurement of presented FPS, game performance or a 60 FPS guarantee. Long recordings may require more RAM. / Перерисовка вне экрана не равна видимому FPS. Частота зависит от дисплея и нагрузки, 60 FPS на каждом компьютере не гарантированы. Длинные записи могут потребовать больше памяти.

## Coverage / Границы проверки

- **Windows.** Installer tamper checks, five shortcuts, dark/light rendering, localization, native caret insertion and refusal for secure/read-only fields. Local `verify.cmd` additionally exercised interrupted audio, retries, 27 journal edge cases and synthetic Russian dictation. / Проверены откат установки, настройки, вставка в тестовое поле, отказ для пароля и поля только для чтения, восстановление после остановки и русская речь.
- **Linux.** 21 tests plus installed package smoke checks: encrypted history with test keys, press/hold including both initial Caps Lock states on Xvfb, GTK UI, virtual PulseAudio microphone, Unicode insertion into another GTK process and refusal on focus change or password. English synthetic audio produced words but some were incorrect. / Это не тест физической клавиатуры, микрофона или произвольного редактора. На Wayland автоматической вставки нет.
- **macOS.** Both native packages unpacked and verified on macOS 15. English `say` fixture recognized; temporary encrypted journal, 51 → 50 retention after reopening, settings and simulated key transitions passed. Physical Caps Lock, live microphone, login item, Keychain prompts, accessibility insertion and visible FPS have **not** been tested on a real user desktop. / Для обеих архитектур проверены готовые приложения, распознавание английского, лимит 50, настройки и моделирование клавиш. Реальные разрешения, физическая клавиша, микрофон, запуск при входе и вставка в чужое поле на Mac не подтверждены.

### 2.3.1 · Start at login / Запуск при входе

[Four platform jobs / Четыре сборки](https://github.com/dwbidwbitlurp-wq/rech/actions/runs/52118542897) · source `8b53941`. All four packages include the same three model files, verified by SHA-256. RAM figures and the additional language samples on this page are from 2.3.0, not new measurements.

- **Windows:** existing task on/off with a simulated task object, real `.lnk` round trip in a temporary folder, unrelated target left untouched, UI states including access denied. The local installation also started through its existing scheduled task. / Проверены переключение на тестовом объекте, ярлык во временной папке, отказ в доступе и запуск установленной версии через её задание.
- **Linux:** temporary XDG profile, initial default, opt-out across relaunches, re-enable, deleted/disabled and third-party entries, storage write failure. Installed GTK package on Xvfb: `--login` stays hidden without recording; manual activation opens the window in both Caps Lock and manual modes. / Проверены настройки XDG, отключение и повторное включение, запуск без показа истории и её открытие вручную. Это не тест реального сеанса Wayland.
- **Mac:** self-tests cover the initial registration decision and no repeat when already handled, disabled or awaiting approval. They do not modify real login items. / Проверена логика регистрации без изменения системных настроек на тестовых машинах.

No full reboot or interactive sign-in test was performed. / Полная перезагрузка и интерактивный вход в учётную запись не проверялись.

## 2.3.0 · Language samples / Примеры распознавания

Additional smoke check: the **packaged Linux decoder** from the `.deb` ran in WSL with synthetic 16 kHz mono PCM in both fixed and Auto modes. No microphone recordings or personal history were used.

| Voice / Голос | Fixed language / Язык задан явно | Auto / Авто |
| :-- | :-- | :-- |
| Microsoft Irina · RU | «Привет, мир! Это проверка локальной диктовки…» | «Привіт, Мір. Это проверка локальной диктовки…» |
| Microsoft Zira · EN | “Hello there. This is a test of offline speech recognition.” | Same opening / Такое же начало |
| eSpeak NG `uk+m2` · UK | Partial, words missed / Распознан фрагмент с пропусками | Same incomplete result / Тот же неполный результат |

Several other robotic eSpeak samples produced no text, including the default Russian, Ukrainian and English voices at 142 words/minute in this test. These samples establish neither accuracy nor performance on human voices. When speaking one language, set it explicitly, particularly for short Russian or Ukrainian phrases.

Несколько других синтетических фраз eSpeak, включая стандартные голоса всех трёх языков на скорости 142 слова в минуту, не дали текста. Это не оценка точности на живых голосах. Если говорите на одном языке, укажите его явно: автоопределение может перепутать короткие русские и украинские фразы.
