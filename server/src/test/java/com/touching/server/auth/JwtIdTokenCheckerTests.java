package com.touching.server.auth;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import com.nimbusds.jose.JWSAlgorithm;
import com.nimbusds.jose.JWSHeader;
import com.nimbusds.jose.crypto.RSASSASigner;
import com.nimbusds.jose.jwk.JWKSet;
import com.nimbusds.jose.jwk.RSAKey;
import com.nimbusds.jose.jwk.gen.RSAKeyGenerator;
import com.nimbusds.jose.jwk.source.ImmutableJWKSet;
import com.nimbusds.jwt.JWTClaimsSet;
import com.nimbusds.jwt.SignedJWT;
import java.util.Date;
import java.util.Set;
import org.junit.jupiter.api.BeforeAll;
import org.junit.jupiter.api.Test;
import org.springframework.http.HttpStatus;
import org.springframework.web.server.ResponseStatusException;

/** 애플 · 구글 증표(JWT) 확인 (#238). 진짜 회사 대신 메모리에 만든 키로 서명해서 시험한다 */
class JwtIdTokenCheckerTests {

    static final String ISS = "https://appleid.apple.com";
    static final String AUD = "com.touching.app";

    static RSAKey companyKey;
    static RSAKey otherKey;
    static JwtIdTokenChecker checker;

    @BeforeAll
    static void keys() throws Exception {
        companyKey = new RSAKeyGenerator(2048).keyID("company").generate();
        otherKey = new RSAKeyGenerator(2048).keyID("company").generate();   // 같은 kid, 다른 키 = 위조
        checker = new JwtIdTokenChecker("애플", new ImmutableJWKSet<>(new JWKSet(companyKey.toPublicJWK())), Set.of(ISS), Set.of(AUD));
    }

    static String token(RSAKey key, String iss, String aud, long expSecondsFromNow) throws Exception {
        var claims = new JWTClaimsSet.Builder()
                .issuer(iss).audience(aud).subject("001234.abc")
                .expirationTime(new Date(System.currentTimeMillis() + expSecondsFromNow * 1000))
                .issueTime(new Date()).build();
        var jwt = new SignedJWT(new JWSHeader.Builder(JWSAlgorithm.RS256).keyID(key.getKeyID()).build(), claims);
        jwt.sign(new RSASSASigner(key));
        return jwt.serialize();
    }

    static void assertUnauthorized(String jwt) {
        assertThatThrownBy(() -> checker.subject(jwt))
                .isInstanceOfSatisfying(ResponseStatusException.class,
                        e -> assertThat(e.getStatusCode()).isEqualTo(HttpStatus.UNAUTHORIZED));
    }

    @Test
    void 맞는_증표면_사용자_번호() throws Exception {
        assertThat(checker.subject(token(companyKey, ISS, AUD, 600))).isEqualTo("001234.abc");
    }

    @Test
    void 다른_앱에게_준_증표는_거절() throws Exception {
        assertUnauthorized(token(companyKey, ISS, "com.someone.else", 600));
    }

    @Test
    void 발급자가_다르면_거절() throws Exception {
        assertUnauthorized(token(companyKey, "https://evil.example", AUD, 600));
    }

    @Test
    void 기간이_지난_증표는_거절() throws Exception {
        assertUnauthorized(token(companyKey, ISS, AUD, -600));
    }

    @Test
    void 다른_키로_서명한_위조는_거절() throws Exception {
        assertUnauthorized(token(otherKey, ISS, AUD, 600));
    }

    @Test
    void 증표_모양이_아니면_거절() {
        assertUnauthorized("not-a-jwt");
    }

    @Test
    void 카카오_답에서_우리_앱이면_회원번호() {
        assertThat(RealSocialChecks.kakaoIdOf("{\"id\":4242,\"expires_in\":3600,\"app_id\":777}", "777")).isEqualTo("4242");
        assertThatThrownBy(() -> RealSocialChecks.kakaoIdOf("{\"id\":4242,\"expires_in\":3600,\"app_id\":999}", "777"))
                .isInstanceOfSatisfying(ResponseStatusException.class,
                        e -> assertThat(e.getStatusCode()).isEqualTo(HttpStatus.UNAUTHORIZED));
    }

    @Test
    void 설정이_없는_회사는_503() {
        var checks = new RealSocialChecks("com.touching.app", "", "");
        assertThatThrownBy(() -> checks.googleSubject("x"))
                .isInstanceOfSatisfying(ResponseStatusException.class,
                        e -> assertThat(e.getStatusCode()).isEqualTo(HttpStatus.SERVICE_UNAVAILABLE));
        assertThatThrownBy(() -> checks.kakaoSubject("x"))
                .isInstanceOfSatisfying(ResponseStatusException.class,
                        e -> assertThat(e.getStatusCode()).isEqualTo(HttpStatus.SERVICE_UNAVAILABLE));
    }
}
