import AppKit

/// Full-screen selection on every display, like macOS screenshots (⇧⌘4):
/// the system crosshair, no dimming, a grey selection with its pixel size.
/// Esc or a right-click cancels.
@MainActor
final class SelectionOverlay {

    struct Selection {
        let rect: CGRect      // global AppKit coordinates
        let screen: NSScreen
    }

    var onFinish: ((Selection?) -> Void)?
    private var windows: [OverlayWindow] = []
    private var previousApp: NSRunningApplication?
    private(set) var isActive = false

    /// Selections smaller than this (in points) count as a click: cancel.
    nonisolated static let minimumSide: CGFloat = 3

    func begin() {
        guard !isActive else { return }
        isActive = true
        let front = NSWorkspace.shared.frontmostApplication
        if front?.processIdentifier != ProcessInfo.processInfo.processIdentifier { previousApp = front }
        for screen in NSScreen.screens {
            let window = OverlayWindow(screen: screen)
            let view = OverlayView(frame: NSRect(origin: .zero, size: screen.frame.size), screen: screen)
            view.onComplete = { [weak self] rect in self?.complete(rect, screen: screen) }
            view.onCancel = { [weak self] in self?.finish(nil) }
            window.contentView = view
            windows.append(window)
        }
        // Active app so Esc reaches us; the overlay joins every Space and
        // full-screen app, so activation never switches Spaces.
        NSApp.activate(ignoringOtherApps: true)
        for window in windows { window.orderFrontRegardless() }
        let mouse = NSEvent.mouseLocation
        let target = windows.first { NSMouseInRect(mouse, $0.frame, false) } ?? windows.first
        target?.makeKey()
        target?.makeFirstResponder(target?.contentView)
        ScreenshotCursor.shared.set()
        // Activation finishes asynchronously and may reset the cursor once.
        DispatchQueue.main.async { [weak self] in
            guard let self, self.isActive else { return }
            self.windows.forEach { $0.invalidateCursorRects(for: $0.contentView!) }
            ScreenshotCursor.shared.set()
        }
    }

    func cancel() { finish(nil) }

    private func complete(_ rect: CGRect, screen: NSScreen) {
        guard rect.width >= Self.minimumSide, rect.height >= Self.minimumSide else { finish(nil); return }
        finish(Selection(rect: rect, screen: screen))
    }

    private func finish(_ selection: Selection?) {
        guard isActive else { return }
        isActive = false
        for window in windows { window.orderOut(nil) }
        windows.removeAll()
        NSCursor.arrow.set()
        if let previousApp, !previousApp.isTerminated { previousApp.activate() }
        previousApp = nil
        onFinish?(selection)
    }
}

final class OverlayWindow: NSWindow {
    init(screen: NSScreen) {
        super.init(contentRect: screen.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        setFrame(screen.frame, display: false)
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        level = .screenSaver
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        ignoresMouseEvents = false
        acceptsMouseMovedEvents = true
        isReleasedWhenClosed = false
        animationBehavior = .none
    }
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
    var overlayView: OverlayView? { contentView as? OverlayView }
}

/// The crosshair macOS itself shows for ⇧⌘4 screenshots, loaded from the
/// system's cursor resources; the standard crosshair if it is missing.
enum ScreenshotCursor {
    static let shared: NSCursor = {
        let base = "/System/Library/Frameworks/ApplicationServices.framework/Versions/A/Frameworks/HIServices.framework/Versions/A/Resources/cursors/screenshotselection"
        guard let image = NSImage(contentsOfFile: base + "/cursor.pdf"), image.size.width > 0 else { return .crosshair }
        let info = NSDictionary(contentsOfFile: base + "/info.plist")
        let x = (info?["hotx"] as? NSNumber)?.doubleValue ?? Double(image.size.width / 2 - 1)
        let y = (info?["hoty"] as? NSNumber)?.doubleValue ?? Double(image.size.height / 2 - 1)
        return NSCursor(image: image, hotSpot: NSPoint(x: x, y: y))
    }()

    static var isSystemCursor: Bool { shared !== NSCursor.crosshair }
}

/// Selection surface in the style of macOS screenshots: the screen is not
/// dimmed and nothing is drawn until the user drags; then a translucent
/// grey rectangle with its size next to the crosshair.
final class OverlayView: NSView {
    var onComplete: ((CGRect) -> Void)?
    var onCancel: (() -> Void)?

    private let screen: NSScreen
    private var start: CGPoint?       // view coordinates
    private var current: CGPoint?

    init(frame: NSRect, screen: NSScreen) {
        self.screen = screen
        super.init(frame: frame)
        wantsLayer = true
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .activeAlways, .inVisibleRect, .cursorUpdate], owner: self))
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) is not used") }

    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func resetCursorRects() { addCursorRect(bounds, cursor: ScreenshotCursor.shared) }
    override func cursorUpdate(with event: NSEvent) { ScreenshotCursor.shared.set() }


    private var selectionRect: CGRect? {
        guard let start, let current else { return nil }
        return Geometry.selection(from: start, to: current, clampedTo: bounds)
    }

    // MARK: Events

    override func mouseMoved(with event: NSEvent) {
        ScreenshotCursor.shared.set()
    }

    override func mouseDown(with event: NSEvent) {
        window?.makeKey()
        ScreenshotCursor.shared.set()
        start = convert(event.locationInWindow, from: nil)
        current = start
        needsDisplay = true
    }

    override func mouseDragged(with event: NSEvent) {
        guard start != nil else { return }
        current = convert(event.locationInWindow, from: nil)
        ScreenshotCursor.shared.set()
        needsDisplay = true
    }

    override func mouseUp(with event: NSEvent) {
        guard start != nil else { return }
        current = convert(event.locationInWindow, from: nil)
        let rect = selectionRect ?? .zero
        start = nil
        current = nil
        needsDisplay = true
        // View coordinates → global screen coordinates.
        let global = CGRect(x: rect.minX + screen.frame.minX, y: rect.minY + screen.frame.minY, width: rect.width, height: rect.height)
        onComplete?(global)
    }

    override func rightMouseDown(with event: NSEvent) { onCancel?() }

    override func keyDown(with event: NSEvent) {
        if event.keyCode == 53 { onCancel?() } else { super.keyDown(with: event) }
    }

    override func cancelOperation(_ sender: Any?) { onCancel?() }

    // MARK: Drawing

    /// Alpha of the invisible surface: 1/255 is the smallest value the
    /// window server treats as "hit", so clicks never fall through to the
    /// app below, while the screen looks exactly as before.
    static let surfaceAlpha: CGFloat = 1.0 / 255.0

    override func draw(_ dirtyRect: NSRect) {
        guard let ctx = NSGraphicsContext.current?.cgContext else { return }
        ctx.clear(dirtyRect)
        ctx.setFillColor(NSColor.black.withAlphaComponent(Self.surfaceAlpha).cgColor)
        ctx.fill(dirtyRect)
        guard let rect = selectionRect, rect.width > 0 || rect.height > 0 else { return }
        // Translucent grey area, like the system's screenshot selection.
        ctx.setFillColor(NSColor(white: 0.5, alpha: 0.28).cgColor)
        ctx.fill(rect)
        ctx.setStrokeColor(NSColor(white: 0.25, alpha: 0.45).cgColor)
        ctx.setLineWidth(1 / max(1, screen.backingScaleFactor))
        ctx.stroke(rect.insetBy(dx: 0.25, dy: 0.25))
        if let current { drawSize(of: rect, at: current) }
    }

    /// Width and height in pixels, stacked to the lower right of the
    /// crosshair (flipped at screen edges), white with a soft shadow.
    private func drawSize(of rect: CGRect, at point: CGPoint) {
        let (w, h) = Geometry.pixelSize(rect, scale: screen.backingScaleFactor)
        let shadow = NSShadow()
        shadow.shadowColor = NSColor.black.withAlphaComponent(0.75)
        shadow.shadowBlurRadius = 2
        shadow.shadowOffset = NSSize(width: 0, height: -0.5)
        let attributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedDigitSystemFont(ofSize: 11, weight: .medium),
            .foregroundColor: NSColor.white,
            .shadow: shadow,
        ]
        let lines = ["\(w)", "\(h)"].map { NSAttributedString(string: $0, attributes: attributes) }
        let width = lines.map { $0.size().width }.max() ?? 0
        let lineHeight = lines[0].size().height
        let height = lineHeight * 2
        var origin = CGPoint(x: point.x + 12, y: point.y - 14 - height)
        if origin.x + width > bounds.maxX - 4 { origin.x = point.x - 12 - width }
        if origin.y < bounds.minY + 4 { origin.y = point.y + 14 }
        lines[0].draw(at: CGPoint(x: origin.x, y: origin.y + lineHeight))
        lines[1].draw(at: origin)
    }
}
