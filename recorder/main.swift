// Records the WorldBox window with the game's audio into an MP4.
// Usage: wbrec <output.mp4> <seconds> [--no-cursor]
// seconds = 0 records until the process receives SIGINT or SIGTERM.
import AVFoundation
import AppKit
import Foundation
import ScreenCaptureKit

let gameBundleId = "com.mkarpenko.worldbox"

final class RecordingDelegate: NSObject, SCRecordingOutputDelegate, SCStreamDelegate {
    var finished = false
    var failed = false
    func recordingOutputDidStartRecording(_ recordingOutput: SCRecordingOutput) {
        FileHandle.standardError.write("recording started\n".data(using: .utf8)!)
    }
    func recordingOutput(_ recordingOutput: SCRecordingOutput, didFailWithError error: Error) {
        FileHandle.standardError.write("recording failed: \(error)\n".data(using: .utf8)!)
        failed = true
        finished = true
    }
    func recordingOutputDidFinishRecording(_ recordingOutput: SCRecordingOutput) {
        FileHandle.standardError.write("recording finished\n".data(using: .utf8)!)
        finished = true
    }
    func stream(_ stream: SCStream, didStopWithError error: Error) {
        FileHandle.standardError.write("stream stopped: \(error)\n".data(using: .utf8)!)
    }
}

func fail(_ message: String) -> Never {
    FileHandle.standardError.write((message + "\n").data(using: .utf8)!)
    exit(1)
}

// Window capture needs a window-server connection, which a plain CLI does not open by itself.
_ = NSApplication.shared

let args = CommandLine.arguments
guard args.count >= 3, let seconds = Double(args[2]) else { fail("usage: wbrec <output.mp4> <seconds>") }
let outputURL = URL(fileURLWithPath: args[1])
try? FileManager.default.removeItem(at: outputURL)

let content: SCShareableContent
do {
    content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: false)
} catch {
    fail("cannot list screen content (screen recording permission missing?): \(error)")
}
// The game can own more than one window (a leftover from switching between fullscreen and windowed);
// the one on screen is the one being played.
let allGameWindows = content.windows.filter { $0.owningApplication?.bundleIdentifier == gameBundleId && $0.windowLayer == 0 }
let onScreen = allGameWindows.filter { $0.isOnScreen }
let gameWindows = onScreen.isEmpty ? allGameWindows : onScreen
guard let window = gameWindows.max(by: { $0.frame.width * $0.frame.height < $1.frame.width * $1.frame.height }) else {
    fail("WorldBox is not running or has no window")
}
// A window filter also works when the game is fullscreen on another Space.
let filter = SCContentFilter(desktopIndependentWindow: window)
let config = SCStreamConfiguration()
let scale = CGFloat(filter.pointPixelScale)
config.width = Int(window.frame.width * scale) / 2 * 2
config.height = Int(window.frame.height * scale) / 2 * 2
config.minimumFrameInterval = CMTime(value: 1, timescale: 120)   // sample faster than the game draws (60), so no game frame is missed
config.showsCursor = !args.contains("--no-cursor")
// A windowed game has a title bar; leave it out of the video.
// Fullscreen on a notched display fills the screen below the notch, so compare against that height.
let screens = NSScreen.screens
let isFullscreen = screens.contains { abs(window.frame.width - $0.frame.width) < 2 && window.frame.height >= $0.frame.height - $0.safeAreaInsets.top - 2 }
var titleBar: CGFloat = 0
if !isFullscreen {
    let content = NSWindow.contentRect(forFrameRect: window.frame, styleMask: [.titled, .closable, .miniaturizable, .resizable])
    titleBar = window.frame.height - content.height
    // When the caller knows the exact size of the game picture (--content WIDTH HEIGHT, in pixels), use that:
    // the estimate above can be a few points off, which would shave rows off the video.
    if let i = args.firstIndex(of: "--content"), args.count > i + 2, let ch = Double(args[i + 2]), ch > 0 {
        let exact = window.frame.height - CGFloat(ch) / scale
        if exact >= 0 && exact < 80 { titleBar = exact }
    }
    config.sourceRect = CGRect(x: 0, y: titleBar, width: window.frame.width, height: window.frame.height - titleBar)
    config.height = Int((window.frame.height - titleBar) * scale) / 2 * 2
}
config.capturesAudio = true
config.sampleRate = 48000
config.channelCount = 2

let delegate = RecordingDelegate()
let stream = SCStream(filter: filter, configuration: config, delegate: delegate)
let recConfig = SCRecordingOutputConfiguration()
recConfig.outputURL = outputURL
recConfig.outputFileType = .mp4
recConfig.videoCodecType = .h264
let recOutput = SCRecordingOutput(configuration: recConfig, delegate: delegate)
do {
    // Capture runs for a moment before the file is opened: the first second of a fresh capture delivers
    // frames unevenly, which would show as stutter at the start of every video.
    try await stream.startCapture()
    try await Task.sleep(nanoseconds: 1_200_000_000)
    try stream.addRecordingOutput(recOutput)
} catch {
    fail("cannot start capture: \(error)")
}
// Stop after the given time, or on SIGINT/SIGTERM (used for open-ended recordings).
signal(SIGINT, SIG_IGN)
signal(SIGTERM, SIG_IGN)
final class StopFlag: @unchecked Sendable { var stop = false }
let flag = StopFlag()
let sources = [SIGINT, SIGTERM].map { sig -> DispatchSourceSignal in
    let src = DispatchSource.makeSignalSource(signal: sig, queue: .global())
    src.setEventHandler { flag.stop = true }
    src.resume()
    return src
}
let began = Date()
while !flag.stop && !delegate.finished && (seconds <= 0 || Date().timeIntervalSince(began) < seconds) {
    try await Task.sleep(nanoseconds: 20_000_000)
}
let recorded = Date().timeIntervalSince(began)
_ = sources
try await stream.stopCapture()
// The file is only playable once the recorder has written its index, so wait for that.
var waited = 0
while !delegate.finished && waited < 100 {
    try await Task.sleep(nanoseconds: 100_000_000)
    waited += 1
}
if !delegate.finished || delegate.failed { fail("recording did not finish cleanly") }
print("{\"file\":\"\(outputURL.path)\",\"width\":\(config.width),\"height\":\(config.height),\"seconds\":\(String(format: "%.2f", recorded))}")
