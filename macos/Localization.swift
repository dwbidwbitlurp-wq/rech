// SPDX-License-Identifier: GPL-3.0-or-later
import Foundation

// Independent of the decoder's "language" preference. Read through UserDefaults
// so background errors and newly opened menus also reflect live changes.
enum InterfaceLanguage: String, CaseIterable {
    case system, ru, en

    private static let key = "uiLanguage"
    static var selection: InterfaceLanguage {
        get { InterfaceLanguage(rawValue: UserDefaults.standard.string(forKey: key) ?? "") ?? .system }
        set { UserDefaults.standard.set(newValue.rawValue, forKey: key) }
    }

    static var current: InterfaceLanguage { selection.resolved }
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

    static var appName: String { text("Речь", "Rech") }
    static var system: String { text("Системный", "System") }
    static var settings: String { text("Настройки", "Settings") }
    static var hotkey: String { text("Клавиша диктовки", "Dictation Key") }
    static var capsOrF8: String { text("Caps Lock или F8", "Caps Lock or F8") }
    static var onlyF8: String { text("Только F8", "F8 Only") }
    static var theme: String { text("Тема", "Theme") }
    static var dark: String { text("Тёмная", "Dark") }
    static var light: String { text("Светлая", "Light") }
    static var interfaceLanguage: String { text("Язык интерфейса", "Interface Language") }
    static var restart: String { text("Перезапустите «Речь», чтобы изменить язык интерфейса.",
                              "Restart Rech to change the interface language.") }
    static var unchanged: String { text("Язык распознавания не изменится.", "The dictation language will stay the same.") }
    static var ok: String { text("ОК", "OK") }
    static var dictationLanguage: String { text("Язык диктовки", "Dictation Language") }
    static var russian: String { text("Русский", "Russian") }
    static var english: String { text("Английский", "English") }
    static var ukrainian: String { text("Украинский", "Ukrainian") }
    static var automatic: String { text("Автоматически", "Automatic") }
    static var start: String { text("Начать диктовку", "Start Dictation") }
    static var stop: String { text("Остановить диктовку", "Stop Dictation") }
    static var history: String { text("История…", "History…") }
    static var pause: String { text("Пауза", "Pause") }
    static var permissions: String { text("Разрешения клавиатуры и вставки…", "Keyboard and Text Insertion Permissions…") }
    static var approval: String { text("Автозапуск · нужно одобрение", "Open at Login · Approval Required") }
    static var login: String { text("Запускать при входе", "Open at Login") }
    static var loginFailed: String { text("Не удалось изменить автозапуск", "Couldn’t change the login setting") }
    static var quit: String { text("Выйти из «Речь»", "Quit Rech") }
    static var hotkeys: String { text("Удерживать F8 (или Fn+F8) · Esc — отмена · ⇧F8 — история",
                              "Hold F8 (or Fn+F8) · Esc to cancel · ⇧F8 for history") }
    static var off: String { text("выкл.", "off") }

    static var opening: String { text("Открываю историю…", "Opening history…") }
    static var unavailable: String { text("История недоступна · проверьте Связку ключей", "History unavailable · Check Keychain") }
    static var ready: String { text("Готово", "Ready") }
    static var dictating: String { text("Диктовка", "Dictating") }
    static var finishing: String { text("Завершение…", "Finishing…") }
    static var recognitionFailed: String { text("Сбой распознавания", "Speech recognition failed") }
    static var saveFailed: String { text("Ошибка сохранения", "Couldn’t save recording") }
    static var draftSaved: String { text("Черновик в истории", "Draft saved to history") }
    static var noResult: String { text("Нет результата · повторите в истории", "No result · Try again from history") }
    static var inserted: String { text("Вставлено", "Text inserted") }
    static var textSaved: String { text("Текст в истории", "Text saved to history") }

    static var historyTitle: String { text("Речь · История", "Rech · History") }
    static var copy: String { text("Копировать", "Copy") }
    static var retry: String { text("Распознать снова", "Transcribe Again") }
    static var delete: String { text("Удалить", "Delete") }
    static var cancel: String { text("Отмена", "Cancel") }
    static var confirmDelete: String { text("Удалить текст и звук?", "Delete the text and audio?") }
    static var draft: String { text("Черновик", "Draft") }
    static var recording: String { text("Запись", "Recording") }
    static var failed: String { text("Сбой", "Failed") }
    static var processing: String { text("Обработка…", "Processing…") }
    static var emptyHistory: String { text("История пуста", "History is empty") }
    static func entryCount(_ count: Int) -> String { text("Записей: \(count)", "Recordings: \(count)") }
    static var copied: String { text("Скопировано", "Copied") }
    static var copyFailed: String { text("Ошибка копирования", "Couldn’t copy text") }
    static var processingFailed: String { text("Не удалось обработать запись", "Couldn’t process recording") }

    static var missingUsage: String { text("В приложении нет NSMicrophoneUsageDescription", "The app is missing NSMicrophoneUsageDescription") }
    static var micDenied: String { text("Нет доступа к микрофону", "Microphone access denied") }
    static var micPermission: String { text("Разрешите доступ к микрофону в настройках конфиденциальности macOS",
                                    "Allow microphone access in macOS Privacy & Security settings") }
    static var micMissing: String { text("Микрофон не найден", "No microphone found") }
    static var micFormat: String { text("Недоступен формат микрофона", "Microphone format unavailable") }
    static var deviceChanged: String { text("Изменилось аудиоустройство, запись прервана", "Audio device changed, recording stopped") }
    static var micStartFailed: String { text("Не удалось запустить микрофон", "Couldn’t start the microphone") }
    static var streamLost: String { text("Пропал поток данных микрофона", "Microphone stopped sending audio") }
    static var queueFull: String { text("Переполнение очереди микрофона", "Microphone queue overflow") }
    static var invalidBuffer: String { text("Некорректный буфер микрофона", "Invalid microphone buffer") }
    static var interrupted: String { text("Обрыв записи микрофона", "Microphone recording interrupted") }
    static var formatChanged: String { text("Изменился формат аудио", "Audio format changed") }
    static var conversionFailed: String { text("Ошибка преобразования аудио", "Audio conversion failed") }
}
