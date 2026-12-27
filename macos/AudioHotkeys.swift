import AppKit
import ApplicationServices
import AVFoundation
import Carbon.HIToolbox
import IOKit
import IOKit.hid
import IOKit.hidsystem

// One identity per start, including the time spent waiting for TCC. Only the
// main thread owns the engine lifecycle. Data callbacks must not sync to main:
// stop() drains them before returning.
final class Mic {
    private var current: Capture?

    func start(onData: @escaping (Data) -> Void, onError: @escaping (String) -> Void) {
        stop()
        let session = Capture(onData: onData)
        current = session
        session.error = { [weak self, weak session] message in
            guard let self = self, let session = session, self.current === session else { return }
            self.stop()
            onError(message)
        }
        guard Bundle.main.object(forInfoDictionaryKey: "NSMicrophoneUsageDescription") != nil else {
            session.fail(L10n.missingUsage)
            return
        }
        switch AVCaptureDevice.authorizationStatus(for: .audio) {
        case .authorized:
            session.begin()
        case .notDetermined:
            AVCaptureDevice.requestAccess(for: .audio) { [weak self, weak session] allowed in
                DispatchQueue.main.async {
                    guard let self = self, let session = session, self.current === session else { return }
                    if allowed { session.begin() } else { session.fail(L10n.micDenied) }
                }
            }
        default:
            session.fail(L10n.micPermission)
        }
    }

    func stop() {
        let session = current
        current = nil
        session?.finish()
    }

    deinit { stop() }
}

private final class Capture {
    var error: ((String) -> Void)?
    private var engine: AVAudioEngine?
    private var observer: NSObjectProtocol?
    private var watchdog: Timer?
    private let worker = DispatchQueue(label: "org.rechdictation.mic", qos: .userInitiated)
    private let deliver: (Data) -> Void
    private let gate = NSLock()
    // Protected by gate. Never wait for the engine or call client code under it.
    private var accepting = false
    private var pending = 0
    private var lastPacket = ProcessInfo.processInfo.systemUptime
    // Worker only (after setup).
    private var converter: AVAudioConverter?
    private var nextSample: AVAudioFramePosition?
    private var broken = false
    private var hasInput = false

    init(onData: @escaping (Data) -> Void) { deliver = onData }

    func fail(_ message: String) {
        DispatchQueue.main.async { [weak self] in self?.error?(message) }
    }

    func begin() {
        guard AVCaptureDevice.default(for: .audio) != nil else {
            fail(L10n.micMissing)
            return
        }
        let audio = AVAudioEngine()
        let input = audio.inputNode
        let source = input.outputFormat(forBus: 0)
        guard input.inputFormat(forBus: 0).sampleRate > 0,
              source.sampleRate > 0, source.channelCount > 0,
              let destination = AVAudioFormat(commonFormat: .pcmFormatInt16, sampleRate: 16_000,
                                              channels: 1, interleaved: false),
              let resampler = AVAudioConverter(from: source, to: destination) else {
            fail(L10n.micFormat)
            return
        }
        engine = audio
        converter = resampler
        observer = NotificationCenter.default.addObserver(forName: .AVAudioEngineConfigurationChange,
                                                          object: audio, queue: nil) { [weak self] _ in
            self?.fail(L10n.deviceChanged)
        }
        gate.lock()
        lastPacket = ProcessInfo.processInfo.systemUptime
        accepting = true
        gate.unlock()
        input.installTap(onBus: 0, bufferSize: 1024, format: nil) { [weak self] buffer, time in
            self?.receive(buffer, sample: time.isSampleTimeValid ? time.sampleTime : nil)
        }
        do {
            try audio.start()
        } catch {
            fail("\(L10n.micStartFailed): \(error.localizedDescription)")
            return
        }
        let timer = Timer(timeInterval: 0.5, repeats: true) { [weak self] _ in
            guard let self = self else { return }
            self.gate.lock()
            let gap = ProcessInfo.processInfo.systemUptime - self.lastPacket
            self.gate.unlock()
            if gap > 2.5 || self.engine?.isRunning != true {
                self.fail(L10n.streamLost)
            }
        }
        watchdog = timer
        RunLoop.main.add(timer, forMode: .common)
    }

    private func receive(_ buffer: AVAudioPCMBuffer, sample: AVAudioFramePosition?) {
        guard buffer.frameLength > 0 else { return }
        gate.lock()
        defer { gate.unlock() }
        guard accepting else { return }
        // Tap memory belongs to the engine. Copy before returning; cap the queue
        // so a blocked consumer cannot accumulate an entire recording in RAM.
        guard pending < 32, let copy = AVAudioPCMBuffer(pcmFormat: buffer.format,
                                                       frameCapacity: buffer.frameLength) else {
            accepting = false
            fail(L10n.queueFull)
            return
        }
        copy.frameLength = buffer.frameLength
        let src = UnsafeMutableAudioBufferListPointer(buffer.mutableAudioBufferList)
        let dst = UnsafeMutableAudioBufferListPointer(copy.mutableAudioBufferList)
        for i in src.indices {
            guard i < dst.count, src[i].mDataByteSize == dst[i].mDataByteSize,
                  let from = src[i].mData, let to = dst[i].mData else {
                accepting = false
                fail(L10n.invalidBuffer)
                return
            }
            memcpy(to, from, Int(src[i].mDataByteSize))
        }
        pending += 1
        lastPacket = ProcessInfo.processInfo.systemUptime
        worker.async { [self] in
            autoreleasepool {
                if let expected = nextSample, let actual = sample, expected != actual {
                    if !broken { fail(L10n.interrupted) }
                    broken = true
                }
                nextSample = sample.map { $0 + Int64(copy.frameLength) }
                hasInput = true
                convert(copy)
            }
            gate.lock()
            pending -= 1
            gate.unlock()
        }
    }

    // Reuse the converter across taps (fractional sample positions and filter
    // state). A temporarily empty input is not EOF. Flush once on normal stop.
    private func convert(_ input: AVAudioPCMBuffer?) {
        guard !broken, let converter = converter else { return }
        guard input.map({ converter.inputFormat.isEqual($0.format) }) ?? true,
              let output = AVAudioPCMBuffer(pcmFormat: converter.outputFormat, frameCapacity: 4096) else {
            broken = true
            fail(L10n.formatChanged)
            return
        }
        var supplied = false
        while true {
            output.frameLength = 0
            var issue: NSError?
            let status = converter.convert(to: output, error: &issue) { _, flag in
                guard let input = input else { flag.pointee = .endOfStream; return nil }
                if supplied { flag.pointee = .noDataNow; return nil }
                supplied = true
                flag.pointee = .haveData
                return input
            }
            if status == .error || (status == .haveData && output.frameLength == 0) {
                broken = true
                fail(L10n.conversionFailed + (issue.map { ": \($0.localizedDescription)" } ?? ""))
                return
            }
            if output.frameLength > 0, let samples = output.int16ChannelData {
                // Native Int16 on Intel and Apple Silicon is little-endian.
                deliver(Data(bytes: samples[0], count: Int(output.frameLength) * 2))
            }
            if status != .haveData { return }
        }
    }

    func finish() {
        error = nil
        watchdog?.invalidate()
        if let observer = observer { NotificationCenter.default.removeObserver(observer) }
        gate.lock()
        accepting = false
        gate.unlock()
        if let engine = engine {
            engine.inputNode.removeTap(onBus: 0)
            engine.stop()
            // DispatchQueue.sync may execute on the caller's thread. Enqueue
            // the tail asynchronously so even its callback is off the main thread.
            let drained = DispatchSemaphore(value: 0)
            worker.async { [self] in
                if hasInput { convert(nil) }
                drained.signal()
            }
            drained.wait()
        }
    }
}

// flagsChanged describes a latch, not physical up/down. Match only keyboard
// Caps Lock input values (not LED reports), without seizing a device.
private final class CapsLock {
    private static let match = [kIOHIDElementUsagePageKey: 0x07,
                                kIOHIDElementUsageKey: 0x39] as CFDictionary
    private let manager = IOHIDManagerCreate(kCFAllocatorDefault, 0)
    private var scheduled = false
    private var connection: io_connect_t = 0
    private var devices = Set<ObjectIdentifier>()
    private var element: IOHIDElement?
    private var refresh: Timer?
    private var baseline = false
    private weak var owner: Hotkeys?
    var available: Bool { !devices.isEmpty }

    init?(_ owner: Hotkeys) {
        guard IOHIDCheckAccess(kIOHIDRequestTypeListenEvent) == kIOHIDAccessTypeGranted else { return nil }
        let service = IOServiceGetMatchingService(kIOMainPortDefault, IOServiceMatching("IOHIDSystem"))
        guard service != 0 else { return nil }
        defer { IOObjectRelease(service) }
        guard IOServiceOpen(service, mach_task_self_, UInt32(kIOHIDParamConnectType), &connection) == KERN_SUCCESS,
              let initial = read() else { return nil }
        baseline = initial
        self.owner = owner
        let context = Unmanaged.passUnretained(self).toOpaque()
        IOHIDManagerSetDeviceMatching(manager, [kIOHIDDeviceUsagePageKey: 1,
                                               kIOHIDDeviceUsageKey: 6] as CFDictionary)
        IOHIDManagerSetInputValueMatching(manager, Self.match)
        IOHIDManagerRegisterDeviceMatchingCallback(manager, { ctx, result, _, device in
            guard let ctx = ctx, result == kIOReturnSuccess else { return }
            Unmanaged<CapsLock>.fromOpaque(ctx).takeUnretainedValue().add(device)
        }, context)
        IOHIDManagerRegisterDeviceRemovalCallback(manager, { ctx, _, _, device in
            guard let ctx = ctx else { return }
            Unmanaged<CapsLock>.fromOpaque(ctx).takeUnretainedValue().remove(device)
        }, context)
        IOHIDManagerRegisterInputValueCallback(manager, { ctx, result, _, value in
            guard let ctx = ctx else { return }
            let caps = Unmanaged<CapsLock>.fromOpaque(ctx).takeUnretainedValue()
            guard result == kIOReturnSuccess else { caps.owner?.disableCaps(); return }
            caps.receive(value)
        }, context)
        IOHIDManagerScheduleWithRunLoop(manager, CFRunLoopGetMain(), CFRunLoopMode.commonModes.rawValue)
        scheduled = true
        guard IOHIDManagerOpen(manager, 0) == kIOReturnSuccess else { return nil }
    }

    deinit {
        refresh?.invalidate()
        if scheduled {
            IOHIDManagerUnscheduleFromRunLoop(manager, CFRunLoopGetMain(), CFRunLoopMode.commonModes.rawValue)
            IOHIDManagerClose(manager, 0)
        }
        if connection != 0 { IOServiceClose(connection) }
    }

    private func add(_ device: IOHIDDevice) {
        guard let transport = IOHIDDeviceGetProperty(device, kIOHIDTransportKey as CFString) as? String,
              ["USB", "Bluetooth", "Bluetooth Low Energy", "SPI", "I2C", "ADB"].contains(transport),
              let elements = IOHIDDeviceCopyMatchingElements(device, Self.match, 0),
              CFArrayGetCount(elements) > 0 else { return }
        if devices.isEmpty { resync() }
        devices.insert(ObjectIdentifier(device))
    }

    private func remove(_ device: IOHIDDevice) {
        devices.remove(ObjectIdentifier(device))
        if let element = element, IOHIDElementGetDevice(element) === device {
            owner?.disableCaps()
        }
    }

    private func receive(_ value: IOHIDValue) {
        let input: IOHIDElement = IOHIDValueGetElement(value)
        let source: IOHIDDevice? = IOHIDElementGetDevice(input)
        guard IOHIDElementGetUsagePage(input) == 0x07, IOHIDElementGetUsage(input) == 0x39,
              let device = source, devices.contains(ObjectIdentifier(device)) else { return }
        let down = IOHIDValueGetIntegerValue(value) != 0
        if let active = element, active !== input {
            // Two keyboards changing one latch: don't overwrite the other user's choice.
            if down { owner?.disableCaps(restore: false) }
            return
        }
        if down {
            guard element == nil else { return }
            refresh?.invalidate()
            element = input
            owner?.capsPressed()
        } else {
            element = nil
            owner?.capsReleased()
            // A short press belongs entirely to macOS. Its toggle may settle
            // after HID up. Never sample the original state at HID down: an
            // already-on latch may have switched off before our callback.
            resync()
            let timer = Timer(timeInterval: 0.3, repeats: false) { [weak self] _ in self?.resync() }
            refresh = timer
            RunLoop.main.add(timer, forMode: .common)
        }
    }

    private func resync() {
        guard element == nil else { return }
        guard let state = read() else { owner?.disableCaps(); return }
        baseline = state
    }

    // Only query the same Caps Lock element, never the CG latch or a key bitmap.
    func isPressed() -> Bool? {
        guard let element = element else { return nil }
        let source: IOHIDDevice? = IOHIDElementGetDevice(element)
        guard let device = source else { return nil }
        // IOHIDDeviceGetValue writes a non-null, unretained reference on success.
        return withUnsafeTemporaryAllocation(of: Unmanaged<IOHIDValue>.self, capacity: 1) { buffer -> Bool? in
            guard let slot = buffer.baseAddress,
                  IOHIDDeviceGetValue(device, element, slot) == kIOReturnSuccess else { return nil }
            return IOHIDValueGetIntegerValue(slot.pointee.takeUnretainedValue()) != 0
        }
    }

    private func read() -> Bool? {
        var state = false
        guard IOHIDGetModifierLockState(connection, .init(kIOHIDCapsLockState), &state) == KERN_SUCCESS
            else { return nil }
        return state
    }

    func restore() -> Bool {
        Self.restore(baseline, read: read) { state in
            IOHIDSetModifierLockState(connection, .init(kIOHIDCapsLockState), state) == KERN_SUCCESS
        }
    }

    static func restore(_ baseline: Bool, read: () -> Bool?, write: (Bool) -> Bool) -> Bool {
        guard let current = read() else { return false }
        return current == baseline || (write(baseline) && read() == baseline)
    }
}

private struct Hold {
    enum Event { case press, release, capsPress, capsRelease, threshold, escape, showHistory, lost }
    enum Action: Equatable { case start, stop, cancel, history }
    private enum Phase { case idle, waiting, recording, ignored }
    private var phase = Phase.idle
    private(set) var caps = false
    var tracking: Bool { phase != .idle }

    func ready(after seconds: TimeInterval) -> Bool {
        phase == .waiting && (caps ? seconds > 0.220 : seconds >= 0.180)
    }

    func needsRestore(_ event: Event) -> Bool {
        guard caps else { return false }
        switch event {
        case .threshold: return phase == .waiting
        case .capsRelease, .lost, .escape: return phase == .recording
        default: return false
        }
    }

    mutating func handle(_ event: Event) -> Action? {
        switch event {
        case .press, .capsPress:
            if phase == .idle {
                caps = event == .capsPress
                phase = .waiting
            }
        case .threshold:
            if phase == .waiting { phase = .recording; return .start }
        case .release, .capsRelease:
            guard caps == (event == .capsRelease) else { return nil }
            defer { self = Hold() }
            return phase == .recording ? .stop : nil
        case .escape:
            if phase == .waiting { phase = .ignored }
            if phase == .recording { phase = .ignored; return .cancel }
        case .lost:
            defer { self = Hold() }
            return phase == .recording ? .cancel : nil
        case .showHistory:
            if phase == .idle { phase = .ignored; return .history }
        }
        return nil
    }
}

final class Hotkeys {
    private static weak var current: Hotkeys?
    static var label: String {
        guard let keys = current, keys.capsLockEnabled else { return L10n.hotkeys }
        guard keys.caps?.available == true else { return L10n.hotkeys + " · Caps Lock: " + L10n.off }
        var label = L10n.hotkeys
        if let key = label.range(of: "F8") { label.replaceSubrange(key, with: L10n.capsOrF8) }
        return label
    }
    private var capsLockEnabled = false
    private var caps: CapsLock?
    private static let key = CGKeyCode(kVK_F8)
    private var tap: CFMachPort?
    private var source: CFRunLoopSource?
    private var timer: Timer?
    private var hold = Hold()
    private var deliver: ((Hold.Action) -> Void)?
    private var missingSince: TimeInterval?
    private var pressedAt: TimeInterval = 0

    static func requestPermissions() {
        // Explicit menu action only. Never prompt from install or a timer.
        if !CGPreflightListenEventAccess() { _ = CGRequestListenEventAccess() }
        let prompt = kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String
        _ = AXIsProcessTrustedWithOptions([prompt: true] as CFDictionary)
    }

    func install(down: @escaping () -> Void, up: @escaping () -> Void,
                 cancel: @escaping () -> Void, history: @escaping () -> Void,
                 capsLockEnabled: Bool = true) -> Bool {
        uninstall()
        guard CGPreflightListenEventAccess() else { return false }
        let mask: CGEventMask = (1 << CGEventType.keyDown.rawValue) | (1 << CGEventType.keyUp.rawValue)
        guard let port = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .tailAppendEventTap,
                                           options: .listenOnly, eventsOfInterest: mask, callback: {
            _, type, event, context in
            if let context = context {
                let keys = Unmanaged<Hotkeys>.fromOpaque(context).takeUnretainedValue()
                keys.receive(type, event)
            }
            return Unmanaged.passUnretained(event)
        }, userInfo: Unmanaged.passUnretained(self).toOpaque()) else { return false }
        guard let runSource = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, port, 0) else {
            CFMachPortInvalidate(port)
            return false
        }
        deliver = { action in
            switch action {
            case .start: down()
            case .stop: up()
            case .cancel: cancel()
            case .history: history()
            }
        }
        tap = port
        source = runSource
        CFRunLoopAddSource(CFRunLoopGetMain(), runSource, .commonModes)
        CGEvent.tapEnable(tap: port, enable: true)
        guard CGEvent.tapIsEnabled(tap: port) else { uninstall(); return false }
        Self.current = self
        self.capsLockEnabled = capsLockEnabled
        if capsLockEnabled { caps = CapsLock(self) }
        return true
    }

    private func receive(_ type: CGEventType, _ event: CGEvent) {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            if let tap = tap { CGEvent.tapEnable(tap: tap, enable: true) }
            send(.lost)
            return
        }
        guard type == .keyDown || type == .keyUp else { return }
        // Only compare the virtual key code. Never decode characters or keep
        // CGEvents, key streams, or information about unrelated keystrokes.
        switch event.getIntegerValueField(.keyboardEventKeycode) {
        case Int64(kVK_Escape):
            if type == .keyDown && event.getIntegerValueField(.keyboardEventAutorepeat) == 0 {
                send(.escape)
            }
        case Int64(Self.key):
            if type == .keyUp { send(.release); return }
            guard !hold.tracking, event.getIntegerValueField(.keyboardEventAutorepeat) == 0 else { return }
            guard event.flags.intersection([.maskCommand, .maskControl, .maskAlternate]).isEmpty else { return }
            begin(event.flags.contains(.maskShift) ? .showHistory : .press)
        default: break
        }
    }

    fileprivate func capsPressed() {
        guard !hold.tracking, !IsSecureEventInputEnabled(),
              CGEventSource.flagsState(.combinedSessionState)
                .intersection([.maskShift, .maskCommand, .maskControl, .maskAlternate]).isEmpty else { return }
        begin(.capsPress)
    }

    fileprivate func capsReleased() {
        guard hold.caps else { return }
        send(IsSecureEventInputEnabled() ? .lost : .capsRelease)
    }

    fileprivate func disableCaps(restore: Bool = true) {
        if restore && hold.needsRestore(.lost) { _ = caps?.restore() }
        caps = nil
        if hold.caps { send(.lost) }
    }

    private func begin(_ event: Hold.Event) {
        pressedAt = ProcessInfo.processInfo.systemUptime
        missingSince = nil
        let clock = Timer(timeInterval: event == .capsPress ? 0.01 : 0.03, repeats: true) {
            [weak self] _ in self?.tick()
        }
        timer = clock
        RunLoop.main.add(clock, forMode: .common)
        send(event)
    }

    private func tick() {
        guard let tap = tap, CGEvent.tapIsEnabled(tap: tap), !IsSecureEventInputEnabled() else {
            send(.lost)
            return
        }
        let now = ProcessInfo.processInfo.systemUptime
        // If a key-up gets lost (e.g. Secure Input), cancel rather than commit
        // dictation. Allow a short grace period for an already queued release.
        let pressed: Bool
        if hold.caps {
            guard let physical = caps?.isPressed() else { disableCaps(); return }
            pressed = physical
        } else {
            pressed = CGEventSource.keyState(.combinedSessionState, key: Self.key)
        }
        guard pressed else {
            if let since = missingSince {
                if now - since > 0.12 {
                    if hold.caps { disableCaps() } else { send(.lost) }
                }
            } else { missingSince = now }
            return
        }
        missingSince = nil
        if hold.ready(after: now - pressedAt) { send(.threshold) }
    }

    private func send(_ event: Hold.Event) {
        // Check at the threshold, then again before up() can commit text.
        // A failed restore cancels this take and leaves F8 installed.
        if hold.needsRestore(event), let caps = caps, !caps.restore() {
            disableCaps(restore: false)
            return
        }
        let action = hold.handle(event)
        if !hold.tracking {
            timer?.invalidate()
            timer = nil
        }
        if let action = action { deliver?(action) }
    }

    func uninstall() {
        if Self.current === self { Self.current = nil }
        if hold.needsRestore(.lost) { _ = caps?.restore() }
        caps = nil
        timer?.invalidate()
        timer = nil
        if let source = source { CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes) }
        if let tap = tap { CFMachPortInvalidate(tap) }
        source = nil
        tap = nil
        hold = Hold()
        deliver = nil
    }

    deinit { uninstall() }

    // Can also run in a standalone swiftc -D RECH_HOTKEY_TESTS build below.
    // No TCC checks, event taps, key injection, AX calls, or audio devices.
    static func selfTest() {
        func expect(_ events: [Hold.Event], _ expected: [Hold.Action]) {
            var state = Hold()
            let actions = events.compactMap { state.handle($0) }
            precondition(actions == expected && !state.tracking)
        }
        expect([.press, .release, .threshold], [])
        expect([.press, .press, .threshold, .threshold, .release, .release], [.start, .stop])
        expect([.press, .escape, .threshold, .release], [])
        expect([.press, .threshold, .escape, .escape, .press, .release], [.start, .cancel])
        expect([.press, .threshold, .lost, .release], [.start, .cancel])
        expect([.showHistory, .showHistory, .threshold, .release], [.history])
        expect([.press, .lost, .press, .threshold, .release], [.start, .stop])
        expect([.capsPress, .capsRelease, .threshold], [])
        expect([.capsPress, .escape, .threshold, .capsRelease], [])
        expect([.capsPress, .press, .release, .threshold, .capsRelease], [.start, .stop])
        expect([.press, .capsPress, .capsRelease, .threshold, .release], [.start, .stop])
        expect([.capsPress, .threshold, .escape, .capsRelease], [.start, .cancel])
        expect([.capsPress, .threshold, .lost, .press, .threshold, .release], [.start, .cancel, .start, .stop])

        var state = Hold()
        _ = state.handle(.capsPress)
        precondition(!state.ready(after: 0.220) && state.ready(after: 0.221))
        precondition(!state.needsRestore(.capsRelease) && !state.needsRestore(.lost))
        precondition(state.needsRestore(.threshold))
        precondition(state.handle(.threshold) == .start)
        precondition(!state.needsRestore(.release) && !state.needsRestore(.threshold))
        precondition(state.needsRestore(.capsRelease) && state.needsRestore(.escape))
        precondition(state.handle(.capsRelease) == .stop)
        _ = state.handle(.press)
        precondition(state.ready(after: 0.180) && !state.needsRestore(.threshold))

        for original in [true, false] {
            var latch = !original
            var writes = 0
            func restore() -> Bool {
                CapsLock.restore(original, read: { latch }) { value in
                    writes += 1
                    latch = value
                    return true
                }
            }
            precondition(restore() && latch == original && writes == 1)
            precondition(restore() && writes == 1)
            precondition(!CapsLock.restore(original, read: { nil }, write: { _ in preconditionFailure() }))
            precondition(!CapsLock.restore(original, read: { !original }, write: { _ in false }))
            precondition(!CapsLock.restore(original, read: { !original }, write: { _ in true }))
        }
    }
}

// Single-use capability for a specific insertion point. Never send keystrokes,
// change focus, access the pasteboard, or read/replace a field's entire value.
// A client that doesn't expose a writable AXSelectedText must use history.
final class Target {
    private struct Pin {
        let pid: pid_t
        let window: AXUIElement
        let field: AXUIElement
        let role: String
        let subrole: String?
        let identifier: String?
        let caret: CFIndex

        func matches(_ other: Pin) -> Bool {
            pid == other.pid && CFEqual(window, other.window) && CFEqual(field, other.field)
                && role == other.role && subrole == other.subrole
                && identifier == other.identifier && caret == other.caret
        }
    }

    private var pin: Pin?
    private var observer: AXObserver?
    private var workspaceTokens: [NSObjectProtocol] = []
    private var invalid = false

    init() {
        guard let original = Self.snapshot() else { return }
        pin = original
        let center = NSWorkspace.shared.notificationCenter
        for name in [NSWorkspace.didActivateApplicationNotification,
                     NSWorkspace.didDeactivateApplicationNotification,
                     NSWorkspace.sessionDidResignActiveNotification,
                     NSWorkspace.willSleepNotification, NSWorkspace.screensDidSleepNotification] {
            workspaceTokens.append(center.addObserver(forName: name, object: nil, queue: .main) {
                [weak self] _ in self?.invalid = true
            })
        }
        // Catch switch-away-and-back between periodic checks where supported.
        // Some apps don't implement AX notifications; check() and the final
        // identity/selection comparison are mandatory regardless.
        var created: AXObserver?
        if AXObserverCreate(original.pid, { _, _, _, ref in
            guard let ref = ref else { return }
            Unmanaged<Target>.fromOpaque(ref).takeUnretainedValue().invalid = true
        }, &created) == .success, let created = created {
            observer = created
            let app = AXUIElementCreateApplication(original.pid)
            let ref = Unmanaged.passUnretained(self).toOpaque()
            for name in [kAXFocusedUIElementChangedNotification, kAXFocusedWindowChangedNotification] {
                _ = AXObserverAddNotification(created, app, name as CFString, ref)
            }
            _ = AXObserverAddNotification(created, original.field, kAXUIElementDestroyedNotification as CFString, ref)
            CFRunLoopAddSource(CFRunLoopGetMain(), AXObserverGetRunLoopSource(created), .commonModes)
        }
    }

    deinit {
        if let observer = observer {
            CFRunLoopRemoveSource(CFRunLoopGetMain(), AXObserverGetRunLoopSource(observer), .commonModes)
        }
        for token in workspaceTokens { NSWorkspace.shared.notificationCenter.removeObserver(token) }
    }

    func check() {
        guard !invalid, let pin = pin, let now = Self.snapshot(), pin.matches(now) else {
            invalid = true
            return
        }
    }

    func insert(_ text: String) -> Bool {
        guard !text.isEmpty, !text.utf8.contains(0), let original = pin, !invalid else { return false }
        check()
        guard !invalid else { return false }
        invalid = true
        // AX provides no atomic compare-and-insert. Address the ORIGINAL object,
        // never whichever control happens to have focus when the write arrives.
        guard let focused = Self.element(AXUIElementCreateSystemWide(), kAXFocusedUIElementAttribute),
              CFEqual(original.field, focused), Self.flag(original.field, kAXFocusedAttribute),
              NSWorkspace.shared.frontmostApplication?.processIdentifier == original.pid,
              !IsSecureEventInputEnabled() else { return false }
        return AXUIElementSetAttributeValue(original.field, kAXSelectedTextAttribute as CFString,
                                            text as CFString) == .success
    }

    private static func read(_ item: AXUIElement, _ key: String) -> CFTypeRef? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(item, key as CFString, &value) == .success else { return nil }
        return value
    }

    private static func element(_ item: AXUIElement, _ key: String) -> AXUIElement? {
        guard let value = read(item, key), CFGetTypeID(value) == AXUIElementGetTypeID() else { return nil }
        return (value as! AXUIElement)
    }

    private static func flag(_ item: AXUIElement, _ key: String) -> Bool {
        (read(item, key) as? Bool) == true
    }

    // Missing optional metadata is distinct from an IPC failure. Never treat a
    // timeout or an unexpected attribute type as evidence that a field is safe.
    private static func optionalAttribute(_ item: AXUIElement, _ key: String, _ result: inout CFTypeRef?) -> Bool {
        switch AXUIElementCopyAttributeValue(item, key as CFString, &result) {
        case .success: return result != nil
        case .attributeUnsupported, .noValue: result = nil; return true
        default: return false
        }
    }

    private static func snapshot() -> Pin? {
        guard AXIsProcessTrusted(), !IsSecureEventInputEnabled(),
              let front = NSWorkspace.shared.frontmostApplication, !front.isTerminated,
              front.processIdentifier != ProcessInfo.processInfo.processIdentifier else { return nil }
        let pid = front.processIdentifier
        let app = AXUIElementCreateApplication(pid)
        var fieldPID: pid_t = 0
        var writable = DarwinBoolean(false)
        var subrole: CFTypeRef?
        var identifier: CFTypeRef?
        var protected: CFTypeRef?
        var range = CFRange(location: -1, length: -1)
        guard let window = element(app, kAXFocusedWindowAttribute),
              let field = element(app, kAXFocusedUIElementAttribute),
              let focused = element(AXUIElementCreateSystemWide(), kAXFocusedUIElementAttribute),
              CFEqual(field, focused),
              AXUIElementGetPid(field, &fieldPID) == .success, fieldPID == pid,
              let owner = element(field, kAXWindowAttribute), CFEqual(owner, window),
              let role = read(field, kAXRoleAttribute) as? String,
              role == kAXTextFieldRole || role == kAXTextAreaRole,
              optionalAttribute(field, kAXSubroleAttribute, &subrole),
              subrole == nil || (subrole as? String) == "AXSearchField",
              optionalAttribute(field, "AXProtectedContent", &protected),
              protected == nil || (protected as? Bool) == false,
              optionalAttribute(field, kAXIdentifierAttribute, &identifier),
              identifier == nil || identifier is String,
              flag(field, kAXEnabledAttribute), flag(field, kAXFocusedAttribute),
              AXUIElementIsAttributeSettable(field, kAXSelectedTextAttribute as CFString, &writable) == .success,
              writable.boolValue,
              let selection = read(field, kAXSelectedTextRangeAttribute),
              CFGetTypeID(selection) == AXValueGetTypeID(),
              AXValueGetValue(selection as! AXValue, .cfRange, &range),
              range.location >= 0, range.location != NSNotFound, range.length == 0,
              NSWorkspace.shared.frontmostApplication?.processIdentifier == pid,
              !IsSecureEventInputEnabled() else { return nil }
        return Pin(pid: pid, window: window, field: field, role: role, subrole: subrole as? String,
                   identifier: identifier as? String, caret: range.location)
    }
}

#if RECH_HOTKEY_TESTS
// swiftc -swift-version 5 -parse-as-library -D RECH_HOTKEY_TESTS Localization.swift AudioHotkeys.swift -o hotkey-tests
private extension Capture {
    // In-memory stereo Float32 only. No engine, device, or permission request.
    static func testConversion() {
        let source = AVAudioFormat(standardFormatWithSampleRate: 48_000, channels: 2)!
        let target = AVAudioFormat(commonFormat: .pcmFormatInt16, sampleRate: 16_000,
                                   channels: 1, interleaved: false)!
        let packet = AVAudioPCMBuffer(pcmFormat: source, frameCapacity: 4800)!
        packet.frameLength = 4800
        for channel in 0..<2 {
            for i in 0..<4800 { packet.floatChannelData![channel][i] = 0.25 }
        }
        var pcm = Data()
        let session = Capture { pcm.append($0) }
        session.converter = AVAudioConverter(from: source, to: target)
        for _ in 0..<10 { session.convert(packet) }
        session.convert(nil)
        // Allow for resampler priming; reject dropped or repeated packets.
        precondition(!session.broken && abs(pcm.count - 32_000) < 512 && pcm.count % 2 == 0)
        precondition(pcm[16_001] > 0 && pcm[16_001] < 128)
    }
}

@main
private enum RunHotkeyTests {
    static func main() {
        Hotkeys.selfTest()
        Capture.testConversion()
    }
}
#endif
