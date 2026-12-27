// SPDX-License-Identifier: GPL-3.0-or-later
import Foundation
import ServiceManagement

// The login item lives in System Settings. Remember only that the initial
// default was considered, not a stale copy of the OS permission.
enum Login {
    private static let key = "loginDefaultHandled"
    static func firstLaunch(handled: Bool, status: SMAppService.Status) -> Bool {
        !handled && status == .notRegistered
    }

    static func initialize() throws {
        let defaults = UserDefaults.standard
        guard !defaults.bool(forKey: key) else { return }
        // Do not register a temporary path (e.g. Gatekeeper translocation).
        let path = Bundle.main.bundleURL.resolvingSymlinksInPath().path
        guard path.hasPrefix("/Applications/") || path.hasPrefix(NSHomeDirectory() + "/Applications/") else { return }
        // Do not reinterpret an earlier installation's absent login item as
        // consent. This runs before Store opens or creates the journal.
        let oldPreferences = ["language", "theme", "uiLanguage", "capsLockEnabled"]
            .contains { defaults.object(forKey: $0) != nil }
        let journal = try Store.journalDirectory(create: false)
        let existing = oldPreferences || FileManager.default.fileExists(atPath: journal.path)
        let service = SMAppService.mainApp
        defaults.set(true, forKey: key)
        if firstLaunch(handled: existing, status: service.status) { try service.register() }
    }

    static func toggle() throws {
        let service = SMAppService.mainApp
        UserDefaults.standard.set(true, forKey: key)
        switch service.status {
        case .enabled: try service.unregister()
        case .requiresApproval: SMAppService.openSystemSettingsLoginItems()
        default: try service.register()
        }
    }

    static func selfTest() {
        precondition(firstLaunch(handled: false, status: .notRegistered))
        for state: SMAppService.Status in [.notRegistered, .enabled, .requiresApproval, .notFound] {
            precondition(!firstLaunch(handled: true, status: state))
            if state != .notRegistered { precondition(!firstLaunch(handled: false, status: state)) }
        }
        print("PASS login policy: initial default, no repeat after opt-out or pending approval")
    }
}
