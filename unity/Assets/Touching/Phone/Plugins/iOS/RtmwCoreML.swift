// #31 · 결정 0008: 아이폰에서 RTMW를 Core ML(Neural Engine)로 실행하는 Swift 쪽.
// Unity(C#)는 [DllImport("__Internal")]로 아래 @_cdecl 함수들을 부른다.
//
// 흐름 (2단계)
//   C# Rtmw_Submit(AR 세션 주소)  ← 카메라 새 화면마다 (초당 60번)
//     → ① ARKit에서 지금 화면을 직접 꺼냄 (영상 복사 없음)
//     → 계산 중이면 버림 (쌓지 않음)
//     → [뒤쪽 작업 줄] ②③ 세로로 돌리고 288×384로 줄이고 BGRA로 (GPU 한 번)
//                      ④⑤ 모델 (색 맞추기는 모델 안, RGB) → ⑥ 가장 큰 칸 찾기
//   C# Rtmw_GetLatest(...)  ← 매 프레임 "새 결과 있어?" 확인
// 영상은 기기 밖으로 나가지 않는다. Unity에 넘기는 것은 133×(x, y, 신뢰도) + 촬영 시각뿐.

import Foundation
import CoreML
import ARKit
import CoreImage

private let kJoints = 133

final class RtmwState {
    static var model: MLModel?
    static var inW = 288, inH = 384           // 모델 입력 (가로, 세로) — 불러올 때 모델에서 읽음
    static let queue = DispatchQueue(label: "touching.rtmw", qos: .userInteractive)
    static let ciContext = CIContext(options: [.cacheIntermediates: false])
    static var inputBuffer: CVPixelBuffer?    // 한 번 만들어 계속 재사용 (한 번에 하나만 계산하니까)

    // 결과 (뒤쪽 작업 줄이 쓰고 Unity가 읽음 → lock)
    static let lock = NSLock()
    static var busy = false
    static var seq: Int32 = 0                 // 결과 번호 (새 결과마다 +1)
    static var dropped: Int32 = 0             // 계산 중이라 버린 화면 수
    static var points = [Float](repeating: 0, count: kJoints * 3)   // x, y, 신뢰도 (x,y는 세로 1440×1920 기준 px)
    static var timestamp: Double = 0          // 촬영 시각 (ARFrame.timestamp, 초)
    static var prepMs: Double = 0             // ②③ 돌리기·줄이기
    static var inferMs: Double = 0            // ④⑤ 모델
    static var decodeMs: Double = 0           // ⑥ 답 읽기
    static var srcW: Int32 = 0, srcH: Int32 = 0   // 원래 카메라 화면 (가로 기준)
}

/// 컴파일된 모델(.mlmodelc) 경로를 받아 불러온다. 걸린 시간(ms)을 돌려준다. 실패하면 -1.
@_cdecl("Rtmw_Load")
public func Rtmw_Load(_ pathPtr: UnsafePointer<CChar>) -> Double {
    let path = String(cString: pathPtr)
    let config = MLModelConfiguration()
    config.computeUnits = .all   // Neural Engine 우선, 안 되는 연산만 GPU·CPU (Xcode 측정과 같은 설정)

    let t0 = CFAbsoluteTimeGetCurrent()
    do {
        let model = try MLModel(contentsOf: URL(fileURLWithPath: path), configuration: config)
        RtmwState.model = model
        let ms = (CFAbsoluteTimeGetCurrent() - t0) * 1000
        if let c = model.modelDescription.inputDescriptionsByName["image"]?.imageConstraint {
            RtmwState.inW = c.pixelsWide
            RtmwState.inH = c.pixelsHigh
        }
        let ins = model.modelDescription.inputDescriptionsByName.keys.sorted()
        let outs = model.modelDescription.outputDescriptionsByName.keys.sorted()
        NSLog("[RtmwCoreML] 불러옴 %.0fms · 입력 %@ %dx%d · 출력 %@", ms, ins.description,
              RtmwState.inW, RtmwState.inH, outs.description)
        return ms
    } catch {
        NSLog("[RtmwCoreML] 불러오기 실패: %@ (%@)", path, error.localizedDescription)
        return -1
    }
}

/// AR Foundation이 주는 세션 주소(XRSessionSubsystem.nativePtr)를 받아 지금 화면을 계산에 넣는다.
/// 반환: 1 = 넣음, 0 = 계산 중이라 버림, -1 모델 없음, -2 세션 주소 없음, -3 세션 못 찾음, -4 화면 없음
@_cdecl("Rtmw_Submit")
public func Rtmw_Submit(_ nativeSession: UnsafeRawPointer?) -> Int32 {
    guard let model = RtmwState.model else { return -1 }
    guard let ns = nativeSession else { return -2 }

    // AR Foundation(ARKit)의 nativePtr = { int version; void* ARSession } 구조
    guard let sessionPtr = ns.load(fromByteOffset: 8, as: UnsafeRawPointer?.self) else { return -3 }
    let session = Unmanaged<ARSession>.fromOpaque(sessionPtr).takeUnretainedValue()
    guard let frame = session.currentFrame else { return -4 }

    RtmwState.lock.lock()
    if RtmwState.busy {                       // 밀리면 버린다
        RtmwState.dropped += 1
        RtmwState.lock.unlock()
        return 0
    }
    RtmwState.busy = true
    RtmwState.lock.unlock()

    let pixels = frame.capturedImage          // 1920×1440 YCbCr (가로) — 복사 아님, 참조만
    let ts = frame.timestamp
    RtmwState.queue.async {
        run(model: model, pixels: pixels, timestamp: ts)
        RtmwState.lock.lock(); RtmwState.busy = false; RtmwState.lock.unlock()
    }
    return 1
}

/// 가장 최근 결과를 꺼낸다. out은 133×3 float. 반환 = 결과 번호(seq). 아직 없으면 0.
/// times(5개): 촬영 시각(초), 돌리기·줄이기 ms, 모델 ms, 답 읽기 ms, 버린 화면 수
@_cdecl("Rtmw_GetLatest")
public func Rtmw_GetLatest(_ out: UnsafeMutablePointer<Float>, _ times: UnsafeMutablePointer<Double>) -> Int32 {
    RtmwState.lock.lock(); defer { RtmwState.lock.unlock() }
    RtmwState.points.withUnsafeBufferPointer { out.update(from: $0.baseAddress!, count: kJoints * 3) }
    times[0] = RtmwState.timestamp
    times[1] = RtmwState.prepMs
    times[2] = RtmwState.inferMs
    times[3] = RtmwState.decodeMs
    times[4] = Double(RtmwState.dropped)
    return RtmwState.seq
}

// MARK: - 뒤쪽 작업 줄에서 하는 일

private func run(model: MLModel, pixels: CVPixelBuffer, timestamp: Double) {
    let W = RtmwState.inW, H = RtmwState.inH
    let srcW = CVPixelBufferGetWidth(pixels), srcH = CVPixelBufferGetHeight(pixels)

    // ②③ 세로로 돌리고(시계 방향 90°) 288×384로 줄이고 BGRA로 — GPU 한 번
    let t0 = CFAbsoluteTimeGetCurrent()
    guard let input = inputBuffer(W, H) else { failLog("입력 버퍼 만들기 실패"); return }
    var img = CIImage(cvPixelBuffer: pixels).oriented(.right)        // 1440×1920 세로
    let scale = CGFloat(W) / img.extent.width                         // 288/1440 = 0.2
    img = img.transformed(by: CGAffineTransform(scaleX: scale, y: CGFloat(H) / img.extent.height))
    img = img.transformed(by: CGAffineTransform(translationX: -img.extent.origin.x, y: -img.extent.origin.y))
    RtmwState.ciContext.render(img, to: input)

    // ④⑤ 모델 (색 맞추기는 모델 안)
    let t1 = CFAbsoluteTimeGetCurrent()
    let out: MLFeatureProvider
    do {
        let provider = try MLDictionaryFeatureProvider(dictionary: ["image": MLFeatureValue(pixelBuffer: input)])
        out = try model.prediction(from: provider)
    } catch {
        failLog("계산 실패: \(error.localizedDescription)")
        return
    }
    guard let sx = out.featureValue(for: "simcc_x")?.multiArrayValue,
          let sy = out.featureValue(for: "simcc_y")?.multiArrayValue else {
        failLog("출력 이름이 다름: \(out.featureNames)")
        return
    }

    // ⑥ 답 읽기: 관절마다 점수표에서 가장 큰 칸 → 위치(칸/2), 그 점수 → 신뢰도
    let t2 = CFAbsoluteTimeGetCurrent()
    let xs = argmaxRows(sx), ys = argmaxRows(sy)
    let back = 1.0 / Float(scale)            // 288×384 → 세로 1440×1920 기준으로 되돌리기 (×5)
    var pts = [Float](repeating: 0, count: kJoints * 3)
    for j in 0..<kJoints {
        pts[j * 3 + 0] = Float(xs.idx[j]) * 0.5 * back
        pts[j * 3 + 1] = Float(ys.idx[j]) * 0.5 * back
        pts[j * 3 + 2] = min(xs.val[j], ys.val[j])
    }
    let t3 = CFAbsoluteTimeGetCurrent()

    RtmwState.lock.lock()
    RtmwState.points = pts
    RtmwState.timestamp = timestamp
    RtmwState.prepMs = (t1 - t0) * 1000
    RtmwState.inferMs = (t2 - t1) * 1000
    RtmwState.decodeMs = (t3 - t2) * 1000
    RtmwState.srcW = Int32(srcW); RtmwState.srcH = Int32(srcH)
    RtmwState.seq &+= 1
    RtmwState.lock.unlock()
}

private var failCount = 0
private func failLog(_ msg: String) {
    failCount += 1
    if failCount <= 3 || failCount % 100 == 0 { NSLog("[RtmwCoreML] %@ (%d번째)", msg, failCount) }
}

private func inputBuffer(_ w: Int, _ h: Int) -> CVPixelBuffer? {
    if let b = RtmwState.inputBuffer, CVPixelBufferGetWidth(b) == w, CVPixelBufferGetHeight(b) == h { return b }
    var b: CVPixelBuffer?
    let attrs: [CFString: Any] = [kCVPixelBufferIOSurfacePropertiesKey: [:] as CFDictionary,
                                  kCVPixelBufferMetalCompatibilityKey: true]
    CVPixelBufferCreate(nil, w, h, kCVPixelFormatType_32BGRA, attrs as CFDictionary, &b)
    RtmwState.inputBuffer = b
    return b
}

/// [1, 133, N] 배열에서 줄마다 가장 큰 값의 위치와 값
private func argmaxRows(_ a: MLMultiArray) -> (idx: [Int], val: [Float]) {
    let rows = a.shape[1].intValue, n = a.shape[2].intValue
    let rs = a.strides[1].intValue, cs = a.strides[2].intValue
    var idx = [Int](repeating: 0, count: rows), val = [Float](repeating: -.infinity, count: rows)
    func scan<T>(_ p: UnsafePointer<T>, _ f: (T) -> Float) {
        for r in 0..<rows {
            var best = -Float.infinity, bi = 0
            let base = p + r * rs
            for i in 0..<n { let v = f(base[i * cs]); if v > best { best = v; bi = i } }
            idx[r] = bi; val[r] = best
        }
    }
    switch a.dataType {
    case .float16:
        scan(a.dataPointer.assumingMemoryBound(to: Float16.self)) { Float($0) }
    case .float32:
        scan(a.dataPointer.assumingMemoryBound(to: Float.self)) { $0 }
    default:
        for r in 0..<rows {
            for i in 0..<n {
                let v = a[[0, NSNumber(value: r), NSNumber(value: i)]].floatValue
                if v > val[r] { val[r] = v; idx[r] = i }
            }
        }
    }
    return (idx, val)
}
