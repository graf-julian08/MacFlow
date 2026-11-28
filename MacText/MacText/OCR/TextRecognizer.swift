import CoreGraphics
import CoreImage
import CoreText
import Foundation
import Vision

/// On-device text recognition with Apple's Vision framework.
enum TextRecognizer {

    struct Options: Sendable, Equatable {
        /// BCP-47 language codes, in priority order ("de-DE", "en-US", …).
        var languages: [String]
        var automaticLanguageDetection: Bool

        static let standard = Options(languages: ["de-DE", "en-US", "fr-FR", "it-IT"], automaticLanguageDetection: true)
    }

    /// Languages the accurate recogniser supports on this Mac (queried once).
    static let supportedLanguages: [String] = {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        return (try? request.supportedRecognitionLanguages()) ?? []
    }()

    /// Recognises text lines and QR codes/barcodes — the fast path used
    /// before copying. Text and codes run in parallel off the main thread;
    /// cancelling the calling task cancels Vision. Document structure is
    /// separate (`structure(_:options:)`) so it never delays the copy.
    static func recognize(_ image: CGImage, options: Options = .standard) async throws -> OCRResult {
        let prepared = upscaledIfSmall(image)
        let size = CGSize(width: image.width, height: image.height)
        let box = RequestBox(options: options)
        let (lines, codes) = try await withTaskCancellationHandler {
            async let lines = Task.detached(priority: .userInitiated) { () throws -> [OCRLine] in
                try VNImageRequestHandler(cgImage: prepared, options: [:]).perform([box.text])
                return (box.text.results ?? []).compactMap { observation in
                    guard let candidate = observation.topCandidates(1).first else { return nil }
                    let text = candidate.string.trimmingCharacters(in: .whitespacesAndNewlines)
                    guard !text.isEmpty else { return nil }
                    return OCRLine(text: text, box: pixelRect(observation.boundingBox, in: size), confidence: candidate.confidence)
                }
            }.value
            async let codes = Task.detached(priority: .userInitiated) { () throws -> [OCRCode] in
                // The original pixels are enough for codes (no upscaling).
                try VNImageRequestHandler(cgImage: image, options: [:]).perform([box.barcodes])
                var seen = Set<String>()
                return (box.barcodes.results ?? []).compactMap { observation in
                    guard let payload = observation.payloadStringValue, !payload.isEmpty, !seen.contains(payload) else { return nil }
                    seen.insert(payload)
                    return OCRCode(payload: payload, symbology: symbologyName(observation.symbology))
                }
            }.value
            return try await (lines, codes)
        } onCancel: {
            box.cancel()
        }
        try Task.checkCancellation()
        return OCRResult(lines: lines, structure: nil, codes: codes, imageSize: size)
    }

    /// Tables, lists and title from Vision's document analysis (macOS 26+);
    /// nil on older systems or when nothing was found. Runs after the copy.
    static func structure(_ image: CGImage, options: Options = .standard) async -> OCRStructure? {
        guard #available(macOS 26.0, *) else { return nil }
        let prepared = upscaledIfSmall(image)
        guard let structure = try? await documentStructure(prepared, options: options) else { return nil }
        return structure.title == nil && structure.tables.isEmpty && structure.lists.isEmpty ? nil : structure
    }

    /// Loads Vision's models ahead of the first scan. The first use in a
    /// process (and the first ever use of document analysis) can take from
    /// a second up to half a minute; doing it at launch keeps scans instant.
    static func warmUp(options: Options = .standard) async {
        let image = warmUpImage()
        _ = try? await recognize(image, options: options)
        _ = await structure(image, options: options)
    }

    private static func warmUpImage() -> CGImage {
        let width = 480, height = 120
        let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                            space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        ctx.setFillColor(CGColor(gray: 1, alpha: 1))
        ctx.fill(CGRect(x: 0, y: 0, width: width, height: height))
        let line = CTLineCreateWithAttributedString(NSAttributedString(string: "Größe 42 — Warm-up", attributes: [
            NSAttributedString.Key(kCTFontAttributeName as String): CTFontCreateWithName("Helvetica" as CFString, 40, nil),
            NSAttributedString.Key(kCTForegroundColorAttributeName as String): CGColor(gray: 0, alpha: 1),
        ]))
        ctx.textPosition = CGPoint(x: 20, y: 44)
        CTLineDraw(line, ctx)
        return ctx.makeImage()!
    }

    // MARK: - Requests

    private final class RequestBox: @unchecked Sendable {
        let text = VNRecognizeTextRequest()
        let barcodes = VNDetectBarcodesRequest()

        init(options: Options) {
            text.recognitionLevel = .accurate
            text.usesLanguageCorrection = true
            text.automaticallyDetectsLanguage = options.automaticLanguageDetection
            let supported = Set(TextRecognizer.supportedLanguages)
            let languages = options.languages.filter { supported.contains($0) }
            if !languages.isEmpty { text.recognitionLanguages = languages }
        }

        func cancel() { text.cancel(); barcodes.cancel() }
    }

    /// Vision's normalised bottom-left box → pixels, top-left origin.
    static func pixelRect(_ normalized: CGRect, in size: CGSize) -> CGRect {
        CGRect(x: normalized.minX * size.width,
               y: (1 - normalized.maxY) * size.height,
               width: normalized.width * size.width,
               height: normalized.height * size.height)
    }

    static func symbologyName(_ symbology: VNBarcodeSymbology) -> String {
        switch symbology {
        case .qr, .microQR: return "QR Code"
        case .aztec: return "Aztec"
        case .pdf417, .microPDF417: return "PDF417"
        case .dataMatrix: return "Data Matrix"
        case .ean8, .ean13: return "EAN"
        case .upce: return "UPC"
        default: return "Barcode"
        }
    }

    // MARK: - Document structure (macOS 26+)

    @available(macOS 26.0, *)
    private static func documentStructure(_ image: CGImage, options: Options) async throws -> OCRStructure {
        var request = RecognizeDocumentsRequest()
        request.textRecognitionOptions.useLanguageCorrection = true
        request.textRecognitionOptions.automaticallyDetectLanguage = options.automaticLanguageDetection
        request.textRecognitionOptions.recognitionLanguages = options.languages.map { Locale.Language(identifier: $0) }
        let documents = try await request.perform(on: image)
        var structure = OCRStructure()
        for document in documents {
            let content = document.document
            if structure.title == nil, let title = content.title?.transcript.trimmingCharacters(in: .whitespacesAndNewlines), !title.isEmpty {
                structure.title = title
            }
            for table in content.tables {
                let rows = table.rows.map { row in
                    row.map { $0.content.text.transcript.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: "\n", with: " ") }
                }
                if rows.count >= 2 { structure.tables.append(rows) }
            }
            for list in content.lists {
                let items = list.items.map { item -> OCRListItem in
                    let ordered: Bool
                    switch item.markerType {
                    case .decimal?, .decorativeDecimal?, .compositeDecimal?, .lowercaseLatin?, .uppercaseLatin?: ordered = true
                    default: ordered = false
                    }
                    return OCRListItem(marker: item.markerString, text: item.itemString, ordered: ordered)
                }
                if !items.isEmpty { structure.lists.append(items) }
            }
        }
        return structure
    }

    // MARK: - Preprocessing

    /// Small selections are scaled up (Lanczos) so thin text keeps enough
    /// pixels for the accurate recogniser. Bounding boxes stay normalised,
    /// so they still map to the original pixel size.
    /// Created once: a CIContext is expensive to set up.
    private static let ciContext = CIContext(options: [.cacheIntermediates: false])

    static func upscaledIfSmall(_ image: CGImage) -> CGImage {
        let longest = max(image.width, image.height)
        guard longest < 1200, image.width > 0, image.height > 0 else { return image }
        let scale = min(3.0, 1600.0 / Double(longest))
        guard scale > 1.2 else { return image }
        let input = CIImage(cgImage: image)
        guard let filter = CIFilter(name: "CILanczosScaleTransform") else { return image }
        filter.setValue(input, forKey: kCIInputImageKey)
        filter.setValue(scale, forKey: kCIInputScaleKey)
        filter.setValue(1.0, forKey: kCIInputAspectRatioKey)
        guard let output = filter.outputImage else { return image }
        return ciContext.createCGImage(output, from: output.extent.integral) ?? image
    }
}
