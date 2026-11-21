// #136 광각(0.5×) 비교용 카메라 입력: ARKit 대신 AVFoundation으로 카메라를 직접 연다.
// ARKit은 화면 영상을 일반(1×) 렌즈로만 준다 (11/19 기기 확인, 광각은 640×480·10fps 하나뿐).
//
// 기본은 지금처럼 ARKit (RtmwCoreML.swift). Unity의 카메라 버튼으로 "AV 1×"·"AV 0.5×"를 고르면
// C#이 AR 세션을 멈춘 뒤 이걸 켠다 (카메라는 한 번에 한쪽만 쓸 수 있다).
// 그림이 오면 ARKit 쪽과 똑같이 계산 줄(run, RtmwCoreML.swift)에 넘긴다 → 모델·프레이밍·센터 스테이지·전송은 같은 코드.
//
// ARKit이 주던 것 → 여기서 받는 곳
//   카메라 그림 1920×1440 · 60fps (420f) → 같은 형식을 골라 연다
//   렌즈 값 (fx, fy, cx, cy) 매 프레임    → 그림에 붙어 오는 intrinsic matrix (그림 크기 기준 px)
//   촬영 시각                           → 그림의 시각 (같은 폰 시계, 기기 켠 뒤 초)
//   중력 (폰 방향)                       → CoreMotion
//   폰 화면 배경                         → 960×720 미리보기 (RtmwCenterStageView 재사용, Unity가 그림)
// 손떨림 보정은 끈다 (그림을 몰래 자르고 움직여 렌즈 값이 틀어짐). 광각의 휜 그림은 기기가 펴 준다(왜곡 보정).

import Foundation
import AVFoundation
import CoreMotion
import CoreImage
import simd

final class RtmwCamera: NSObject, AVCaptureVideoDataOutputSampleBufferDelegate {
    static let shared = RtmwCamera()
    /// 폰 화면 배경용 미리보기 (센서 방향 그대로, 960×720). 센터 스테이지 영상과 같은 방식
    static let preview = RtmwCenterStageView()

    private let session = AVCaptureSession()
    private let queue = DispatchQueue(label: "touching.camera", qos: .userInteractive)
    private let motion = CMMotionManager()
    private var device: AVCaptureDevice?
    private var observers: [NSObjectProtocol] = []

    // Unity가 읽는 것 (lock)
    private let lock = NSLock()
    private var k: [Float] = [0, 0, 0, 0]        // fx, fy, cx, cy (그림 1920×1440 기준 px)
    private var state: Int32 = 0                  // 0 꺼짐 · 1 켜는 중 · 2 도는 중 · -1 오류
    private var fps: Float = 0
    private var fov: Float = 0                    // 긴 변 화각(°)
    private var error = ""
    private var frameCount = 0, secondStart = 0.0

    private func set(state s: Int32, error e: String = "") {
        lock.lock(); state = s; if !e.isEmpty { error = e }; lock.unlock()
        if !e.isEmpty { NSLog("[RtmwCamera] %@", e) }
    }

    /// 켜기. 무거운 일(startRunning)은 카메라 작업 줄에서 한다 → Unity를 멈추지 않음
    func start(ultraWide: Bool, autoFocus: Bool) {
        set(state: 1)
        lock.lock(); error = ""; k = [0, 0, 0, 0]; fps = 0; lock.unlock()
        queue.async { [self] in
            if session.isRunning { session.stopRunning() }
            do { try configure(ultraWide: ultraWide, autoFocus: autoFocus) } catch {
                set(state: -1, error: "설정 실패: \(error.localizedDescription)"); return
            }
            if observers.isEmpty { watch() }
            motion.deviceMotionUpdateInterval = 1.0 / 60
            if motion.isDeviceMotionAvailable && !motion.isDeviceMotionActive { motion.startDeviceMotionUpdates() }
            frameCount = 0; secondStart = CACurrentMediaTime()
            session.startRunning()
            NSLog("[RtmwCamera] 켬: %@ · 초점 %@", ultraWide ? "광각 0.5×" : "일반 1×", autoFocus ? "자동" : "고정")
        }
    }

    /// 끄기. 끝날 때까지 기다린다 (바로 뒤에 ARKit이 카메라를 다시 잡으므로)
    func stop() {
        queue.sync {
            if session.isRunning { session.stopRunning() }
            motion.stopDeviceMotionUpdates()
        }
        set(state: 0)
    }

    func setAutoFocus(_ on: Bool) {
        queue.async { [self] in
            guard let d = device, (try? d.lockForConfiguration()) != nil else { return }
            applyFocus(d, on)
            d.unlockForConfiguration()
        }
    }

    private func applyFocus(_ d: AVCaptureDevice, _ auto: Bool) {
        // 고정: 한 번 맞추고 그대로 (.autoFocus = 한 번 맞춘 뒤 잠김). 사람은 2~4m라 그 뒤로 거의 안 움직임 (#87)
        if auto, d.isFocusModeSupported(.continuousAutoFocus) { d.focusMode = .continuousAutoFocus }
        else if d.isFocusModeSupported(.autoFocus) { d.focusMode = .autoFocus }
        else if d.isFocusModeSupported(.locked) { d.focusMode = .locked }
    }

    private func configure(ultraWide: Bool, autoFocus: Bool) throws {
        session.beginConfiguration()
        defer { session.commitConfiguration() }
        session.inputs.forEach { session.removeInput($0) }
        session.outputs.forEach { session.removeOutput($0) }
        session.sessionPreset = .inputPriority          // 형식을 직접 고름

        let type: AVCaptureDevice.DeviceType = ultraWide ? .builtInUltraWideCamera : .builtInWideAngleCamera
        guard let d = AVCaptureDevice.default(type, for: .video, position: .back) else {
            throw NSError(domain: "RtmwCamera", code: 1, userInfo: [NSLocalizedDescriptionKey: "이 폰에 \(ultraWide ? "광각" : "일반") 렌즈 없음"])
        }
        let input = try AVCaptureDeviceInput(device: d)
        guard session.canAddInput(input) else {
            throw NSError(domain: "RtmwCamera", code: 2, userInfo: [NSLocalizedDescriptionKey: "카메라 입력을 넣을 수 없음 (ARKit이 아직 쓰는 중?)"])
        }
        session.addInput(input)

        let out = AVCaptureVideoDataOutput()
        out.videoSettings = [kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_420YpCbCr8BiPlanarFullRange]  // ARKit과 같은 420f
        out.alwaysDiscardsLateVideoFrames = true       // 밀리면 버린다
        out.setSampleBufferDelegate(self, queue: queue)
        guard session.canAddOutput(out) else {
            throw NSError(domain: "RtmwCamera", code: 3, userInfo: [NSLocalizedDescriptionKey: "영상 출력을 넣을 수 없음"])
        }
        session.addOutput(out)

        // 1920×1440 · 420f · 60fps (비닝 안 한 것 먼저)
        let fmts = d.formats.filter { f in
            let s = CMVideoFormatDescriptionGetDimensions(f.formatDescription)
            return s.width == 1920 && s.height == 1440
                && CMFormatDescriptionGetMediaSubType(f.formatDescription) == kCVPixelFormatType_420YpCbCr8BiPlanarFullRange
                && f.videoSupportedFrameRateRanges.contains { $0.maxFrameRate >= 60 }
        }
        guard let fmt = fmts.first(where: { !$0.isVideoBinned }) ?? fmts.first else {
            throw NSError(domain: "RtmwCamera", code: 4, userInfo: [NSLocalizedDescriptionKey: "1920×1440 60fps 형식 없음"])
        }
        try d.lockForConfiguration()
        d.activeFormat = fmt
        d.activeVideoMinFrameDuration = CMTime(value: 1, timescale: 60)
        d.activeVideoMaxFrameDuration = CMTime(value: 1, timescale: 60)
        if d.isGeometricDistortionCorrectionSupported { d.isGeometricDistortionCorrectionEnabled = true }
        applyFocus(d, autoFocus)
        d.unlockForConfiguration()

        if let c = out.connection(with: .video) {
            if c.isCameraIntrinsicMatrixDeliverySupported { c.isCameraIntrinsicMatrixDeliveryEnabled = true }
            else { NSLog("[RtmwCamera] 이 렌즈는 렌즈 값을 매 프레임 주지 않음") }
            if c.isVideoStabilizationSupported { c.preferredVideoStabilizationMode = .off }
            // 방향은 건드리지 않는다 → 센서 원래 방향(가로 1920×1440), ARKit과 같음
        }
        device = d
        lock.lock(); fov = fmt.videoFieldOfView; lock.unlock()
    }

    /// 다른 앱이 카메라를 쓰거나 오류가 나면 이유를 남긴다 (끝나면 AVFoundation이 알아서 다시 켬)
    private func watch() {
        let nc = NotificationCenter.default
        observers.append(nc.addObserver(forName: AVCaptureSession.wasInterruptedNotification, object: session, queue: nil) { [weak self] n in
            let r = (n.userInfo?[AVCaptureSessionInterruptionReasonKey] as? Int).map { "\($0)" } ?? "?"
            self?.set(state: 1, error: "카메라 잠깐 멈춤 (이유 \(r))")
        })
        observers.append(nc.addObserver(forName: AVCaptureSession.interruptionEndedNotification, object: session, queue: nil) { [weak self] _ in
            self?.set(state: 2)
        })
        observers.append(nc.addObserver(forName: AVCaptureSession.runtimeErrorNotification, object: session, queue: nil) { [weak self] n in
            let e = (n.userInfo?[AVCaptureSessionErrorKey] as? NSError)?.localizedDescription ?? "?"
            self?.set(state: -1, error: "카메라 오류: \(e)")
        })
    }

    // MARK: - 그림이 올 때마다 (카메라 작업 줄)

    func captureOutput(_ output: AVCaptureOutput, didOutput sb: CMSampleBuffer, from connection: AVCaptureConnection) {
        guard let pixels = CMSampleBufferGetImageBuffer(sb) else { return }
        let ts = CMTimeGetSeconds(CMSampleBufferGetPresentationTimeStamp(sb))   // 기기 켠 뒤 초 (ARFrame.timestamp와 같은 시계)

        var kk: [Float]? = nil
        if let att = CMGetAttachment(sb, key: kCMSampleBufferAttachmentKey_CameraIntrinsicMatrix, attachmentModeOut: nil) as? Data,
           att.count >= MemoryLayout<matrix_float3x3>.size {
            let m = att.withUnsafeBytes { $0.load(as: matrix_float3x3.self) }   // 열 우선: [fx 0 0 | 0 fy 0 | cx cy 1]
            kk = [m.columns.0.x, m.columns.1.y, m.columns.2.x, m.columns.2.y]
        }
        frameCount += 1
        let now = CACurrentMediaTime()
        var newFps: Float? = nil
        if now - secondStart >= 1 { newFps = Float(Double(frameCount) / (now - secondStart)); frameCount = 0; secondStart = now }
        lock.lock()
        if let kk { k = kk }
        if let newFps { fps = newFps }
        if state == 1 { state = 2 }
        lock.unlock()

        submitPixels(pixels, timestamp: ts, seen: gravityRotation())
        // 폰 화면 배경 (센서 방향, 절반 크기). 그리는 중이면 이번 것은 버림
        let w = CVPixelBufferGetWidth(pixels), h = CVPixelBufferGetHeight(pixels)
        RtmwCamera.preview.submit(pixels, rot: 0, crop: CGRect(x: 0, y: 0, width: w, height: h), outW: w / 2, outH: h / 2)
    }

    /// CoreMotion 중력 → 폰 방향 (RtmwCoreML.swift gravityRotation과 같은 규칙, 같은 번호).
    /// 기기 좌표(세로로 들었을 때 x 오른쪽, y 위) → 카메라 좌표: 카메라 x = 기기 −y, 카메라 y = 기기 x.
    /// 세계 위쪽 = −중력 → ux = g.y, uy = −g.x
    private func gravityRotation() -> Int? {
        guard let g = motion.deviceMotion?.gravity else { return nil }
        let ux = Float(g.y), uy = Float(-g.x)
        guard hypot(ux, uy) > 0.5 else { return nil }       // 카메라가 거의 위·아래를 봄
        let deg = atan2(uy, ux) * 180 / .pi
        let q = Int(((deg - 90) / 90).rounded())
        let center = 90 + Float(q) * 90
        var d = abs(deg - center).truncatingRemainder(dividingBy: 360); if d > 180 { d = 360 - d }
        guard d < 35 else { return nil }
        return ((q % 4) + 4) % 4
    }

    /// RtmwCoreML.swift submit()과 같은 규칙: 계산 중이면 버리고, 방향은 0.2초 연속이어야 바꾼다
    private func submitPixels(_ pixels: CVPixelBuffer, timestamp ts: Double, seen: Int?) {
        guard let model = RtmwState.model else { return }
        RtmwState.lock.lock()
        if RtmwState.busy {
            RtmwState.dropped += 1
            RtmwState.lock.unlock()
            return
        }
        RtmwState.busy = true
        if RtmwState.rotationMode < 0, let r = seen, r != RtmwState.rotation {
            if r == RtmwState.rotCandidate { RtmwState.rotCount += 1 } else { RtmwState.rotCandidate = r; RtmwState.rotCount = 1 }
            if RtmwState.rotCount >= 10 { RtmwState.rotation = r; RtmwState.rotCount = 0 }
        } else { RtmwState.rotCount = 0 }
        let rot = RtmwState.rotation
        RtmwState.lock.unlock()
        RtmwState.queue.async {
            run(model: model, pixels: pixels, timestamp: ts, rot: rot)
            RtmwState.lock.lock(); RtmwState.busy = false; RtmwState.lock.unlock()
        }
    }

    /// Unity용: out = fx, fy, cx, cy, 받은 fps, 화각(°). 반환 = 상태 (0 꺼짐 · 1 켜는 중 · 2 도는 중 · -1 오류)
    func info(_ out: UnsafeMutablePointer<Float>) -> Int32 {
        lock.lock(); defer { lock.unlock() }
        for i in 0..<4 { out[i] = k[i] }
        out[4] = fps; out[5] = fov
        return state
    }

    func lastError() -> String { lock.lock(); defer { lock.unlock() }; return error }
}

// MARK: - Unity에서 부르는 함수

/// 켜기 (Unity가 AR 세션을 먼저 멈춘 뒤). ultraWide 1 = 광각 0.5×, 0 = 일반 1×. 반환 -1 = 모델 없음
@_cdecl("Rtmw_CamStart")
public func Rtmw_CamStart(_ ultraWide: Int32, _ autoFocus: Int32) -> Int32 {
    guard RtmwState.model != nil else { return -1 }
    RtmwCamera.shared.start(ultraWide: ultraWide != 0, autoFocus: autoFocus != 0)
    return 1
}

/// 끄기 (끝날 때까지 기다림 → 바로 뒤에 AR 세션을 켜도 됨)
@_cdecl("Rtmw_CamStop")
public func Rtmw_CamStop() { RtmwCamera.shared.stop() }

/// 초점 자동(1) / 고정(0)
@_cdecl("Rtmw_CamSetAutoFocus")
public func Rtmw_CamSetAutoFocus(_ on: Int32) { RtmwCamera.shared.setAutoFocus(on != 0) }

/// out(6개) = fx, fy, cx, cy, 받은 fps, 긴 변 화각(°). 반환 = 상태
@_cdecl("Rtmw_CamGetInfo")
public func Rtmw_CamGetInfo(_ out: UnsafeMutablePointer<Float>) -> Int32 { RtmwCamera.shared.info(out) }

/// 마지막 오류 문구 (UTF-8). 반환 = 바이트 수
@_cdecl("Rtmw_CamGetError")
public func Rtmw_CamGetError(_ buf: UnsafeMutablePointer<UInt8>, _ cap: Int32) -> Int32 {
    let bytes = Array(RtmwCamera.shared.lastError().utf8.prefix(Int(cap)))
    if bytes.isEmpty { return 0 }
    bytes.withUnsafeBufferPointer { buf.update(from: $0.baseAddress!, count: bytes.count) }
    return Int32(bytes.count)
}

/// 폰 화면 배경(미리보기)의 MTLTexture 주소. info(5개) = 가로, 세로, 방향(늘 0 = 센서 방향), 그린 µs, 장 번호
@_cdecl("Rtmw_GetPreviewTexture")
public func Rtmw_GetPreviewTexture(_ info: UnsafeMutablePointer<Int32>) -> UnsafeMutableRawPointer? {
    RtmwCamera.preview.latest(info)
}
