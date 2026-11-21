// #31 · 결정 0008: 아이폰에서 RTMW를 Core ML(Neural Engine)로 실행하는 Swift 쪽.
// Unity(C#)는 [DllImport("__Internal")]로 아래 @_cdecl 함수들을 부른다.
//
// 흐름 (2단계)
//   C# Rtmw_Submit(AR 세션 주소)  ← 카메라 새 화면마다 (초당 60번)
//     → ① ARKit에서 지금 화면을 직접 꺼냄 (영상 복사 없음)
//     → 계산 중이면 버림 (쌓지 않음)
//     → [뒤쪽 작업 줄] ②③ 똑바로 돌리고, 사람 칸만 잘라 288×384로 줄이고 BGRA로 (GPU 한 번, RtmwFraming.swift)
//                      ④⑤ 모델 (색 맞추기는 모델 안, RGB) → ⑥ 가장 큰 칸 찾기 → 센서 좌표로 되돌림
//   C# Rtmw_GetLatest(...)  ← 매 프레임 "새 결과 있어?" 확인
// 영상은 기기 밖으로 나가지 않는다. Unity에 넘기는 것은 133×(x, y, 신뢰도) + 촬영 시각뿐.

import Foundation
import CoreML
import ARKit
import CoreImage
import QuartzCore

private let kJoints = 133

final class RtmwState {
    static var model: MLModel?
    static var modelPath = ""                 // 계산 장치를 바꿀 때 다시 불러오려고 기억
    // 기본: ANE+CPU (#31 측정: ANE용으로 고친 모델에서 평균 9.7ms·60fps, GPU+CPU 13.6ms, .all은 장치를 오가며 느림)
    static var units: MLComputeUnits = {
        if #available(iOS 16.0, *) { return .cpuAndNeuralEngine } else { return .all }
    }()
    static var inW = 288, inH = 384           // 모델 입력 (가로, 세로) — 불러올 때 모델에서 읽음
    static let queue = DispatchQueue(label: "touching.rtmw", qos: .userInteractive)
    static let ciContext = CIContext(options: [.cacheIntermediates: false])
    static var inputBuffer: CVPixelBuffer?    // 한 번 만들어 계속 재사용 (한 번에 하나만 계산하니까)

    // 결과 (뒤쪽 작업 줄이 쓰고 Unity가 읽음 → lock)
    static let lock = NSLock()
    static var busy = false
    static var lastSubmittedTs: Double = 0    // 같은 카메라 화면을 두 번 넣지 않게 (촬영 시각으로 구분)
    // #36 자동 넣기: Unity 화면 프레임과 상관없이 새 카메라 화면을 직접 확인해서 넣는다
    static let autoQueue = DispatchQueue(label: "touching.rtmw.auto", qos: .userInteractive)
    static var autoTimer: DispatchSourceTimer?
    static weak var autoSession: ARSession?
    static var seq: Int32 = 0                 // 결과 번호 (새 결과마다 +1)
    static var dropped: Int32 = 0             // 계산 중이라 버린 화면 수
    static var points = [Float](repeating: 0, count: kJoints * 3)   // x, y, 신뢰도 (x,y는 센서 가로 1920×1440 기준 px, 폰 방향과 상관없음)
    static var cropSensor = [Float](repeating: 0, count: 4)        // 이번 결과에 쓴 칸 (센서 좌표 x0, y0, x1, y1)
    // 폰 방향·프레이밍 켬 (Unity가 바꾸고 작업 줄이 읽음 → lock)
    static var rotationMode = -1              // -1 자동 (ARKit 중력으로), 0~3 고정
    static var rotation = 1                   // 지금 쓰는 방향. RtmwRotate: 0 가로 · 1 세로 · 2 가로 반대 · 3 세로 거꾸로
    static var rotCandidate = 1, rotCount = 0 // 자동: 새 방향이 이만큼 연속 나와야 바꿈 (흔들려도 깜빡이지 않게)
    static var framingOn = true
    static var framing = RtmwFraming()        // 작업 줄에서만 씀
    static var framingRot = -1                // 작업 줄에서만: 칸을 정한 방향 (바뀌면 칸을 처음부터)
    // 센터 스테이지 (RtmwCenterStage.swift): 영상통화용 가상 카메라. 관절 좌표와는 상관없음
    static var centerStage = RtmwCenterStage()   // 작업 줄에서만
    static var csRot = -1                        // 작업 줄에서만
    static var csSensor = [Float](repeating: 0, count: 4)   // 가상 카메라 칸 (센서 좌표 x0, y0, x1, y1)
    static var csFlags: Int32 = 0                // 1 다시 잡는 중, 2 급하게 따라가는 중
    static var csViewOn = false                  // 센터 스테이지 영상 만들기 (켰을 때만 GPU를 씀)
    static var timestamp: Double = 0          // 촬영 시각 (ARFrame.timestamp, 초)
    static var prepMs: Double = 0             // ②③ 돌리기·줄이기
    static var inferMs: Double = 0            // ④⑤ 모델
    static var decodeMs: Double = 0           // ⑥ 답 읽기
    static var reloadMs: Double = 0          // 계산 장치 바꿔 다시 불러온 ms (-2 불러오는 중, -1 실패)
    static var unitsMode: Int32 = 1           // 지금 계산 장치 (Rtmw_SetComputeUnits의 mode)
    static var planAne: Double = -1, planGpu: Double = -1, planCpu: Double = -1   // 연산 수 (-1 아직)
    static var planText = ""                  // ANE 밖으로 간 연산 목록 (화면 표시용)
    static var latencyMs: Double = 0         // 지연: 카메라가 찍은 순간 → 결과가 나온 순간
    static var srcW: Int32 = 0, srcH: Int32 = 0   // 원래 카메라 화면 (가로 기준)
}

/// 컴파일된 모델(.mlmodelc) 경로를 받아 불러온다. 걸린 시간(ms)을 돌려준다. 실패하면 -1.
@_cdecl("Rtmw_Load")
public func Rtmw_Load(_ pathPtr: UnsafePointer<CChar>) -> Double {
    let path = String(cString: pathPtr)
    RtmwState.modelPath = path
    let config = MLModelConfiguration()
    config.computeUnits = RtmwState.units   // 기본 ANE+CPU (위 units 참고)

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
        logComputePlan(path: path, config: config)
        return ms
    } catch {
        NSLog("[RtmwCoreML] 불러오기 실패: %@ (%@)", path, error.localizedDescription)
        return -1
    }
}

/// #31 속도 실험 ①: 계산 장치를 바꿔 모델을 다시 불러온다 (작업 줄에서 → 계산과 겹치지 않음).
/// mode: 0 전부(.all) · 1 ANE+CPU · 2 GPU+CPU · 3 CPU만. 결과는 Rtmw_GetLatest의 times[5](불러온 ms)·times[6](지금 장치)
@_cdecl("Rtmw_SetComputeUnits")
public func Rtmw_SetComputeUnits(_ mode: Int32) {
    let units: MLComputeUnits
    switch mode {
    case 1:
        if #available(iOS 16.0, *) { units = .cpuAndNeuralEngine } else { units = .all }   // 앱 최소 iOS 15
    case 2: units = .cpuAndGPU
    case 3: units = .cpuOnly
    default: units = .all
    }
    RtmwState.queue.async {
        RtmwState.units = units
        RtmwState.reloadMs = -2                     // 불러오는 중
        RtmwState.reloadMs = RtmwState.modelPath.withCString { Rtmw_Load($0) }
        RtmwState.unitsMode = mode
    }
}

/// AR Foundation이 주는 세션 주소(XRSessionSubsystem.nativePtr)를 받아 지금 화면을 계산에 넣는다.
/// 반환: 1 = 넣음, 0 = 계산 중이라 버림, -1 모델 없음, -2 세션 주소 없음, -3 세션 못 찾음, -4 화면 없음
/// AR Foundation(ARKit)의 nativePtr = { int version; void* ARSession } 구조 → ARSession
private func sessionFrom(_ nativeSession: UnsafeRawPointer?) -> ARSession? {
    guard let ns = nativeSession,
          let sessionPtr = ns.load(fromByteOffset: 8, as: UnsafeRawPointer?.self) else { return nil }
    return Unmanaged<ARSession>.fromOpaque(sessionPtr).takeUnretainedValue()
}

@_cdecl("Rtmw_Submit")
public func Rtmw_Submit(_ nativeSession: UnsafeRawPointer?) -> Int32 {
    guard RtmwState.model != nil else { return -1 }
    guard nativeSession != nil else { return -2 }
    guard let session = sessionFrom(nativeSession) else { return -3 }
    return submit(session)
}

/// #36 카메라 새 화면을 Swift가 직접 확인해서 넣기 시작 (약 4ms마다). Unity 화면이 열 관리로 30fps로 떨어져도
/// RTMW는 카메라 속도(60fps)대로 돈다. 반환: 1 시작함(또는 이미 도는 중), -1 모델 없음, -3 세션 못 찾음
@_cdecl("Rtmw_StartAuto")
public func Rtmw_StartAuto(_ nativeSession: UnsafeRawPointer?) -> Int32 {
    guard RtmwState.model != nil else { return -1 }
    guard let session = sessionFrom(nativeSession) else { return -3 }
    RtmwState.autoSession = session
    if RtmwState.autoTimer != nil { return 1 }
    let t = DispatchSource.makeTimerSource(queue: RtmwState.autoQueue)
    t.schedule(deadline: .now(), repeating: .milliseconds(4), leeway: .milliseconds(1))
    t.setEventHandler {
        guard let s = RtmwState.autoSession else { Rtmw_StopAuto(); return }
        _ = submit(s)
    }
    RtmwState.autoTimer = t
    t.resume()
    NSLog("[RtmwCoreML] 자동 넣기 시작 (4ms마다 새 카메라 화면 확인)")
    return 1
}

@_cdecl("Rtmw_StopAuto")
public func Rtmw_StopAuto() {
    RtmwState.autoTimer?.cancel()
    RtmwState.autoTimer = nil
}

/// 폰 방향: -1 자동 (기본, ARKit이 아는 중력 방향으로) · 0 가로(홈 쪽이 오른쪽) · 1 세로 · 2 가로(홈 쪽이 왼쪽) · 3 세로 거꾸로
@_cdecl("Rtmw_SetRotation")
public func Rtmw_SetRotation(_ mode: Int32) {
    RtmwState.lock.withLock {
        RtmwState.rotationMode = mode < 0 ? -1 : Int(mode) & 3
        if mode >= 0 { RtmwState.rotation = Int(mode) & 3 }
    }
}

/// 지금 쓰는 폰 방향 (0~3)
@_cdecl("Rtmw_GetRotation")
public func Rtmw_GetRotation() -> Int32 {
    RtmwState.lock.withLock { Int32(RtmwState.rotation) }
}

/// 사진 속 "세계의 위쪽"이 어느 쪽인지로 폰 방향을 정한다 (화면 회전 잠금과 상관없음, 그 화면과 같은 순간의 자세).
/// ARKit 카메라 좌표: x = 가로로 들었을 때(홈 쪽이 오른쪽) 오른쪽 = 센서 사진의 오른쪽, y = 위쪽.
/// 세계 위쪽(0,1,0)을 카메라 x·y에 투영한 방향 → 위(+y) 0 가로 · 왼쪽(−x) 1 세로 · 아래 2 · 오른쪽(+x) 3
/// 반환 nil = 바닥·천장을 보고 있거나 두 방향 사이 (그대로 둠)
private func gravityRotation(_ camera: ARCamera) -> Int? {
    let t = camera.transform
    let ux = t.columns.0.y, uy = t.columns.1.y          // 세계 위쪽을 카메라 x축, y축으로 본 값
    guard hypot(ux, uy) > 0.5 else { return nil }       // 카메라가 거의 위·아래를 봄
    let deg = atan2(uy, ux) * 180 / .pi                 // 위(+y) = 90°
    let q = Int(((deg - 90) / 90).rounded())             // 위 0, 왼쪽(180°) 1, 아래(−90°) −2→2, 오른쪽(0°) −1→3
    let center = 90 + Float(q) * 90
    var d = abs(deg - center).truncatingRemainder(dividingBy: 360); if d > 180 { d = 360 - d }
    guard d < 35 else { return nil }                    // 대각선 근처는 바꾸지 않음
    return ((q % 4) + 4) % 4
}

/// 자동 프레이밍 켬(1)/끔(0). 끄면 화면 전체를 넣는다 (비교용)
@_cdecl("Rtmw_SetFraming")
public func Rtmw_SetFraming(_ on: Int32) {
    RtmwState.lock.withLock { RtmwState.framingOn = on != 0 }
}

/// 센터 스테이지 영상 만들기 켬(1)/끔(0). 가상 카메라 칸 계산은 늘 한다 (가볍다)
@_cdecl("Rtmw_SetCenterStageView")
public func Rtmw_SetCenterStageView(_ on: Int32) {
    RtmwState.lock.withLock { RtmwState.csViewOn = on != 0 }
}

/// 가상 카메라 칸 (센서 좌표 x0, y0, x1, y1). 반환 = 1 다시 잡는 중 | 2 급하게 따라가는 중
@_cdecl("Rtmw_GetCenterStage")
public func Rtmw_GetCenterStage(_ out: UnsafeMutablePointer<Float>) -> Int32 {
    RtmwState.lock.lock(); defer { RtmwState.lock.unlock() }
    for i in 0..<4 { out[i] = RtmwState.csSensor[i] }
    return RtmwState.csFlags
}

/// 센터 스테이지 영상의 MTLTexture 주소 (Unity Texture2D.CreateExternalTexture용). 없으면 nil.
/// info(5개) = 가로, 세로, 방향(0~3, 이 방향으로 똑바로), 그린 시간 µs, 장 번호
@_cdecl("Rtmw_GetCenterStageTexture")
public func Rtmw_GetCenterStageTexture(_ info: UnsafeMutablePointer<Int32>) -> UnsafeMutableRawPointer? {
    RtmwCenterStageView.shared.latest(info)
}

/// 가장 최근 결과에 쓴 칸 (센서 좌표 x0, y0, x1, y1). 반환 = 결과 번호
@_cdecl("Rtmw_GetCrop")
public func Rtmw_GetCrop(_ out: UnsafeMutablePointer<Float>) -> Int32 {
    RtmwState.lock.lock(); defer { RtmwState.lock.unlock() }
    for i in 0..<4 { out[i] = RtmwState.cropSensor[i] }
    return RtmwState.seq
}

/// 지금 카메라 화면을 계산에 넣는다. 반환: 1 넣음, 0 계산 중이라 버림, 2 이미 넣은 화면, -1 모델 없음, -4 화면 없음
private func submit(_ session: ARSession) -> Int32 {
    guard let model = RtmwState.model else { return -1 }
    guard let frame = session.currentFrame else { return -4 }
    let ts = frame.timestamp
    let seen = gravityRotation(frame.camera)

    RtmwState.lock.lock()
    if ts <= RtmwState.lastSubmittedTs {      // 같은 화면 (자동 넣기가 카메라보다 자주 확인하므로 흔함)
        RtmwState.lock.unlock()
        return 2
    }
    if RtmwState.busy {                       // 밀리면 버린다
        RtmwState.dropped += 1
        RtmwState.lock.unlock()
        return 0
    }
    RtmwState.busy = true
    RtmwState.lastSubmittedTs = ts
    if RtmwState.rotationMode < 0, let r = seen, r != RtmwState.rotation {
        if r == RtmwState.rotCandidate { RtmwState.rotCount += 1 } else { RtmwState.rotCandidate = r; RtmwState.rotCount = 1 }
        if RtmwState.rotCount >= 10 { RtmwState.rotation = r; RtmwState.rotCount = 0 }   // 약 0.2초 연속이면 바꿈
    } else { RtmwState.rotCount = 0 }
    let rot = RtmwState.rotation
    RtmwState.lock.unlock()

    let pixels = frame.capturedImage          // 1920×1440 YCbCr (가로) — 복사 아님, 참조만
    RtmwState.queue.async {
        run(model: model, pixels: pixels, timestamp: ts, rot: rot)
        RtmwState.lock.lock(); RtmwState.busy = false; RtmwState.lock.unlock()
    }
    return 1
}

/// 가장 최근 결과를 꺼낸다. out은 133×3 float. 반환 = 결과 번호(seq). 아직 없으면 0.
/// times(11개): 촬영 시각(초), 돌리기·줄이기 ms, 모델 ms, 답 읽기 ms, 버린 화면 수, 다시 불러온 ms, 지금 계산 장치, 지연 ms(찍음 → 결과), 연산 수(ANE, GPU, CPU · 계획)
@_cdecl("Rtmw_GetLatest")
public func Rtmw_GetLatest(_ out: UnsafeMutablePointer<Float>, _ times: UnsafeMutablePointer<Double>) -> Int32 {
    RtmwState.lock.lock(); defer { RtmwState.lock.unlock() }
    RtmwState.points.withUnsafeBufferPointer { out.update(from: $0.baseAddress!, count: kJoints * 3) }
    times[0] = RtmwState.timestamp
    times[1] = RtmwState.prepMs
    times[2] = RtmwState.inferMs
    times[3] = RtmwState.decodeMs
    times[4] = Double(RtmwState.dropped)
    times[5] = RtmwState.reloadMs
    times[6] = Double(RtmwState.unitsMode)
    times[7] = RtmwState.latencyMs
    times[8] = RtmwState.planAne
    times[9] = RtmwState.planGpu
    times[10] = RtmwState.planCpu
    return RtmwState.seq
}

/// ANE 밖으로 간 연산 목록을 UTF-8로 buf에 넣는다. 반환 = 바이트 수
@_cdecl("Rtmw_GetPlanText")
public func Rtmw_GetPlanText(_ buf: UnsafeMutablePointer<UInt8>, _ cap: Int32) -> Int32 {
    RtmwState.lock.lock(); defer { RtmwState.lock.unlock() }
    let bytes = Array(RtmwState.planText.utf8.prefix(Int(cap)))
    bytes.withUnsafeBufferPointer { buf.update(from: $0.baseAddress!, count: bytes.count) }
    return Int32(bytes.count)
}

// MARK: - #31 ANE 실험: 연산마다 어느 장치에서 돌 계획인지 (iOS 17.4+)

/// 지금 설정(computeUnits)으로 연산마다 ANE/GPU/CPU 중 어디서 돌지 Xcode 로그에 출력한다.
/// ANE에서 빠지는 연산(이름별 개수, 계산량 비율)을 보고 변환 스크립트에서 고친다.
private func logComputePlan(path: String, config: MLModelConfiguration) {
    RtmwState.planAne = -1; RtmwState.planGpu = -1; RtmwState.planCpu = -1
    RtmwState.lock.lock(); RtmwState.planText = ""; RtmwState.lock.unlock()
    guard #available(iOS 17.4, *) else { NSLog("[ComputePlan] iOS 17.4 이상 필요"); return }
    let url = URL(fileURLWithPath: path)
    Task.detached {
        do {
            let plan = try await MLComputePlan.load(contentsOf: url, configuration: config)
            guard case let .program(program) = plan.modelStructure,
                  let main = program.functions["main"] else {
                NSLog("[ComputePlan] mlprogram 구조가 아님"); return
            }
            var count = ["ANE": 0, "GPU": 0, "CPU": 0, "?": 0]
            var cost = ["ANE": 0.0, "GPU": 0.0, "CPU": 0.0, "?": 0.0]
            var offAne: [String: Int] = [:]          // ANE가 아닌 곳으로 간 연산: "장치 이름" → 개수
            var offAneSupported: [String: String] = [:]   // 그 연산이 ANE도 지원은 하는지

            func name(_ d: MLComputeDevice) -> String {
                switch d {
                case .neuralEngine: return "ANE"
                case .gpu: return "GPU"
                case .cpu: return "CPU"
                @unknown default: return "?"
                }
            }
            func walk(_ block: MLModelStructure.Program.Block) {
                for op in block.operations {
                    for b in op.blocks { walk(b) }
                    guard let usage = plan.deviceUsage(for: op) else { continue }   // const 등은 장치 없음
                    let dev = name(usage.preferred)
                    count[dev, default: 0] += 1
                    cost[dev, default: 0] += plan.estimatedCost(of: op)?.weight ?? 0
                    if dev != "ANE" {
                        let key = "\(dev) \(op.operatorName)"
                        offAne[key, default: 0] += 1
                        offAneSupported[key] = usage.supported.contains { name($0) == "ANE" } ? "ANE 지원함" : "ANE 지원 안 함"
                    }
                }
            }
            walk(main.block)

            RtmwState.planAne = Double(count["ANE"]!)
            RtmwState.planGpu = Double(count["GPU"]!)
            RtmwState.planCpu = Double(count["CPU"]!)
            let total = count.values.reduce(0, +)
            NSLog("[ComputePlan] 설정 %d · 연산 %d개 · ANE %d · GPU %d · CPU %d · 계산량 비율 ANE %.1f%% GPU %.1f%% CPU %.1f%%",
                  config.computeUnits.rawValue, total, count["ANE"]!, count["GPU"]!, count["CPU"]!,
                  cost["ANE"]! * 100, cost["GPU"]! * 100, cost["CPU"]! * 100)
            var text = ""
            for (k, n) in offAne.sorted(by: { $0.value > $1.value }) {
                NSLog("[ComputePlan]   ANE 밖: %@ ×%d (%@)", k, n, offAneSupported[k] ?? "")
                text += "\(k) ×\(n) (\(offAneSupported[k] ?? ""))\n"
            }
            RtmwState.lock.withLock { RtmwState.planText = text }
        } catch {
            NSLog("[ComputePlan] 실패: %@", error.localizedDescription)
        }
    }
}

// MARK: - 뒤쪽 작업 줄에서 하는 일

func run(model: MLModel, pixels: CVPixelBuffer, timestamp: Double, rot: Int) {   // RtmwCamera.swift(#136 AVFoundation)도 부름
    let W = RtmwState.inW, H = RtmwState.inH
    let srcW = CVPixelBufferGetWidth(pixels), srcH = CVPixelBufferGetHeight(pixels)
    let on = RtmwState.lock.withLock { RtmwState.framingOn }

    // ②③ 똑바로 돌리고, 사람 칸만 잘라 288×384로 줄이고 BGRA로 — GPU 한 번
    let t0 = CFAbsoluteTimeGetCurrent()
    guard let input = inputBuffer(W, H) else { failLog("입력 버퍼 만들기 실패"); return }
    let up = RtmwRotate.uprightSize(CGFloat(srcW), CGFloat(srcH), rot)
    if RtmwState.framing.enabled != on || RtmwState.framingRot != rot {   // 켬/끔·방향이 바뀌면 칸을 처음부터
        RtmwState.framing.enabled = on; RtmwState.framing.reset(); RtmwState.framingRot = rot
    }
    let crop = RtmwState.framing.crop(up)
    let img = RtmwInput.make(CIImage(cvPixelBuffer: pixels), rot: rot, crop: crop, outW: W, outH: H)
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

    // ⑥ 답 읽기: 관절마다 점수표에서 가장 큰 칸 → 똑바로 좌표 → 다음 칸 정하기 → 센서 좌표
    let t2 = CFAbsoluteTimeGetCurrent()
    let upPts = RtmwInput.decode(sx, sy, crop: crop, inW: W, inH: H)
    RtmwState.framing.update(upPts, used: crop)
    let pts = RtmwInput.toSensor(upPts, sw: srcW, sh: srcH, rot: rot)
    let c = RtmwRotate.rectToSensor(crop, CGFloat(srcW), CGFloat(srcH), rot)

    // 센터 스테이지: 가상 카메라 칸 (세로면 3:4, 가로면 16:9 영상). 방향이 바뀌면 처음부터
    if RtmwState.csRot != rot {
        RtmwState.centerStage.aspect = rot & 1 == 1 ? 3.0 / 4.0 : 16.0 / 9.0
        RtmwState.centerStage.reset(); RtmwState.csRot = rot
    }
    let cs = RtmwState.centerStage.update(upPts, up: up, t: timestamp)
    let csS = RtmwRotate.rectToSensor(cs, CGFloat(srcW), CGFloat(srcH), rot)
    let csFlags: Int32 = (RtmwState.centerStage.moving ? 1 : 0) | (RtmwState.centerStage.urgent ? 2 : 0)
    let t3 = CFAbsoluteTimeGetCurrent()
    let latency = (CACurrentMediaTime() - timestamp) * 1000   // ARFrame.timestamp와 같은 시계(기기 켠 뒤 시간)

    RtmwState.lock.lock()
    RtmwState.points = pts
    RtmwState.cropSensor = [Float(c.minX), Float(c.minY), Float(c.maxX), Float(c.maxY)]
    RtmwState.csSensor = [Float(csS.minX), Float(csS.minY), Float(csS.maxX), Float(csS.maxY)]
    RtmwState.csFlags = csFlags
    let csView = RtmwState.csViewOn
    RtmwState.timestamp = timestamp
    RtmwState.prepMs = (t1 - t0) * 1000
    RtmwState.inferMs = (t2 - t1) * 1000
    RtmwState.decodeMs = (t3 - t2) * 1000
    RtmwState.latencyMs = latency
    RtmwState.srcW = Int32(srcW); RtmwState.srcH = Int32(srcH)
    RtmwState.seq &+= 1
    RtmwState.lock.unlock()

    // 센터 스테이지 영상 (480p): 관절 결과를 낸 뒤 다른 작업 줄에서 그린다 (관절 계산을 늦추지 않음)
    let (ow, oh) = rot & 1 == 1 ? (480, 640) : (854, 480)
    if csView {
        RtmwCenterStageView.shared.submit(pixels, rot: rot, crop: cs, outW: ow, outH: oh)
    }
    // #102 노트북으로 보낼 영상 (JPEG, 켰을 때만, 15fps): 같은 센터 스테이지 칸 (RtmwVideo.swift)
    RtmwVideo.shared.submit(pixels, rot: rot, crop: cs, outW: ow, outH: oh, timestamp: timestamp)
    // #119 QR로 노트북 찾기 (켰을 때만, 1초 4번, 다른 작업 줄): 같은 카메라 화면
    RtmwQr.shared.offer(pixels)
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
