import AppKit
import Carbon.HIToolbox

/// A key plus modifiers, stored as a Carbon virtual key code.
struct KeyCombo: Equatable, Codable, Sendable {
    var keyCode: UInt32
    var modifiers: NSEvent.ModifierFlags.RawValue
    /// Key label as shown at recording time ("T", "1", "F5", "Space").
    var key: String

    static let standard = KeyCombo(keyCode: UInt32(kVK_ANSI_T), modifiers: NSEvent.ModifierFlags([.command, .shift]).rawValue, key: "T")

    var flags: NSEvent.ModifierFlags { NSEvent.ModifierFlags(rawValue: modifiers).intersection([.command, .shift, .option, .control]) }

    /// "⌃⌥⇧⌘T" in Apple's canonical modifier order.
    var displayString: String {
        var s = ""
        if flags.contains(.control) { s += "⌃" }
        if flags.contains(.option) { s += "⌥" }
        if flags.contains(.shift) { s += "⇧" }
        if flags.contains(.command) { s += "⌘" }
        return s + key
    }

    var carbonModifiers: UInt32 {
        var m: UInt32 = 0
        if flags.contains(.command) { m |= UInt32(cmdKey) }
        if flags.contains(.shift) { m |= UInt32(shiftKey) }
        if flags.contains(.option) { m |= UInt32(optionKey) }
        if flags.contains(.control) { m |= UInt32(controlKey) }
        return m
    }

    /// A global shortcut needs ⌘, ⌃ or ⌥; Shift alone would hijack typing.
    var isValidGlobalShortcut: Bool { !flags.intersection([.command, .control, .option]).isEmpty }

    /// Builds a combo from a key-down event (used by the recorder).
    static func from(_ event: NSEvent) -> KeyCombo? {
        let special: [UInt16: String] = [
            UInt16(kVK_Space): "Space", UInt16(kVK_Return): "↩", UInt16(kVK_Tab): "⇥", UInt16(kVK_Delete): "⌫",
            UInt16(kVK_ForwardDelete): "⌦", UInt16(kVK_LeftArrow): "←", UInt16(kVK_RightArrow): "→",
            UInt16(kVK_UpArrow): "↑", UInt16(kVK_DownArrow): "↓", UInt16(kVK_Home): "↖", UInt16(kVK_End): "↘",
            UInt16(kVK_PageUp): "⇞", UInt16(kVK_PageDown): "⇟",
            UInt16(kVK_F1): "F1", UInt16(kVK_F2): "F2", UInt16(kVK_F3): "F3", UInt16(kVK_F4): "F4", UInt16(kVK_F5): "F5",
            UInt16(kVK_F6): "F6", UInt16(kVK_F7): "F7", UInt16(kVK_F8): "F8", UInt16(kVK_F9): "F9", UInt16(kVK_F10): "F10",
            UInt16(kVK_F11): "F11", UInt16(kVK_F12): "F12",
        ]
        let label: String
        if let s = special[event.keyCode] {
            label = s
        } else if let chars = event.charactersIgnoringModifiers?.uppercased(), let first = chars.first, !first.isWhitespace, !first.isNewline {
            label = String(first)
        } else {
            return nil
        }
        // Modifier-only keys never form a shortcut.
        if [kVK_Command, kVK_Shift, kVK_Option, kVK_Control, kVK_RightCommand, kVK_RightShift, kVK_RightOption, kVK_RightControl, kVK_CapsLock, kVK_Function]
            .map({ UInt16($0) }).contains(event.keyCode) { return nil }
        let flags = event.modifierFlags.intersection([.command, .shift, .option, .control])
        return KeyCombo(keyCode: UInt32(event.keyCode), modifiers: flags.rawValue, key: label)
    }
}

/// Global hotkey via Carbon `RegisterEventHotKey`, which needs no
/// Accessibility or Input Monitoring permission.
@MainActor
final class HotkeyManager {

    static let shared = HotkeyManager()

    var onPressed: (() -> Void)?
    private(set) var combo: KeyCombo?
    private var hotKeyRef: EventHotKeyRef?
    private var handlerRef: EventHandlerRef?
    private let signature: OSType = 0x4D_54_58_54 // "MTXT"

    enum RegistrationError: LocalizedError {
        case invalid
        case unavailable(OSStatus)
        var errorDescription: String? {
            switch self {
            case .invalid: return "A shortcut needs ⌘, ⌃ or ⌥."
            case .unavailable(let status): return "This shortcut is already used by macOS or another app (error \(status))."
            }
        }
    }

    /// Registers `combo`, replacing any previous registration. On failure the
    /// previous shortcut stays active.
    func register(_ combo: KeyCombo) throws {
        guard combo.isValidGlobalShortcut else { throw RegistrationError.invalid }
        installHandlerIfNeeded()
        let previous = self.combo
        unregister()
        var ref: EventHotKeyRef?
        let id = EventHotKeyID(signature: signature, id: 1)
        let status = RegisterEventHotKey(combo.keyCode, combo.carbonModifiers, id, GetApplicationEventTarget(), 0, &ref)
        guard status == noErr, let ref else {
            if let previous, previous != combo { try? register(previous) }
            throw RegistrationError.unavailable(status)
        }
        hotKeyRef = ref
        self.combo = combo
    }

    func unregister() {
        if let hotKeyRef { UnregisterEventHotKey(hotKeyRef) }
        hotKeyRef = nil
        combo = nil
    }

    /// Re-registers the current shortcut (after wake or display changes).
    func refresh() {
        guard let combo else { return }
        try? register(combo)
    }

    private func installHandlerIfNeeded() {
        guard handlerRef == nil else { return }
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, _ -> OSStatus in
            var id = EventHotKeyID()
            GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil,
                              MemoryLayout<EventHotKeyID>.size, nil, &id)
            guard id.signature == 0x4D_54_58_54 else { return OSStatus(eventNotHandledErr) }
            DispatchQueue.main.async {
                MainActor.assumeIsolated { HotkeyManager.shared.onPressed?() }
            }
            return noErr
        }, 1, &spec, nil, &handlerRef)
    }
}
