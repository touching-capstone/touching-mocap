// 폰 마이크: 지금은 06·07 화면의 입력 레벨 표시용. 12/4까지 레슨 음성은 노트북 마이크 (결정 0015 보류, 12/4 뒤 선택).
// - 입력 레벨(dBFS)은 06·07 화면 표시용
// - 소리는 0015 형식(16비트 · 48kHz · 모노)으로 바꿔 20ms(960샘플)씩 잘라 둔다. 보내는 코드는 없다 (0015를 고르면 C#이 가져가서 TCP 9872로)
// - 화면 프레임과 상관없이 오디오 스레드에서 처리 (관절 전송 #36과 같은 방식). 밀리면 오래된 덩어리부터 버린다
// - 저장하지 않는다. 내 노트북으로만 보낸다
//
// 상태: 0 꺼짐 · 1 권한 묻는 중 · 2 녹음 중 · -1 권한 없음 · -2 오류

import Foundation
import AVFoundation

final class RtmwAudio {
    static let shared = RtmwAudio()

    static let sampleRate = 48000.0
    static let chunkSamples = 960            // 20ms
    private static let keepChunks = 25        // 최대 0.5초만 쌓아 둠 (안 가져가면 버림)

    private let engine = AVAudioEngine()
    private let lock = NSLock()
    private let outFormat = AVAudioFormat(commonFormat: .pcmFormatInt16, sampleRate: RtmwAudio.sampleRate, channels: 1, interleaved: true)!
    private var converter: AVAudioConverter?
    private var wanted = false                // C#이 켜 달라고 했는가 (권한 기다리는 동안 꺼 달라고 하면 안 켬)
    private var observing = false

    // lock으로 보호 (C#이 읽음)
    private var state: Int32 = 0
    private var levelDb: Float = -120
    private var err = ""
    private var pending: [Int16] = []
    private var pendingTime = 0.0             // pending[0]을 녹음한 시각 (systemUptime과 같은 시계, 초)
    private var chunks: [(seq: Int64, time: Double, samples: [Int16])] = []
    private var seq: Int64 = 0

    func start() {
        lock.lock()
        wanted = true
        if state == 1 || state == 2 { lock.unlock(); return }
        state = 1
        lock.unlock()
        AVAudioSession.sharedInstance().requestRecordPermission { ok in
            DispatchQueue.main.async {
                if !ok { self.set(-1, "마이크 권한 없음"); return }
                self.lock.lock(); let go = self.wanted; self.lock.unlock()
                if go { self.begin() } else { self.set(0, "") }
            }
        }
    }

    func stop() {
        lock.lock(); wanted = false; let s = state; lock.unlock()
        if s == 2 {
            engine.inputNode.removeTap(onBus: 0)
            engine.stop()
            try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
        }
        lock.lock()
        if state != -1 { state = 0 }
        levelDb = -120; pending.removeAll(); chunks.removeAll()
        lock.unlock()
    }

    private func set(_ s: Int32, _ e: String) {
        lock.lock(); state = s; err = e; lock.unlock()
    }

    private func begin() {
        do {
            let session = AVAudioSession.sharedInstance()
            // 영상통화용: 목소리에 맞춘 처리. 다른 앱 소리와 섞어도 되게, 스피커로
            try session.setCategory(.playAndRecord, mode: .videoChat, options: [.defaultToSpeaker, .allowBluetoothHFP, .mixWithOthers])
            try session.setPreferredSampleRate(RtmwAudio.sampleRate)
            try session.setPreferredIOBufferDuration(0.01)
            try session.setActive(true)

            let input = engine.inputNode
            let fmt = input.outputFormat(forBus: 0)
            guard fmt.sampleRate > 0, fmt.channelCount > 0 else { set(-2, "마이크 입력 없음"); return }
            converter = AVAudioConverter(from: fmt, to: outFormat)
            input.removeTap(onBus: 0)
            input.installTap(onBus: 0, bufferSize: AVAudioFrameCount(fmt.sampleRate * 0.01), format: fmt) { [weak self] buf, when in
                self?.onBuffer(buf, when)
            }
            engine.prepare()
            try engine.start()
            lock.lock(); pending.removeAll(); chunks.removeAll(); lock.unlock()
            set(2, "")
            observe()
        } catch {
            set(-2, "마이크 시작 실패: \(error.localizedDescription)")
        }
    }

    /// 전화·Siri 등으로 끊겼다가 끝나면 다시 켬
    private func observe() {
        if observing { return }
        observing = true
        NotificationCenter.default.addObserver(forName: AVAudioSession.interruptionNotification, object: nil, queue: .main) { [weak self] n in
            guard let self = self,
                  let raw = n.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt,
                  let type = AVAudioSession.InterruptionType(rawValue: raw) else { return }
            self.lock.lock(); let go = self.wanted; self.lock.unlock()
            if type == .ended && go && !self.engine.isRunning {
                self.set(0, "")
                self.begin()
            }
        }
    }

    private func onBuffer(_ buf: AVAudioPCMBuffer, _ when: AVAudioTime) {
        let n = Int(buf.frameLength)
        if n == 0 { return }
        // 입력 레벨: 첫 채널 RMS → dBFS (빨리 오르고 천천히 내려감)
        var db: Float = -120
        if let ch = buf.floatChannelData?[0] {
            var sum: Float = 0
            for i in 0..<n { sum += ch[i] * ch[i] }
            let rms = sqrt(sum / Float(n))
            db = rms > 0 ? max(-120, 20 * log10(rms)) : -120
        }
        let t = when.isHostTimeValid ? AVAudioTime.seconds(forHostTime: when.hostTime) : ProcessInfo.processInfo.systemUptime

        // 보낼 형식으로 바꾸기
        var out: [Int16] = []
        if let conv = converter {
            let cap = AVAudioFrameCount(Double(n) * RtmwAudio.sampleRate / buf.format.sampleRate) + 32
            if let ob = AVAudioPCMBuffer(pcmFormat: outFormat, frameCapacity: cap) {
                var given = false
                var e: NSError?
                conv.convert(to: ob, error: &e) { _, status in
                    if given { status.pointee = .noDataNow; return nil }
                    given = true; status.pointee = .haveData; return buf
                }
                if e == nil, let p = ob.int16ChannelData?[0] {
                    out = Array(UnsafeBufferPointer(start: p, count: Int(ob.frameLength)))
                }
            }
        }

        lock.lock()
        levelDb = db > levelDb ? db : levelDb + (db - levelDb) * 0.15
        if !out.isEmpty {
            if pending.isEmpty { pendingTime = t }
            pending.append(contentsOf: out)
            while pending.count >= RtmwAudio.chunkSamples {
                seq += 1
                chunks.append((seq, pendingTime, Array(pending[0..<RtmwAudio.chunkSamples])))
                pending.removeFirst(RtmwAudio.chunkSamples)
                pendingTime += Double(RtmwAudio.chunkSamples) / RtmwAudio.sampleRate
            }
            if chunks.count > RtmwAudio.keepChunks { chunks.removeFirst(chunks.count - RtmwAudio.keepChunks) }
        }
        lock.unlock()
    }

    func read(_ outState: inout Int32, _ outLevel: inout Float) {
        lock.lock(); outState = state; outLevel = levelDb; lock.unlock()
    }

    func lastError() -> String { lock.lock(); defer { lock.unlock() }; return err }

    /// afterSeq 다음 덩어리 하나 (960샘플). 없으면 0, 있으면 덩어리 번호를 돌려줌
    func next(after: Int64, _ out: UnsafeMutablePointer<Int16>, _ time: UnsafeMutablePointer<Double>) -> Int64 {
        lock.lock(); defer { lock.unlock() }
        guard let c = chunks.first(where: { $0.seq > after }) else { return 0 }
        c.samples.withUnsafeBufferPointer { out.update(from: $0.baseAddress!, count: RtmwAudio.chunkSamples) }
        time.pointee = c.time
        return c.seq
    }
}

@_cdecl("Rtmw_MicStart")
public func Rtmw_MicStart() { RtmwAudio.shared.start() }

@_cdecl("Rtmw_MicStop")
public func Rtmw_MicStop() { RtmwAudio.shared.stop() }

/// 반환 = 상태 (0 꺼짐 · 1 권한 묻는 중 · 2 녹음 중 · -1 권한 없음 · -2 오류), level = 입력 레벨 dBFS (-120 ~ 0)
@_cdecl("Rtmw_MicState")
public func Rtmw_MicState(_ level: UnsafeMutablePointer<Float>) -> Int32 {
    var s: Int32 = 0; var l: Float = -120
    RtmwAudio.shared.read(&s, &l)
    level.pointee = l
    return s
}

@_cdecl("Rtmw_MicGetError")
public func Rtmw_MicGetError(_ buf: UnsafeMutablePointer<UInt8>, _ cap: Int32) -> Int32 {
    let bytes = Array(RtmwAudio.shared.lastError().utf8.prefix(Int(cap)))
    if bytes.isEmpty { return 0 }
    bytes.withUnsafeBufferPointer { buf.update(from: $0.baseAddress!, count: bytes.count) }
    return Int32(bytes.count)
}

/// 보낼 소리: afterSeq 다음 20ms(960샘플, 16비트 48kHz 모노) 하나를 out에, 녹음 시각(초)을 time에. 반환 = 덩어리 번호, 없으면 0
@_cdecl("Rtmw_MicNext")
public func Rtmw_MicNext(_ afterSeq: Int64, _ out: UnsafeMutablePointer<Int16>, _ time: UnsafeMutablePointer<Double>) -> Int64 {
    RtmwAudio.shared.next(after: afterSeq, out, time)
}
