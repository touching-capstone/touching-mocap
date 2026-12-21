package com.touching.server.auth;

import com.nimbusds.jose.JOSEException;
import com.nimbusds.jose.JWSAlgorithm;
import com.nimbusds.jose.RemoteKeySourceException;
import com.nimbusds.jose.jwk.source.JWKSource;
import com.nimbusds.jose.proc.BadJOSEException;
import com.nimbusds.jose.proc.JWSVerificationKeySelector;
import com.nimbusds.jose.proc.SecurityContext;
import com.nimbusds.jwt.JWTClaimsSet;
import com.nimbusds.jwt.proc.DefaultJWTClaimsVerifier;
import com.nimbusds.jwt.proc.DefaultJWTProcessor;
import java.text.ParseException;
import java.util.Set;
import org.springframework.http.HttpStatus;
import org.springframework.web.server.ResponseStatusException;

/**
 * 애플 · 구글이 준 증표(JWT) 확인 (#238).
 * ① 그 회사 공개 키로 서명 확인 (RS256) ② 만료(exp) ③ 발급자(iss) ④ 받는 앱(aud = 우리 앱) → 맞으면 sub(사용자 번호).
 */
public class JwtIdTokenChecker {

    private final String company;
    private final Set<String> issuers;
    private final DefaultJWTProcessor<SecurityContext> processor = new DefaultJWTProcessor<>();

    /**
     * @param company   오류 문구에 쓸 이름 ("애플", "구글")
     * @param keys      그 회사 공개 키 (진짜는 인터넷 주소에서 읽어 잠시 저장, 테스트는 메모리)
     * @param issuers   받아들일 iss
     * @param audiences 받아들일 aud (우리 앱 번들 ID · 클라이언트 ID). 비어 있으면 안 된다
     */
    public JwtIdTokenChecker(String company, JWKSource<SecurityContext> keys, Set<String> issuers, Set<String> audiences) {
        if (audiences.isEmpty()) throw new IllegalArgumentException("aud가 비어 있으면 어느 앱의 증표든 받게 된다");
        this.company = company;
        this.issuers = Set.copyOf(issuers);
        processor.setJWSKeySelector(new JWSVerificationKeySelector<>(JWSAlgorithm.RS256, keys));
        // aud 중 하나가 우리 앱이어야 하고, sub · exp · iss · aud가 꼭 있어야 한다. exp는 시계 차이 60초까지 봐 준다
        processor.setJWTClaimsSetVerifier(new DefaultJWTClaimsVerifier<>(
                Set.copyOf(audiences), new JWTClaimsSet.Builder().build(), Set.of("sub", "exp", "iss", "aud"), null));
    }

    public String subject(String jwt) {
        if (jwt == null || jwt.isBlank()) throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "증표(token)가 비어 있어요");
        JWTClaimsSet claims;
        try {
            claims = processor.process(jwt.trim(), null);
        } catch (RemoteKeySourceException e) {
            throw new ResponseStatusException(HttpStatus.SERVICE_UNAVAILABLE, company + " 서버에 연결하지 못했어요. 잠시 뒤에 다시 해 주세요");
        } catch (ParseException | BadJOSEException | JOSEException e) {
            throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, company + " 로그인을 확인하지 못했어요");
        }
        if (!issuers.contains(claims.getIssuer()))
            throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, company + " 로그인을 확인하지 못했어요");
        return claims.getSubject();
    }
}
