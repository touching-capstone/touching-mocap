package com.touching.server.auth;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Index;
import jakarta.persistence.Table;
import java.time.Instant;

/**
 * 로그인 상태 하나 = "출입증" (#48).
 * 로그인하면 무작위 출입증을 앱에 주고, 서버에는 그 출입증의 SHA-256 값만 저장한다 (DB가 새어도 출입증으로 못 씀).
 * 한 계정이 여러 노트북에서 동시에 로그인할 수 있다 (전시: 강사용·학생용 계정을 노트북마다 미리 로그인).
 */
@Entity
@Table(name = "login_session", indexes = @Index(columnList = "accountId"))
public class LoginSession {

    @Id
    @Column(length = 64)
    private String tokenHash;

    @Column(nullable = false)
    private Long accountId;

    @Column(nullable = false)
    private Instant expiresAt;

    protected LoginSession() {
    }

    public LoginSession(String tokenHash, Long accountId, Instant expiresAt) {
        this.tokenHash = tokenHash;
        this.accountId = accountId;
        this.expiresAt = expiresAt;
    }

    public String getTokenHash() { return tokenHash; }
    public Long getAccountId() { return accountId; }
    public Instant getExpiresAt() { return expiresAt; }
}
