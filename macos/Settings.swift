// SPDX-License-Identifier: GPL-3.0-or-later
import AppKit

enum Settings {
    enum Theme: String {
        case dark, light

        init(saved: String?) { self = Theme(rawValue: saved ?? "") ?? .dark }

        @MainActor func apply() {
            NSApp.appearance = NSAppearance(named: self == .dark ? .darkAqua : .aqua)
        }
    }

    enum Dictation: String, CaseIterable {
        case ru, en, uk, auto

        init(saved: String?) { self = Dictation(rawValue: saved ?? "") ?? .ru }

        var title: String {
            switch self {
            case .ru: return L10n.russian
            case .en: return L10n.english
            case .uk: return L10n.ukrainian
            case .auto: return L10n.automatic
            }
        }
    }

    enum Choice: Equatable {
        case capsLock(Bool), interface(InterfaceLanguage), dictation(Dictation), theme(Theme)
    }

    static var language: Dictation {
        get { Dictation(saved: UserDefaults.standard.string(forKey: "language")) }
        set { UserDefaults.standard.set(newValue.rawValue, forKey: "language") }
    }

    static var capsLockEnabled: Bool {
        get { UserDefaults.standard.object(forKey: "capsLockEnabled") as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: "capsLockEnabled") }
    }

    static var theme: Theme {
        get { Theme(saved: UserDefaults.standard.string(forKey: "theme")) }
        set { UserDefaults.standard.set(newValue.rawValue, forKey: "theme") }
    }

    // Check stored codes without opening preferences or creating AppKit objects.
    static func selfTest() {
        precondition(Theme(saved: nil) == .dark && Theme(saved: "unknown") == .dark)
        precondition(Theme(saved: "light") == .light)
        precondition(Dictation(saved: nil) == .ru && Dictation(saved: "unknown") == .ru)
        for choice in Dictation.allCases {
            precondition(Dictation(saved: choice.rawValue) == choice)
        }
    }

    // A submenu can have only one parent. Build both entry points from the
    // current selections and translations, not a cached set of menu items.
    @MainActor static func menu(target: AnyObject, action: Selector) -> NSMenu {
        let menu = NSMenu(title: L10n.settings)
        menu.autoenablesItems = false
        func group(_ title: String, _ selected: Choice, _ choices: [(String, Choice)]) {
            let parent = menu.addItem(withTitle: title, action: nil, keyEquivalent: "")
            let sub = NSMenu(title: title)
            sub.autoenablesItems = false
            for (name, choice) in choices {
                let item = sub.addItem(withTitle: name, action: action, keyEquivalent: "")
                item.target = target
                item.representedObject = choice
                if choice == selected {
                    item.state = .on
                    parent.title = "\(title) · \(name)"
                }
            }
            parent.submenu = sub
            parent.isEnabled = true
        }
        group(L10n.hotkey, .capsLock(capsLockEnabled),
              [(L10n.capsOrF8, .capsLock(true)), (L10n.onlyF8, .capsLock(false))])
        group(L10n.interfaceLanguage, .interface(InterfaceLanguage.selection),
              InterfaceLanguage.allCases.map { ($0.title, .interface($0)) })
        group(L10n.dictationLanguage, .dictation(language),
              Dictation.allCases.map { ($0.title, .dictation($0)) })
        group(L10n.theme, .theme(theme), [(L10n.dark, .theme(.dark)), (L10n.light, .theme(.light))])
        return menu
    }
}
