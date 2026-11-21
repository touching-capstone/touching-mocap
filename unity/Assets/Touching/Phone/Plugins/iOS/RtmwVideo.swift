// #102 폰 → 노트북 영상 (결정 0009 확정 조건 측정용 시험). 제품 기능이 아니라 지연·fps를 재는 시험이다.
// 이미 계산에 쓰는 카메라 화면(새로 카메라를 열지 않음)에서 센터 스테이지 칸만 잘라 480p로 줄이고 JPEG로 압축해 둔다.
// 보내는 건 Unity(C#, Net/VideoSender.cs)가 TCP 9871로 한다 (찍은 시각을 노트북 시계로 바꾸는 시계 맞추기가 C#에 있어서).
//
// 규칙 (#102 B 제안)
//   - 시작값 480p · 15fps. 영상은 저장하지 않고 내 노트북으로만 (결정 0009)
//   - 밀리면 버린다: 압축 중이면 새 화면은 버리고, C#이 아직 안 보낸 장은 새 장으로 덮어쓴다 (쌓지 않음)
//   - 관절 계산을 늦추지 않게 따로 작업 줄에서 압축

import Foundation
import CoreImage

final class RtmwVideo {
    static let shared = RtmwVideo()

    private let queue = DispatchQueue(label: "touching.video", qos: .userInitiated)
    private let ctx = CIContext(options: [.cacheIntermediates: false])
    private let srgb = CGColorSpace(name: CGColorSpace.sRGB)!
    private let lock = NSLock()

    private var enabled = false
    private var interval = 1.0 / 15
    private var quality: Float = 0.6
    private var busy = false
    private var lastTs = -1.0

    // C#이 읽는 것 (lock)
    private var latest = Data()
    private var latestTs = 0.0
    private var latestSeq: Int32 = 0
    private var encodeMs = 0.0
    private var latestW = 0, latestH = 0

    func set(enabled on: Bool, fps: Double, quality q: Float) {
        lock.lock()
        enabled = on; interval = 1.0 / max(1, fps); quality = q; lastTs = -1
        if !on { latest = Data() }
        lock.unlock()
    }

    /// 계산 줄(run)에서 매 화면 부른다. 켜져 있고, 압축 중이 아니고, 간격이 지났을 때만 압축
    func submit(_ pixels: CVPixelBuffer, rot: Int, crop: CGRect, outW: Int, outH: Int, timestamp ts: Double) {
        lock.lock()
        if !enabled || busy || (lastTs >= 0 && ts - lastTs < interval - 0.004) { lock.unlock(); return }
        busy = true; lastTs = ts
        let q = quality
        lock.unlock()
        queue.async { [self] in
            let t0 = CFAbsoluteTimeGetCurrent()
            let img = RtmwInput.make(CIImage(cvPixelBuffer: pixels), rot: rot, crop: crop, outW: outW, outH: outH)
            let data = ctx.jpegRepresentation(of: img, colorSpace: srgb,
                                              options: [CIImageRepresentationOption(rawValue: kCGImageDestinationLossyCompressionQuality as String): q])
            let ms = (CFAbsoluteTimeGetCurrent() - t0) * 1000
            lock.lock()
            if let data, enabled { latest = data; latestTs = ts; latestSeq &+= 1; encodeMs = ms; latestW = outW; latestH = outH }
            busy = false
            lock.unlock()
        }
    }

    /// 가장 최근 장을 buf에 복사. info = [찍은 시각(초, 폰 시계), 장 번호, 압축 ms, 가로, 세로]. 반환 = 바이트 수 (없거나 buf가 작으면 0)
    func copyLatest(_ buf: UnsafeMutablePointer<UInt8>, _ cap: Int, _ info: UnsafeMutablePointer<Double>) -> Int32 {
        lock.lock(); defer { lock.unlock() }
        info[0] = latestTs; info[1] = Double(latestSeq); info[2] = encodeMs; info[3] = Double(latestW); info[4] = Double(latestH)
        guard !latest.isEmpty, latest.count <= cap else { return 0 }
        latest.copyBytes(to: buf, count: latest.count)
        return Int32(latest.count)
    }
}

/// 영상 압축 켬(1)/끔(0), fps, JPEG 품질(0~1)
@_cdecl("Rtmw_VideoSet")
public func Rtmw_VideoSet(_ on: Int32, _ fps: Double, _ quality: Float) {
    RtmwVideo.shared.set(enabled: on != 0, fps: fps, quality: quality)
}

/// 가장 최근 JPEG. info(5개) = 찍은 시각(초, 폰 시계), 장 번호, 압축 ms, 가로, 세로. 반환 = 바이트 수
@_cdecl("Rtmw_VideoGetLatest")
public func Rtmw_VideoGetLatest(_ buf: UnsafeMutablePointer<UInt8>, _ cap: Int32, _ info: UnsafeMutablePointer<Double>) -> Int32 {
    RtmwVideo.shared.copyLatest(buf, Int(cap), info)
}
