import AppKit
import SwiftUI

/// Explains the Screen Recording permission and links to System Settings.
/// macOS applies a new grant only to a freshly started process, so the
/// popup offers "Restart MacText" once the switch has been turned on.
@MainActor
final class PermissionPrompt: ObservableObject {

    static let shared = PermissionPrompt()

    @Published private(set) var granted = Permissions.hasScreenRecording
    private let presenter = GlassPanelController()
    private var requestedThisLaunch = false
    private var timer: Timer?

    private init() {
        presenter.onClose = { [weak self] in self?.stopPolling() }
    }

    func show() {
        // Registers MacText in the Screen Recording list (and shows the
        // system prompt the very first time).
        if !requestedThisLaunch {
            requestedThisLaunch = true
            Permissions.requestScreenRecording()
        }
        granted = Permissions.hasScreenRecording
        presenter.show(PermissionView(prompt: self), resizable: false)
        startPolling()
    }

    func close() { presenter.close(restoreFocus: true) }

    func openSettings() { Permissions.openScreenRecordingSettings() }

    func restart() { Permissions.relaunch() }

    private func startPolling() {
        timer?.invalidate()
        let timer = Timer(timeInterval: 1, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.granted = Permissions.hasScreenRecording }
        }
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }

    private func stopPolling() {
        timer?.invalidate()
        timer = nil
    }
}

private struct PermissionView: View {
    @ObservedObject var prompt: PermissionPrompt

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            PanelTitleBar(symbol: "rectangle.dashed.badge.record", tint: AppSettings.shared.accentColor,
                          title: "Screen Recording", subtitle: "MacText")
            VStack(alignment: .leading, spacing: 14) {
                Text("MacText reads text from the area you select with Apple's screenshot selection. macOS asks for the Screen Recording permission for this. Images are deleted right after recognition and never leave your Mac.")
                    .font(.system(size: 12.5))
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
                VStack(alignment: .leading, spacing: 8) {
                    step(1, "Click “Open System Settings”.")
                    step(2, "Turn on MacText under Screen & System Audio Recording.")
                    step(3, "Click “Restart MacText”.")
                }
                HStack(spacing: 8) {
                    Image(systemName: prompt.granted ? "checkmark.circle.fill" : "circle.dashed")
                        .foregroundStyle(prompt.granted ? Color(nsColor: .systemGreen) : .secondary)
                    Text(prompt.granted ? "Permission granted" : "Permission not granted yet")
                        .font(.system(size: 12, weight: .medium))
                }
                PanelFooter(leading: {
                    Button("Restart MacText") { prompt.restart() }
                        .controlSize(.large)
                }, cancelTitle: "Later", primaryTitle: "Open System Settings",
                   onCancel: { prompt.close() }, onPrimary: { prompt.openSettings() })
            }
            .padding(.horizontal, 22)
            .padding(.top, 10)
            .padding(.bottom, 18)
        }
        .frame(width: 460)
        .background { PanelBackground() }
    }

    private func step(_ n: Int, _ text: String) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 10) {
            Text("\(n)")
                .font(.system(size: 11, weight: .bold))
                .foregroundStyle(.white)
                .frame(width: 18, height: 18)
                .background(Circle().fill(AppSettings.shared.accentColor))
            Text(text).font(.system(size: 12.5))
        }
    }
}
