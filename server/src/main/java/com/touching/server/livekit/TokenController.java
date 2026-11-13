package com.touching.server.livekit;

import io.livekit.server.AccessToken;
import io.livekit.server.CanPublish;
import io.livekit.server.CanPublishData;
import io.livekit.server.CanSubscribe;
import io.livekit.server.RoomJoin;
import io.livekit.server.RoomName;
import jakarta.servlet.http.HttpServletRequest;
import jakarta.validation.Valid;
import jakarta.validation.constraints.NotBlank;
import jakarta.validation.constraints.Pattern;
import org.springframework.util.StringUtils;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestBody;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RestController;

/**
 * LiveKit 입장권(토큰) 발급 (#34).
 *
 * 앱(노트북)은 LiveKit 시크릿을 갖지 않는다. 방에 들어가기 전에 이 서버에 "이 방에 이 이름으로 들어갈래"라고 묻고,
 * 서버가 시크릿으로 서명한 토큰과 LiveKit 주소를 돌려준다.
 *
 * POST /api/livekit/token   {"room":"touching-dev","identity":"instructor"}
 *   → 200 {"serverUrl":"ws://192.168.0.10:7880","token":"eyJ...","room":"touching-dev","identity":"instructor"}
 *   → 400 이름 형식이 틀리면 (영문·숫자·-·_ , 1~64자)
 *
 * 지금은 누구나 받을 수 있다 (같은 Wi-Fi 안 개발·전시용). 로그인이 생기면(#48) 로그인한 사람만 받게 바꾼다.
 */
@RestController
@RequestMapping("/api/livekit")
public class TokenController {

    private static final String NAME_RULE = "^[A-Za-z0-9_-]{1,64}$";

    public record TokenRequest(
            @NotBlank @Pattern(regexp = NAME_RULE, message = "방 이름은 영문·숫자·-·_ 1~64자") String room,
            @NotBlank @Pattern(regexp = NAME_RULE, message = "참가자 이름은 영문·숫자·-·_ 1~64자") String identity) {
    }

    public record TokenResponse(String serverUrl, String token, String room, String identity) {
    }

    private final LiveKitProperties props;

    public TokenController(LiveKitProperties props) {
        this.props = props;
    }

    @PostMapping("/token")
    public TokenResponse token(@Valid @RequestBody TokenRequest req, HttpServletRequest http) {
        var token = new AccessToken(props.apiKey(), props.apiSecret());
        token.setIdentity(req.identity());
        token.setName(req.identity());
        token.setTtl(props.tokenTtlMinutes() * 60_000L);   // 밀리초
        token.addGrants(
                new RoomJoin(true),
                new RoomName(req.room()),
                new CanPublish(true),       // 영상·음성
                new CanSubscribe(true),
                new CanPublishData(true));  // 3D 관절 (PoseCodec)

        return new TokenResponse(serverUrl(http), token.toJwt(), req.room(), req.identity());
    }

    /** 앱이 이 서버에 접속한 주소(예: 192.168.0.10)에 LiveKit 포트 7880 을 붙인다. 설정에 public-url 이 있으면 그것을 쓴다. */
    private String serverUrl(HttpServletRequest http) {
        if (StringUtils.hasText(props.publicUrl())) return props.publicUrl();
        String host = http.getServerName();
        if (host.contains(":")) host = "[" + host + "]";   // IPv6
        return "ws://" + host + ":7880";
    }
}
