// 센터 스테이지: 영상통화 화면(결정 0009, 정면 폰 영상)을 위한 "가상 카메라맨". ARKit을 쓰지 않아서 Mac에서 시험한다.
//
// 모델용 칸(RtmwFraming)과 따로 둔다
//   모델용 칸   : 팔다리가 잘리지 않게 빨리 커진다 → 정확도에는 좋지만 사람이 보면 출렁인다
//   가상 카메라 : 사람이 보기 편하게 움직인다 (아래 규칙). 관절 좌표·삼각측량과는 아무 상관 없음 (영상에만 씀)
//
// 움직이는 규칙 (카메라맨처럼)
//   ① 구도: 전신 + 머리 위 여백, 화면 밖으로 나가지 않음 (검은 띠 없음), 너무 확대하지 않음 (흐려짐)
//   ② 가만히: 사람이 조금 움직이면(칸 가운데 영역 안) 카메라는 그대로
//   ③ 다시 잡기: 벗어나면 부드럽게 출발 → 감속하며 목표에 멈춤 (스프링). 확대·축소는 이동보다 천천히
//   ④ 급할 때: 몸이 칸 밖으로 나가려 하면 빨리 따라감
//   ⑤ 놓치면: 1초 그대로 있다가 천천히 화면 전체로

import Foundation
import CoreGraphics

struct RtmwCenterStage {
    var aspect: CGFloat = 3.0 / 4.0      // 내보낼 영상 가로 ÷ 세로 (세로 폰 3:4. 가로 폰이면 4:3·16:9)
    var conf: Float = 3.0                // 모델 점수 이 이상인 점만 씀
    var minBody = 6                      // 몸 17점 중 이만큼 보여야 "사람 있음"
    var headRoom: CGFloat = 0.10         // 머리 위 여백 (사람 키 대비)
    var footRoom: CGFloat = 0.06         // 발 아래 여백
    var sideRoom: CGFloat = 0.12         // 좌우 여백 (사람 키 대비, 한쪽)
    var maxZoom: CGFloat = 3.0           // 화면 전체 대비 최대 확대 (원본 1440줄 → 480p 영상이면 3배까지 선명, 720p면 2배)
    var deadX: CGFloat = 0.08            // 가운데 영역: 칸 너비의 ±8% 안에서는 좌우로 안 움직임
    var deadY: CGFloat = 0.06            // 위아래 ±6% (점프는 대부분 이 안 → 화면이 같이 뛰지 않음)
    var deadZoom: CGFloat = 0.12         // 크기가 12% 넘게 달라져야 확대·축소 시작
    var settle: CGFloat = 0.015          // 목표에 이만큼 가까워지고 거의 멈추면 "다 잡음"
    var panSpeed: CGFloat = 4.0          // 이동 스프링 세기 (약 1.2초에 거의 도착)
    var zoomSpeed: CGFloat = 2.5         // 확대·축소 스프링 (약 2초)
    var urgentSpeed: CGFloat = 9.0       // 몸이 잘리려 할 때
    var lostHold: Double = 1.0           // 사람을 놓쳐도 이 시간(초)은 그대로
    var targetSmooth: CGFloat = 0.4      // 목표 구도를 이 시간(초)만큼 평균 → 제자리 춤의 좌우 흔들림은 상쇄 (급할 때는 안 씀)

    private(set) var rect = CGRect.zero  // 지금 가상 카메라 칸 (똑바로 좌표)
    private(set) var moving = false      // 다시 잡는 중인가 (화면 표시·시험용)
    private(set) var urgent = false
    private var cx: CGFloat = 0, cy: CGFloat = 0, h: CGFloat = 0
    private var vx: CGFloat = 0, vy: CGFloat = 0, vh: CGFloat = 0
    private var lastT = -1.0, lostSince = -1.0
    private var sx: CGFloat = 0, sy: CGFloat = 0, sh: CGFloat = 0   // 평균 낸 목표
    private var size = CGSize.zero

    mutating func reset() { lastT = -1; size = .zero }

    /// 새 관절 결과마다 부른다. pts = 똑바로 좌표 (x, y, 점수)×133, up = 똑바로 화면 크기, t = 촬영 시각(초)
    @discardableResult
    mutating func update(_ pts: [Float], up: CGSize, t: Double) -> CGRect {
        let maxH = min(up.height, up.width / aspect)        // 화면 안에 들어가는 가장 큰 칸
        let minH = maxH / maxZoom
        if up != size || lastT < 0 {                        // 처음·방향 바뀜: 화면 전체에서 시작
            size = up; cx = up.width / 2; cy = up.height / 2; h = maxH
            vx = 0; vy = 0; vh = 0; moving = false; lostSince = -1
            sx = cx; sy = cy; sh = h
        }
        let dt = CGFloat(min(max(t - lastT, 0), 0.1)); lastT = t
        let w = h * aspect

        // ① 목표 구도
        var minX = CGFloat.infinity, minY = CGFloat.infinity, maxX = -CGFloat.infinity, maxY = -CGFloat.infinity
        var body = 0
        urgent = false
        let inner = CGRect(x: cx - w / 2, y: cy - h / 2, width: w, height: h).insetBy(dx: w * 0.03, dy: h * 0.03)
        for j in 0..<(pts.count / 3) where pts[j * 3 + 2] >= conf {
            let x = CGFloat(pts[j * 3]), y = CGFloat(pts[j * 3 + 1])
            minX = min(minX, x); maxX = max(maxX, x); minY = min(minY, y); maxY = max(maxY, y)
            if j < 17 { body += 1 }
            if j < 23 && !inner.contains(CGPoint(x: x, y: y)) { urgent = true }   // ④ 몸·발이 칸 가장자리 밖
        }
        var tx = cx, ty = cy, th = h, speed = panSpeed
        if body >= minBody {
            lostSince = -1
            let bh = maxY - minY
            let top = minY - bh * headRoom, bottom = maxY + bh * footRoom
            let width = (maxX - minX) + bh * sideRoom * 2
            th = min(max(max(bottom - top, width / aspect), minH), maxH)
            tx = (minX + maxX) / 2; ty = (top + bottom) / 2
            if urgent { speed = urgentSpeed }
        } else {
            urgent = false
            if lostSince < 0 { lostSince = t }
            if t - lostSince > lostHold { tx = up.width / 2; ty = up.height / 2; th = maxH; speed = panSpeed * 0.5 }   // ⑤
        }

        // 목표 평균 (지수 평균, 약 targetSmooth초). 급할 때는 지금 목표를 그대로
        let a = targetSmooth > 0 ? min(1, dt / targetSmooth) : 1
        sx += (tx - sx) * a; sy += (ty - sy) * a; sh += (th - sh) * a
        if !urgent { tx = sx; ty = sy; th = sh }

        // ② 가만히 / ③ 다시 잡기
        let far = abs(tx - cx) > w * deadX || abs(ty - cy) > h * deadY || abs(th - h) > h * deadZoom
        if !moving && (far || urgent || (lostSince >= 0 && t - lostSince > lostHold)) { moving = true }
        if moving {
            let near = abs(tx - cx) < w * settle && abs(ty - cy) < h * settle && abs(th - h) < h * settle
            let slow = hypot(vx, vy) < w * 0.05 && abs(vh) < h * 0.05   // 초당 칸 크기의 5% 미만
            if near && slow && !urgent { moving = false }
        }
        if !moving { tx = cx; ty = cy; th = h }             // 목표 = 지금 자리 → 남은 속도만 부드럽게 멈춤

        // 스프링 (임계 감쇠: 넘치지 않고 부드럽게 멈춤)
        func spring(_ x: inout CGFloat, _ v: inout CGFloat, _ target: CGFloat, _ k: CGFloat) {
            v += (k * k * (target - x) - 2 * k * v) * dt
            x += v * dt
        }
        spring(&cx, &vx, tx, speed)
        spring(&cy, &vy, ty, speed)
        spring(&h, &vh, th, urgent ? urgentSpeed * 0.6 : zoomSpeed)

        // ① 화면 밖으로 나가지 않게
        if h > maxH { h = maxH; vh = min(vh, 0) }
        if h < minH { h = minH; vh = max(vh, 0) }
        let nw = h * aspect
        let lx = min(max(cx, nw / 2), up.width - nw / 2), ly = min(max(cy, h / 2), up.height - h / 2)
        if lx != cx { cx = lx; vx = 0 }
        if ly != cy { cy = ly; vy = 0 }
        rect = CGRect(x: cx - nw / 2, y: cy - h / 2, width: nw, height: h)
        return rect
    }
}
