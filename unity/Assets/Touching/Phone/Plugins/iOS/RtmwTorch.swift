// 12/9 QR 스캔 화면(Figma 1060:1507 "손전등"): 어두운 곳에서 노트북 QR이 안 읽힐 때 폰 뒤 플래시를 켠다.
// AR 카메라(ARKit)가 쓰고 있는 같은 뒤 카메라의 torch만 바꾼다 (카메라를 새로 열지 않음). 플래시가 없는 기기면 0

import AVFoundation

@_cdecl("Rtmw_SetTorch")
public func Rtmw_SetTorch(_ on: Int32) -> Int32 {
    guard let d = AVCaptureDevice.default(.builtInWideAngleCamera, for: .video, position: .back), d.hasTorch else { return 0 }
    do {
        try d.lockForConfiguration()
        defer { d.unlockForConfiguration() }
        if on != 0 { try d.setTorchModeOn(level: AVCaptureDevice.maxAvailableTorchLevel) }
        else { d.torchMode = .off }
        return 1
    } catch {
        return 0
    }
}

@_cdecl("Rtmw_TorchOn")
public func Rtmw_TorchOn() -> Int32 {
    guard let d = AVCaptureDevice.default(.builtInWideAngleCamera, for: .video, position: .back), d.hasTorch else { return 0 }
    return d.torchMode == .on ? 1 : 0
}
