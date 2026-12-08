package com.touching.server.auth;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import java.time.Instant;

/**
 * 계정 하나 (#48). 비밀번호는 원래 글자가 아니라 BCrypt 암호값만 저장한다 → DB를 봐도 비밀번호를 알 수 없다.
 */
@Entity
@Table(name = "account")
public class Account {

    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 로그인 아이디 (영문 소문자·숫자·_ , 겹치지 않음) */
    @Column(nullable = false, unique = true, length = 20)
    private String username;

    @Column(nullable = false, length = 100)
    private String passwordHash;

    @Column(nullable = false)
    private Instant createdAt;

    /** 가입할 때 고른 역할 "instructor"(강사) | "student"(수강생). 12/4 전에 만든 계정은 null → 방을 만든 사람이 강사 */
    @Column(length = 20)
    private String role;

    protected Account() {
    }

    public Account(String username, String passwordHash) {
        this(username, passwordHash, null);
    }

    public Account(String username, String passwordHash, String role) {
        this.username = username;
        this.passwordHash = passwordHash;
        this.role = role;
        this.createdAt = Instant.now();
    }

    public Long getId() { return id; }
    public String getUsername() { return username; }
    public String getPasswordHash() { return passwordHash; }
    public Instant getCreatedAt() { return createdAt; }
    public String getRole() { return role; }
    public boolean isStudent() { return "student".equals(role); }
}
