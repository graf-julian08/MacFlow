import AppKit
import ServiceManagement
import SwiftUI

/// Settings, shown when MacText is opened again (Finder, Spotlight,
/// Launchpad) — MacText has no Dock or menu bar icon.
@MainActor
final class SettingsWindow {

    static let shared = SettingsWindow()
    private let presenter = GlassPanelController()
    let recorder = HotkeyRecorder()

    private init() {
        presenter.onClose = { [weak self] in self?.recorder.stop() }
    }

    func show() {
        presenter.show(SettingsView(settings: .shared, recorder: recorder, permission: .shared), resizable: false)
        PermissionStatus.shared.refresh()
    }

    func close() { presenter.close(restoreFocus: true) }
}

/// Live Screen Recording state for the settings window.
@MainActor
final class PermissionStatus: ObservableObject {
    static let shared = PermissionStatus()
    @Published private(set) var granted = Permissions.hasScreenRecording
    func refresh() { granted = Permissions.hasScreenRecording }
}

/// Records a new global shortcut. The current one is suspended while
/// recording so it can be pressed again (Carbon would swallow it).
@MainActor
final class HotkeyRecorder: ObservableObject {
    @Published private(set) var recording = false
    @Published private(set) var error: String?
    private var monitor: Any?

    func start() {
        guard !recording else { return }
        error = nil
        recording = true
        HotkeyManager.shared.unregister()
        monitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown]) { [weak self] event in
            guard let self, self.recording else { return event }
            self.handle(event)
            return nil
        }
    }

    func stop() {
        guard recording else { return }
        recording = false
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        // Back to the stored shortcut if nothing new was accepted.
        if HotkeyManager.shared.combo == nil { try? HotkeyManager.shared.register(AppSettings.shared.hotkey) }
    }

    func reset() {
        apply(.standard)
    }

    private func handle(_ event: NSEvent) {
        let flags = event.modifierFlags.intersection([.command, .shift, .option, .control])
        if event.keyCode == 53 && flags.isEmpty { stop(); return }      // Esc cancels
        guard let combo = KeyCombo.from(event) else { return }
        guard combo.isValidGlobalShortcut else {
            error = "Use at least ⌘, ⌃ or ⌥ together with a key."
            NSSound.beep()
            return
        }
        apply(combo)
    }

    private func apply(_ combo: KeyCombo) {
        do {
            try HotkeyManager.shared.register(combo)
            AppSettings.shared.hotkey = combo
            error = nil
            if recording {
                recording = false
                if let monitor { NSEvent.removeMonitor(monitor) }
                monitor = nil
            }
        } catch {
            self.error = error.localizedDescription
            NSSound.beep()
            if !recording { try? HotkeyManager.shared.register(AppSettings.shared.hotkey) }
        }
    }
}

private struct SettingsView: View {
    @ObservedObject var settings: AppSettings
    @ObservedObject var recorder: HotkeyRecorder
    @ObservedObject var permission: PermissionStatus
    @State private var loginStatus = SMAppService.mainApp.status

    private static let supported: [String] = {
        let all = TextRecognizer.supportedLanguages
        let preferred = TextRecognizer.Options.standard.languages.filter(all.contains)
        return preferred + all.filter { !preferred.contains($0) }
    }()

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            PanelTitleBar(symbol: "gearshape.fill", tint: settings.accentColor, title: "MacText", subtitle: "Settings")
            VStack(alignment: .leading, spacing: 14) {
                PanelCard {
                    row("Shortcut") {
                        Button(action: { recorder.recording ? recorder.stop() : recorder.start() }) {
                            Text(recorder.recording ? "Press a shortcut…" : settings.hotkey.displayString)
                                .font(.system(size: 12.5, weight: .medium).monospacedDigit())
                                .frame(minWidth: 130)
                        }
                        .controlSize(.large)
                        .help(recorder.recording ? "Esc cancels" : "Click, then press the new shortcut")
                        if settings.hotkey != .standard {
                            Button("Reset") { recorder.reset() }.controlSize(.small)
                        }
                    }
                    if let error = recorder.error {
                        Text(error).font(.system(size: 11.5)).foregroundStyle(Color(nsColor: .systemRed))
                    } else {
                        Text("Press the shortcut anywhere, then drag over the text — the same selection as ⇧⌘4. Esc cancels.")
                            .font(.system(size: 11.5)).foregroundStyle(.secondary)
                    }
                }
                PanelCard {
                    Toggle("Open at login", isOn: $settings.launchAtLogin)
                        .onChange(of: settings.launchAtLogin) { _, _ in loginStatus = SMAppService.mainApp.status }
                    if loginStatus == .requiresApproval {
                        HStack {
                            Text("Allow MacText under Login Items in System Settings.")
                                .font(.system(size: 11.5)).foregroundStyle(.secondary)
                            Button("Open") { SMAppService.openSystemSettingsLoginItems() }.controlSize(.small)
                        }
                    }
                    Toggle("Play sound when a scan fails", isOn: $settings.playSounds)
                }
                PanelCard {
                    Toggle("Detect language automatically", isOn: $settings.automaticLanguageDetection)
                    Text("Recognition languages").font(.system(size: 12, weight: .medium))
                    ScrollView(.vertical) {
                        LazyVGrid(columns: [GridItem(.flexible(), alignment: .leading), GridItem(.flexible(), alignment: .leading)], alignment: .leading, spacing: 6) {
                            ForEach(Self.supported, id: \.self) { code in
                                Toggle(Self.name(code), isOn: binding(code))
                                    .toggleStyle(.checkbox)
                                    .disabled(settings.languages == [code])
                            }
                        }
                    }
                    .frame(height: 118)
                }
                PanelCard {
                    HStack(spacing: 8) {
                        Image(systemName: permission.granted ? "checkmark.circle.fill" : "exclamationmark.circle.fill")
                            .foregroundStyle(permission.granted ? Color(nsColor: .systemGreen) : Color(nsColor: .systemOrange))
                        Text(permission.granted ? "Screen Recording allowed" : "Screen Recording not allowed")
                            .font(.system(size: 12.5, weight: .medium))
                        Spacer()
                        if !permission.granted {
                            Button("Open System Settings") { PermissionPrompt.shared.show() }.controlSize(.small)
                            Button("Restart") { Permissions.relaunch() }.controlSize(.small)
                        }
                    }
                }
                HStack(spacing: 10) {
                    Text("Version \(Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "–")")
                        .font(.system(size: 11.5)).foregroundStyle(.secondary)
                    Spacer()
                    Button("Quit MacText") { NSApp.terminate(nil) }
                        .controlSize(.large)
                    Button("Done") { SettingsWindow.shared.close() }
                        .keyboardShortcut(.defaultAction)
                        .buttonStyle(.borderedProminent)
                        .tint(settings.accentColor)
                        .controlSize(.large)
                }
            }
            .padding(.horizontal, 22)
            .padding(.top, 10)
            .padding(.bottom, 18)
        }
        .frame(width: 500)
        .background { PanelBackground() }
        .onReceive(Timer.publish(every: 1, on: .main, in: .common).autoconnect()) { _ in
            permission.refresh()
            loginStatus = SMAppService.mainApp.status
        }
    }

    private func row<Content: View>(_ title: String, @ViewBuilder content: () -> Content) -> some View {
        HStack(spacing: 10) {
            Text(title).font(.system(size: 12)).frame(width: 110, alignment: .leading)
            content()
            Spacer(minLength: 0)
        }
    }

    private func binding(_ code: String) -> Binding<Bool> {
        Binding(
            get: { settings.languages.contains(code) },
            set: { on in
                var list = settings.languages
                if on, !list.contains(code) { list.append(code) }
                if !on { list.removeAll { $0 == code } }
                if !list.isEmpty { settings.languages = Self.supported.filter(list.contains) }
            }
        )
    }

    static func name(_ code: String) -> String {
        Locale(identifier: "en").localizedString(forIdentifier: code) ?? code
    }
}
