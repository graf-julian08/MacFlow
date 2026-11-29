import AppKit
import ImageIO

/// Captures with Apple's own screenshot tool, so the selection is exactly
/// the macOS one (⇧⌘4): the system crosshair with coordinates, Space for
/// window mode, Esc to cancel, every display, Space and full-screen app.
///
/// `screencapture` cannot write to memory, so the image goes into a
/// private, per-capture folder inside the user's temporary directory
/// (readable only by the user), is read into memory as soon as the tool
/// exits and is deleted right away — the file exists only for a moment.
@MainActor
final class CaptureSession {

    struct Capture {
        let image: CGImage
        /// True when macOS put the image on the clipboard instead (the user
        /// held Control while selecting); the caller restores the clipboard.
        let viaClipboard: Bool
    }

    enum CaptureError: LocalizedError {
        case permissionDenied
        case failed(String)
        var errorDescription: String? {
            switch self {
            case .permissionDenied: return "MacText is not allowed to record the screen."
            case .failed(let message): return message
            }
        }
    }

    static let tool = URL(fileURLWithPath: "/usr/sbin/screencapture")
    static let folderPrefix = "MacText-capture-"

    private var process: Process?
    var isRunning: Bool { process?.isRunning ?? false }

    /// Apple's interactive selection. Returns nil when the user cancelled.
    func select(pasteboard: NSPasteboard = .general) async throws -> Capture? {
        // -i interactive (selection; Space toggles window mode), -o no
        // window shadow, -x silent, -r no DPI metadata, PNG is lossless.
        try await run(["-i", "-o", "-x", "-r", "-t", "png"], pasteboard: pasteboard)
    }

    /// Non-interactive capture of a rect in global top-left points (tests).
    func capture(_ rect: CGRect) async throws -> Capture? {
        let r = rect.integral
        return try await run(["-x", "-r", "-t", "png", "-R\(Int(r.minX)),\(Int(r.minY)),\(Int(r.width)),\(Int(r.height))"], pasteboard: nil)
    }

    /// Ends a running selection (hotkey pressed again, sleep, quit).
    func cancel() {
        guard let process, process.isRunning else { return }
        process.interrupt()
    }

    private func run(_ arguments: [String], pasteboard: NSPasteboard?) async throws -> Capture? {
        guard process == nil else { return nil }
        let folder = try Self.makePrivateFolder()
        defer { try? FileManager.default.removeItem(at: folder) }
        let file = folder.appendingPathComponent("capture.png")
        let changeCount = pasteboard?.changeCount

        let process = Process()
        process.executableURL = Self.tool
        process.arguments = arguments + [file.path]
        process.standardOutput = FileHandle.nullDevice
        let errors = Pipe()
        process.standardError = errors
        self.process = process
        defer { self.process = nil }

        let status: Int32 = try await withCheckedThrowingContinuation { continuation in
            process.terminationHandler = { continuation.resume(returning: $0.terminationStatus) }
            do {
                try process.run()
            } catch {
                process.terminationHandler = nil
                continuation.resume(throwing: CaptureError.failed("Could not start the screenshot tool: \(error.localizedDescription)"))
            }
        }

        // Read the file into memory, then delete it at once (the folder
        // follows in `defer`).
        if let data = try? Data(contentsOf: file) {
            try? FileManager.default.removeItem(at: file)
            guard let image = Self.decode(data) else { throw CaptureError.failed("The screenshot could not be read.") }
            return Capture(image: image, viaClipboard: false)
        }
        // Control held during the selection: macOS copied the image instead.
        if let pasteboard, let changeCount, pasteboard.changeCount != changeCount,
           let image = Self.image(from: pasteboard) {
            return Capture(image: image, viaClipboard: true)
        }
        let message = String(data: errors.fileHandleForReading.readDataToEndOfFile(), encoding: .utf8)?
            .trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if !message.isEmpty, status != 0, status != 1, status != 2 {
            NSLog("MacText: screencapture exited with \(status): \(message)")
        }
        return nil          // Esc, cancelled or nothing selected
    }

    // MARK: - Helpers

    /// A fresh folder only the user can read, inside the user's temporary
    /// directory (not synced, not backed up).
    static func makePrivateFolder() throws -> URL {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(folderPrefix + UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        return folder
    }

    /// Removes folders left behind if MacText was killed mid-capture.
    static func removeLeftovers() {
        let temp = FileManager.default.temporaryDirectory
        let items = (try? FileManager.default.contentsOfDirectory(at: temp, includingPropertiesForKeys: nil)) ?? []
        for item in items where item.lastPathComponent.hasPrefix(folderPrefix) {
            try? FileManager.default.removeItem(at: item)
        }
    }

    static func decode(_ data: Data) -> CGImage? {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil) else { return nil }
        return CGImageSourceCreateImageAtIndex(source, 0, [kCGImageSourceShouldCacheImmediately: true] as CFDictionary)
    }

    static func image(from pasteboard: NSPasteboard) -> CGImage? {
        for type in [NSPasteboard.PasteboardType.png, .tiff] {
            if let data = pasteboard.data(forType: type), let image = decode(data) { return image }
        }
        return nil
    }
}
