package com.touching.server.livekit;

import jakarta.servlet.http.HttpServletRequest;
import jakarta.validation.Valid;
import jakarta.validation.constraints.NotBlank;
import jakarta.validation.constraints.Pattern;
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
 * 로그인 없이 누구나 받을 수 있는 개발용 (Sandbox_C 시험). 실제 앱 흐름은 로그인 → 레슨 방 입장(POST /api/rooms/{code}/join, #48).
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

    private final LiveKitTokens tokens;

    public TokenController(LiveKitTokens tokens) {
        this.tokens = tokens;
    }

    @PostMapping("/token")
    public TokenResponse token(@Valid @RequestBody TokenRequest req, HttpServletRequest http) {
        String jwt = tokens.create(req.room(), req.identity(), req.identity(), null);
        return new TokenResponse(tokens.serverUrl(http), jwt, req.room(), req.identity());
    }
}
