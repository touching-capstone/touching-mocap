package com.touching.server.auth;

import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.security.SecureRandom;
import java.time.Duration;
import java.time.Instant;
import java.util.Base64;
import java.util.HexFormat;
import java.util.Locale;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.http.HttpStatus;
import org.springframework.security.crypto.bcrypt.BCryptPasswordEncoder;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;
import org.springframework.web.server.ResponseStatusException;

/**
 * 가입·로그인·로그아웃·출입증 확인 (#48).
 *
 * 출입증(토큰): 로그인하면 무작위 32바이트를 앱에 준다. 앱은 다음 요청마다 "Authorization: Bearer <출입증>"으로 보낸다.
 * 서버에는 출입증의 SHA-256 값만 저장하고, 기간(touching.auth.session-days)이 지나면 다시 로그인해야 한다.
 */
@Service
public class AuthService {

    /** 아이디: 영문 소문자·숫자·_ 3~20자 (대문자로 써도 소문자로 바꿔 저장) */
    public static final String USERNAME_RULE = "^[a-z0-9_]{3,20}$";
    public static final int PASSWORD_MIN = 8;
    public static final int PASSWORD_MAX = 64;   // BCrypt는 72바이트까지만 본다

    private static final String BEARER = "Bearer ";

    private final AccountRepository accounts;
    private final LoginSessionRepository sessions;
    private final BCryptPasswordEncoder encoder = new BCryptPasswordEncoder();
    private final SecureRandom random = new SecureRandom();
    private final Duration sessionLength;

    public AuthService(AccountRepository accounts, LoginSessionRepository sessions,
                       @Value("${touching.auth.session-days:30}") int sessionDays) {
        this.accounts = accounts;
        this.sessions = sessions;
        this.sessionLength = Duration.ofDays(sessionDays);
    }

    public record Login(String token, Account account, Instant expiresAt) {
    }

    @Transactional
    public Account signup(String username, String password) {
        return signup(username, password, null);
    }

    /** role = "instructor" | "student" | null(고르지 않음 = 예전처럼 방을 만든 사람이 강사) */
    @Transactional
    public Account signup(String username, String password, String role) {
        if (role != null && !role.equals("instructor") && !role.equals("student"))
            throw bad(HttpStatus.BAD_REQUEST, "역할은 강사 또는 수강생이에요");
        String name = normalize(username);
        if (!name.matches(USERNAME_RULE))
            throw bad(HttpStatus.BAD_REQUEST, "아이디는 영문 소문자·숫자·_ 3~20자예요");
        if (password == null || password.length() < PASSWORD_MIN || password.length() > PASSWORD_MAX)
            throw bad(HttpStatus.BAD_REQUEST, "비밀번호는 " + PASSWORD_MIN + "~" + PASSWORD_MAX + "자예요");
        if (accounts.existsByUsername(name))
            throw bad(HttpStatus.CONFLICT, "이미 있는 아이디예요");
        return accounts.save(new Account(name, encoder.encode(password), role));
    }

    @Transactional
    public Login login(String username, String password) {
        var account = accounts.findByUsername(normalize(username)).orElse(null);
        // 아이디가 없을 때도 같은 말 (어떤 아이디가 있는지 알려 주지 않게)
        if (account == null || password == null || !encoder.matches(password, account.getPasswordHash()))
            throw bad(HttpStatus.UNAUTHORIZED, "아이디 또는 비밀번호가 맞지 않아요");
        return issue(account);
    }

    /** 이 계정의 출입증을 새로 만든다 (아이디 로그인 · 소셜 로그인 공통) */
    @Transactional
    public Login issue(Account account) {
        byte[] raw = new byte[32];
        random.nextBytes(raw);
        String token = Base64.getUrlEncoder().withoutPadding().encodeToString(raw);
        Instant expires = Instant.now().plus(sessionLength);
        sessions.save(new LoginSession(hash(token), account.getId(), expires));
        return new Login(token, account, expires);
    }

    /**
     * 소셜 로그인으로 처음 온 사람의 계정 (#238). 아이디는 자동(예: kakao_3f9a1c07b2e4),
     * 비밀번호는 아무도 모르는 무작위 값 → 이 계정은 소셜 로그인으로만 들어온다
     */
    @Transactional
    public Account createSocial(String provider, String providerUserId, String role) {
        if (role != null && !role.equals("instructor") && !role.equals("student"))
            throw bad(HttpStatus.BAD_REQUEST, "역할은 강사 또는 수강생이에요");
        String hex = hash(provider + ":" + providerUserId);
        String name = provider + "_" + hex.substring(0, 20 - provider.length() - 1);
        if (accounts.existsByUsername(name))
            throw bad(HttpStatus.CONFLICT, "계정을 만들지 못했어요. 다시 해 주세요");
        byte[] raw = new byte[32];
        random.nextBytes(raw);
        String unusable = encoder.encode(Base64.getUrlEncoder().withoutPadding().encodeToString(raw));
        return accounts.save(Account.social(name, unusable, role, provider, providerUserId));
    }

    @Transactional
    public void logout(String authorization) {
        String token = tokenOf(authorization);
        if (token != null) sessions.deleteById(hash(token));
    }

    /** 출입증이 맞으면 그 계정, 없거나 기간이 지났으면 401 */
    @Transactional
    public Account require(String authorization) {
        String token = tokenOf(authorization);
        if (token == null) throw bad(HttpStatus.UNAUTHORIZED, "로그인이 필요해요");
        var session = sessions.findById(hash(token)).orElse(null);
        if (session == null) throw bad(HttpStatus.UNAUTHORIZED, "로그인이 필요해요");
        if (session.getExpiresAt().isBefore(Instant.now())) {
            sessions.delete(session);
            throw bad(HttpStatus.UNAUTHORIZED, "로그인 기간이 지났어요. 다시 로그인해 주세요");
        }
        return accounts.findById(session.getAccountId())
                .orElseThrow(() -> bad(HttpStatus.UNAUTHORIZED, "로그인이 필요해요"));
    }

    private static String tokenOf(String authorization) {
        if (authorization == null || !authorization.startsWith(BEARER)) return null;
        String t = authorization.substring(BEARER.length()).trim();
        return t.isEmpty() ? null : t;
    }

    private static String normalize(String username) {
        return username == null ? "" : username.trim().toLowerCase(Locale.ROOT);
    }

    static String hash(String token) {
        try {
            var d = MessageDigest.getInstance("SHA-256").digest(token.getBytes(StandardCharsets.UTF_8));
            return HexFormat.of().formatHex(d);
        } catch (NoSuchAlgorithmException e) {
            throw new IllegalStateException(e);
        }
    }

    static ResponseStatusException bad(HttpStatus status, String reason) {
        return new ResponseStatusException(status, reason);
    }
}
