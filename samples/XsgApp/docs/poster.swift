// Draws docs/poster.png from docs/desktop.png, ios.png and android.png.
// Run from anywhere on macOS: swift samples/XsgApp/docs/poster.swift
import AppKit
let D = URL(fileURLWithPath: #filePath).deletingLastPathComponent().path + "/"
let W: CGFloat = 2600, H: CGFloat = 1500
let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(W), pixelsHigh: Int(H), bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
func R(_ x: CGFloat,_ y: CGFloat,_ w: CGFloat,_ h: CGFloat) -> NSRect { NSRect(x: x, y: H-y-h, width: w, height: h) }
func c(_ h: Int,_ a: CGFloat = 1) -> NSColor { NSColor(srgbRed: CGFloat((h>>16)&255)/255, green: CGFloat((h>>8)&255)/255, blue: CGFloat(h&255)/255, alpha: a) }
func rr(_ r: NSRect,_ rad: CGFloat) -> NSBezierPath { NSBezierPath(roundedRect: r, xRadius: rad, yRadius: rad) }
func fill(_ p: NSBezierPath,_ col: NSColor) { col.setFill(); p.fill() }
func shadow(_ blur: CGFloat,_ dy: CGFloat, _ body: () -> Void) { NSGraphicsContext.saveGraphicsState(); let s = NSShadow(); s.shadowBlurRadius = blur; s.shadowOffset = NSSize(width: 0, height: -dy); s.shadowColor = c(0, 0.5); s.set(); body(); NSGraphicsContext.restoreGraphicsState() }
func img(_ n: String,_ r: NSRect,_ rad: CGFloat) { NSGraphicsContext.saveGraphicsState(); rr(r, rad).addClip(); NSImage(contentsOfFile: D+n)!.draw(in: r); NSGraphicsContext.restoreGraphicsState() }
func font(_ size: CGFloat,_ w: NSFont.Weight,_ d: NSFontDescriptor.SystemDesign) -> NSFont { let f = NSFont.systemFont(ofSize: size, weight: w); if d == .default { return f }; if let fd = f.fontDescriptor.withDesign(d), let g = NSFont(descriptor: fd, size: size) { return g }; return NSFont(name: "NewYorkLarge-Bold", size: size) ?? f }
func text(_ s: String,_ size: CGFloat,_ w: NSFont.Weight,_ col: NSColor,_ x: CGFloat,_ y: CGFloat, center: Bool = false, right: Bool = false, kern: CGFloat = 0, design: NSFontDescriptor.SystemDesign = .default) {
  let a: [NSAttributedString.Key: Any] = [.font: font(size, w, design), .foregroundColor: col, .kern: kern]
  let str = NSAttributedString(string: s, attributes: a); let sz = str.size()
  str.draw(at: NSPoint(x: center ? x - sz.width/2 : (right ? x - sz.width : x), y: H - y - sz.height)) }

// background
NSGradient(colors: [c(0x16193d), c(0x241e5e), c(0x0e3550)])!.draw(in: R(0,0,W,H), angle: -30)
NSGradient(colors: [c(0x6a4cf0,0.55), c(0x6a4cf0,0)])!.draw(in: NSBezierPath(ovalIn: R(-400,-500,1600,1200)), relativeCenterPosition: .zero)
NSGradient(colors: [c(0x0bb4d9,0.45), c(0x0bb4d9,0)])!.draw(in: NSBezierPath(ovalIn: R(1700,700,1500,1200)), relativeCenterPosition: .zero)

// title
text("THE OPENAVALON DISTRIBUTION OF LIBREWPF", 24, .semibold, c(0xa9c8ff), 124, 70, kern: 5)
text("OpenAvalon", 128, .bold, .white, 116, 108, kern: -1, design: .serif)
text("One WPF codebase, native on Mac, iPhone and Android.", 42, .regular, c(0xffffff,0.92), 124, 268)
// MacBook
let sx: CGFloat = 120, sy: CGFloat = 400, sw: CGFloat = 1380, sh: CGFloat = 862
shadow(60, 30) { fill(rr(R(sx,sy,sw,sh), 34), c(0x0c0c10)) }
fill(rr(R(sx+2,sy+2,sw-4,sh-4), 32), c(0x1a1a1f))
let scr = R(sx+26, sy+26, sw-52, sh-52)
NSGradient(colors: [c(0x5b3fd8), c(0x2f6fd6), c(0x18b0d0)])!.draw(in: rr(scr, 10), angle: -35)
fill(rr(R(sx+sw/2-70, sy+2, 140, 26), 10), c(0x0c0c10)) // notch
// menu bar
fill(NSBezierPath(rect: R(sx+26, sy+26, sw-52, 30)), c(0xffffff,0.25))
text("XSG", 18, .bold, .white, sx+80, sy+30)
let wh: CGFloat = 740, ww = wh*840/1720
shadow(40, 18) { fill(rr(R(sx+sw/2-ww/2, sy+68, ww, wh), 12), .white) }
img("desktop.png", R(sx+sw/2-ww/2, sy+68, ww, wh), 12)
// base
let base = NSBezierPath(); let by = sy+sh
base.move(to: NSPoint(x: sx-70, y: H-by)); base.line(to: NSPoint(x: sx+sw+70, y: H-by))
base.line(to: NSPoint(x: sx+sw+40, y: H-by-38)); base.line(to: NSPoint(x: sx-40, y: H-by-38)); base.close()
shadow(40, 20) { NSGradient(colors: [c(0xe4e6ea), c(0xa7abb2)])!.draw(in: base, angle: -90) }
fill(rr(R(sx+sw/2-120, by, 240, 12), 6), c(0x8e9299))

// iPhone
let ix: CGFloat = 1620, iy: CGFloat = 400, iw: CGFloat = 400, ih: CGFloat = 870
shadow(60, 30) { fill(rr(R(ix-20,iy-20,iw+40,ih+40), 78), c(0x3a3a40)) }
fill(rr(R(ix-16,iy-16,iw+32,ih+32), 74), c(0x08080a))
img("ios.png", R(ix,iy,iw,ih), 58)
fill(rr(R(ix+iw/2-62, iy+16, 124, 36), 18), c(0x000000)) // Dynamic Island
for (yy, hh) in [(CGFloat(180),CGFloat(50)),(250,90),(360,90)] { fill(rr(R(ix-24, iy+yy, 6, hh), 3), c(0x3a3a40)) }
fill(rr(R(ix+iw+18, iy+280, 6, 140), 3), c(0x3a3a40))

// Pixel
let px: CGFloat = 2110, py: CGFloat = 400, pw: CGFloat = 391, ph: CGFloat = 870
shadow(60, 30) { fill(rr(R(px-22,py-22,pw+44,ph+44), 60), c(0xd9d6cf)) }
fill(rr(R(px-14,py-14,pw+28,ph+28), 54), c(0x0b0b0d))
img("android.png", R(px,py,pw,ph), 44)
let sb = R(px, py, pw, 44); NSGraphicsContext.saveGraphicsState(); rr(R(px,py,pw,ph),44).addClip(); fill(NSBezierPath(rect: sb), c(0xf8f8f8)); NSGraphicsContext.restoreGraphicsState()
let ink = c(0x1f1f1f)
text("2:39", 19, .medium, ink, px+40, py+12)
// signal
let sg = NSBezierPath(); sg.move(to: NSPoint(x: px+pw-112, y: H-(py+34))); sg.line(to: NSPoint(x: px+pw-94, y: H-(py+34))); sg.line(to: NSPoint(x: px+pw-94, y: H-(py+16))); sg.close(); fill(sg, ink)
// wifi
let wc = NSPoint(x: px+pw-70, y: H-(py+34)); let wf = NSBezierPath(); wf.move(to: wc); wf.appendArc(withCenter: wc, radius: 19, startAngle: 45, endAngle: 135); wf.close(); fill(wf, ink)
// battery
fill(rr(R(px+pw-48, py+15, 11, 20), 2.5), ink); fill(rr(R(px+pw-45.5, py+12.5, 6, 3), 1), ink)
fill(NSBezierPath(ovalIn: R(px+pw/2-13, py+9, 26, 26)), c(0x000000))
fill(rr(R(px+pw+20, py+170, 6, 80), 3), c(0xbab6ae)); fill(rr(R(px+pw+20, py+290, 6, 150), 3), c(0xbab6ae))

// labels
for (x, t, s) in [(sx+sw/2, "MacBook", "macOS"), (ix+iw/2, "iPhone", "iOS"), (px+pw/2, "Pixel", "Android")] {
  text(t, 38, .semibold, .white, x, 1330, center: true, design: .serif); text(s, 24, .medium, c(0xa9c8ff), x, 1382, center: true, kern: 1) }
text("WebGPU rendering", 26, .medium, c(0xffffff,0.85), W-130, 92, right: true)
text("XAML compiled by XSG", 26, .medium, c(0xffffff,0.85), W-130, 132, right: true)
text("Fluent theme", 26, .medium, c(0xffffff,0.85), W-130, 172, right: true)
text("Mobile support ships only in the OpenAvalon distribution.", 22, .regular, c(0xffffff,0.55), W/2, 1452, center: true, kern: 0.5)

try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: D + "poster.png"))
