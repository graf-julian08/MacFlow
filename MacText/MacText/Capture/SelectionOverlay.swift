import AppKit

/// Full-screen selection overlay on every display: crosshair, dimmed
/// surroundings, live pixel size. Esc or a right-click cancels.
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
            view.onActivity = { [weak self] in self?.windows.forEach { $0.overlayView?.clearIfIdle(except: view) } }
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
        NSCursor.crosshair.set()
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

final class OverlayView: NSView {
    var onComplete: ((CGRect) -> Void)?
    var onCancel: (() -> Void)?
    var onActivity: (() -> Void)?

    private let screen: NSScreen
    private var start: CGPoint?       // view coordinates
    private var current: CGPoint?
    private var pointer: CGPoint?

    init(frame: NSRect, screen: NSScreen) {
        self.screen = screen
        super.init(frame: frame)
        wantsLayer = true
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .activeAlways, .inVisibleRect, .cursorUpdate], owner: self))
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) is not used") }

    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func resetCursorRects() { addCursorRect(bounds, cursor: .crosshair) }
    override func cursorUpdate(with event: NSEvent) { NSCursor.crosshair.set() }

    func clearIfIdle(except active: OverlayView) {
        guard self !== active, start == nil, pointer != nil else { return }
        pointer = nil
        needsDisplay = true
    }

    private var selectionRect: CGRect? {
        guard let start, let current else { return nil }
        return Geometry.selection(from: start, to: current, clampedTo: bounds)
    }

    // MARK: Events

    override func mouseMoved(with event: NSEvent) {
        pointer = convert(event.locationInWindow, from: nil)
        onActivity?()
        needsDisplay = true
    }

    override func mouseDown(with event: NSEvent) {
        window?.makeKey()
        start = convert(event.locationInWindow, from: nil)
        current = start
        onActivity?()
        needsDisplay = true
    }

    override func mouseDragged(with event: NSEvent) {
        guard start != nil else { return }
        current = convert(event.locationInWindow, from: nil)
        pointer = current
        needsDisplay = true
    }

    override func mouseUp(with event: NSEvent) {
        guard start != nil else { return }
        current = convert(event.locationInWindow, from: nil)
        let rect = selectionRect ?? .zero
        start = nil
        current = nil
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

    override func draw(_ dirtyRect: NSRect) {
        guard let ctx = NSGraphicsContext.current?.cgContext else { return }
        ctx.setFillColor(NSColor.black.withAlphaComponent(0.28).cgColor)
        ctx.fill(bounds)
        guard let rect = selectionRect else {
            if let pointer { drawGuides(at: pointer, in: ctx) }
            return
        }
        ctx.clear(rect)
        // Fully transparent pixels let clicks through; 0.005 (> 1/255) keeps
        // the hole clickable while looking clear.
        ctx.setFillColor(NSColor.white.withAlphaComponent(0.005).cgColor)
        ctx.fill(rect)
        ctx.setStrokeColor(NSColor.white.cgColor)
        ctx.setLineWidth(1)
        ctx.stroke(rect.insetBy(dx: 0.5, dy: 0.5))
        ctx.setStrokeColor(NSColor.black.withAlphaComponent(0.35).cgColor)
        ctx.stroke(rect.insetBy(dx: -0.5, dy: -0.5))
        drawSizeLabel(for: rect)
    }

    private func drawGuides(at point: CGPoint, in ctx: CGContext) {
        ctx.setStrokeColor(NSColor.white.withAlphaComponent(0.5).cgColor)
        ctx.setLineWidth(1)
        ctx.setLineDash(phase: 0, lengths: [4, 4])
        ctx.move(to: CGPoint(x: point.x.rounded() + 0.5, y: 0)); ctx.addLine(to: CGPoint(x: point.x.rounded() + 0.5, y: bounds.maxY))
        ctx.move(to: CGPoint(x: 0, y: point.y.rounded() + 0.5)); ctx.addLine(to: CGPoint(x: bounds.maxX, y: point.y.rounded() + 0.5))
        ctx.strokePath()
        ctx.setLineDash(phase: 0, lengths: [])
    }

    private func drawSizeLabel(for rect: CGRect) {
        let (w, h) = Geometry.pixelSize(rect, scale: screen.backingScaleFactor)
        let text = "\(w) × \(h)" as NSString
        let attributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedDigitSystemFont(ofSize: 11, weight: .semibold),
            .foregroundColor: NSColor.white,
        ]
        let size = text.size(withAttributes: attributes)
        var origin = CGPoint(x: rect.maxX - size.width - 12, y: rect.minY - size.height - 12)
        if origin.y < 4 { origin.y = rect.minY + 6 }
        origin.x = max(4, origin.x)
        let pill = CGRect(x: origin.x - 6, y: origin.y - 3, width: size.width + 12, height: size.height + 6)
        let path = NSBezierPath(roundedRect: pill, xRadius: pill.height / 2, yRadius: pill.height / 2)
        NSColor.black.withAlphaComponent(0.72).setFill()
        path.fill()
        text.draw(at: origin, withAttributes: attributes)
    }
}
