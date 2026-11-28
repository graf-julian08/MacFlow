import AppKit
import CoreImage
import XCTest
@testable import MacText

/// Renders test images in memory (nothing is written to disk).
enum Fixture {
    struct Text {
        var string: String
        var x: CGFloat
        var y: CGFloat                 // from the top, in pixels
        var size: CGFloat              // font size in pixels
        var weight: NSFont.Weight = .regular
    }

    static func image(width: Int, height: Int, _ texts: [Text],
                      background: NSColor = .white, foreground: NSColor = .black) -> CGImage {
        let space = CGColorSpace(name: CGColorSpace.sRGB)!
        let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                            space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        ctx.setFillColor(background.cgColor)
        ctx.fill(CGRect(x: 0, y: 0, width: width, height: height))
        ctx.translateBy(x: 0, y: CGFloat(height))
        ctx.scaleBy(x: 1, y: -1)
        let previous = NSGraphicsContext.current
        NSGraphicsContext.current = NSGraphicsContext(cgContext: ctx, flipped: true)
        for t in texts {
            let attributes: [NSAttributedString.Key: Any] = [
                .font: NSFont.systemFont(ofSize: t.size, weight: t.weight),
                .foregroundColor: foreground,
            ]
            (t.string as NSString).draw(at: CGPoint(x: t.x, y: t.y), withAttributes: attributes)
        }
        NSGraphicsContext.current = previous
        return ctx.makeImage()!
    }

    /// Lines stacked from the top with a fixed line height.
    static func lines(_ strings: [String], size: CGFloat = 32, x: CGFloat = 40, top: CGFloat = 40,
                      lineHeight: CGFloat? = nil, width: Int = 1600, background: NSColor = .white,
                      foreground: NSColor = .black) -> CGImage {
        let step = lineHeight ?? size * 1.5
        let texts = strings.enumerated().map { Text(string: $0.element, x: x, y: top + CGFloat($0.offset) * step, size: size) }
        let height = Int(top * 2 + step * CGFloat(strings.count))
        return image(width: width, height: height, texts, background: background, foreground: foreground)
    }

    static func qrCode(_ payload: String) -> CGImage {
        let filter = CIFilter(name: "CIQRCodeGenerator")!
        filter.setValue(Data(payload.utf8), forKey: "inputMessage")
        filter.setValue("M", forKey: "inputCorrectionLevel")
        let output = filter.outputImage!.transformed(by: CGAffineTransform(scaleX: 12, y: 12))
        let padded = output.composited(over: CIImage(color: .white).cropped(to: output.extent.insetBy(dx: -48, dy: -48)))
        return CIContext().createCGImage(padded, from: padded.extent)!
    }

    /// An OCR line for formatter tests (pixel box, top-left origin).
    static func line(_ text: String, x: CGFloat, y: CGFloat, w: CGFloat? = nil, h: CGFloat = 20) -> OCRLine {
        OCRLine(text: text, box: CGRect(x: x, y: y, width: w ?? CGFloat(text.count) * h * 0.5, height: h), confidence: 1)
    }
}
