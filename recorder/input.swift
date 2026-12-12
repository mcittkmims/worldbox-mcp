// wbinput: sends real mouse and keyboard input to the WorldBox window.
// Reads one command per line on stdin, answers one line per command ("ok ..." or "error ...").
//   window                      -> "ok x y width height" of the game picture, in screen points
//   move X Y SECONDS            -> glide the cursor to a screen point (drags if a button is down)
//   down left|right, up left|right
//   keydown CODE, keyup CODE    -> macOS virtual key codes
//   scroll DX DY                -> turn the mouse wheel by that many pixels at the cursor
//   reset                       -> release everything still held
// Needs the Accessibility permission for the app that launched it.
import AppKit
import CoreGraphics
import Foundation

let gameBundleId = "com.mkarpenko.worldbox"
setvbuf(stdout, nil, _IOLBF, 0)
let source = CGEventSource(stateID: .hidSystemState)
var held: [CGMouseButton: Bool] = [.left: false, .right: false]
var keysDown = Set<CGKeyCode>()
var pos: CGPoint = CGEvent(source: nil)?.location ?? .zero

func gameRect() -> CGRect? {
    guard let app = NSRunningApplication.runningApplications(withBundleIdentifier: gameBundleId).first,
          let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] else { return nil }
    var best: CGRect? = nil
    for w in list where (w[kCGWindowOwnerPID as String] as? pid_t) == app.processIdentifier {
        guard let b = w[kCGWindowBounds as String] as? [String: CGFloat], (w[kCGWindowLayer as String] as? Int) == 0 else { continue }
        let r = CGRect(x: b["X"] ?? 0, y: b["Y"] ?? 0, width: b["Width"] ?? 0, height: b["Height"] ?? 0)
        if best == nil || r.width * r.height > best!.width * best!.height { best = r }
    }
    guard var r = best else { return nil }
    // A windowed game has a title bar above the picture; fullscreen (below the notch) does not.
    let full = NSScreen.screens.contains { abs(r.width - $0.frame.width) < 2 && r.height >= $0.frame.height - $0.safeAreaInsets.top - 2 }
    if !full {
        let content = NSWindow.contentRect(forFrameRect: r, styleMask: [.titled, .closable, .miniaturizable, .resizable])
        let bar = r.height - content.height
        r = CGRect(x: r.minX, y: r.minY + bar, width: r.width, height: r.height - bar)
    }
    return r
}

func postMouse(_ type: CGEventType, _ p: CGPoint, _ button: CGMouseButton, dx: Double = 0, dy: Double = 0) {
    guard let e = CGEvent(mouseEventSource: source, mouseType: type, mouseCursorPosition: p, mouseButton: button) else { return }
    e.setIntegerValueField(.mouseEventDeltaX, value: Int64(dx.rounded()))
    e.setIntegerValueField(.mouseEventDeltaY, value: Int64(dy.rounded()))
    e.post(tap: .cghidEventTap)
}

func moveType() -> (CGEventType, CGMouseButton) {
    if held[.left] == true { return (.leftMouseDragged, .left) }
    if held[.right] == true { return (.rightMouseDragged, .right) }
    return (.mouseMoved, .left)
}

func move(to target: CGPoint, seconds: Double) {
    // Position follows the real clock, so the glide ends on time even if this process is scheduled late.
    let start = pos
    let t0 = DispatchTime.now().uptimeNanoseconds
    while true {
        let elapsed = Double(DispatchTime.now().uptimeNanoseconds - t0) / 1e9
        let t = seconds <= 0 ? 1 : min(1, elapsed / seconds)
        let p = CGPoint(x: start.x + (target.x - start.x) * t, y: start.y + (target.y - start.y) * t)
        let (type, button) = moveType()
        postMouse(type, p, button, dx: Double(p.x - pos.x), dy: Double(p.y - pos.y))
        pos = p
        if t >= 1 { break }
        usleep(4000)
    }
}

func key(_ code: CGKeyCode, down: Bool) {
    CGEvent(keyboardEventSource: source, virtualKey: code, keyDown: down)?.post(tap: .cghidEventTap)
    if down { keysDown.insert(code) } else { keysDown.remove(code) }
}

func reset() {
    if held[.left] == true { postMouse(.leftMouseUp, pos, .left); held[.left] = false }
    if held[.right] == true { postMouse(.rightMouseUp, pos, .right); held[.right] = false }
    for k in keysDown { key(k, down: false) }
}

pthread_set_qos_class_self_np(QOS_CLASS_USER_INTERACTIVE, 0)
let activity = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .latencyCritical], reason: "sending input")
guard CGPreflightPostEventAccess() else {
    print("error no permission: allow the app running this tool under System Settings > Privacy & Security > Accessibility")
    exit(2)
}
signal(SIGTERM) { _ in reset(); exit(0) }
signal(SIGINT) { _ in reset(); exit(0) }

while let line = readLine() {
    let a = line.split(separator: " ").map(String.init)
    guard let cmd = a.first else { continue }
    switch cmd {
    case "window":
        if let r = gameRect() { print("ok \(r.minX) \(r.minY) \(r.width) \(r.height)") } else { print("error WorldBox has no window on screen") }
    case "move":
        guard a.count >= 3, let x = Double(a[1]), let y = Double(a[2]) else { print("error usage: move X Y SECONDS"); continue }
        move(to: CGPoint(x: x, y: y), seconds: a.count > 3 ? Double(a[3]) ?? 0 : 0)
        print("ok")
    case "down", "up":
        guard a.count >= 2, a[1] == "left" || a[1] == "right" else { print("error usage: \(cmd) left|right"); continue }
        let b: CGMouseButton = a[1] == "left" ? .left : .right
        let type: CGEventType = cmd == "down" ? (b == .left ? .leftMouseDown : .rightMouseDown) : (b == .left ? .leftMouseUp : .rightMouseUp)
        postMouse(type, pos, b)
        held[b] = cmd == "down"
        print("ok")
    case "keydown", "keyup":
        guard a.count >= 2, let c = UInt16(a[1]) else { print("error usage: \(cmd) CODE"); continue }
        key(c, down: cmd == "keydown")
        print("ok")
    case "scroll":
        // Wheel movement in pixels at the cursor: positive dy scrolls up, positive dx scrolls left. Sent in small steps so it looks natural.
        guard a.count >= 3, let dx = Double(a[1]), let dy = Double(a[2]) else { print("error usage: scroll DX DY"); continue }
        let n = max(1, Int(max(abs(dx), abs(dy)) / 12))
        for _ in 0..<n {
            if let e = CGEvent(scrollWheelEvent2Source: source, units: .pixel, wheelCount: 2, wheel1: Int32((dy / Double(n)).rounded()), wheel2: Int32((dx / Double(n)).rounded()), wheel3: 0) {
                e.location = pos
                e.post(tap: .cghidEventTap)
            }
            usleep(12000)
        }
        print("ok")
    case "reset":
        reset(); print("ok")
    default:
        print("error unknown command \(cmd)")
    }
}
reset()
