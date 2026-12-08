package com.touching.server.auth;

import org.springframework.data.jpa.repository.JpaRepository;

/** 로그인 상태(출입증의 SHA-256 값)를 DB에서 읽고 쓰는 곳 */
public interface LoginSessionRepository extends JpaRepository<LoginSession, String> {
}
