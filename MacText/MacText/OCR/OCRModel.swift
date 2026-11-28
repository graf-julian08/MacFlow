import CoreGraphics
import Foundation

/// One recognised text line (a Vision text observation).
struct OCRLine: Hashable, Sendable {
    var text: String
    /// Bounding box in image pixels, top-left origin.
    var box: CGRect
    var confidence: Float
}

/// A list item reported by Vision's document analysis (macOS 26+).
struct OCRListItem: Hashable, Sendable {
    var marker: String
    var text: String
    var ordered: Bool
}

/// Structure reported by Vision's document analysis (macOS 26+). Only
/// what Vision states explicitly is stored; nothing is inferred here.
struct OCRStructure: Hashable, Sendable {
    var title: String?
    var lists: [[OCRListItem]] = []
    var tables: [[[String]]] = []
}

/// A QR code or barcode found in the selection.
struct OCRCode: Hashable, Sendable, Identifiable {
    var id: String { symbology + ":" + payload }
    var payload: String
    var symbology: String
}

/// Everything recognised in one capture. The image itself is not kept.
struct OCRResult: Sendable {
    var lines: [OCRLine]
    var structure: OCRStructure?
    var codes: [OCRCode]
    var imageSize: CGSize

    var hasText: Bool {
        lines.contains { !$0.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
    }
}
