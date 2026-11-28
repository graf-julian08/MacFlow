import AppKit
import ScreenCaptureKit

/// One finished scan, kept in memory only (never written to disk).
struct Scan: Identifiable, Sendable {
    var id = UUID()
    let date: Date
    var result: OCRResult
    var formatted: FormattedText
    /// Text that was put on the clipboard (nil when nothing was copied).
    let copiedText: String?
}

/// In-memory history of the most recent scans.
@MainActor
final class ScanHistory: ObservableObject {
    @Published private(set) var scans: [Scan] = []
    let limit: Int

    init(limit: Int) { self.limit = max(1, limit) }

    func add(_ scan: Scan) {
        scans.insert(scan, at: 0)
        if scans.count > limit { scans.removeLast(scans.count - limit) }
    }

    /// Replaces a scan with an enriched version (same id), if still kept.
    func replace(_ scan: Scan) {
        if let index = scans.firstIndex(where: { $0.id == scan.id }) { scans[index] = scan }
    }

    func scan(id: UUID) -> Scan? { scans.first { $0.id == id } }

    func clear() { scans.removeAll() }
}

/// Drives one capture: hotkey → selection → capture → OCR → clipboard → HUD.
@MainActor
final class ScanCoordinator: ObservableObject {

    enum State: Equatable { case idle, selecting, scanning }

    static let shared = ScanCoordinator()

    private(set) var state: State = .idle
    let history = ScanHistory(limit: AppSettings.shared.historySize)

    /// Clipboard content from before the most recent copy by MacText.
    @Published private(set) var previousClipboard: ClipboardSnapshot?
    /// changeCount right after MacText wrote to the clipboard; lets the
    /// panel tell whether someone else has changed it since.
    private(set) var ownChangeCount: Int?

    private let overlay = SelectionOverlay()
    private var content: Task<SCShareableContent, Error>?
    private var scanTask: Task<Void, Never>?
    private var enrichTask: Task<Void, Never>?
    private var hudID: UUID?

    var onShowResult: ((Scan) -> Void)?
    /// Called when background document analysis improved a scan.
    var onScanUpdated: ((Scan) -> Void)?
    var onOpenSettings: (() -> Void)?

    private init() {
        overlay.onFinish = { [weak self] selection in self?.selectionFinished(selection) }
    }

    // MARK: - Trigger

    func hotkeyPressed() {
        switch state {
        case .idle: beginSelection()
        case .selecting: overlay.cancel()          // pressing again cancels
        case .scanning: break                      // one scan at a time
        }
    }

    func beginSelection() {
        guard state == .idle else { return }
        guard Permissions.hasScreenRecording else {
            PermissionPrompt.shared.show()
            return
        }
        state = .selecting
        enrichTask?.cancel()
        HUDController.shared.removeAll()
        content = ScreenCapturer.prefetchContent()
        overlay.begin()
    }

    /// Cancels whatever is running (sleep, display changes, quit).
    func cancelAll() {
        if overlay.isActive { overlay.cancel() }
        scanTask?.cancel()
    }

    // MARK: - Pipeline

    private func selectionFinished(_ selection: SelectionOverlay.Selection?) {
        guard state == .selecting else { return }
        guard let selection, let content else {
            self.content?.cancel()
            self.content = nil
            state = .idle
            return
        }
        self.content = nil
        state = .scanning
        let options = AppSettings.shared.recognitionOptions
        let id = HUDController.shared.begin("Recognizing text…", symbol: "text.viewfinder") { [weak self] in
            self?.scanTask?.cancel()
        }
        hudID = id

        scanTask = Task { [weak self] in
            do {
                // Critical path: capture → text → clipboard. MacText's own
                // windows are excluded by the filter, so no waiting here.
                let image = try await ScreenCapturer.capture(selection.rect, on: selection.screen, content: content)
                try Task.checkCancellation()
                let result = try await TextRecognizer.recognize(image, options: options)
                try Task.checkCancellation()
                self?.finish(result: result, formatted: TextFormatter.format(result), image: image, options: options, hud: id)
            } catch is CancellationError {
                self?.finishCancelled(hud: id)
            } catch ScreenCapturer.CaptureError.permissionDenied {
                self?.finishFailed(hud: id, permission: true, message: nil)
            } catch {
                if Task.isCancelled { self?.finishCancelled(hud: id) } else { self?.finishFailed(hud: id, permission: false, message: error.localizedDescription) }
            }
        }
    }

    private func finish(result: OCRResult, formatted: FormattedText, image: CGImage, options: TextRecognizer.Options, hud: UUID) {
        defer { reset() }
        let text = formatted.plain
        let codes = result.codes.map(\.payload)

        if result.hasText, !text.isEmpty {
            copy(text)
            let scan = Scan(date: Date(), result: result, formatted: formatted, copiedText: text)
            history.add(scan)
            HUDController.shared.succeed(hud, title: "Text copied", detail: Self.summary(text),
                                         action: HUDAction(title: "Show") { [weak self] in self?.show(scan) })
            enrich(scan, image: image, options: options)
        } else if !codes.isEmpty {
            let payload = codes.joined(separator: "\n")
            copy(payload)
            let scan = Scan(date: Date(), result: result, formatted: formatted, copiedText: payload)
            history.add(scan)
            HUDController.shared.succeed(hud, title: codes.count == 1 ? "Code copied" : "\(codes.count) codes copied",
                                         detail: Self.summary(payload),
                                         action: HUDAction(title: "Show") { [weak self] in self?.show(scan) })
        } else {
            // Clipboard stays untouched.
            HUDController.shared.info(hud, title: "No text found", detail: "The clipboard was not changed.", symbol: "text.magnifyingglass")
        }
    }

    /// Opens the newest version of a scan (it may have been enriched).
    private func show(_ scan: Scan) {
        onShowResult?(history.scan(id: scan.id) ?? scan)
    }

    /// Document analysis (tables, lists, title) after the text is already
    /// on the clipboard. Only the result panel's modes use it.
    private func enrich(_ scan: Scan, image: CGImage, options: TextRecognizer.Options) {
        enrichTask?.cancel()
        // Not detached: cancelling enrichTask (a new scan starts) also
        // cancels Vision. The nonisolated call runs off the main thread.
        enrichTask = Task(priority: .utility) { [weak self] in
            let structure = await TextRecognizer.structure(image, options: options)
            guard let structure, !Task.isCancelled, let self else { return }
            var enriched = self.history.scan(id: scan.id) ?? scan
            enriched.result.structure = structure
            enriched.formatted = TextFormatter.format(enriched.result)
            guard enriched.formatted != scan.formatted else { return }
            self.history.replace(enriched)
            self.onScanUpdated?(enriched)
        }
    }

    private func copy(_ text: String) {
        let pasteboard = NSPasteboard.general
        // Only back up content that is not MacText's own earlier result, so
        // "Restore" always returns to what the user had before scanning.
        if ownChangeCount != pasteboard.changeCount || previousClipboard == nil {
            previousClipboard = Clipboard.snapshot(pasteboard)
        }
        Clipboard.write(text, to: pasteboard)
        ownChangeCount = pasteboard.changeCount
    }

    private func finishCancelled(hud: UUID) {
        HUDController.shared.cancelled(hud)
        reset()
    }

    private func finishFailed(hud: UUID, permission: Bool, message: String?) {
        if permission {
            HUDController.shared.fail(hud, title: "Screen Recording needed", detail: "Allow MacText in System Settings, then restart it.",
                                      action: HUDAction(title: "Open") { PermissionPrompt.shared.show() })
        } else {
            HUDController.shared.fail(hud, title: "Scan failed", detail: message)
        }
        reset()
    }

    private func reset() {
        scanTask = nil
        hudID = nil
        state = .idle
    }

    // MARK: - Clipboard restore

    var canRestoreClipboard: Bool { previousClipboard != nil }

    @discardableResult
    func restorePreviousClipboard() -> Bool {
        guard let previousClipboard else { return false }
        let ok = Clipboard.restore(previousClipboard)
        self.previousClipboard = nil
        ownChangeCount = nil
        return ok
    }

    /// Copies text from the panel; keeps the original backup.
    func copyFromPanel(_ text: String) {
        copy(text)
    }

    static func summary(_ text: String) -> String {
        let words = text.split { $0.isWhitespace || $0.isNewline }.count
        let lines = text.split(separator: "\n", omittingEmptySubsequences: true).count
        let first = text.split(separator: "\n").first.map(String.init)?.trimmingCharacters(in: .whitespaces) ?? ""
        let counts = "\(words) \(words == 1 ? "word" : "words") · \(lines) \(lines == 1 ? "line" : "lines")"
        return first.isEmpty ? counts : "\(counts) — \(first)"
    }
}
