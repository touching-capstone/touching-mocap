package com.touching.server.auth;

import java.util.Optional;
import org.springframework.data.jpa.repository.JpaRepository;

/** 계정을 DB에서 읽고 쓰는 곳 (Spring Data JPA가 내용을 자동으로 만든다) */
public interface AccountRepository extends JpaRepository<Account, Long> {
    Optional<Account> findByUsername(String username);
    boolean existsByUsername(String username);
    Optional<Account> findByProviderAndProviderUserId(String provider, String providerUserId);
}
