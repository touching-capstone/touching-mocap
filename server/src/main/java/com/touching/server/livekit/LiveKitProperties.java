package com.touching.server.livekit;

import org.springframework.boot.context.properties.ConfigurationProperties;

/**
 * application.properties 의 livekit.* 값.
 *
 * @param apiKey           LiveKit API 키 (토큰에 "누가 만들었나"로 들어감)
 * @param apiSecret        LiveKit API 시크릿 (토큰 서명용. 앱에는 절대 보내지 않는다)
 * @param publicUrl        앱에게 알려 줄 LiveKit 주소. 비어 있으면 요청이 들어온 주소로 만든다
 * @param tokenTtlMinutes  토큰 유효 시간 (분)
 */
@ConfigurationProperties(prefix = "livekit")
public record LiveKitProperties(String apiKey, String apiSecret, String publicUrl, int tokenTtlMinutes) {
}
