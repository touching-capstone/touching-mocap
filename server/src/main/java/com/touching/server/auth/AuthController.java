package com.touching.server.auth;

import jakarta.validation.constraints.NotNull;
import java.time.Instant;
import org.springframework.http.HttpHeaders;
import org.springframework.http.HttpStatus;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestBody;
import org.springframework.web.bind.annotation.RequestHeader;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.ResponseStatus;
import org.springframework.web.bind.annotation.RestController;

/**
 * 가입·로그인 (#48).
 *
 * POST /api/auth/signup  {"username":"minchae","password":"...","role":"student"}  → 201 {"username":"minchae","role":"student"}
 *                        role = "instructor"(강사) | "student"(수강생), 빼면 null (예전 계정처럼 방을 만든 사람이 강사)
 *                        → 400 형식 틀림 · 409 이미 있는 아이디
 * POST /api/auth/login   {"username":"minchae","password":"..."}  → 200 {"token":"...","username":"minchae","expiresAt":"...","role":"student"}
 *                        → 401 아이디 또는 비밀번호 틀림
 * GET  /api/auth/me      (Authorization: Bearer <token>)         → 200 {"username":"minchae","role":"student"} · 401
 * POST /api/auth/logout  (Authorization: Bearer <token>)         → 204
 * POST /api/auth/social  {"provider":"apple","token":"<회사 증표>","role":"student","name":""}  (#238)
 *                        → 200 login과 같은 답. 처음이면 계정을 만든다 (아이디 자동, role은 처음에만)
 *                        → 400 형식 틀림 · 401 틀린 증표 · 503 서버에 그 회사 설정 없음 / 회사 서버 연결 실패
 */
@RestController
@RequestMapping("/api/auth")
public class AuthController {

    public record Credentials(@NotNull String username, @NotNull String password) {
    }

    public record SignupRequest(@NotNull String username, @NotNull String password, String role) {
    }

    public record Me(String username, String role) {
        static Me of(Account a) { return new Me(a.getUsername(), a.getRole()); }
    }

    public record LoginResponse(String token, String username, Instant expiresAt, String role) {
    }

    /** name: 애플이 처음 한 번 주는 이름 (지금은 저장하지 않는다) */
    public record SocialRequest(@NotNull String provider, @NotNull String token, String role, String name) {
    }

    private final AuthService auth;
    private final SocialLoginService social;

    public AuthController(AuthService auth, SocialLoginService social) {
        this.auth = auth;
        this.social = social;
    }

    @PostMapping("/signup")
    @ResponseStatus(HttpStatus.CREATED)
    public Me signup(@RequestBody SignupRequest c) {
        String role = c.role() == null || c.role().isBlank() ? null : c.role().trim();
        return Me.of(auth.signup(c.username(), c.password(), role));
    }

    @PostMapping("/login")
    public LoginResponse login(@RequestBody Credentials c) {
        var l = auth.login(c.username(), c.password());
        return new LoginResponse(l.token(), l.account().getUsername(), l.expiresAt(), l.account().getRole());
    }

    @PostMapping("/social")
    public LoginResponse social(@RequestBody SocialRequest c) {
        var l = social.login(c.provider(), c.token(), c.role());
        return new LoginResponse(l.token(), l.account().getUsername(), l.expiresAt(), l.account().getRole());
    }

    @GetMapping("/me")
    public Me me(@RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        return Me.of(auth.require(authorization));
    }

    @PostMapping("/logout")
    @ResponseStatus(HttpStatus.NO_CONTENT)
    public void logout(@RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        auth.logout(authorization);
    }
}
