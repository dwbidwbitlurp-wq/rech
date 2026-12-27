// SPDX-License-Identifier: GPL-3.0-or-later
import Foundation
import AppKit
import Darwin
import ServiceManagement

private enum Failure: Error { case protocolError, invalidSample, noSpeech }

// One client per take, confined to the decoder queue. One reply per frame,
// including unchanged captions (-1) and the final zero-length request.
private final class Decoder {
    private let child = Process()
    private let retry: Bool
    private let input = Pipe(), output = Pipe()

    init(_ language: String, retry: Bool = false) throws {
        self.retry = retry
        let bundle = Bundle.main
        child.executableURL = bundle.url(forAuxiliaryExecutable: "rech-asr")
            ?? bundle.executableURL?.deletingLastPathComponent().appendingPathComponent("rech-asr")
        guard child.executableURL != nil else { throw Failure.protocolError }
        child.arguments = [retry ? "retry" : "live", language]
        child.standardInput = input
        child.standardOutput = output
        try child.run()
    }

    deinit {
        try? input.fileHandleForWriting.close()
        try? output.fileHandleForReading.close()
        if child.isRunning { child.terminate() }
    }

    private func read(_ count: Int) throws -> Data {
        var result = Data()
        while result.count < count {
            guard let part = try output.fileHandleForReading.read(upToCount: count - result.count),
                  !part.isEmpty else { throw Failure.protocolError }
            result.append(part)
        }
        return result
    }

    func send(_ pcm: Data) throws -> String? {
        guard pcm.count <= 128000, pcm.count % 2 == 0 else { throw Failure.protocolError }
        let timeout = DispatchWorkItem { [weak child = self.child] in
            if let p = child, p.isRunning { p.terminate() }
        }
        let seconds = retry && pcm.isEmpty ? 120 : 20
        DispatchQueue.global().asyncAfter(deadline: .now() + .seconds(seconds), execute: timeout)
        defer { timeout.cancel() }
        var size = UInt32(pcm.count).littleEndian
        var packet = withUnsafeBytes(of: &size) { Data($0) }
        packet.append(pcm)
        try input.fileHandleForWriting.write(contentsOf: packet)
        let header = try read(4)
        let n = header.reversed().reduce(0) { ($0 << 8) | Int($1) }
        if n == 0xffff_ffff && !pcm.isEmpty { return nil }
        guard n <= 4 * 1024 * 1024, let text = String(data: try read(n), encoding: .utf8)
        else { throw Failure.protocolError }
        if pcm.isEmpty {
            child.waitUntilExit()
            guard child.terminationStatus == 0 else { throw Failure.protocolError }
        }
        return text.trimmingCharacters(in: .whitespacesAndNewlines)
    }
}

private func recognize(_ pcm: Data, language: String, retry: Bool) throws -> String {
    guard !pcm.isEmpty, pcm.count % 2 == 0 else { throw Failure.invalidSample }
    let decoder = try Decoder(language, retry: retry && pcm.count <= 600 * 32000)
    for i in stride(from: 0, to: pcm.count, by: 10240) {
        _ = try decoder.send(pcm.subdata(in: i..<min(i + 10240, pcm.count)))
    }
    guard let text = try decoder.send(Data()), !text.isEmpty else { throw Failure.noSpeech }
    return text
}

private func selfTest(_ args: [String]) throws {
    guard args.count == 4, ["ru", "en"].contains(args[3]) else { throw Failure.invalidSample }
    let fm = FileManager.default
    let root = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
    try fm.createDirectory(at: root, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
    defer { try? fm.removeItem(at: root) }
    InterfaceLanguage.selfTest()
    Settings.selfTest()
    Login.selfTest()
    Hotkeys.selfTest()
    try Store.selfTest()
    precondition(Wave.level(Data([0, 0])) == 0 && Wave.level(Data([0, 128])) == 1)
    let store = try Store(temporary: root)
    let sample = try Data(contentsOf: URL(fileURLWithPath: args[2]))
    let id = try store.begin()
    for i in stride(from: 0, to: sample.count, by: 16000) {
        try store.append(id, sample.subdata(in: i..<min(sample.count, i + 16000)))
    }
    let pcm = try store.audio(id)
    guard pcm == sample else { throw Failure.invalidSample }
    let text = try recognize(pcm, language: args[3], retry: false)
    guard text.filter({ $0.isLetter }).count >= 3 else { throw Failure.noSpeech }
    try store.save(id, text, "done")
    guard store.list().contains(where: { $0.id == id && $0.text == text && $0.hasAudio })
    else { throw Failure.invalidSample }
    print("PASS \(args[3]): \(text)")
}

// Microphone callbacks enqueue independent work. A slow or broken decoder
// must not delay the audio journal. The gate orders the last buffer and EOF.
private final class Take {
    private let store: Store
    private let gate = NSLock()
    private var closed = false, overloaded = false, queued = 0
    private let journal = DispatchQueue(label: "rech.journal", qos: .utility)
    private var id: String?, pending = Data(), diskError = false
    private let speech = DispatchQueue(label: "rech.live", qos: .userInitiated)
    private var decoder: Decoder?, caption = "", lastSave = Date.distantPast
    private let display: (String) -> Void

    init(_ store: Store, _ language: String, display: @escaping (String) -> Void) {
        self.store = store
        self.display = display
        speech.async { [self] in
            do { decoder = try Decoder(language) } catch { disconnected() }
        }
    }

    private func disconnected() {
        decoder = nil
        DispatchQueue.main.async { [display] in display(L10n.recognitionFailed) }
    }

    private func flush() {
        guard !pending.isEmpty else { return }
        defer { pending.removeAll(keepingCapacity: true) }
        if let id = id, !diskError {
            do { try store.append(id, pending) } catch { diskError = true }
        }
    }

    func feed(_ pcm: Data) {
        gate.lock(); defer { gate.unlock() }
        guard !closed, !pcm.isEmpty else { return }
        journal.async { [self] in
            // No empty entry (or eviction) while waiting for microphone consent.
            if id == nil && !diskError {
                do { id = try store.begin() } catch { diskError = true }
            }
            pending.append(pcm)
            if pending.count >= 16000 { flush() }
        }
        // Bound live lag. Never resume after dropping a frame: a partial
        // transcript cannot be safely inserted. Keep journaling for retry.
        guard !overloaded else { return }
        if queued + pcm.count > 32000 * 10 {
            overloaded = true
            speech.async { [self] in disconnected() }
            return
        }
        queued += pcm.count
        speech.async { [self] in
            defer {
                gate.lock()
                queued -= pcm.count
                gate.unlock()
            }
            guard let decoder = decoder else { return }
            do {
                guard let text = try decoder.send(pcm), !text.isEmpty, text != caption else { return }
                caption = text
                DispatchQueue.main.async { [display] in display(text) }
                if Date().timeIntervalSince(lastSave) >= 1 {
                    lastSave = Date()
                    journal.async { [self] in
                        guard let id = id else { return }
                        try? store.save(id, text, "recording") // retry at final checkpoint
                    }
                }
            } catch { disconnected() }
        }
    }

    func end(draft: Bool, completion: @escaping (String, Bool, Bool) -> Void) {
        gate.lock(); defer { gate.unlock() }
        guard !closed else { return }
        closed = true
        journal.async { [self] in flush() }
        speech.async { [self] in
            let final = (try? decoder?.send(Data())) ?? ""
            decoder = nil
            let text = final.isEmpty ? caption : final
            journal.async { [self] in
                if let id = id {
                    do {
                        let status = draft ? "draft" : (final.isEmpty || diskError ? "failed" : "done")
                        try store.save(id, text, status)
                        try store.prune()
                    } catch { diskError = true }
                }
                DispatchQueue.main.async { [diskError] in completion(text, !final.isEmpty, !diskError) }
            }
        }
    }
}

private final class Strip {
    let wave = Wave(frame: NSRect(x: 12, y: 8, width: 42, height: 24))
    private let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 320, height: 40),
                                styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
    let label = NSTextField(labelWithString: "")

    init() {
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.level = .floating
        panel.hidesOnDeactivate = false
        panel.ignoresMouseEvents = true
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
        let view = panel.contentView!
        view.wantsLayer = true
        view.layer?.cornerRadius = 11
        view.addSubview(wave)
        label.frame = NSRect(x: 62, y: 10, width: 244, height: 20)
        label.font = .systemFont(ofSize: 15, weight: .medium)
        label.textColor = .labelColor
        label.maximumNumberOfLines = 1
        label.lineBreakMode = .byTruncatingHead
        view.addSubview(label)
    }

    func show() {
        // CALayer stores a fixed CGColor. Resolve it again after theme changes.
        panel.effectiveAppearance.performAsCurrentDrawingAppearance {
            self.wave.reset()
            self.panel.contentView?.layer?.backgroundColor = NSColor.windowBackgroundColor.cgColor
        }
        label.stringValue = "…"
        let screen = NSScreen.screens.first { $0.frame.contains(NSEvent.mouseLocation) } ?? NSScreen.main
        if let frame = screen?.visibleFrame {
            panel.setFrameOrigin(NSPoint(x: frame.midX - 160, y: frame.minY + 36))
        }
        panel.orderFrontRegardless()
    }
    func hide() { panel.orderOut(nil); wave.reset(); label.stringValue = "" }
}

private final class History: NSObject, NSTableViewDataSource, NSTableViewDelegate {
    private let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 600, height: 460),
                                  styleMask: [.titled, .closable, .resizable], backing: .buffered, defer: false)
    private let table = NSTableView(), detail = NSTextView()
    private let copyButton = NSButton(), retryButton = NSButton(), deleteButton = NSButton()
    private let note = NSTextField(labelWithString: "")
    private var entries = [Entry]()
    private let store: Store
    private let queue = DispatchQueue(label: "rech.history", qos: .userInitiated)
    private(set) var busy = false
    var recording = false { didSet { update() } }
    let settingsButton = NSButton()
    private var selected: Entry? {
        entries.indices.contains(table.selectedRow) ? entries[table.selectedRow] : nil
    }

    init(_ store: Store) {
        self.store = store
        super.init()
        window.isReleasedWhenClosed = false
        window.contentMinSize = NSSize(width: 520, height: 340)
        window.center()
        let column = NSTableColumn(identifier: NSUserInterfaceItemIdentifier("take"))
        column.resizingMask = .autoresizingMask
        table.addTableColumn(column)
        table.columnAutoresizingStyle = .lastColumnOnlyAutoresizingStyle
        table.headerView = nil
        table.rowHeight = 32
        table.usesAlternatingRowBackgroundColors = true
        table.dataSource = self
        table.delegate = self
        let list = NSScrollView(), preview = NSScrollView()
        list.documentView = table
        table.autoresizingMask = [.width]
        preview.documentView = detail
        detail.isEditable = false
        detail.isRichText = false
        detail.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        detail.isVerticallyResizable = true
        detail.isHorizontallyResizable = false
        detail.autoresizingMask = [.width]
        detail.textContainer?.containerSize = NSSize(width: 0, height: CGFloat.greatestFiniteMagnitude)
        detail.textContainer?.widthTracksTextView = true
        detail.textContainerInset = NSSize(width: 8, height: 8)
        detail.font = .systemFont(ofSize: 15)
        for scroll in [list, preview] {
            scroll.hasVerticalScroller = true
            scroll.borderType = .bezelBorder
        }
        for (button, action) in [(copyButton, #selector(copyText)),
                                 (retryButton, #selector(retry)),
                                 (deleteButton, #selector(deleteEntry))] {
            button.bezelStyle = .rounded
            button.target = self
            button.action = action
        }
        note.textColor = .secondaryLabelColor
        settingsButton.bezelStyle = .rounded
        settingsButton.imagePosition = .imageOnly
        let buttons = NSStackView(views: [copyButton, retryButton, deleteButton, settingsButton])
        buttons.orientation = .horizontal
        let stack = NSStackView(views: [list, preview, note, buttons])
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 10
        stack.translatesAutoresizingMaskIntoConstraints = false
        let view = window.contentView!
        view.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.leadingAnchor.constraint(equalTo: view.leadingAnchor, constant: 16),
            stack.trailingAnchor.constraint(equalTo: view.trailingAnchor, constant: -16),
            stack.topAnchor.constraint(equalTo: view.topAnchor, constant: 16),
            stack.bottomAnchor.constraint(equalTo: view.bottomAnchor, constant: -16),
            list.widthAnchor.constraint(equalTo: stack.widthAnchor),
            preview.widthAnchor.constraint(equalTo: stack.widthAnchor),
            preview.heightAnchor.constraint(equalTo: list.heightAnchor, multiplier: 0.6)
        ])
        refreshLanguage()
    }

    func refreshLanguage() {
        window.title = L10n.historyTitle
        copyButton.title = L10n.copy
        retryButton.title = L10n.retry
        deleteButton.title = L10n.delete
        settingsButton.image = NSImage(systemSymbolName: "gearshape", accessibilityDescription: L10n.settings)
        settingsButton.toolTip = L10n.settings
        table.reloadData(forRowIndexes: IndexSet(integersIn: entries.indices), columnIndexes: IndexSet(integer: 0))
        update()
    }

    var visible: Bool { window.isVisible }
    func show() {
        reload()
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }
    func reload() {
        queue.async { [store = self.store, self] in
            let rows = store.list()
            DispatchQueue.main.async { [self] in
                let id = rows.first?.id == entries.first?.id ? selected?.id : nil
                entries = rows
                table.reloadData()
                if !rows.isEmpty {
                    let index = rows.firstIndex { $0.id == id } ?? 0
                    table.selectRowIndexes(IndexSet(integer: index), byExtendingSelection: false)
                    table.scrollRowToVisible(index)
                }
                update()
            }
        }
    }
    func numberOfRows(in tableView: NSTableView) -> Int { entries.count }
    func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView? {
        let e = entries[row]
        let date = DateFormatter.localizedString(from: e.date, dateStyle: .short, timeStyle: .short)
        let label = NSTextField(labelWithString: "\(date)   \(e.statusTitle)   \(e.text.prefix(120))")
        label.lineBreakMode = .byTruncatingTail
        return label
    }
    func tableViewSelectionDidChange(_ notification: Notification) { update() }
    private func update() {
        detail.string = selected?.text ?? ""
        note.stringValue = busy ? L10n.processing : (entries.isEmpty ? L10n.emptyHistory : L10n.entryCount(entries.count))
        settingsButton.isEnabled = !recording
        copyButton.isEnabled = selected?.text.isEmpty == false
        retryButton.isEnabled = !recording && !busy && selected?.hasAudio == true && selected?.status != "recording"
        deleteButton.isEnabled = !recording && !busy && selected != nil && selected?.status != "recording"
    }
    @objc private func copyText() {
        guard let e = selected else { return }
        NSPasteboard.general.clearContents()
        note.stringValue = NSPasteboard.general.setString(e.text, forType: .string) ? L10n.copied : L10n.copyFailed
    }
    @objc private func deleteEntry() {
        guard let e = selected else { return }
        let alert = NSAlert()
        alert.messageText = L10n.confirmDelete
        alert.addButton(withTitle: L10n.delete)
        alert.addButton(withTitle: L10n.cancel)
        if alert.runModal() == .alertFirstButtonReturn, !recording { performWork { try $0.delete(e.id) } }
    }
    @objc private func retry() {
        guard let e = selected else { return }
        let lang = Settings.language.rawValue
        performWork { store in
            let text = try recognize(store.audio(e.id), language: lang, retry: true)
            if e.text.isEmpty || e.text == text {
                try store.save(e.id, text, "done")
            } else {
                let id = try store.begin()
                try store.save(id, text, "done")
                try store.prune()
            }
        }
    }
    private func performWork(_ work: @escaping (Store) throws -> Void) {
        busy = true
        update()
        queue.async { [store = self.store, self] in
            let success = (try? work(store)) != nil
            DispatchQueue.main.async { [self] in
                busy = false
                if success { table.deselectAll(nil); reload() }
                else { update(); note.stringValue = L10n.processingFailed }
            }
        }
    }
}

private final class Coordinator: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    private let menu = NSMenu(), mic = Mic(), keys = Hotkeys(), hud = Strip()
    private var store: Store?, history: History?
    private var take: Take?, target: Target?, timer: Timer?
    private var manual = false, paused = false, finishing = false, quitting = false, installed = false
    private var deadline = Date.distantFuture
    private var message = { L10n.opening }
    private var loginError = false
    private var canConfigure: Bool { take == nil && !finishing && !quitting }

    func applicationDidFinishLaunching(_ notification: Notification) {
        Settings.theme.apply()
        do { try Login.initialize() } catch { loginError = true }
        menu.autoenablesItems = false
        menu.delegate = self
        item.menu = menu
        icon()
        let center = NSWorkspace.shared.notificationCenter
        for name in [NSWorkspace.willSleepNotification, NSWorkspace.sessionDidResignActiveNotification,
                     NSWorkspace.screensDidSleepNotification] {
            center.addObserver(self, selector: #selector(interrupt(_:)), name: name, object: nil)
        }
        DispatchQueue.global(qos: .userInitiated).async {
            let opened = try? Store()
            DispatchQueue.main.async { [self] in
                guard let opened = opened else {
                    message = { L10n.unavailable }
                    icon()
                    return
                }
                store = opened
                history = History(opened)
                history?.settingsButton.target = self
                history?.settingsButton.action = #selector(showSettings(_:))
                message = { L10n.ready }
                install()
                icon()
            }
        }
    }

    private func icon() {
        let symbol = take == nil ? (paused ? "pause.circle" : "waveform") : "record.circle.fill"
        let image = NSImage(systemSymbolName: symbol, accessibilityDescription: L10n.appName)
        image?.isTemplate = true
        item.button?.image = image
        item.button?.contentTintColor = take == nil ? nil : .systemRed
        item.button?.toolTip = "\(L10n.appName) · \(message())"
    }
    private func install() {
        keys.uninstall()
        installed = false
        guard !paused, store != nil else { return }
        installed = keys.install(down: { [weak self] in self?.start(manual: false) },
                                 up: { [weak self] in if self?.manual == false { self?.stop() } },
                                 cancel: { [weak self] in self?.stop(draft: true) },
                                 history: { [weak self] in self?.openHistory() },
                                 capsLockEnabled: Settings.capsLockEnabled)
    }
    func menuNeedsUpdate(_ menu: NSMenu) {
        if !installed && take == nil && !paused && !quitting { install() }
        menu.removeAllItems()
        func add(_ title: String, _ action: Selector?, enabled: Bool = true, checked: Bool = false) -> NSMenuItem {
            let entry = menu.addItem(withTitle: title, action: action, keyEquivalent: "")
            entry.target = self
            entry.isEnabled = enabled && action != nil
            entry.state = checked ? .on : .off
            return entry
        }
        _ = add(message(), nil)
        _ = add(Hotkeys.label + (installed ? "" : " · \(L10n.off)"), nil)
        menu.addItem(.separator())
        _ = add(take == nil ? L10n.start : L10n.stop, #selector(toggle),
                enabled: !paused && !finishing && store != nil && history?.busy == false)
        _ = add(L10n.history, #selector(openHistory), enabled: history != nil)
        let settings = add(L10n.settings, nil)
        settings.submenu = settingsMenu()
        settings.isEnabled = canConfigure
        _ = add(L10n.pause, #selector(togglePause), checked: paused)
        menu.addItem(.separator())
        _ = add(L10n.permissions, #selector(permissions), enabled: canConfigure)
        if loginError { _ = add(L10n.loginFailed, nil) }
        if SMAppService.mainApp.status == .requiresApproval {
            _ = add(L10n.approval, #selector(toggleLogin), enabled: canConfigure)
        }
        menu.addItem(.separator())
        add(L10n.quit, #selector(quit)).keyEquivalent = "q"
    }
    @objc private func toggleLogin() {
        guard canConfigure else { return }
        do { try Login.toggle(); loginError = false }
        catch { loginError = true }
        icon()
    }
    @objc private func permissions() {
        guard canConfigure else { return }
        Hotkeys.requestPermissions()
        if canConfigure { install() }
    }
    private func settingsMenu() -> NSMenu {
        let list = Settings.menu(target: self, action: #selector(chooseSetting(_:)))
        list.addItem(.separator())
        let status = SMAppService.mainApp.status
        let entry = list.addItem(withTitle: status == .requiresApproval ? L10n.approval : L10n.login,
                                 action: #selector(toggleLogin), keyEquivalent: "")
        entry.target = self
        entry.state = status == .enabled ? .on : .off
        return list
    }
    @objc private func showSettings(_ sender: NSButton) {
        guard canConfigure else { return }
        settingsMenu().popUp(positioning: nil, at: NSPoint(x: 0, y: sender.bounds.maxY), in: sender)
    }
    @objc private func chooseSetting(_ sender: NSMenuItem) {
        // A global hotkey may have started a take while the menu was open.
        guard canConfigure, let choice = sender.representedObject as? Settings.Choice else { return }
        switch choice {
        case .capsLock(let enabled):
            guard enabled != Settings.capsLockEnabled else { return }
            Settings.capsLockEnabled = enabled
            install()
        case .interface(let selection):
            guard selection != InterfaceLanguage.selection else { return }
            InterfaceLanguage.selection = selection
            history?.refreshLanguage()
            icon()
        case .dictation(let code):
            Settings.language = code
        case .theme(let theme):
            Settings.theme = theme
            theme.apply()
        }
    }
    @objc private func openHistory() { history?.show() }
    @objc private func togglePause() {
        paused.toggle()
        if paused { stop(draft: true) }
        install()
        icon()
    }
    @objc private func toggle() {
        if take == nil { start(manual: true) } else { stop() }
    }
    @objc private func interrupt(_ note: Notification) { stop(draft: true) }
    @objc private func quit() { NSApp.terminate(nil) }

    private func start(manual: Bool) {
        guard !quitting, !paused, take == nil, let store = store, history?.busy == false else { return }
        self.manual = manual
        history?.recording = true
        target = Target()
        let session = Take(store, Settings.language.rawValue) { [weak self] text in
            self?.hud.label.stringValue = String(text.suffix(160))
        }
        take = session
        message = { L10n.dictating }
        icon()
        hud.show()
        deadline = Date().addingTimeInterval(1800)
        let clock = Timer(timeInterval: 0.4, target: self, selector: #selector(checkTarget(_:)),
                          userInfo: nil, repeats: true)
        timer = clock
        RunLoop.main.add(clock, forMode: .common)
        mic.start(onData: { [weak self, weak session] pcm in
            guard let active = session else { return }
            active.feed(pcm)
            let level = Wave.level(pcm)
            DispatchQueue.main.async { [weak self, weak active] in
                guard let owner = self, let current = active, owner.take === current, !owner.finishing else { return }
                owner.hud.wave.push(level)
            }
        }, onError: { [weak self, weak session] reason in
            guard let session = session, self?.take === session else { return }
            self?.stop(draft: true, reason: reason)
        })
    }

    @objc private func checkTarget(_ clock: Timer) {
        target?.check()
        if Date() >= deadline { stop(draft: true) }
    }

    private func stop(draft: Bool = false, reason: String? = nil) {
        guard let session = take else { return }
        if draft { target = nil }
        guard !finishing else { return }
        finishing = true
        message = { L10n.finishing }
        mic.stop()
        session.end(draft: draft) { [weak self] text, complete, saved in
            guard let self = self else { return }
            self.timer?.invalidate()
            self.timer = nil
            self.hud.hide()
            if let reason = reason { self.message = { reason } }
            else if !saved { self.message = { L10n.saveFailed } }
            else if draft { self.message = { L10n.draftSaved } }
            else if !complete { self.message = { L10n.noResult } }
            else if text.utf16.count <= 8000, self.target?.insert(text) == true { self.message = { L10n.inserted } }
            else { self.message = { L10n.textSaved } }
            self.target = nil
            self.take = nil
            self.finishing = false
            self.history?.recording = false
            if self.history?.visible == true { self.history?.reload() }
            self.icon()
            if self.quitting { NSApp.reply(toApplicationShouldTerminate: true) }
        }
    }
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        quitting = true
        keys.uninstall()
        guard take != nil else { return .terminateNow }
        stop(draft: true)
        return .terminateLater
    }
}

// Keep CLI above *all* application initialization, including the status bar,
// preferences, real history, accessibility checks and microphone permission.
signal(SIGPIPE, SIG_IGN)
if CommandLine.arguments.dropFirst().first == "--self-test" {
    do { try selfTest(CommandLine.arguments); exit(0) }
    catch { fputs("FAIL: \(error)\n", stderr); exit(1) }
}
private let app = NSApplication.shared
private let coordinator = Coordinator()
app.setActivationPolicy(.accessory)
app.delegate = coordinator
app.run()
