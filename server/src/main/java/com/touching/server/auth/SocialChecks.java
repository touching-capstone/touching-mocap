package com.touching.server.auth;

/**
 * 소셜 로그인 증표 확인 (#238). 맞으면 그 회사의 사용자 번호를 돌려주고,
 * 틀리면 ResponseStatusException(401 틀린 증표 · 503 서버 설정 없음 / 그 회사에 연결 못 함)을 던진다.
 * 진짜 확인은 {@link RealSocialChecks}, 테스트는 가짜로 바꿔 끼운다.
 */
public interface SocialChecks {

    /** 애플 identityToken(JWT) → sub */
    String appleSubject(String identityToken);

    /** 구글 id_token(JWT) → sub */
    String googleSubject(String idToken);

    /** 카카오 access_token → 카카오 회원번호(id) */
    String kakaoSubject(String accessToken);
}
