import AppKit
import ScreenCaptureKit

/// Captures a screen region with ScreenCaptureKit. MacText's own windows
/// (the selection overlay) are excluded by the content filter, so they can
/// never appear in the image. The image only lives in memory.
enum ScreenCapturer {

    enum CaptureError: LocalizedError {
        case permissionDenied
        case displayNotFound
        case failed(String)

        var errorDescription: String? {
            switch self {
            case .permissionDenied: return "MacText is not allowed to record the screen."
            case .displayNotFound: return "The display is no longer available."
            case .failed(let message): return message
            }
        }
    }

    /// Fetched when the overlay opens so the capture after mouse-up is fast.
    static func prefetchContent() -> Task<SCShareableContent, Error> {
        Task.detached(priority: .userInitiated) {
            try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        }
    }

    /// `rect` is in global AppKit coordinates (bottom-left origin) and must
    /// lie on `screen`.
    static func capture(_ rect: CGRect, on screen: NSScreen, content: Task<SCShareableContent, Error>, retry: Bool = true) async throws -> CGImage {
        let shareable: SCShareableContent
        do {
            shareable = try await content.value
        } catch {
            if isPermissionError(error) { throw CaptureError.permissionDenied }
            guard retry else { throw CaptureError.failed(error.localizedDescription) }
            try Task.checkCancellation()
            return try await capture(rect, on: screen, content: prefetchContent(), retry: false)
        }
        let display = screen.displayID.flatMap { id in shareable.displays.first { $0.displayID == id } }
            // One display: it can only be this one (IDs can change briefly).
            ?? (NSScreen.screens.count == 1 && shareable.displays.count == 1 ? shareable.displays.first : nil)
        guard let display else {
            guard retry else { throw CaptureError.displayNotFound }
            // The display list was stale; fetch it again once.
            try Task.checkCancellation()
            return try await capture(rect, on: screen, content: prefetchContent(), retry: false)
        }
        let ownApps = shareable.applications.filter { $0.processID == ProcessInfo.processInfo.processIdentifier }
        let filter = SCContentFilter(display: display, excludingApplications: ownApps, exceptingWindows: [])
        let local = Geometry.displayLocalRect(rect, screenFrame: screen.frame)
        let scale = CGFloat(filter.pointPixelScale)
        let configuration = SCStreamConfiguration()
        configuration.sourceRect = local
        configuration.width = max(1, Int((local.width * scale).rounded()))
        configuration.height = max(1, Int((local.height * scale).rounded()))
        configuration.showsCursor = false
        configuration.captureResolution = .best
        configuration.scalesToFit = false
        configuration.colorSpaceName = CGColorSpace.sRGB
        do {
            return try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: configuration)
        } catch {
            if isPermissionError(error) { throw CaptureError.permissionDenied }
            guard retry else { throw CaptureError.failed(error.localizedDescription) }
            // ScreenCaptureKit can fail once on stale content (e.g. right
            // after a display change); retry once with fresh content.
            try Task.checkCancellation()
            return try await capture(rect, on: screen, content: prefetchContent(), retry: false)
        }
    }

    static func isPermissionError(_ error: Error) -> Bool {
        let ns = error as NSError
        if ns.domain == SCStreamErrorDomain && ns.code == SCStreamError.userDeclined.rawValue { return true }
        return !CGPreflightScreenCaptureAccess()
    }
}

/// Coordinate conversions, kept pure for testing.
enum Geometry {
    /// Global AppKit rect (bottom-left origin) → display-local points with a
    /// top-left origin, as ScreenCaptureKit expects.
    static func displayLocalRect(_ rect: CGRect, screenFrame: CGRect) -> CGRect {
        CGRect(x: rect.minX - screenFrame.minX,
               y: screenFrame.maxY - rect.maxY,
               width: rect.width,
               height: rect.height)
    }

    /// Rect spanned by two points, clamped to a screen.
    static func selection(from a: CGPoint, to b: CGPoint, clampedTo bounds: CGRect) -> CGRect {
        let x1 = min(max(min(a.x, b.x), bounds.minX), bounds.maxX)
        let y1 = min(max(min(a.y, b.y), bounds.minY), bounds.maxY)
        let x2 = min(max(max(a.x, b.x), bounds.minX), bounds.maxX)
        let y2 = min(max(max(a.y, b.y), bounds.minY), bounds.maxY)
        return CGRect(x: x1, y: y1, width: x2 - x1, height: y2 - y1)
    }

    /// Size in physical pixels for the label in the overlay.
    static func pixelSize(_ rect: CGRect, scale: CGFloat) -> (Int, Int) {
        (Int((rect.width * scale).rounded()), Int((rect.height * scale).rounded()))
    }
}

extension NSScreen {
    var displayID: CGDirectDisplayID? {
        (deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber).map { CGDirectDisplayID($0.uint32Value) }
    }
}
