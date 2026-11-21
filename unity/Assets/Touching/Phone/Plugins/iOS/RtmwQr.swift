// #119 QR로 노트북 찾기: 카메라 화면에서 QR을 읽는다 (Apple Vision, Unity 패키지 추가 없음)
// - 켰을 때만 (C#의 Rtmw_QrScan(1)), 1초에 4번까지. 관절 계산(run)과 다른 작업 줄에서 → 관절 속도에 영향 없음
// - 카메라를 새로 열지 않는다: run()이 관절 계산에 쓴 같은 화면(ARKit · AV 둘 다)을 넘겨준다
// - "touching://"로 시작하는 QR만 받는다. 하나 찾으면 스스로 꺼진다 (C#이 Rtmw_QrTake로 가져감)

import Foundation
import Vision
import CoreVideo

final class RtmwQr {
    static let shared = RtmwQr()
    static let prefix = "touching://"
    private static let everySec = 0.25

    private let queue = DispatchQueue(label: "touching.qr", qos: .userInitiated)
    private let lock = NSLock()
    private var on = false
    private var busy = false
    private var last = 0.0
    private var found = ""          // 찾은 QR 글자 (가져가면 비움)
    private var other = 0           // 우리 것이 아닌 QR을 본 횟수 (화면 안내용)

    func set(_ v: Bool) {
        lock.lock(); on = v; found = ""; other = 0; lock.unlock()
    }

    /// run()이 관절 계산을 마친 뒤 부른다. 꺼져 있거나 바쁘면 바로 돌아감
    func offer(_ pixels: CVPixelBuffer) {
        lock.lock()
        let now = ProcessInfo.processInfo.systemUptime
        guard on, !busy, now - last >= RtmwQr.everySec else { lock.unlock(); return }
        busy = true; last = now
        lock.unlock()
        queue.async {
            let req = VNDetectBarcodesRequest()
            req.symbologies = [.qr]
            try? VNImageRequestHandler(cvPixelBuffer: pixels, options: [:]).perform([req])
            let texts = (req.results ?? []).compactMap { $0.payloadStringValue }
            let mine = texts.first { $0.lowercased().hasPrefix(RtmwQr.prefix) }
            self.lock.lock()
            if self.on {
                if let m = mine { self.found = m; self.on = false }
                else if !texts.isEmpty { self.other += 1 }
            }
            self.busy = false
            self.lock.unlock()
        }
    }

    func take() -> String { lock.lock(); defer { lock.unlock() }; let s = found; found = ""; return s }
    func otherCount() -> Int32 { lock.lock(); defer { lock.unlock() }; return Int32(other) }
}

/// 1 = QR 찾기 시작, 0 = 멈춤
@_cdecl("Rtmw_QrScan")
public func Rtmw_QrScan(_ on: Int32) { RtmwQr.shared.set(on != 0) }

/// 찾은 QR 글자를 buf(UTF-8)에 넣고 바이트 수를 돌려준다. 없으면 0. 가져가면 비워진다.
/// other = 우리 것이 아닌 QR을 본 횟수
@_cdecl("Rtmw_QrTake")
public func Rtmw_QrTake(_ buf: UnsafeMutablePointer<UInt8>, _ cap: Int32, _ other: UnsafeMutablePointer<Int32>) -> Int32 {
    other.pointee = RtmwQr.shared.otherCount()
    let bytes = Array(RtmwQr.shared.take().utf8.prefix(Int(cap)))
    if bytes.isEmpty { return 0 }
    bytes.withUnsafeBufferPointer { buf.update(from: $0.baseAddress!, count: bytes.count) }
    return Int32(bytes.count)
}
