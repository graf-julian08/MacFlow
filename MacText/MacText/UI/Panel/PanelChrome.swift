import AppKit
import SwiftUI

// Panel chrome copied from MacFlow (MacFlow/UI/ToolPanels/ToolPanelController.swift):
// glass background, slim title bar with custom window buttons, drag area and
// the same window setup. MacFlow itself is not referenced or changed.

/// Presents one glass panel at a time and returns focus to the previous app
/// when it closes.
@MainActor
final class GlassPanelController: NSObject, NSWindowDelegate {

    private(set) var panel: GlassPanel?
    private var previousApp: NSRunningApplication?
    var onClose: (() -> Void)?

    var isPresenting: Bool { panel != nil }

    func show<V: View>(_ view: V, resizable: Bool, autosaveName: String? = nil, at location: NSPoint? = nil) {
        if let panel {
            // Reuse the window so its position and size stay where the user left them.
            (panel.contentViewController as? NSHostingController<AnyView>)?.rootView = AnyView(view)
            NSApp.activate(ignoringOtherApps: true)
            panel.makeKeyAndOrderFront(nil)
            return
        }
        let front = NSWorkspace.shared.frontmostApplication
        if front?.bundleIdentifier != Bundle.main.bundleIdentifier { previousApp = front }

        let controller = NSHostingController(rootView: AnyView(view))
        controller.sizingOptions = resizable ? [.minSize] : [.preferredContentSize]
        let size = controller.view.fittingSize
        let panel = GlassPanel(contentRect: NSRect(origin: .zero, size: size),
                               styleMask: resizable ? [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView]
                                                    : [.titled, .closable, .fullSizeContentView],
                               backing: .buffered, defer: false)
        panel.titleVisibility = .hidden
        panel.titlebarAppearsTransparent = true
        // The glass background covers the system buttons; the title bar
        // draws its own (same actions and shortcuts).
        for type: NSWindow.ButtonType in [.closeButton, .miniaturizeButton, .zoomButton] {
            panel.standardWindowButton(type)?.isHidden = true
        }
        panel.isMovableByWindowBackground = true
        panel.isReleasedWhenClosed = false
        panel.level = .floating
        panel.collectionBehavior = [.fullScreenAuxiliary, .moveToActiveSpace]
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.delegate = self
        panel.contentViewController = controller
        let point = location ?? Self.defaultLocation()
        panel.setFrame(Self.frame(size: size, around: point), display: false)
        if let autosaveName {
            panel.setFrameAutosaveName(autosaveName)
            if let visible = panel.screen?.visibleFrame, !visible.intersects(panel.frame) {
                panel.setFrame(Self.frame(size: panel.frame.size, around: point), display: false)
            }
        }
        panel.onEscape = { [weak self] in self?.close(restoreFocus: true) }
        NSApp.activate(ignoringOtherApps: true)
        panel.alphaValue = 0
        panel.makeKeyAndOrderFront(nil)
        NSAnimationContext.runAnimationGroup { ctx in
            ctx.duration = 0.18
            ctx.timingFunction = CAMediaTimingFunction(name: .easeOut)
            panel.animator().alphaValue = 1
        }
        self.panel = panel
    }

    /// Centre of the screen with the mouse, slightly above the middle.
    static func defaultLocation() -> NSPoint {
        let screen = NSScreen.screens.first { NSMouseInRect(NSEvent.mouseLocation, $0.frame, false) } ?? NSScreen.main
        guard let visible = screen?.visibleFrame else { return NSEvent.mouseLocation }
        return NSPoint(x: visible.midX, y: visible.midY + visible.height * 0.08)
    }

    static func frame(size: CGSize, around point: NSPoint) -> NSRect {
        let screen = NSScreen.screens.first { NSMouseInRect(point, $0.frame, false) } ?? NSScreen.main
        var origin = NSPoint(x: point.x - size.width / 2, y: point.y - size.height / 2)
        if let visible = screen?.visibleFrame {
            origin.x = min(max(origin.x, visible.minX + 12), visible.maxX - size.width - 12)
            origin.y = min(max(origin.y, visible.minY + 12), visible.maxY - size.height - 12)
        }
        return NSRect(origin: origin, size: size)
    }

    func close(restoreFocus: Bool) {
        guard let panel else { return }
        self.panel = nil
        panel.delegate = nil
        NSAnimationContext.runAnimationGroup({ ctx in
            ctx.duration = 0.14
            panel.animator().alphaValue = 0
        }, completionHandler: {
            panel.orderOut(nil)
        })
        if restoreFocus, let previousApp, !previousApp.isTerminated {
            previousApp.activate()
        }
        previousApp = nil
        onClose?()
    }

    func windowWillClose(_ notification: Notification) {
        panel = nil
        if let previousApp, !previousApp.isTerminated { previousApp.activate() }
        previousApp = nil
        onClose?()
    }
}

final class GlassPanel: NSPanel {
    var onEscape: (() -> Void)?
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { true }
    override func cancelOperation(_ sender: Any?) { onEscape?() }
}

struct PanelBackground: View {
    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 24, style: .continuous)
        if #available(macOS 26.0, *) {
            shape.fill(Color.clear).glassEffect(.regular, in: shape)
        } else {
            VisualEffectBackground().clipShape(shape)
        }
    }
}

struct VisualEffectBackground: NSViewRepresentable {
    func makeNSView(context: Context) -> NSVisualEffectView {
        let v = NSVisualEffectView()
        v.material = .popover
        v.blendingMode = .behindWindow
        v.state = .active
        return v
    }
    func updateNSView(_ nsView: NSVisualEffectView, context: Context) {}
}

// MARK: - Title bar

/// Slim top bar of every panel: window buttons, icon, title and subtitle,
/// all vertically centred. The free area moves the window; double-click
/// follows the system "double-click a window's title bar" preference.
struct PanelTitleBar<Accessory: View>: View {
    let symbol: String
    let tint: Color
    let title: String
    let subtitle: String?
    @ViewBuilder var accessory: () -> Accessory
    @State private var window: NSWindow?

    var body: some View {
        ZStack(alignment: .leading) {
            WindowDragArea()
            HStack(spacing: 0) {
                WindowButtons(window: window)
                    .padding(.trailing, 16)
                ZStack {
                    Circle().fill(tint)
                    Image(systemName: symbol)
                        .font(.system(size: 9.5, weight: .bold))
                        .foregroundStyle(.white)
                }
                .frame(width: 20, height: 20)
                .padding(.trailing, 8)
                Text(title)
                    .font(.system(size: 13, weight: .semibold))
                    .lineLimit(1)
                    .layoutPriority(1)
                    .allowsHitTesting(false)
                if let subtitle, !subtitle.isEmpty {
                    Text(subtitle)
                        .font(.system(size: 12))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                        .truncationMode(.middle)
                        .padding(.leading, 7)
                        .allowsHitTesting(false)
                }
                Spacer(minLength: 12)
                accessory()
            }
            .padding(.leading, 20)
            .padding(.trailing, 16)
        }
        .frame(height: 44)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(WindowReader(window: $window))
        .accessibilityElement(children: .contain)
    }
}

extension PanelTitleBar where Accessory == EmptyView {
    init(symbol: String, tint: Color, title: String, subtitle: String?) {
        self.init(symbol: symbol, tint: tint, title: title, subtitle: subtitle) { EmptyView() }
    }
}

/// Close / minimise / zoom in the macOS style: coloured when the window is
/// key, grey otherwise, glyphs on hover.
private struct WindowButtons: View {
    let window: NSWindow?
    @Environment(\.controlActiveState) private var activeState
    @Environment(\.colorScheme) private var scheme
    @State private var hovering = false

    private var canMinimize: Bool { window?.styleMask.contains(.miniaturizable) ?? false }
    private var canZoom: Bool { window?.styleMask.contains(.resizable) ?? false }

    var body: some View {
        HStack(spacing: 8) {
            button(color: Color(red: 1.0, green: 0.37, blue: 0.34), glyph: "xmark", enabled: true, help: "Close") {
                window?.performClose(nil)
            }
            button(color: Color(red: 1.0, green: 0.74, blue: 0.18), glyph: "minus", enabled: canMinimize, help: "Minimise") {
                window?.performMiniaturize(nil)
            }
            button(color: Color(red: 0.16, green: 0.78, blue: 0.25), glyph: "plus", enabled: canZoom, help: "Zoom") {
                window?.performZoom(nil)
            }
        }
        .onHover { hovering = $0 }
    }

    private func button(color: Color, glyph: String, enabled: Bool, help: String, action: @escaping () -> Void) -> some View {
        let active = activeState == .key || activeState == .active || hovering
        let grey = scheme == .dark ? Color.white.opacity(0.22) : Color.black.opacity(0.16)
        return Button(action: action) {
            ZStack {
                Circle().fill(enabled && active ? color : grey)
                Circle().strokeBorder(Color.black.opacity(enabled && active ? 0.12 : 0.06), lineWidth: 0.5)
                if hovering && enabled {
                    Image(systemName: glyph)
                        .font(.system(size: 7.5, weight: .heavy))
                        .foregroundStyle(Color.black.opacity(0.55))
                }
            }
            .frame(width: 13, height: 13)
            .contentShape(Circle())
        }
        .buttonStyle(.plain)
        .disabled(!enabled)
        .help(help)
        .accessibilityLabel(help)
    }
}

/// Gives SwiftUI access to the hosting window.
private struct WindowReader: NSViewRepresentable {
    @Binding var window: NSWindow?
    func makeNSView(context: Context) -> NSView {
        let view = NSView()
        DispatchQueue.main.async { window = view.window }
        return view
    }
    func updateNSView(_ nsView: NSView, context: Context) {
        if window !== nsView.window { DispatchQueue.main.async { window = nsView.window } }
    }
}

/// Moves the window when the bar is dragged.
struct WindowDragArea: NSViewRepresentable {
    func makeNSView(context: Context) -> WindowDragView { WindowDragView() }
    func updateNSView(_ nsView: WindowDragView, context: Context) {}
}

final class WindowDragView: NSView {
    override var mouseDownCanMoveWindow: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func mouseDown(with event: NSEvent) {
        guard let window else { return }
        if event.clickCount == 2 {
            let action = UserDefaults.standard.persistentDomain(forName: UserDefaults.globalDomain)?["AppleActionOnDoubleClick"] as? String ?? "Maximize"
            switch action {
            case "Minimize": if window.styleMask.contains(.miniaturizable) { window.performMiniaturize(nil) }
            case "None": break
            default: if window.styleMask.contains(.resizable) { window.performZoom(nil) }
            }
            return
        }
        window.performDrag(with: event)
    }
}

/// Footer button row in MacFlow's style.
struct PanelFooter<Leading: View>: View {
    @ViewBuilder var leading: () -> Leading
    let cancelTitle: String
    let primaryTitle: String?
    var primaryEnabled = true
    let onCancel: () -> Void
    var onPrimary: () -> Void = {}

    var body: some View {
        HStack(spacing: 10) {
            leading()
            Spacer()
            Button(cancelTitle) { onCancel() }
                .keyboardShortcut(.cancelAction)
                .controlSize(.large)
            if let primaryTitle {
                Button(primaryTitle) { onPrimary() }
                    .keyboardShortcut(.defaultAction)
                    .buttonStyle(.borderedProminent)
                    .tint(AppSettings.shared.accentColor)
                    .controlSize(.large)
                    .disabled(!primaryEnabled)
            }
        }
    }
}

/// Grouped card used inside panels (copied from MacFlow's ToolComponents).
struct PanelCard<Content: View>: View {
    @ViewBuilder let content: () -> Content
    var body: some View {
        VStack(alignment: .leading, spacing: 10) { content() }
            .padding(12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Color.primary.opacity(0.05)))
    }
}
