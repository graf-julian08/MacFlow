import CoreGraphics
import CoreImage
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

    /// Languages the accurate recogniser supports on this Mac.
    static var supportedLanguages: [String] {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        return (try? request.supportedRecognitionLanguages()) ?? []
    }

    /// Recognises text, QR codes/barcodes and (macOS 26+) document structure.
    /// Runs off the main thread; cancelling the calling task cancels Vision.
    static func recognize(_ image: CGImage, options: Options = .standard) async throws -> OCRResult {
        let prepared = upscaledIfSmall(image)
        let size = CGSize(width: image.width, height: image.height)

        async let base = recognizeLinesAndCodes(prepared, imageSize: size, options: options)
        var structure: OCRStructure?
        if #available(macOS 26.0, *) {
            structure = try? await documentStructure(prepared, options: options)
        }
        let (lines, codes) = try await base
        try Task.checkCancellation()
        return OCRResult(lines: lines, structure: structure, codes: codes, imageSize: size)
    }

    // MARK: - Lines and codes (VNRecognizeTextRequest, VNDetectBarcodesRequest)

    private final class RequestBox: @unchecked Sendable {
        let text = VNRecognizeTextRequest()
        let barcodes = VNDetectBarcodesRequest()
        func cancel() { text.cancel(); barcodes.cancel() }
    }

    private static func recognizeLinesAndCodes(_ image: CGImage, imageSize: CGSize, options: Options) async throws -> ([OCRLine], [OCRCode]) {
        let box = RequestBox()
        box.text.recognitionLevel = .accurate
        box.text.usesLanguageCorrection = true
        box.text.automaticallyDetectsLanguage = options.automaticLanguageDetection
        let supported = Set(supportedLanguages)
        let languages = options.languages.filter { supported.contains($0) }
        if !languages.isEmpty { box.text.recognitionLanguages = languages }

        return try await withTaskCancellationHandler {
            try await Task.detached(priority: .userInitiated) { () throws -> ([OCRLine], [OCRCode]) in
                let handler = VNImageRequestHandler(cgImage: image, options: [:])
                try handler.perform([box.text, box.barcodes])
                try Task.checkCancellation()
                let lines: [OCRLine] = (box.text.results ?? []).compactMap { observation in
                    guard let candidate = observation.topCandidates(1).first else { return nil }
                    let text = candidate.string.trimmingCharacters(in: .whitespacesAndNewlines)
                    guard !text.isEmpty else { return nil }
                    return OCRLine(text: text, box: pixelRect(observation.boundingBox, in: imageSize), confidence: candidate.confidence)
                }
                var seen = Set<String>()
                let codes: [OCRCode] = (box.barcodes.results ?? []).compactMap { observation in
                    guard let payload = observation.payloadStringValue, !payload.isEmpty, !seen.contains(payload) else { return nil }
                    seen.insert(payload)
                    return OCRCode(payload: payload, symbology: symbologyName(observation.symbology))
                }
                return (lines, codes)
            }.value
        } onCancel: {
            box.cancel()
        }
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
        let context = CIContext(options: [.cacheIntermediates: false])
        return context.createCGImage(output, from: output.extent.integral) ?? image
    }
}
