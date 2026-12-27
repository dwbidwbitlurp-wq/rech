// SPDX-License-Identifier: GPL-3.0-or-later
import AppKit
import QuartzCore

// Core Animation interpolates between microphone levels on the display clock.
// No timer, polling or per-frame CPU rendering when the strip is hidden.
final class Wave: NSView {
    private var bars = [CALayer]()
    private var previous = Array(repeating: CGFloat(0), count: 9)
    private var next = 0

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        for i in 0..<previous.count {
            let bar = CALayer()
            bar.bounds = CGRect(x: 0, y: 0, width: 2.4, height: 3)
            bar.position = CGPoint(x: 3 + CGFloat(i) * 4.5, y: frame.height / 2)
            bar.cornerRadius = 1.2
            layer?.addSublayer(bar)
            bars.append(bar)
        }
        reset()
    }
    required init?(coder: NSCoder) { nil }

    nonisolated static func level(_ data: Data) -> CGFloat {
        let peak = data.withUnsafeBytes { (bytes: UnsafeRawBufferPointer) -> Int in
            var highest = 0
            for i in stride(from: 0, to: bytes.count - 1, by: 16) {
                let sample = Int16(bitPattern: UInt16(bytes[i]) | (UInt16(bytes[i+1]) << 8))
                highest = max(highest, abs(Int(sample)))
            }
            return highest
        }
        return min(1, sqrt(CGFloat(peak) / 14000))
    }

    func reset() {
        CATransaction.begin(); CATransaction.setDisableActions(true)
        next = 0
        for i in bars.indices {
            previous[i] = 0
            bars[i].removeAllAnimations()
            bars[i].backgroundColor = NSColor.labelColor.cgColor
            bars[i].bounds.size.height = 3
        }
        CATransaction.commit()
    }

    func push(_ level: CGFloat) {
        previous[next] = level
        next = (next + 1) % bars.count
        CATransaction.begin()
        CATransaction.setAnimationDuration(0.085)
        CATransaction.setAnimationTimingFunction(CAMediaTimingFunction(name: .easeOut))
        for i in bars.indices {
            let sample = previous[(next + i) % bars.count]
            let weight = 1 - CGFloat(abs(i - 4)) * 0.13
            bars[i].bounds.size.height = 3 + sample * weight * 15
        }
        CATransaction.commit()
    }
}
