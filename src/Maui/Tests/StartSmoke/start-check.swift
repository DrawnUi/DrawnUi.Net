// Starts a Mac app several times, brings its window to the front (no mouse or keyboard input) and
// checks that the app stays open. Needs a logged-in, unlocked Mac with the display on.
//
//   swiftc -o start-check start-check.swift
//   ./start-check <path to .app> [starts = 10] [expected size, e.g. 540x480]
//
// Exit code: 0 = every start stayed open in front (and had the expected size)
//            1 = at least one start crashed or quit, or the window had another size
//            2 = not valid: the window did not come to the front, or the app could not be opened
import Cocoa

setvbuf(stdout, nil, _IOLBF, 0)
let args = CommandLine.arguments
guard args.count > 1, FileManager.default.fileExists(atPath: args[1]) else {
    print("usage: start-check <path to .app> [starts] [WxH]"); exit(2)
}
let app = URL(fileURLWithPath: args[1]).standardizedFileURL
let starts = args.count > 2 ? max(1, Int(args[2]) ?? 10) : 10
let expected: String? = args.count > 3 ? args[3] : nil
let watch = 7.0, needFront = 3.0   // seconds each start is watched / must be seen in front

func spin(_ s: Double) { RunLoop.main.run(until: Date().addingTimeInterval(s)) }

/// The size of the app's window when it is the topmost normal window on the screen.
func topmostSize(_ pid: pid_t) -> String? {
    let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
    guard let w = list.first(where: { $0[kCGWindowLayer as String] as? Int == 0 }),
          w[kCGWindowOwnerPID as String] as? pid_t == pid,
          let b = w[kCGWindowBounds as String], let r = CGRect(dictionaryRepresentation: b as! CFDictionary) else { return nil }
    return "\(Int(r.width))x\(Int(r.height))"
}

/// `open` on a running app brings it forward; NSRunningApplication.activate from a command line
/// program did not do it reliably (another app or a system dialog kept the front).
func bringForward() {
    let p = Process()
    p.executableURL = URL(fileURLWithPath: "/usr/bin/open")
    p.arguments = [app.path]
    try? p.run(); p.waitUntilExit()
}

var passed = 0, crashed = 0, notFront = 0, wrongSize = 0, notOpened = 0
for i in 1...starts {
    let c = NSWorkspace.OpenConfiguration()
    c.activates = true; c.createsNewApplicationInstance = true; c.addsToRecentItems = false
    // After a crash macOS asks "reopen windows?" before the app shows its own window: skip that question.
    c.arguments = ["-ApplePersistenceIgnoreState", "YES"]
    var running: NSRunningApplication?, answered = false
    NSWorkspace.shared.openApplication(at: app, configuration: c) { a, e in
        DispatchQueue.main.async { running = a; if let e { print("open error:", e.localizedDescription) }; answered = true }
    }
    let asked = Date()
    while !answered && Date().timeIntervalSince(asked) < 30 { spin(0.05) }
    guard let a = running else { notOpened += 1; print("\(i): could not be opened"); continue }

    let t0 = Date()
    var front = 0.0, last = Date(), nudges = 0, sizes: [String] = []
    while Date().timeIntervalSince(t0) < watch && !a.isTerminated {
        spin(0.1)
        let now = Date(), step = now.timeIntervalSince(last); last = now
        if NSWorkspace.shared.frontmostApplication?.processIdentifier == a.processIdentifier, let s = topmostSize(a.processIdentifier) {
            front += step
            if sizes.last != s { sizes.append(s) }
        } else if now.timeIntervalSince(t0) > 2, nudges < 3, !a.isTerminated {
            nudges += 1; bringForward(); spin(0.5); last = Date()
        }
    }
    let life = String(format: "%.1f s", Date().timeIntervalSince(t0)), seen = String(format: "%.1f s in front", front)
    if a.isTerminated { crashed += 1; print("\(i): CRASHED OR QUIT after \(life)") }
    else if front < needFront { notFront += 1; print("\(i): NOT VALID, only \(seen)") }
    else if let expected, sizes.last != expected { wrongSize += 1; print("\(i): WRONG SIZE \(sizes), expected \(expected)") }
    else { passed += 1; print("\(i): ok, \(seen), window \(sizes.joined(separator: " then "))") }

    // Closes only what this program opened: every instance from this exact path.
    let ours = NSWorkspace.shared.runningApplications.filter { $0.bundleURL?.standardizedFileURL.path == app.path }
    ours.forEach { $0.terminate() }
    let q = Date()
    while ours.contains(where: { !$0.isTerminated }) && Date().timeIntervalSince(q) < 3 { spin(0.1) }
    ours.filter { !$0.isTerminated }.forEach { $0.forceTerminate() }
    spin(0.5)
}
print("passed \(passed) of \(starts), crashed or quit \(crashed), wrong size \(wrongSize), never in front \(notFront), not opened \(notOpened)")
exit(crashed + wrongSize > 0 ? 1 : (passed == starts ? 0 : 2))
