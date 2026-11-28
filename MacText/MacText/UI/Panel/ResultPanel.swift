import AppKit
import SwiftUI
import Translation

/// State of the "Show" panel: one scan, the chosen mode and the user's edits.
@MainActor
final class ResultModel: ObservableObject {

    @Published private(set) var scan: Scan?
    @Published var mode: TextMode = .plain { didSet { if mode != oldValue { loadText() } } }
    @Published var tableStyle: TableStyle = .tsv { didSet { if tableStyle != oldValue { loadText() } } }
    @Published var text = "" { didSet { if text != oldValue { textChanged() } } }
    @Published private(set) var detected: [DetectedItem] = []
    @Published private(set) var status: String?
    @Published var showTranslation = false

    /// Edits per mode, so switching modes never loses typed changes.
    private var edits: [String: String] = [:]
    private var loading = false
    private var statusTask: Task<Void, Never>?
    weak var textView: NSTextView?

    var availableModes: [TextMode] { scan?.formatted.availableModes ?? [.plain] }
    var codes: [OCRCode] { scan?.result.codes ?? [] }
    private var key: String { mode == .table ? "table." + tableStyle.rawValue : mode.rawValue }
    var isEdited: Bool { edits[key] != nil }

    func load(_ scan: Scan) {
        self.scan = scan
        edits = [:]
        loading = true
        mode = .plain
        tableStyle = .tsv
        loading = false
        loadText()
    }

    /// Background document analysis finished for this scan: new modes may
    /// appear; the current text is refreshed unless the user edited it.
    func update(_ newer: Scan) {
        guard newer.id == scan?.id else { return }
        scan = newer
        if !availableModes.contains(mode) { mode = .plain }
        if edits[key] == nil { loadText() }
    }

    private func loadText() {
        guard let scan else { return }
        loading = true
        text = edits[key] ?? scan.formatted.text(for: mode, tableStyle: tableStyle)
        loading = false
        detected = DataDetection.items(in: text)
    }

    private func textChanged() {
        guard !loading, let scan else { return }
        let original = scan.formatted.text(for: mode, tableStyle: tableStyle)
        edits[key] = text == original ? nil : text
        detected = DataDetection.items(in: text)
    }

    func revert() {
        edits[key] = nil
        loadText()
    }

    func cycleMode(by step: Int) {
        let modes = availableModes
        guard let index = modes.firstIndex(of: mode), modes.count > 1 else { return }
        mode = modes[(index + step + modes.count) % modes.count]
    }

    func selectMode(at index: Int) {
        let modes = availableModes
        if modes.indices.contains(index) { mode = modes[index] }
    }

    // MARK: Actions

    func copyAll() { copy(text, label: "Text copied") }

    func copy(_ value: String, label: String = "Copied") {
        guard !value.isEmpty else { return }
        ScanCoordinator.shared.copyFromPanel(value)
        flash(label)
    }

    func restoreClipboard() {
        flash(ScanCoordinator.shared.restorePreviousClipboard() ? "Previous clipboard restored" : "Nothing to restore")
    }

    func open(_ url: URL) { NSWorkspace.shared.open(url) }

    private func flash(_ message: String) {
        statusTask?.cancel()
        status = message
        statusTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 1_800_000_000)
            guard !Task.isCancelled else { return }
            self?.status = nil
        }
    }
}

/// Opens the result panel and handles its keyboard shortcuts.
@MainActor
final class ResultPanelController {

    static let shared = ResultPanelController()

    let model = ResultModel()
    private let presenter = GlassPanelController()
    private var monitor: Any?

    private init() {
        presenter.onClose = { [weak self] in self?.removeMonitor() }
    }

    var isPresenting: Bool { presenter.isPresenting }

    func show(_ scan: Scan) {
        model.load(scan)
        presenter.show(ResultView(model: model, history: ScanCoordinator.shared.history, coordinator: .shared), resizable: true, autosaveName: "MacTextResultPanel")
        installMonitor()
    }

    func close() { presenter.close(restoreFocus: true) }

    func scanUpdated(_ scan: Scan) {
        if presenter.isPresenting { model.update(scan) }
    }

    private func installMonitor() {
        guard monitor == nil else { return }
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard let self, let panel = self.presenter.panel, event.window === panel else { return event }
            return self.handle(event) ? nil : event
        }
    }

    private func removeMonitor() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
    }

    /// Returns true when the event was consumed.
    private func handle(_ event: NSEvent) -> Bool {
        let flags = event.modifierFlags.intersection([.command, .shift, .option, .control])
        let editing = model.textView.map { presenter.panel?.firstResponder === $0 } ?? false
        let key = event.charactersIgnoringModifiers?.lowercased() ?? ""

        switch (event.keyCode, flags) {
        case (53, []):                                    // Esc
            close(); return true
        case (48, []), (48, [.control]):                  // Tab, ⌃Tab
            model.cycleMode(by: 1); return true
        case (48, [.shift]), (48, [.control, .shift]):    // ⇧Tab, ⌃⇧Tab
            model.cycleMode(by: -1); return true
        case (123, []) where !editing:                    // ←
            model.cycleMode(by: -1); return true
        case (124, []) where !editing:                    // →
            model.cycleMode(by: 1); return true
        case (36, [.command]), (76, [.command]):          // ⌘↩ copy and close
            model.copyAll(); close(); return true
        default:
            break
        }
        if flags == [.command] {
            if key == "c" {
                // A selection in the editor copies normally; otherwise ⌘C
                // copies the whole text of the current mode.
                if editing, let tv = model.textView, tv.selectedRange().length > 0 { return false }
                model.copyAll(); return true
            }
            if let digit = Int(key), (1...5).contains(digit) {
                model.selectMode(at: digit - 1); return true
            }
            if key == "w" { close(); return true }
        }
        return false
    }
}

// MARK: - View

private struct ResultView: View {
    @ObservedObject var model: ResultModel
    @ObservedObject var history: ScanHistory
    @ObservedObject var coordinator: ScanCoordinator

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            PanelTitleBar(symbol: "text.viewfinder", tint: AppSettings.shared.accentColor, title: "Recognized Text", subtitle: subtitle) {
                historyMenu
            }
            VStack(alignment: .leading, spacing: 12) {
                modeBar
                editor
                if !model.detected.isEmpty || !model.codes.isEmpty { detectedSection }
                Text("Plain text only — fonts, colours and bold or italic styles are not recognised.")
                    .font(.system(size: 11))
                    .foregroundStyle(.tertiary)
                footer
            }
            .padding(.horizontal, 22)
            .padding(.top, 10)
            .padding(.bottom, 18)
            .frame(maxHeight: .infinity, alignment: .top)
        }
        .frame(minWidth: 640, idealWidth: 680, maxWidth: .infinity, minHeight: 480, idealHeight: 560, maxHeight: .infinity, alignment: .top)
        .background { PanelBackground() }
        .translationPresentation(isPresented: $model.showTranslation, text: model.text) { translated in
            model.text = translated
        }
    }

    private var subtitle: String {
        guard let scan = model.scan else { return "" }
        let time = scan.date.formatted(date: .omitted, time: .shortened)
        return "\(time) · " + ScanCoordinator.summary(model.text).components(separatedBy: " — ").first!
    }

    // MARK: Mode bar

    private var modeBar: some View {
        HStack(spacing: 10) {
            Picker("Mode", selection: $model.mode) {
                ForEach(model.availableModes) { Text($0.title).tag($0) }
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .fixedSize()
            .help("Tab or ←/→ switches the mode, ⌘1–⌘5 picks one")
            if model.mode == .table {
                Picker("Format", selection: $model.tableStyle) {
                    ForEach(TableStyle.allCases) { Text($0.title).tag($0) }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .fixedSize()
            }
            Spacer(minLength: 8)
            if model.isEdited {
                Button("Revert") { model.revert() }
                    .controlSize(.small)
                    .help("Undo your edits in this mode")
            }
            Button { model.showTranslation = true } label: {
                Label("Translate", systemImage: "translate")
            }
            .controlSize(.small)
            .disabled(model.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            .help("Translate with Apple's on-device Translation")
        }
    }

    // MARK: Editor

    private var editor: some View {
        ResultTextEditor(text: $model.text,
                         monospaced: model.mode == .layout || (model.mode == .table && model.tableStyle == .tsv),
                         wraps: !(model.mode == .layout || model.mode == .table),
                         register: { [weak model] in model?.textView = $0 })
            .overlay {
                if model.text.isEmpty {
                    Text(model.codes.isEmpty ? "No text" : "No text — only codes were found.")
                        .font(.system(size: 12.5))
                        .foregroundStyle(.secondary)
                        .allowsHitTesting(false)
                }
            }
            .frame(minHeight: 220, maxHeight: .infinity)
            .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Color.primary.opacity(0.05)))
            .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
    }

    // MARK: Detected items

    private var detectedSection: some View {
        PanelCard {
            ScrollView(.vertical) {
                VStack(alignment: .leading, spacing: 6) {
                    ForEach(model.detected) { item in
                        row(symbol: item.symbol, text: item.text) {
                            if let url = item.url {
                                Button(item.openTitle) { model.open(url) }.controlSize(.small)
                            }
                            Button("Copy") { model.copy(item.text) }.controlSize(.small)
                        }
                    }
                    ForEach(model.codes) { code in
                        row(symbol: code.symbology.hasPrefix("QR") ? "qrcode" : "barcode", text: code.payload, caption: code.symbology) {
                            if let url = URL(string: code.payload), let scheme = url.scheme?.lowercased(), ["http", "https", "mailto", "tel"].contains(scheme) {
                                Button("Open") { model.open(url) }.controlSize(.small)
                            }
                            Button("Copy") { model.copy(code.payload) }.controlSize(.small)
                        }
                    }
                }
            }
            .frame(maxHeight: 132)
        }
    }

    private func row<Buttons: View>(symbol: String, text: String, caption: String? = nil, @ViewBuilder buttons: () -> Buttons) -> some View {
        HStack(spacing: 10) {
            Image(systemName: symbol)
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(AppSettings.shared.accentColor)
                .frame(width: 18)
            Text(text)
                .font(.system(size: 12.5))
                .lineLimit(1)
                .truncationMode(.middle)
                .textSelection(.enabled)
            if let caption {
                Text(caption).font(.system(size: 11)).foregroundStyle(.secondary)
            }
            Spacer(minLength: 8)
            buttons()
        }
    }

    // MARK: History

    private var historyMenu: some View {
        Menu {
            if history.scans.isEmpty {
                Text("No scans yet")
            } else {
                ForEach(history.scans) { scan in
                    Button(Self.historyTitle(scan)) { ResultPanelController.shared.show(scan) }
                }
                Divider()
                Button("Clear History") { history.clear() }
            }
        } label: {
            Image(systemName: "clock.arrow.circlepath")
        }
        .menuStyle(.borderlessButton)
        .menuIndicator(.hidden)
        .fixedSize()
        .help("Recent scans (kept in memory until MacText quits)")
    }

    static func historyTitle(_ scan: Scan) -> String {
        let time = scan.date.formatted(date: .omitted, time: .shortened)
        let source = scan.copiedText ?? scan.formatted.plain
        let first = source.split(separator: "\n").first.map(String.init) ?? ""
        let short = first.count > 48 ? String(first.prefix(47)) + "…" : first
        return "\(time) — \(short.isEmpty ? "(empty)" : short)"
    }

    // MARK: Footer

    private var footer: some View {
        HStack(spacing: 10) {
            Button("Restore Previous Clipboard") { model.restoreClipboard() }
                .controlSize(.large)
                .disabled(!coordinator.canRestoreClipboard)
                .help("Puts back what was on the clipboard before MacText copied")
            if let status = model.status {
                Label(status, systemImage: "checkmark")
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
                    .transition(.opacity)
            }
            Spacer()
            Button("Close") { ResultPanelController.shared.close() }
                .controlSize(.large)
            Button("Copy") { model.copyAll() }
                .buttonStyle(.borderedProminent)
                .tint(AppSettings.shared.accentColor)
                .controlSize(.large)
                .disabled(model.text.isEmpty)
                .help("Copy all text (⌘C, or ⌘↩ to copy and close)")
        }
        .animation(.easeOut(duration: 0.18), value: model.status)
    }
}

// MARK: - Text editor

/// Plain-text NSTextView: no smart quotes, dashes or spelling replacement,
/// so the recognised text is never altered behind the user's back.
private struct ResultTextEditor: NSViewRepresentable {
    @Binding var text: String
    var monospaced: Bool
    var wraps: Bool
    var register: (NSTextView) -> Void

    func makeCoordinator() -> Coordinator { Coordinator(self) }

    func makeNSView(context: Context) -> NSScrollView {
        let scroll = NSScrollView()
        scroll.drawsBackground = false
        scroll.borderType = .noBorder
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true

        let textView = NSTextView(frame: .zero)
        textView.isRichText = false
        textView.importsGraphics = false
        textView.allowsUndo = true
        textView.isEditable = true
        textView.isSelectable = true
        textView.usesFindBar = true
        textView.isIncrementalSearchingEnabled = true
        textView.isAutomaticQuoteSubstitutionEnabled = false
        textView.isAutomaticDashSubstitutionEnabled = false
        textView.isAutomaticTextReplacementEnabled = false
        textView.isAutomaticSpellingCorrectionEnabled = false
        textView.isAutomaticLinkDetectionEnabled = false
        textView.isAutomaticDataDetectionEnabled = false
        textView.isContinuousSpellCheckingEnabled = false
        textView.smartInsertDeleteEnabled = false
        textView.drawsBackground = false
        textView.textContainerInset = NSSize(width: 10, height: 10)
        textView.minSize = .zero
        textView.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        textView.isVerticallyResizable = true
        textView.autoresizingMask = [.width]
        textView.delegate = context.coordinator
        textView.string = text
        scroll.documentView = textView
        apply(to: textView, in: scroll)
        register(textView)
        return scroll
    }

    func updateNSView(_ scroll: NSScrollView, context: Context) {
        context.coordinator.parent = self
        guard let textView = scroll.documentView as? NSTextView else { return }
        if textView.string != text {
            let selection = textView.selectedRanges
            // Undo steps refer to the old text; never replay them on new text.
            textView.undoManager?.removeAllActions(withTarget: textView.textStorage as Any)
            textView.undoManager?.removeAllActions(withTarget: textView)
            textView.string = text
            let length = (text as NSString).length
            textView.selectedRanges = selection.compactMap { value in
                let r = value.rangeValue
                return r.location <= length ? NSValue(range: NSRange(location: r.location, length: min(r.length, length - r.location))) : nil
            }.ifEmpty([NSValue(range: NSRange(location: 0, length: 0))])
        }
        apply(to: textView, in: scroll)
    }

    private func apply(to textView: NSTextView, in scroll: NSScrollView) {
        let font = monospaced ? NSFont.monospacedSystemFont(ofSize: 12.5, weight: .regular) : NSFont.systemFont(ofSize: 13)
        if textView.font != font { textView.font = font }
        textView.textColor = .labelColor
        guard let container = textView.textContainer else { return }
        if wraps {
            scroll.hasHorizontalScroller = false
            textView.isHorizontallyResizable = false
            container.widthTracksTextView = true
            container.containerSize = NSSize(width: scroll.contentSize.width, height: CGFloat.greatestFiniteMagnitude)
            textView.frame.size.width = scroll.contentSize.width
        } else {
            scroll.hasHorizontalScroller = true
            textView.isHorizontallyResizable = true
            container.widthTracksTextView = false
            container.containerSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        }
    }

    final class Coordinator: NSObject, NSTextViewDelegate {
        var parent: ResultTextEditor
        init(_ parent: ResultTextEditor) { self.parent = parent }
        func textDidChange(_ notification: Notification) {
            guard let textView = notification.object as? NSTextView else { return }
            parent.text = textView.string
        }
    }
}

private extension Array {
    func ifEmpty(_ fallback: [Element]) -> [Element] { isEmpty ? fallback : self }
}
