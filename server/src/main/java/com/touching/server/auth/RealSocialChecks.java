package com.touching.server.auth;

import com.nimbusds.jose.jwk.source.JWKSource;
import com.nimbusds.jose.jwk.source.JWKSourceBuilder;
import com.nimbusds.jose.proc.SecurityContext;
import com.nimbusds.jose.util.JSONObjectUtils;
import java.io.IOException;
import java.net.URI;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.text.ParseException;
import java.time.Duration;
import java.util.Arrays;
import java.util.Set;
import java.util.stream.Collectors;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.http.HttpStatus;
import org.springframework.stereotype.Component;
import org.springframework.web.server.ResponseStatusException;

/**
 * 소셜 로그인 증표를 진짜 회사에 맞춰 확인한다 (#238). 비밀 키는 필요 없다.
 * - 애플: 공개 키 https://appleid.apple.com/auth/keys · iss = https://appleid.apple.com · aud = 우리 앱 번들 ID
 * - 구글: 공개 키 https://www.googleapis.com/oauth2/v3/certs · iss = accounts.google.com · aud = 우리 클라이언트 ID
 * - 카카오: GET https://kapi.kakao.com/v1/user/access_token_info (Bearer 토큰) → id(회원번호) · app_id(우리 앱인지)
 * 공개 키는 처음 쓸 때 받아 잠시 저장한다 (매번 받지 않는다). 설정이 비어 있는 회사는 503으로 거절한다.
 */
@Component
public class RealSocialChecks implements SocialChecks {

    static final String APPLE_KEYS = "https://appleid.apple.com/auth/keys";
    static final String GOOGLE_KEYS = "https://www.googleapis.com/oauth2/v3/certs";
    static final String KAKAO_TOKEN_INFO = "https://kapi.kakao.com/v1/user/access_token_info";

    private final JwtIdTokenChecker apple;
    private final JwtIdTokenChecker google;
    private final String kakaoAppId;
    private final HttpClient http = HttpClient.newBuilder().connectTimeout(Duration.ofSeconds(5)).build();

    public RealSocialChecks(@Value("${touching.social.apple-audiences:com.touching.app}") String appleAudiences,
                            @Value("${touching.social.google-client-ids:}") String googleClientIds,
                            @Value("${touching.social.kakao-app-id:}") String kakaoAppId) {
        var appleAud = split(appleAudiences);
        var googleAud = split(googleClientIds);
        this.apple = appleAud.isEmpty() ? null
                : new JwtIdTokenChecker("애플", remoteKeys(APPLE_KEYS), Set.of("https://appleid.apple.com"), appleAud);
        this.google = googleAud.isEmpty() ? null
                : new JwtIdTokenChecker("구글", remoteKeys(GOOGLE_KEYS), Set.of("https://accounts.google.com", "accounts.google.com"), googleAud);
        this.kakaoAppId = kakaoAppId == null ? "" : kakaoAppId.trim();
    }

    @Override
    public String appleSubject(String identityToken) {
        if (apple == null) throw notSet("애플");
        return apple.subject(identityToken);
    }

    @Override
    public String googleSubject(String idToken) {
        if (google == null) throw notSet("구글");
        return google.subject(idToken);
    }

    @Override
    public String kakaoSubject(String accessToken) {
        if (kakaoAppId.isEmpty()) throw notSet("카카오");
        if (accessToken == null || accessToken.isBlank())
            throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "증표(token)가 비어 있어요");
        HttpResponse<String> res;
        try {
            var req = HttpRequest.newBuilder(URI.create(KAKAO_TOKEN_INFO))
                    .header("Authorization", "Bearer " + accessToken.trim())
                    .timeout(Duration.ofSeconds(8)).GET().build();
            res = http.send(req, HttpResponse.BodyHandlers.ofString());
        } catch (IOException e) {
            throw new ResponseStatusException(HttpStatus.SERVICE_UNAVAILABLE, "카카오 서버에 연결하지 못했어요. 잠시 뒤에 다시 해 주세요");
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            throw new ResponseStatusException(HttpStatus.SERVICE_UNAVAILABLE, "카카오 서버에 연결하지 못했어요");
        }
        // 카카오: 틀리거나 만료된 토큰 = 401 (그 밖의 4xx도 우리 쪽에서는 '확인 못 함')
        if (res.statusCode() >= 400 && res.statusCode() < 500)
            throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "카카오 로그인을 확인하지 못했어요");
        if (res.statusCode() != 200)
            throw new ResponseStatusException(HttpStatus.SERVICE_UNAVAILABLE, "카카오 서버가 답하지 않아요 (" + res.statusCode() + ")");
        return kakaoIdOf(res.body(), kakaoAppId);
    }

    /** 카카오 답 {"id":123,"expires_in":..,"app_id":456} → 우리 앱이 받은 토큰이면 id */
    static String kakaoIdOf(String body, String ourAppId) {
        try {
            var map = JSONObjectUtils.parse(body);
            Object id = map.get("id"), app = map.get("app_id");
            if (id == null || app == null) throw new ParseException("id 또는 app_id 없음", 0);
            if (!ourAppId.equals(String.valueOf(app)))
                throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "다른 앱에서 받은 카카오 로그인이에요");
            return String.valueOf(id);
        } catch (ParseException e) {
            throw new ResponseStatusException(HttpStatus.SERVICE_UNAVAILABLE, "카카오 답을 읽지 못했어요");
        }
    }

    private static ResponseStatusException notSet(String company) {
        return new ResponseStatusException(HttpStatus.SERVICE_UNAVAILABLE, "서버에 " + company + " 로그인 설정이 아직 없어요");
    }

    private static Set<String> split(String list) {
        if (list == null) return Set.of();
        return Arrays.stream(list.split(",")).map(String::trim).filter(s -> !s.isEmpty()).collect(Collectors.toUnmodifiableSet());
    }

    private static JWKSource<SecurityContext> remoteKeys(String url) {
        try {
            // 받은 키를 잠시 저장하고, 모르는 키(kid)가 오면 다시 받는다 (회사가 키를 바꿔도 따라감)
            return JWKSourceBuilder.<SecurityContext>create(URI.create(url).toURL()).retrying(true).build();
        } catch (java.net.MalformedURLException e) {
            throw new IllegalStateException(e);
        }
    }
}
