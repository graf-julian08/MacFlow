// Renders MacText's app icon (a text viewfinder on MacFlow's soft squircle)
// into an .iconset and converts it with iconutil.
// Usage: swift Scripts/make-icon.swift <out.icns> [preview.png]
import AppKit
import CoreGraphics

let p3 = CGColorSpace(name: CGColorSpace.displayP3)!
func color(_ r: CGFloat, _ g: CGFloat, _ b: CGFloat, _ a: CGFloat = 1) -> CGColor {
    CGColor(colorSpace: p3, components: [r, g, b, a])!
}
let accent = color(0.0, 0.47, 1.0)

func render(_ size: Int) -> CGImage {
    let s = CGFloat(size)
    let ctx = CGContext(data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: 0,
                        space: p3, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    ctx.scaleBy(x: s / 1024, y: s / 1024)
    // macOS icon grid: 824 pt body, centred, continuous corners (as MacFlow).
    let body = CGRect(x: 100, y: 100, width: 824, height: 824)
    let squircle = CGPath(roundedRect: body, cornerWidth: 185, cornerHeight: 185, transform: nil)
    ctx.saveGState()
    ctx.setShadow(offset: CGSize(width: 0, height: -12), blur: 28, color: CGColor(gray: 0, alpha: 0.28))
    ctx.addPath(squircle); ctx.setFillColor(CGColor(gray: 1, alpha: 1)); ctx.fillPath()
    ctx.restoreGState()
    ctx.saveGState()
    ctx.addPath(squircle); ctx.clip()
    let bg = CGGradient(colorsSpace: p3, colors: [color(0.97, 0.98, 1.0), color(0.86, 0.89, 0.95)] as CFArray, locations: [0, 1])!
    ctx.drawLinearGradient(bg, start: CGPoint(x: 512, y: 924), end: CGPoint(x: 512, y: 100), options: [])

    // Text lines on a white card.
    let card = CGRect(x: 262, y: 262, width: 500, height: 500)
    ctx.saveGState()
    ctx.setShadow(offset: CGSize(width: 0, height: -8), blur: 22, color: CGColor(gray: 0, alpha: 0.14))
    ctx.addPath(CGPath(roundedRect: card, cornerWidth: 56, cornerHeight: 56, transform: nil))
    ctx.setFillColor(CGColor(gray: 1, alpha: 0.97)); ctx.fillPath()
    ctx.restoreGState()
    let widths: [CGFloat] = [340, 300, 360, 220]
    for (i, w) in widths.enumerated() {
        let y = 640 - CGFloat(i) * 92
        let bar = CGRect(x: 332, y: y - 20, width: w, height: 40)
        ctx.addPath(CGPath(roundedRect: bar, cornerWidth: 20, cornerHeight: 20, transform: nil))
        ctx.setFillColor(i == 1 ? accent : CGColor(gray: 0.62, alpha: 0.55))
        ctx.fillPath()
    }

    // Viewfinder corners around the card.
    let frame = CGRect(x: 196, y: 196, width: 632, height: 632)
    let arm: CGFloat = 150, radius: CGFloat = 70
    ctx.setStrokeColor(accent)
    ctx.setLineWidth(44)
    ctx.setLineCap(.round)
    ctx.setLineJoin(.round)
    for (cx, cy, dx, dy) in [(frame.minX, frame.minY, 1.0, 1.0), (frame.maxX, frame.minY, -1.0, 1.0),
                             (frame.minX, frame.maxY, 1.0, -1.0), (frame.maxX, frame.maxY, -1.0, -1.0)] as [(CGFloat, CGFloat, CGFloat, CGFloat)] {
        let path = CGMutablePath()
        path.move(to: CGPoint(x: cx, y: cy + dy * arm))
        path.addArc(tangent1End: CGPoint(x: cx, y: cy), tangent2End: CGPoint(x: cx + dx * arm, y: cy), radius: radius)
        path.addLine(to: CGPoint(x: cx + dx * arm, y: cy))
        ctx.addPath(path)
        ctx.strokePath()
    }
    ctx.restoreGState()
    return ctx.makeImage()!
}

let out = URL(fileURLWithPath: CommandLine.arguments[1])
let set = FileManager.default.temporaryDirectory.appendingPathComponent("AppIcon-\(UUID().uuidString).iconset")
try! FileManager.default.createDirectory(at: set, withIntermediateDirectories: true)
for base in [16, 32, 128, 256, 512] {
    for scale in [1, 2] {
        let px = base * scale
        let name = scale == 1 ? "icon_\(base)x\(base).png" : "icon_\(base)x\(base)@2x.png"
        let rep = NSBitmapImageRep(cgImage: render(px))
        try! rep.representation(using: .png, properties: [:])!.write(to: set.appendingPathComponent(name))
    }
}
if CommandLine.arguments.count > 2 {
    let rep = NSBitmapImageRep(cgImage: render(512))
    try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: CommandLine.arguments[2]))
}
let p = Process()
p.executableURL = URL(fileURLWithPath: "/usr/bin/iconutil")
p.arguments = ["-c", "icns", set.path, "-o", out.path]
try! p.run(); p.waitUntilExit()
try? FileManager.default.removeItem(at: set)
print(p.terminationStatus == 0 ? "Icon written to \(out.path)" : "iconutil failed")
