# Rech — уведомления о сторонних компонентах

Область документа: нативная библиотека TinyASR и три модели из публичного проекта TinyASR. Ссылки ниже служат для проверки происхождения и лицензий, а не для загрузки установщиком.

## TinyASR — GNU GPL версии 3 или более поздней

- [Исходный код](https://github.com/dkaraush/tinyasr/tree/bd8e59900de75a18ce1dc0041d6afb703a53c117), ревизия `bd8e59900de75a18ce1dc0041d6afb703a53c117`.
- [Манифест Rust](https://github.com/dkaraush/tinyasr/blob/bd8e59900de75a18ce1dc0041d6afb703a53c117/Cargo.toml#L1-L16): `GPL-3.0-or-later`. [Условия проекта](https://github.com/dkaraush/tinyasr/blob/bd8e59900de75a18ce1dc0041d6afb703a53c117/README.md#L89-L93) прямо распространяются и на файлы в `models/`.
- [Полный текст GNU GPL v3](https://github.com/dkaraush/tinyasr/blob/bd8e59900de75a18ce1dc0041d6afb703a53c117/LICENSE) прилагается к поставке как `LICENSE`. Программа распространяется без гарантий в пределах, допускаемых законом (разделы 15–16).

Rech в сборке, объединённой с TinyASR, распространяется по GNU GPL версии 3 или, по выбору получателя, любой более поздней версии. Условия сторонних компонентов и их исходные уведомления сохраняются.

## Модели в комплекте

Модели взяты из публичного репозитория TinyASR по той же ревизии, что и исходники. В исходном дереве Rech они находятся в `weights/` в исходных архивах `.gz`, в готовом приложении — в `models/` в распакованном виде. Веса не изменялись. Файлы установленных приложений, чаты и записи пользователей не являются источниками моделей и не входят в пакет. Сборка не требует Telegram. Проверка: `weights.sha256` и `models.sha256`.

| Локальное имя | Назначение | Публичный ориентир и условия |
|---|---|---|
| `en-ru-uk.tzf` | Распознавание английской, русской и украинской речи | [en-ru-uk.tzf.gz](https://github.com/dkaraush/tinyasr/blob/bd8e59900de75a18ce1dc0041d6afb703a53c117/models/en-ru-uk.tzf.gz) — GPL-3.0-or-later |
| `tinypar.tpar` | Разбиение текста на абзацы | [tinypar.tpar.gz](https://github.com/dkaraush/tinyasr/blob/bd8e59900de75a18ce1dc0041d6afb703a53c117/models/tinypar.tpar.gz) — GPL-3.0-or-later |
| `silero_vad.onnx` | Обнаружение речи | [silero_vad.onnx.gz](https://github.com/dkaraush/tinyasr/blob/bd8e59900de75a18ce1dc0041d6afb703a53c117/models/silero_vad.onnx.gz) — Silero VAD — MIT; см. оговорку ниже |

[README TinyASR](https://github.com/dkaraush/tinyasr/blob/bd8e59900de75a18ce1dc0041d6afb703a53c117/README.md#L89-L93) указывает два обстоятельства: общее заявление GPL для `models/` и отдельное указание MIT для [Silero VAD](https://github.com/snakers4/silero-vad). MIT относится к исходному компоненту Silero; это не подтверждает, что любая копия или модификация ONNX распространяется исключительно под MIT. [Реализация VAD в TinyASR](https://github.com/dkaraush/tinyasr/blob/bd8e59900de75a18ce1dc0041d6afb703a53c117/src/vad.rs#L1-L8) относится к коду TinyASR.

Для сведения: [описание обучения](https://github.com/dkaraush/tinyasr/blob/bd8e59900de75a18ce1dc0041d6afb703a53c117/README.md#L93) называет основным набором данных YODAS v3 (ESPnet, CC BY 3.0). Лицензия набора данных не указана как лицензия весов. Набор данных не поставляется.

## Silero VAD — оригинал уведомления MIT

[Источник уведомления](https://github.com/snakers4/silero-vad/blob/master/LICENSE). Текст сохранён без перевода.

```text
MIT License

Copyright (c) 2020-present Silero Team

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```


## Исходный код версии 2.2.0

[Все исходники, сценарии сборки и модели](https://github.com/dwbidwbitlurp-wq/rech/tree/v2.2.0) · [скачать исходники ZIP](https://github.com/dwbidwbitlurp-wq/rech/archive/refs/tags/v2.2.0.zip). Этот независимый проект не аффилирован с Telegram. Код ОС и .NET Framework не включены в поставку.
