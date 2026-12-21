package com.touching.server.auth;

import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.http.HttpStatus;
import org.springframework.stereotype.Service;
import org.springframework.web.server.ResponseStatusException;

/**
 * 소셜 로그인 (#238): 회사 증표 확인 → 계정 찾기(없으면 만들기) → 아이디 로그인과 같은 출입증.
 * 폰(범관 #240)과 노트북이 같은 회사 · 같은 사람으로 로그인하면 같은 계정 = 같은 수업 기록이 보인다.
 */
@Service
public class SocialLoginService {

    private final SocialChecks checks;
    private final AuthService auth;
    private final AccountRepository accounts;

    public SocialLoginService(SocialChecks checks, AuthService auth, AccountRepository accounts) {
        this.checks = checks;
        this.auth = auth;
        this.accounts = accounts;
    }

    /**
     * @param provider "apple" | "google" | "kakao"
     * @param token    애플 identityToken · 구글 id_token · 카카오 access_token
     * @param role     "instructor" | "student" | 빈칸. 처음 만드는 계정에만 쓰인다 (이미 있으면 그 계정의 역할 그대로)
     */
    public AuthService.Login login(String provider, String token, String role) {
        String p = provider == null ? "" : provider.trim().toLowerCase(java.util.Locale.ROOT);
        String subject = switch (p) {
            case "apple" -> checks.appleSubject(token);
            case "google" -> checks.googleSubject(token);
            case "kakao" -> checks.kakaoSubject(token);
            default -> throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "provider는 apple · google · kakao 중 하나예요");
        };
        if (subject == null || subject.isBlank())
            throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "로그인을 확인하지 못했어요");

        String r = role == null || role.isBlank() ? null : role.trim();
        var account = accounts.findByProviderAndProviderUserId(p, subject).orElse(null);
        if (account == null) {
            try {
                account = auth.createSocial(p, subject, r);
            } catch (DataIntegrityViolationException e) {
                // 같은 사람이 거의 동시에 두 번 눌러 먼저 만들어졌다 → 그 계정을 쓴다
                account = accounts.findByProviderAndProviderUserId(p, subject)
                        .orElseThrow(() -> new ResponseStatusException(HttpStatus.CONFLICT, "계정을 만들지 못했어요. 다시 해 주세요"));
            }
        }
        return auth.issue(account);
    }
}
