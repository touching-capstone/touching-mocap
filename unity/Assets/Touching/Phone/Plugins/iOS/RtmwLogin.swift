// 12/9 소셜 로그인 (Figma 903:1535 로그인 화면의 카카오 · 구글 · 애플 버튼).
// 폰은 "이 사람 맞아요" 증표(토큰)만 받아서 C#으로 넘긴다 → C#(Net/SocialLogin.cs)이 우리 서버 POST /api/auth/social로 보내 출입증으로 바꾼다.
// - 애플: AuthenticationServices의 Sign in with Apple → identityToken (JWT). 앱에 "Sign in with Apple" 기능이 켜져 있어야 함(Editor/IosBuildFix)
// - 카카오 · 구글: 회사 SDK 없이 ASWebAuthenticationSession(시스템 로그인 창)으로 로그인 주소를 열고, 돌아온 주소(코드)를 C#에 넘긴다.
//   SDK를 안 쓰므로 Unity 빌드에 패키지(CocoaPods 등)를 더하지 않는다.
// - 쿠키를 남기지 않는 창(ephemeral): 전시 폰을 여러 사람이 써도 앞사람 계정이 남지 않고, "○○로 로그인하려 합니다" 확인 창도 뜨지 않는다.
// C#은 매 프레임 Rtmw_LoginPoll로 결과를 가져간다: "ok\t<값>" · "cancel\t" · "err\t<이유>"

import Foundation
import UIKit
import AuthenticationServices

final class RtmwLogin: NSObject, ASAuthorizationControllerDelegate, ASAuthorizationControllerPresentationContextProviding, ASWebAuthenticationPresentationContextProviding {
    static let shared = RtmwLogin()

    private let lock = NSLock()
    private var result = ""                       // 끝났으면 채움 (가져가면 비움)
    private var web: ASWebAuthenticationSession?   // 창이 떠 있는 동안 붙잡아 둔다
    private var apple: ASAuthorizationController?

    private func finish(_ s: String) {
        lock.lock(); result = s; lock.unlock()
        web = nil; apple = nil
    }

    func take() -> String {
        lock.lock(); defer { lock.unlock() }
        let r = result; result = ""
        return r
    }

    private func window() -> UIWindow {
        let scenes = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }
        for s in scenes { if let w = s.windows.first(where: { $0.isKeyWindow }) { return w } }
        return scenes.first?.windows.first ?? UIWindow()
    }

    // ── 애플 ──
    func startApple() {
        lock.lock(); result = ""; lock.unlock()
        let req = ASAuthorizationAppleIDProvider().createRequest()
        req.requestedScopes = [.fullName]
        let c = ASAuthorizationController(authorizationRequests: [req])
        c.delegate = self
        c.presentationContextProvider = self
        apple = c
        c.performRequests()
    }

    func presentationAnchor(for controller: ASAuthorizationController) -> ASPresentationAnchor { window() }

    func authorizationController(controller: ASAuthorizationController, didCompleteWithAuthorization authorization: ASAuthorization) {
        guard let cred = authorization.credential as? ASAuthorizationAppleIDCredential,
              let data = cred.identityToken, let token = String(data: data, encoding: .utf8) else {
            finish("err\t애플 로그인 답을 읽지 못했어요"); return
        }
        // 이름은 처음 로그인할 때 한 번만 온다
        var name = ""
        if let n = cred.fullName { name = [n.familyName, n.givenName].compactMap { $0 }.joined() }
        finish("ok\t" + token + "\t" + name)
    }

    func authorizationController(controller: ASAuthorizationController, didCompleteWithError error: Error) {
        if let e = error as? ASAuthorizationError, e.code == .canceled { finish("cancel\t"); return }
        finish("err\t" + error.localizedDescription)
    }

    // ── 카카오 · 구글 (웹 로그인 창) ──
    func startWeb(_ url: String, _ scheme: String) {
        lock.lock(); result = ""; lock.unlock()
        guard let u = URL(string: url) else { finish("err\t로그인 주소가 잘못됐어요"); return }
        let s = ASWebAuthenticationSession(url: u, callbackURLScheme: scheme) { [weak self] back, error in
            guard let self = self else { return }
            if let back = back { self.finish("ok\t" + back.absoluteString); return }
            if let e = error as? ASWebAuthenticationSessionError, e.code == .canceledLogin { self.finish("cancel\t"); return }
            self.finish("err\t" + (error?.localizedDescription ?? "로그인 창이 닫혔어요"))
        }
        s.presentationContextProvider = self
        s.prefersEphemeralWebBrowserSession = true
        web = s
        if !s.start() { finish("err\t로그인 창을 열지 못했어요") }
    }

    func presentationAnchor(for session: ASWebAuthenticationSession) -> ASPresentationAnchor { window() }
}

@_cdecl("Rtmw_LoginApple")
public func Rtmw_LoginApple() {
    DispatchQueue.main.async { RtmwLogin.shared.startApple() }
}

@_cdecl("Rtmw_LoginWeb")
public func Rtmw_LoginWeb(_ url: UnsafePointer<CChar>, _ scheme: UnsafePointer<CChar>) {
    let u = String(cString: url), s = String(cString: scheme)
    DispatchQueue.main.async { RtmwLogin.shared.startWeb(u, s) }
}

/// 결과를 buf에 UTF-8로 담고 길이를 돌려준다. 아직이면 0, buf가 작으면 -1(결과는 버림)
@_cdecl("Rtmw_LoginPoll")
public func Rtmw_LoginPoll(_ buf: UnsafeMutablePointer<UInt8>, _ cap: Int32) -> Int32 {
    let r = RtmwLogin.shared.take()
    if r.isEmpty { return 0 }
    let bytes = Array(r.utf8)
    if bytes.count > Int(cap) { return -1 }
    for i in 0..<bytes.count { buf[i] = bytes[i] }
    return Int32(bytes.count)
}
