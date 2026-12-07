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

    private final AuthService auth;

    public AuthController(AuthService auth) {
        this.auth = auth;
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
