// SPDX-License-Identifier: GPL-3.0-or-later
import Foundation

// Independent of the decoder's "language" preference. Freeze the UI language
// for this launch so the menu, existing windows and background errors agree.
enum InterfaceLanguage: String, CaseIterable {
    case system, ru, en

    private static let key = "uiLanguage"
    static var selection: InterfaceLanguage {
        get { InterfaceLanguage(rawValue: UserDefaults.standard.string(forKey: key) ?? "") ?? .system }
        set { UserDefaults.standard.set(newValue.rawValue, forKey: key) }
    }

    static let current = selection.resolved
    var resolved: InterfaceLanguage {
        self == .system ? Self.systemLanguage(Locale.preferredLanguages.first) : self
    }

    static func systemLanguage(_ first: String?) -> InterfaceLanguage {
        let code = (first ?? "").prefix { $0 != "-" && $0 != "_" }.lowercased()
        switch code {
        case "ru", "uk", "be", "kk", "ky", "uz", "hy", "az", "tg", "tk": return .ru
        default: return .en
        }
    }

    var title: String {
        switch self {
        case .system: return L10n.system
        case .ru: return "Русский"
        case .en: return "English"
        }
    }

    // No preferences or application initialization in the CLI self-test.
    static func selfTest() {
        for code in ["ru", "uk", "be", "kk", "ky", "uz", "hy", "az", "tg", "tk"] {
            precondition(systemLanguage(code) == .ru, code)
        }
        for tag in ["ru-RU", "uk-UA", "uz-Latn-UZ", "KK_KZ"] {
            precondition(systemLanguage(tag) == .ru, tag)
        }
        for tag in ["en-RU", "de", "en", "de-RU", "rus", ""] {
            precondition(systemLanguage(tag) == .en, tag)
        }
        precondition(systemLanguage(nil) == .en)
    }
}

enum L10n {
    private static func text(_ ru: String, _ en: String) -> String {
        InterfaceLanguage.current == .ru ? ru : en
    }

    static let appName = text("Речь", "Rech")
    static let system = text("Системный", "System")
    static let interfaceLanguage = text("Язык интерфейса", "Interface Language")
    static let restart = text("Перезапустите «Речь», чтобы изменить язык интерфейса.",
                              "Restart Rech to change the interface language.")
    static let unchanged = text("Язык распознавания не изменится.", "The dictation language will stay the same.")
    static let ok = text("ОК", "OK")
    static let dictationLanguage = text("Язык диктовки", "Dictation Language")
    static let russian = text("Русский", "Russian")
    static let english = text("Английский", "English")
    static let ukrainian = text("Украинский", "Ukrainian")
    static let automatic = text("Автоматически", "Automatic")
    static let start = text("Начать диктовку", "Start Dictation")
    static let stop = text("Остановить диктовку", "Stop Dictation")
    static let history = text("История…", "History…")
    static let pause = text("Пауза", "Pause")
    static let permissions = text("Разрешения клавиатуры и вставки…", "Keyboard and Text Insertion Permissions…")
    static let approval = text("Автозапуск · нужно одобрение", "Open at Login · Approval Required")
    static let login = text("Запускать при входе", "Open at Login")
    static let loginFailed = text("Не удалось изменить автозапуск", "Couldn’t change the login setting")
    static let quit = text("Выйти из «Речь»", "Quit Rech")
    static let hotkeys = text("Удерживать F8 (или Fn+F8) · Esc — отмена · ⇧F8 — история",
                              "Hold F8 (or Fn+F8) · Esc to cancel · ⇧F8 for history")
    static let off = text("выкл.", "off")

    static let opening = text("Открываю историю…", "Opening history…")
    static let unavailable = text("История недоступна · проверьте Связку ключей", "History unavailable · Check Keychain")
    static let ready = text("Готово", "Ready")
    static let dictating = text("Диктовка", "Dictating")
    static let finishing = text("Завершение…", "Finishing…")
    static let recognitionFailed = text("Сбой распознавания", "Speech recognition failed")
    static let saveFailed = text("Ошибка сохранения", "Couldn’t save recording")
    static let draftSaved = text("Черновик в истории", "Draft saved to history")
    static let noResult = text("Нет результата · повторите в истории", "No result · Try again from history")
    static let inserted = text("Вставлено", "Text inserted")
    static let textSaved = text("Текст в истории", "Text saved to history")

    static let historyTitle = text("Речь · История", "Rech · History")
    static let copy = text("Копировать", "Copy")
    static let retry = text("Распознать снова", "Transcribe Again")
    static let delete = text("Удалить", "Delete")
    static let cancel = text("Отмена", "Cancel")
    static let confirmDelete = text("Удалить текст и звук?", "Delete the text and audio?")
    static let draft = text("Черновик", "Draft")
    static let recording = text("Запись", "Recording")
    static let failed = text("Сбой", "Failed")
    static let processing = text("Обработка…", "Processing…")
    static let emptyHistory = text("История пуста", "History is empty")
    static func entryCount(_ count: Int) -> String { text("Записей: \(count)", "Recordings: \(count)") }
    static let copied = text("Скопировано", "Copied")
    static let copyFailed = text("Ошибка копирования", "Couldn’t copy text")
    static let processingFailed = text("Не удалось обработать запись", "Couldn’t process recording")

    static let missingUsage = text("В приложении нет NSMicrophoneUsageDescription", "The app is missing NSMicrophoneUsageDescription")
    static let micDenied = text("Нет доступа к микрофону", "Microphone access denied")
    static let micPermission = text("Разрешите доступ к микрофону в настройках конфиденциальности macOS",
                                    "Allow microphone access in macOS Privacy & Security settings")
    static let micMissing = text("Микрофон не найден", "No microphone found")
    static let micFormat = text("Недоступен формат микрофона", "Microphone format unavailable")
    static let deviceChanged = text("Изменилось аудиоустройство, запись прервана", "Audio device changed, recording stopped")
    static let micStartFailed = text("Не удалось запустить микрофон", "Couldn’t start the microphone")
    static let streamLost = text("Пропал поток данных микрофона", "Microphone stopped sending audio")
    static let queueFull = text("Переполнение очереди микрофона", "Microphone queue overflow")
    static let invalidBuffer = text("Некорректный буфер микрофона", "Invalid microphone buffer")
    static let interrupted = text("Обрыв записи микрофона", "Microphone recording interrupted")
    static let formatChanged = text("Изменился формат аудио", "Audio format changed")
    static let conversionFailed = text("Ошибка преобразования аудио", "Audio conversion failed")
}
