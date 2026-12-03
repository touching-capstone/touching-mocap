package com.touching.server.livekit;

import io.livekit.server.AccessToken;
import io.livekit.server.CanPublish;
import io.livekit.server.CanPublishData;
import io.livekit.server.CanSubscribe;
import io.livekit.server.RoomJoin;
import io.livekit.server.RoomName;
import jakarta.servlet.http.HttpServletRequest;
import org.springframework.stereotype.Component;
import org.springframework.util.StringUtils;

/**
 * LiveKit 입장권(토큰) 만들기 — 개발용 토큰 API(#34)와 레슨 방 입장(#48)이 같이 쓴다.
 * 시크릿은 서버에만 있고, 앱에는 서명된 토큰과 LiveKit 주소만 보낸다.
 */
@Component
public class LiveKitTokens {

    private final LiveKitProperties props;

    public LiveKitTokens(LiveKitProperties props) {
        this.props = props;
    }

    /**
     * @param room     LiveKit 방 이름
     * @param identity LiveKit 안에서 사람을 구분하는 값 (방 안에서 겹치면 먼저 들어온 사람이 나가진다 → 겹치지 않게)
     * @param name     화면에 보일 이름 (한글 가능)
     * @param metadata 같이 실어 보낼 글 (예: 역할). 없으면 null
     */
    public String create(String room, String identity, String name, String metadata) {
        var token = new AccessToken(props.apiKey(), props.apiSecret());
        token.setIdentity(identity);
        token.setName(name);
        if (metadata != null) token.setMetadata(metadata);
        token.setTtl(props.tokenTtlMinutes() * 60_000L);   // 밀리초
        token.addGrants(
                new RoomJoin(true),
                new RoomName(room),
                new CanPublish(true),       // 영상·음성
                new CanSubscribe(true),
                new CanPublishData(true));  // 3D 관절 (PoseCodec)
        return token.toJwt();
    }

    /** 앱이 이 서버에 접속한 주소(예: 192.168.0.10)에 LiveKit 포트 7880 을 붙인다. 설정에 public-url 이 있으면 그것을 쓴다. */
    public String serverUrl(HttpServletRequest http) {
        if (StringUtils.hasText(props.publicUrl())) return props.publicUrl();
        String host = http.getServerName();
        if (host.contains(":")) host = "[" + host + "]";   // IPv6
        return "ws://" + host + ":7880";
    }
}
