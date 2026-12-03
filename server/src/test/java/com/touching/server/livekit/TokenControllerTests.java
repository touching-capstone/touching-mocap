package com.touching.server.livekit;

import static org.assertj.core.api.Assertions.assertThat;

import java.nio.charset.StandardCharsets;
import java.util.Base64;
import org.junit.jupiter.api.Test;
import org.springframework.mock.web.MockHttpServletRequest;

/** 토큰 안에 방·이름·권한이 제대로 들어가는지, LiveKit 주소를 제대로 알려 주는지 (#34) */
class TokenControllerTests {

    private static String payload(String jwt) {
        return new String(Base64.getUrlDecoder().decode(jwt.split("\\.")[1]), StandardCharsets.UTF_8);
    }

    @Test
    void 토큰에_방과_이름과_권한이_들어간다() {
        var c = new TokenController(new LiveKitTokens(new LiveKitProperties("devkey", "secret", "", 60)));
        var http = new MockHttpServletRequest();
        http.setServerName("192.168.0.10");

        var res = c.token(new TokenController.TokenRequest("touching-dev", "instructor"), http);

        assertThat(res.serverUrl()).isEqualTo("ws://192.168.0.10:7880");
        assertThat(res.room()).isEqualTo("touching-dev");
        String p = payload(res.token());
        assertThat(p).contains("\"iss\":\"devkey\"", "\"sub\":\"instructor\"", "\"room\":\"touching-dev\"",
                "\"roomJoin\":true", "\"canPublishData\":true");
    }

    @Test
    void 설정에_주소가_있으면_그것을_알려_준다() {
        var c = new TokenController(new LiveKitTokens(new LiveKitProperties("k", "s", "wss://example.livekit.cloud", 60)));
        var res = c.token(new TokenController.TokenRequest("r", "u"), new MockHttpServletRequest());
        assertThat(res.serverUrl()).isEqualTo("wss://example.livekit.cloud");
    }
}
