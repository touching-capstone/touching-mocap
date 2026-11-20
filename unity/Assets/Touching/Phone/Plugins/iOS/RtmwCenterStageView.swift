// 센터 스테이지 영상: 가상 카메라 칸(RtmwCenterStage)만 잘라 작은 영상(480p)으로 만든다.
// 지금은 폰 화면에 띄워 움직임을 맞춰 보는 용도 (Unity가 Metal 텍스처로 바로 그림, 복사 없음).
// #102에서 노트북으로 보낼 영상도 이 화면을 압축해서 보낸다 (결정 0009: 영상은 내 노트북으로만, 저장 안 함).
//
// 관절 계산 줄(touching.rtmw)을 늦추지 않게 따로 작업 줄에서 그리고, 그리는 중이면 이번 화면은 버린다.
// 화면 3장을 돌려 쓴다: Unity가 앞 장을 그리는 동안 다음 장에 쓴다.

import Foundation
import CoreImage
import CoreVideo
import Metal

final class RtmwCenterStageView {
    static let shared = RtmwCenterStageView()

    private let queue = DispatchQueue(label: "touching.centerstage", qos: .userInitiated)
    private let lock = NSLock()
    private var busy = false
    private let device = MTLCreateSystemDefaultDevice()
    private lazy var ctx: CIContext = device.map { CIContext(mtlDevice: $0, options: [.cacheIntermediates: false]) }
        ?? CIContext(options: [.cacheIntermediates: false])
    private var cache: CVMetalTextureCache?

    private struct Slot { let buf: CVPixelBuffer; let cvTex: CVMetalTexture; let tex: MTLTexture }
    private var slots: [Slot] = []
    private var retired: [Slot] = []        // 크기가 바뀌어 안 쓰는 장 (Unity가 아직 그리고 있을 수 있어 지우지 않음, 방향 바꿀 때만 생김)
    private var next = 0

    // Unity가 읽는 것 (lock)
    private(set) var front: MTLTexture?
    private(set) var frontW = 0, frontH = 0, frontRot = 0
    private(set) var renderMs = 0.0
    private(set) var count: Int32 = 0

    /// 이번 카메라 화면에서 crop(똑바로 좌표)만 잘라 outW×outH로. 그리는 중이면 버린다
    func submit(_ pixels: CVPixelBuffer, rot: Int, crop: CGRect, outW: Int, outH: Int) {
        lock.lock()
        if busy { lock.unlock(); return }
        busy = true
        lock.unlock()
        queue.async { [self] in
            let t0 = CFAbsoluteTimeGetCurrent()
            if let s = slot(outW, outH) {
                let img = RtmwInput.make(CIImage(cvPixelBuffer: pixels), rot: rot, crop: crop, outW: outW, outH: outH)
                ctx.render(img, to: s.buf)
                let ms = (CFAbsoluteTimeGetCurrent() - t0) * 1000
                lock.lock()
                front = s.tex; frontW = outW; frontH = outH; frontRot = rot; renderMs = ms; count &+= 1
                lock.unlock()
            }
            lock.lock(); busy = false; lock.unlock()
        }
    }

    /// 다음에 쓸 장 (크기가 바뀌면 새로 3장)
    private func slot(_ w: Int, _ h: Int) -> Slot? {
        if slots.first.map({ CVPixelBufferGetWidth($0.buf) != w || CVPixelBufferGetHeight($0.buf) != h }) ?? true {
            retired += slots; slots = []
            guard let device else { return nil }
            if cache == nil { CVMetalTextureCacheCreate(nil, nil, device, nil, &cache) }
            guard let cache else { return nil }
            let attrs: [CFString: Any] = [kCVPixelBufferIOSurfacePropertiesKey: [:] as CFDictionary,
                                          kCVPixelBufferMetalCompatibilityKey: true]
            for _ in 0..<3 {
                var b: CVPixelBuffer?
                CVPixelBufferCreate(nil, w, h, kCVPixelFormatType_32BGRA, attrs as CFDictionary, &b)
                var cv: CVMetalTexture?
                // Unity 색 공간이 Linear → sRGB 텍스처로 줘야 색이 맞다 (Core Image는 sRGB로 씀)
                guard let b, CVMetalTextureCacheCreateTextureFromImage(nil, cache, b, nil, .bgra8Unorm_srgb, w, h, 0, &cv) == kCVReturnSuccess,
                      let cv, let tex = CVMetalTextureGetTexture(cv) else { return nil }
                slots.append(Slot(buf: b, cvTex: cv, tex: tex))
            }
            next = 0
        }
        // Unity가 그리고 있을 앞 장은 건너뛴다
        lock.lock(); let busyTex = front; lock.unlock()
        var s = slots[next % 3]
        if s.tex === busyTex { next += 1; s = slots[next % 3] }
        next += 1
        return s
    }

    /// Unity용: 가장 최근 장의 MTLTexture 주소 (없으면 nil). info = [가로, 세로, 방향, 그린 µs, 장 번호]
    func latest(_ info: UnsafeMutablePointer<Int32>) -> UnsafeMutableRawPointer? {
        lock.lock(); defer { lock.unlock() }
        info[0] = Int32(frontW); info[1] = Int32(frontH); info[2] = Int32(frontRot)
        info[3] = Int32(renderMs * 1000); info[4] = count
        guard let f = front else { return nil }
        return Unmanaged.passUnretained(f as AnyObject).toOpaque()
    }
}
