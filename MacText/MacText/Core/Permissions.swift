import AppKit
import CoreGraphics

/// Screen Recording permission (TCC). Bound to the code signature, so
/// MacText is always signed with the same identity.
enum Permissions {

    static var hasScreenRecording: Bool { CGPreflightScreenCaptureAccess() }

    /// Shows the system prompt once (macOS remembers the answer). Returns the
    /// current state; a fresh grant often needs a relaunch to take effect.
    @discardableResult
    static func requestScreenRecording() -> Bool { CGRequestScreenCaptureAccess() }

    static func openScreenRecordingSettings() {
        let urls = [
            "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension?Privacy_ScreenCapture",
            "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture",
        ]
        for string in urls {
            if let url = URL(string: string), NSWorkspace.shared.open(url) { return }
        }
    }

    /// Relaunches MacText once this instance has quit (macOS applies a new
    /// Screen Recording grant only to newly started processes).
    static func relaunch() {
        let path = Bundle.main.bundlePath
        let pid = String(ProcessInfo.processInfo.processIdentifier)
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/bin/sh")
        // Arguments are passed as $0/$1, never interpolated into the script.
        task.arguments = ["-c", "while /bin/kill -0 \"$1\" 2>/dev/null; do /bin/sleep 0.1; done; /usr/bin/open \"$0\"", path, pid]
        do {
            try task.run()
            NSApp.terminate(nil)
        } catch {
            NSLog("MacText: relaunch failed: \(error.localizedDescription)")
        }
    }
}
