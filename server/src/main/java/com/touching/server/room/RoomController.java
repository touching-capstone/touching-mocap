package com.touching.server.room;

import com.touching.server.auth.AuthService;
import com.touching.server.livekit.LiveKitTokens;
import jakarta.servlet.http.HttpServletRequest;
import java.security.SecureRandom;
import java.time.Instant;
import java.util.HexFormat;
import java.util.List;
import org.springframework.http.HttpHeaders;
import org.springframework.http.HttpStatus;
import org.springframework.transaction.annotation.Transactional;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestBody;
import org.springframework.web.bind.annotation.RequestHeader;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.ResponseStatus;
import org.springframework.web.bind.annotation.RestController;
import org.springframework.web.server.ResponseStatusException;

/**
 * 레슨 방 만들기·입장 (#48). 모두 로그인 필요 (Authorization: Bearer <출입증>).
 *
 * POST /api/rooms                 → 201 {"code":"482913","createdAt":"..."}   강사가 방을 만든다 (수강생 계정은 403)
 * GET  /api/rooms/mine            → 200 [{"code":...}, ...]                  내가 만든 방 (최근 순)
 * POST /api/rooms/{code}/join  {"displayName":"민채"}
 *   → 200 {"serverUrl","token","room","code","identity","displayName","role"}
 *     role = 수강생 계정이면 항상 "student". 강사 계정 · 역할 없는 예전 계정은 방을 만든 계정이면 "instructor", 아니면 "student"
 *   → 404 없는 방 코드 · 400 이름 형식 틀림
 *
 * LiveKit identity = "u<계정번호>-<무작위>": 같은 계정으로 노트북 여러 대가 들어와도 겹치지 않는다
 * (LiveKit은 같은 identity가 들어오면 먼저 있던 사람을 내보낸다). 화면에 보일 이름은 displayName (한글 가능).
 */
@RestController
@RequestMapping("/api/rooms")
public class RoomController {

    public static final int NAME_MAX = 20;

    public record RoomInfo(String code, Instant createdAt) {
    }

    public record JoinRequest(String displayName) {
    }

    public record JoinResponse(String serverUrl, String token, String room, String code,
                               String identity, String displayName, String role) {
    }

    private final AuthService auth;
    private final LessonRoomRepository rooms;
    private final LiveKitTokens tokens;
    private final SecureRandom random = new SecureRandom();

    public RoomController(AuthService auth, LessonRoomRepository rooms, LiveKitTokens tokens) {
        this.auth = auth;
        this.rooms = rooms;
        this.tokens = tokens;
    }

    @PostMapping
    @ResponseStatus(HttpStatus.CREATED)
    @Transactional
    public RoomInfo create(@RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        if (me.isStudent()) throw new ResponseStatusException(HttpStatus.FORBIDDEN, "수강생 계정은 방을 만들 수 없어요. 강사에게 받은 방 코드로 들어가 주세요");
        for (int i = 0; i < 20; i++) {
            String code = String.format("%06d", random.nextInt(1_000_000));
            if (rooms.existsById(code)) continue;
            var room = rooms.save(new LessonRoom(code, me.getId()));
            return new RoomInfo(room.getCode(), room.getCreatedAt());
        }
        throw new ResponseStatusException(HttpStatus.SERVICE_UNAVAILABLE, "방 코드를 만들지 못했어요. 다시 눌러 주세요");
    }

    @GetMapping("/mine")
    public List<RoomInfo> mine(@RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        return rooms.findByOwnerIdOrderByCreatedAtDesc(me.getId()).stream()
                .map(r -> new RoomInfo(r.getCode(), r.getCreatedAt()))
                .toList();
    }

    @PostMapping("/{code}/join")
    public JoinResponse join(@PathVariable String code, @RequestBody JoinRequest req,
                             @RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization,
                             HttpServletRequest http) {
        var me = auth.require(authorization);
        String c = code == null ? "" : code.trim();
        var room = c.matches("^\\d{6}$") ? rooms.findById(c).orElse(null) : null;
        if (room == null) throw new ResponseStatusException(HttpStatus.NOT_FOUND, "없는 방 코드예요. 6자리 숫자를 확인해 주세요");

        String name = cleanName(req == null ? null : req.displayName());
        String role = !me.isStudent() && room.getOwnerId().equals(me.getId()) ? "instructor" : "student";
        byte[] r = new byte[3];
        random.nextBytes(r);
        String identity = "u" + me.getId() + "-" + HexFormat.of().formatHex(r);
        String metadata = "{\"role\":\"" + role + "\"}";

        String jwt = tokens.create(room.liveKitRoom(), identity, name, metadata);
        return new JoinResponse(tokens.serverUrl(http), jwt, room.liveKitRoom(), room.getCode(), identity, name, role);
    }

    /** 화면에 보일 이름: 앞뒤 공백 제거, 1~20자, 줄바꿈 같은 보이지 않는 글자는 안 됨 */
    static String cleanName(String raw) {
        String n = raw == null ? "" : raw.strip();
        if (n.isEmpty() || n.codePointCount(0, n.length()) > NAME_MAX)
            throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "이름은 1~" + NAME_MAX + "자로 입력해 주세요");
        if (n.codePoints().anyMatch(Character::isISOControl))
            throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "이름에 쓸 수 없는 글자가 있어요");
        return n;
    }
}
