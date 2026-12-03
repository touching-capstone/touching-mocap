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
 * POST /api/auth/signup  {"username":"minchae","password":"..."}  → 201 {"username":"minchae"}
 *                        → 400 형식 틀림 · 409 이미 있는 아이디
 * POST /api/auth/login   {"username":"minchae","password":"..."}  → 200 {"token":"...","username":"minchae","expiresAt":"..."}
 *                        → 401 아이디 또는 비밀번호 틀림
 * GET  /api/auth/me      (Authorization: Bearer <token>)         → 200 {"username":"minchae"} · 401
 * POST /api/auth/logout  (Authorization: Bearer <token>)         → 204
 */
@RestController
@RequestMapping("/api/auth")
public class AuthController {

    public record Credentials(@NotNull String username, @NotNull String password) {
    }

    public record Me(String username) {
    }

    public record LoginResponse(String token, String username, Instant expiresAt) {
    }

    private final AuthService auth;

    public AuthController(AuthService auth) {
        this.auth = auth;
    }

    @PostMapping("/signup")
    @ResponseStatus(HttpStatus.CREATED)
    public Me signup(@RequestBody Credentials c) {
        return new Me(auth.signup(c.username(), c.password()).getUsername());
    }

    @PostMapping("/login")
    public LoginResponse login(@RequestBody Credentials c) {
        var l = auth.login(c.username(), c.password());
        return new LoginResponse(l.token(), l.account().getUsername(), l.expiresAt());
    }

    @GetMapping("/me")
    public Me me(@RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        return new Me(auth.require(authorization).getUsername());
    }

    @PostMapping("/logout")
    @ResponseStatus(HttpStatus.NO_CONTENT)
    public void logout(@RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        auth.logout(authorization);
    }
}
