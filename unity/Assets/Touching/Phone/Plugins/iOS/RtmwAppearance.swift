// 아이폰 다크/라이트 설정 (폰 앱 화면이 따라감, 11/21 범관 결정).
// UIScreen의 값은 앱이 정한 모양과 상관없이 아이폰 설정 그대로다. Unity 메인 스레드에서 부른다.

import UIKit

/// 1 = 다크, 0 = 라이트 (모르면 다크)
@_cdecl("Rtmw_IsDarkMode")
public func Rtmw_IsDarkMode() -> Int32 {
    switch UIScreen.main.traitCollection.userInterfaceStyle {
    case .light: return 0
    default: return 1
    }
}
