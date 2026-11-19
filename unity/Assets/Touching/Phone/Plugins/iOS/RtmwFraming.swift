// 가로 모드 + 자동 프레이밍 (사람 따라 잘라 넣기). ARKit을 쓰지 않아서 Mac에서도 같은 코드로 시험한다.
//
// 좌표 세 가지
//   센서   : 카메라가 주는 그대로 (항상 가로 1920×1440, 왼쪽 위 0,0). 노트북·엔진·렌즈 값(intrinsics)이 쓰는 좌표.
//            → Unity·노트북에 내보내는 관절 좌표는 모두 이것 (폰을 어떻게 들든 같음)
//   똑바로 : 사람이 서 있게 돌린 화면. 세로로 들면 1440×1920, 가로로 들면 1920×1440
//   입력   : 잘라 낸 칸을 줄인 모델 입력 288×384
//
// 흐름: 센서 → (돌림) 똑바로 → (칸 잘라 줄임) 입력 → 모델 → 입력 좌표 → 똑바로 좌표 → 센서 좌표
// 칸은 직전 결과로 정한다 (60fps라 한 프레임 늦어도 거의 같음). 사람을 놓치면 화면 전체로 넓혀 다시 찾는다.
// 광학 줌이 아니라 "잘라 넣기"만 하므로 렌즈 값은 그대로다 (삼각측량 바뀌는 것 없음).

import Foundation
import CoreImage
import CoreML

/// rot = 센서를 시계 방향으로 몇 번(90°씩) 돌려야 사람이 똑바로 서는가
///   0 = 가로 (홈 쪽이 오른쪽, 카메라 원래 방향) · 1 = 세로 · 2 = 가로 반대 · 3 = 세로 거꾸로
enum RtmwRotate {
    static func cg(_ rot: Int) -> CGImagePropertyOrientation {
        switch rot & 3 { case 1: return .right; case 2: return .down; case 3: return .left; default: return .up }
    }

    /// 똑바로 돌린 화면 크기
    static func uprightSize(_ sw: CGFloat, _ sh: CGFloat, _ rot: Int) -> CGSize {
        rot & 1 == 1 ? CGSize(width: sh, height: sw) : CGSize(width: sw, height: sh)
    }

    /// 똑바로 좌표 → 센서 좌표 (sw×sh = 센서 크기)
    static func toSensor(_ x: CGFloat, _ y: CGFloat, _ sw: CGFloat, _ sh: CGFloat, _ rot: Int) -> CGPoint {
        switch rot & 3 {
        case 1: return CGPoint(x: y, y: sh - x)
        case 2: return CGPoint(x: sw - x, y: sh - y)
        case 3: return CGPoint(x: sw - y, y: x)
        default: return CGPoint(x: x, y: y)
        }
    }

    /// 똑바로 좌표의 사각형 → 센서 좌표의 사각형 (90°씩만 돌리니 사각형은 그대로 사각형)
    static func rectToSensor(_ r: CGRect, _ sw: CGFloat, _ sh: CGFloat, _ rot: Int) -> CGRect {
        let a = toSensor(r.minX, r.minY, sw, sh, rot), b = toSensor(r.maxX, r.maxY, sw, sh, rot)
        return CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y))
    }
}

/// 사람을 따라가는 칸 (똑바로 좌표, 왼쪽 위 0,0). 모델 입력과 같은 3:4 모양.
/// 뒤쪽 작업 줄 하나에서만 쓴다 (lock 필요 없음).
struct RtmwFraming {
    var enabled = true
    var aspect: CGFloat = 288.0 / 384.0     // 가로 ÷ 세로 (모델 입력과 같게)
    var pad: CGFloat = 1.25                 // 사람 상자보다 25% 넓게 (RTMPose 학습 때와 같은 여유)
    var edgePad: CGFloat = 0.2              // 칸 가장자리에 붙은 점이 있으면 그쪽으로 20% 더 (팔다리가 칸 밖으로 나갈 때)
    var minHeightFrac: CGFloat = 0.35       // 칸 높이 최소 = 화면 긴 변의 35% (너무 확대하면 흐려서 오히려 나쁨)
    var conf: Float = 3.0                   // 모델 점수 이 이상인 점만 상자에 씀 (사람 있으면 5 근처)
    var minBody = 6                         // 몸 17점 중 이만큼 보여야 "사람 있음"
    var lostLimit = 3                       // 이만큼 연속 놓치면 전체 화면으로
    var grow: CGFloat = 0.6                 // 칸이 커질 때 따라가는 비율 (빨리: 팔다리 잘리지 않게)
    var shrink: CGFloat = 0.12              // 작아질 때 (천천히: 떨리지 않게)

    private(set) var box: CGRect?           // nil = 전체 화면
    private var lost = 0
    private var size = CGSize.zero          // 칸을 정한 화면 크기 (방향이 바뀌면 처음부터)

    mutating func reset() { box = nil; lost = 0 }

    /// 화면 전체가 들어가는 3:4 칸 (남는 곳은 검게 채움)
    func fullBox(_ up: CGSize) -> CGRect {
        let h = max(up.height, up.width / aspect), w = h * aspect
        return CGRect(x: (up.width - w) / 2, y: (up.height - h) / 2, width: w, height: h)
    }

    /// 이번에 잘라 낼 칸
    mutating func crop(_ up: CGSize) -> CGRect {
        if up != size { size = up; reset() }
        guard enabled, let b = box else { return fullBox(up) }
        return b
    }

    /// 모델 결과(똑바로 좌표 x, y, 점수)를 보고 다음 칸을 정한다. used = 이번에 쓴 칸
    mutating func update(_ pts: [Float], used: CGRect) {
        guard enabled else { box = nil; return }
        let n = pts.count / 3
        var minX = CGFloat.infinity, minY = CGFloat.infinity, maxX = -CGFloat.infinity, maxY = -CGFloat.infinity
        var body = 0
        var nearL = false, nearR = false, nearT = false, nearB = false
        let mx = used.width * 0.03, my = used.height * 0.03
        for j in 0..<n where pts[j * 3 + 2] >= conf {
            let x = CGFloat(pts[j * 3]), y = CGFloat(pts[j * 3 + 1])
            minX = min(minX, x); maxX = max(maxX, x); minY = min(minY, y); maxY = max(maxY, y)
            if j < 17 { body += 1 }
            if x < used.minX + mx { nearL = true }
            if x > used.maxX - mx { nearR = true }
            if y < used.minY + my { nearT = true }
            if y > used.maxY - my { nearB = true }
        }
        guard body >= minBody else {
            lost += 1
            if lost >= lostLimit { box = nil }
            return
        }
        lost = 0

        // 목표 칸: 사람 상자 × 1.25, 3:4, 가장자리에 붙은 쪽은 더 넓게
        var t = CGRect(x: minX, y: minY, width: maxX - minX, height: maxY - minY)
        let ex = t.width * edgePad, ey = t.height * edgePad
        if nearL { t.origin.x -= ex; t.size.width += ex }
        if nearR { t.size.width += ex }
        if nearT { t.origin.y -= ey; t.size.height += ey }
        if nearB { t.size.height += ey }
        t = shape(t, scale: pad)

        // 부드럽게: 변마다 바깥으로는 빨리, 안으로는 천천히
        if let b = box {
            func step(_ cur: CGFloat, _ tgt: CGFloat, _ outward: Bool) -> CGFloat {
                cur + (tgt - cur) * (outward ? grow : shrink)
            }
            let l = step(b.minX, t.minX, t.minX < b.minX), r = step(b.maxX, t.maxX, t.maxX > b.maxX)
            let top = step(b.minY, t.minY, t.minY < b.minY), bot = step(b.maxY, t.maxY, t.maxY > b.maxY)
            t = shape(CGRect(x: l, y: top, width: r - l, height: bot - top), scale: 1)
        }
        box = fit(t)
    }

    /// 가운데는 그대로, 3:4로 (사람을 덮도록 긴 쪽 기준) + 최소 크기
    private func shape(_ r: CGRect, scale: CGFloat) -> CGRect {
        var h = max(r.height, r.width / aspect) * scale
        h = max(h, max(size.width, size.height) * minHeightFrac)
        let w = h * aspect
        return CGRect(x: r.midX - w / 2, y: r.midY - h / 2, width: w, height: h)
    }

    /// 화면 안으로 밀어 넣기. 화면보다 크면 전체 칸으로
    private func fit(_ r: CGRect) -> CGRect? {
        let full = fullBox(size)
        if r.height >= full.height { return nil }
        var o = r.origin
        o.x = r.width <= size.width ? min(max(o.x, 0), size.width - r.width) : (size.width - r.width) / 2
        o.y = r.height <= size.height ? min(max(o.y, 0), size.height - r.height) : (size.height - r.height) / 2
        return CGRect(origin: o, size: r.size)
    }
}

enum RtmwInput {
    /// 센서 화면 → 똑바로 돌리고 → crop(똑바로 좌표, 왼쪽 위 기준)만 잘라 → outW×outH. 칸이 화면 밖으로 나간 곳은 검정
    static func make(_ sensor: CIImage, rot: Int, crop: CGRect, outW: Int, outH: Int) -> CIImage {
        var img = sensor.oriented(RtmwRotate.cg(rot))
        img = img.transformed(by: CGAffineTransform(translationX: -img.extent.origin.x, y: -img.extent.origin.y))
        let upH = img.extent.height
        // Core Image는 왼쪽 아래가 0,0 → 칸의 아래 변 = upH - crop.maxY
        let sx = CGFloat(outW) / crop.width, sy = CGFloat(outH) / crop.height
        img = img.transformed(by: CGAffineTransform(translationX: -crop.minX, y: -(upH - crop.maxY)))
                 .transformed(by: CGAffineTransform(scaleX: sx, y: sy))
        let out = CGRect(x: 0, y: 0, width: outW, height: outH)
        return img.composited(over: CIImage(color: .black).cropped(to: out)).cropped(to: out)
    }

    /// SimCC 답(칸 번호) → 똑바로 좌표 (x, y, 점수)
    static func decode(_ sx: MLMultiArray, _ sy: MLMultiArray, crop: CGRect, inW: Int, inH: Int) -> [Float] {
        let xs = argmaxRows(sx), ys = argmaxRows(sy)
        let n = xs.idx.count
        let kx = Float(crop.width) / Float(inW), ky = Float(crop.height) / Float(inH)
        var pts = [Float](repeating: 0, count: n * 3)
        for j in 0..<n {
            pts[j * 3 + 0] = Float(crop.minX) + Float(xs.idx[j]) * 0.5 * kx   // SimCC는 한 픽셀을 2칸으로 나눔
            pts[j * 3 + 1] = Float(crop.minY) + Float(ys.idx[j]) * 0.5 * ky
            pts[j * 3 + 2] = min(xs.val[j], ys.val[j])
        }
        return pts
    }

    /// 똑바로 좌표 점들 → 센서 좌표 (점수는 그대로)
    static func toSensor(_ pts: [Float], sw: Int, sh: Int, rot: Int) -> [Float] {
        var out = pts
        for j in 0..<(pts.count / 3) {
            let p = RtmwRotate.toSensor(CGFloat(pts[j * 3]), CGFloat(pts[j * 3 + 1]), CGFloat(sw), CGFloat(sh), rot)
            out[j * 3] = Float(p.x); out[j * 3 + 1] = Float(p.y)
        }
        return out
    }
}

/// [1, 133, N] 배열에서 줄마다 가장 큰 값의 위치와 값
func argmaxRows(_ a: MLMultiArray) -> (idx: [Int], val: [Float]) {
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
