package com.touching.server.lesson;

import com.touching.server.auth.Account;
import com.touching.server.auth.AuthService;
import com.touching.server.room.LessonRoom;
import com.touching.server.room.LessonRoomRepository;
import jakarta.servlet.http.HttpServletRequest;
import java.io.IOException;
import java.time.Instant;
import java.util.ArrayList;
import java.util.List;
import java.util.StringJoiner;
import org.springframework.core.io.FileSystemResource;
import org.springframework.core.io.Resource;
import org.springframework.http.HttpHeaders;
import org.springframework.http.HttpStatus;
import org.springframework.http.MediaType;
import org.springframework.http.ResponseEntity;
import org.springframework.transaction.annotation.Transactional;
import org.springframework.web.bind.annotation.DeleteMapping;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.PutMapping;
import org.springframework.web.bind.annotation.RequestBody;
import org.springframework.web.bind.annotation.RequestHeader;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.bind.annotation.ResponseStatus;
import org.springframework.web.bind.annotation.RestController;
import org.springframework.web.server.ResponseStatusException;

/**
 * 수업 · 수업 기록 · 체크포인트 · 핀 · 연습 (결정 0023). 모두 로그인 필요 (Authorization: Bearer <출입증>).
 * 강사 = 그 방을 만든 계정. 수강생 = 방 코드로 "지금 수업"을 물어본 계정.
 *
 * 수업
 *   POST /api/rooms/{code}/lessons {"title":"후렴"}        → 201 수업          강사만. 그 방에 안 끝난 수업이 있으면 그것을 끝내고 새로 시작
 *   GET  /api/rooms/{code}/lessons/current                 → 200 수업          그 방에서 지금 하는 수업 (없으면 404). 부르면 수강생으로 남는다
 *   POST /api/lessons/{id}/end                             → 200 수업          강사만
 *   GET  /api/lessons                                      → 200 [수업...]     내가 가르쳤거나 들은 수업 (최근 순)
 *   GET  /api/lessons/{id}                                 → 200 수업 + 기록 목록 + 체크포인트(핀 · 내 연습 포함)
 * 수업 기록 (관절 좌표 파일 TPL1, 영상 아님). who = teacher | student
 *   PUT  /api/lessons/{id}/recordings/{who}   본문 = 파일 바이트   → 200 기록 정보    강사만 (두 파일 모두 강사 노트북의 수업 시계라 체크포인트와 맞는다)
 *   GET  /api/lessons/{id}/recordings/{who}                        → 200 파일 바이트
 * 체크포인트 · 핀
 *   PUT    /api/lessons/{id}/checkpoints/{number} {"startSec":12.5,"endSec":20}        → 200 체크포인트   강사만 (같은 번호면 고친다)
 *   DELETE /api/lessons/{id}/checkpoints/{number}                                       → 204              강사만 (핀 · 연습 결과도 같이)
 *   PUT    /api/lessons/{id}/checkpoints/{number}/pins {"atSec":1.2,"joints":[7],"xyz":[x,y,z]}  → 200 핀   강사만 (같은 순간 ±0.05초면 고친다)
 *   DELETE /api/lessons/{id}/checkpoints/{number}/pins?atSec=1.2                        → 204              강사만
 * 연습
 *   PUT  /api/lessons/{id}/checkpoints/{number}/practice {"fromSec":0,"toSec":8,"loops":3,"cleanLoops":1}  → 200 내 연습 (바퀴 수는 쌓인다)
 */
@RestController
@RequestMapping("/api")
public class LessonController {

    static final int JOINTS = 17;
    static final float PIN_SAME_SEC = 0.05f;
    static final float MAX_SEC = 6 * 3600f;

    public record StartRequest(String title) {
    }

    public record LessonInfo(Long id, String roomCode, String title, String role, Instant startedAt, Instant endedAt) {
    }

    public record RecordingInfo(String who, long bytes, long frames, int poseVersion, Instant uploadedAt) {
    }

    public record CheckpointRequest(Float startSec, Float endSec) {
    }

    public record PinBody(Float atSec, List<Integer> joints, List<Float> xyz) {
    }

    public record PracticeRequest(Float fromSec, Float toSec, Integer loops, Integer cleanLoops) {
    }

    public record PracticeInfo(float fromSec, float toSec, int loops, int cleanLoops, Instant passedAt) {
    }

    public record CheckpointInfo(int number, float startSec, float endSec, List<PinBody> pins, PracticeInfo practice) {
    }

    public record LessonDetail(LessonInfo lesson, List<RecordingInfo> recordings, List<CheckpointInfo> checkpoints) {
    }

    private final AuthService auth;
    private final LessonRoomRepository rooms;
    private final LessonRepository lessons;
    private final LessonMemberRepository members;
    private final MotionRecordingRepository recordings;
    private final LessonCheckpointRepository checkpoints;
    private final LessonPinRepository pins;
    private final PracticeRepository practices;
    private final RecordingStore store;

    public LessonController(AuthService auth, LessonRoomRepository rooms, LessonRepository lessons, LessonMemberRepository members,
                            MotionRecordingRepository recordings, LessonCheckpointRepository checkpoints,
                            LessonPinRepository pins, PracticeRepository practices, RecordingStore store) {
        this.auth = auth;
        this.rooms = rooms;
        this.lessons = lessons;
        this.members = members;
        this.recordings = recordings;
        this.checkpoints = checkpoints;
        this.pins = pins;
        this.practices = practices;
        this.store = store;
    }

    // ───────────────────────── 수업 ─────────────────────────

    @PostMapping("/rooms/{code}/lessons")
    @ResponseStatus(HttpStatus.CREATED)
    @Transactional
    public LessonInfo start(@PathVariable String code, @RequestBody(required = false) StartRequest req,
                            @RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        var room = room(code);
        if (!room.getOwnerId().equals(me.getId())) throw new ResponseStatusException(HttpStatus.FORBIDDEN, "수업은 방을 만든 강사만 시작할 수 있어요");
        lessons.findFirstByRoomCodeAndEndedAtIsNullOrderByStartedAtDesc(room.getCode()).ifPresent(Lesson::end);
        String title = req == null || req.title() == null ? "" : req.title().strip();
        if (title.isEmpty()) title = "수업";
        if (title.codePointCount(0, title.length()) > 40 || title.codePoints().anyMatch(Character::isISOControl))
            throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "수업 이름은 40자까지예요");
        return info(lessons.save(new Lesson(room.getCode(), me.getId(), title)), me);
    }

    @GetMapping("/rooms/{code}/lessons/current")
    @Transactional
    public LessonInfo current(@PathVariable String code,
                              @RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        var room = room(code);
        var lesson = lessons.findFirstByRoomCodeAndEndedAtIsNullOrderByStartedAtDesc(room.getCode())
                .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "아직 시작한 수업이 없어요"));
        if (!lesson.getTeacherId().equals(me.getId()) && !members.existsByLessonIdAndAccountId(lesson.getId(), me.getId()))
            members.save(new LessonMember(lesson.getId(), me.getId()));
        return info(lesson, me);
    }

    @PostMapping("/lessons/{id}/end")
    @Transactional
    public LessonInfo end(@PathVariable Long id, @RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        var lesson = teaching(id, me);
        lesson.end();
        return info(lessons.save(lesson), me);
    }

    @GetMapping("/lessons")
    @Transactional(readOnly = true)
    public List<LessonInfo> mine(@RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        var out = new ArrayList<Lesson>(lessons.findByTeacherIdOrderByStartedAtDesc(me.getId()));
        var joined = members.findByAccountId(me.getId()).stream().map(LessonMember::getLessonId).toList();
        if (!joined.isEmpty()) out.addAll(lessons.findByIdInOrderByStartedAtDesc(joined));
        out.sort((a, b) -> b.getStartedAt().compareTo(a.getStartedAt()));
        return out.stream().map(l -> info(l, me)).toList();
    }

    @GetMapping("/lessons/{id}")
    @Transactional(readOnly = true)
    public LessonDetail detail(@PathVariable Long id, @RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        var lesson = attending(id, me);
        var recs = recordings.findByLessonId(id).stream().map(LessonController::info).toList();
        var cps = new ArrayList<CheckpointInfo>();
        for (var c : checkpoints.findByLessonIdOrderBySeqNo(id)) cps.add(info(c, me));
        return new LessonDetail(info(lesson, me), recs, cps);
    }

    // ───────────────────────── 수업 기록 ─────────────────────────

    @PutMapping(value = "/lessons/{id}/recordings/{who}", consumes = MediaType.APPLICATION_OCTET_STREAM_VALUE)
    @Transactional
    public RecordingInfo upload(@PathVariable Long id, @PathVariable String who, HttpServletRequest http,
                                @RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) throws IOException {
        var me = auth.require(authorization);
        teaching(id, me);
        final String w = who(who);
        var saved = store.save(id, w, http.getInputStream());
        var rec = recordings.findByLessonIdAndWho(id, w).orElseGet(() -> new MotionRecording(id, w));
        rec.uploaded(saved.bytes(), saved.poseVersion(), saved.frames());
        return info(recordings.save(rec));
    }

    @GetMapping("/lessons/{id}/recordings/{who}")
    @Transactional(readOnly = true)
    public ResponseEntity<Resource> download(@PathVariable Long id, @PathVariable String who,
                                             @RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        attending(id, me);
        who = who(who);
        var rec = recordings.findByLessonIdAndWho(id, who).orElse(null);
        var file = store.path(id, who);
        if (rec == null || !file.toFile().isFile()) throw new ResponseStatusException(HttpStatus.NOT_FOUND, "아직 올라온 수업 기록이 없어요");
        return ResponseEntity.ok()
                .contentType(MediaType.APPLICATION_OCTET_STREAM)
                .contentLength(file.toFile().length())
                .header(HttpHeaders.CONTENT_DISPOSITION, "attachment; filename=\"lesson-" + id + "-" + who + ".tpl\"")
                .body(new FileSystemResource(file));
    }

    // ───────────────────────── 체크포인트 · 핀 ─────────────────────────

    @PutMapping("/lessons/{id}/checkpoints/{number}")
    @Transactional
    public CheckpointInfo putCheckpoint(@PathVariable Long id, @PathVariable int number, @RequestBody CheckpointRequest req,
                                        @RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        teaching(id, me);
        if (number < 1 || number > 9999) throw bad("체크포인트 번호는 1부터예요");
        float start = sec(req == null ? null : req.startSec(), "시작 시각"), end = sec(req == null ? null : req.endSec(), "끝 시각");
        if (end <= start) throw bad("끝 시각은 시작 시각보다 뒤여야 해요");
        var c = checkpoints.findByLessonIdAndSeqNo(id, number).orElseGet(() -> new LessonCheckpoint(id, number));
        c.range(start, end);
        return info(checkpoints.save(c), me);
    }

    @DeleteMapping("/lessons/{id}/checkpoints/{number}")
    @ResponseStatus(HttpStatus.NO_CONTENT)
    @Transactional
    public void deleteCheckpoint(@PathVariable Long id, @PathVariable int number,
                                 @RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        teaching(id, me);
        var c = checkpoint(id, number);
        pins.deleteByCheckpointId(c.getId());
        practices.deleteByCheckpointId(c.getId());
        checkpoints.delete(c);
    }

    @PutMapping("/lessons/{id}/checkpoints/{number}/pins")
    @Transactional
    public PinBody putPin(@PathVariable Long id, @PathVariable int number, @RequestBody PinBody req,
                          @RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        teaching(id, me);
        var c = checkpoint(id, number);
        float at = sec(req == null ? null : req.atSec(), "핀 시각");
        if (at > c.getEndSec() - c.getStartSec() + 0.5f) throw bad("핀 시각이 체크포인트 길이를 넘어요");
        var joints = req.joints();
        var xyz = req.xyz();
        if (joints == null || joints.isEmpty() || joints.size() > JOINTS || xyz == null || xyz.size() != joints.size() * 3)
            throw bad("핀에는 옮긴 관절 번호와, 관절마다 x·y·z 세 값이 있어야 해요");
        boolean[] seen = new boolean[JOINTS];
        for (Integer j : joints) {
            if (j == null || j < 0 || j >= JOINTS || seen[j]) throw bad("관절 번호는 0~" + (JOINTS - 1) + " 사이에서 겹치지 않게 보내 주세요");
            seen[j] = true;
        }
        for (Float v : xyz)
            if (v == null || v.isNaN() || v.isInfinite() || Math.abs(v) > 100f) throw bad("관절 자리 값이 이상해요");

        LessonPin pin = null;
        for (var p : pins.findByCheckpointIdOrderByAtSec(c.getId()))
            if (Math.abs(p.getAtSec() - at) <= PIN_SAME_SEC) pin = p;
        if (pin == null) pin = new LessonPin(c.getId(), at);
        pin.set(at, join(joints), join(xyz));
        return info(pins.save(pin));
    }

    @DeleteMapping("/lessons/{id}/checkpoints/{number}/pins")
    @ResponseStatus(HttpStatus.NO_CONTENT)
    @Transactional
    public void deletePin(@PathVariable Long id, @PathVariable int number, @RequestParam float atSec,
                          @RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        teaching(id, me);
        var c = checkpoint(id, number);
        for (var p : pins.findByCheckpointIdOrderByAtSec(c.getId()))
            if (Math.abs(p.getAtSec() - atSec) <= PIN_SAME_SEC) pins.delete(p);
    }

    // ───────────────────────── 연습 ─────────────────────────

    @PutMapping("/lessons/{id}/checkpoints/{number}/practice")
    @Transactional
    public PracticeInfo practice(@PathVariable Long id, @PathVariable int number, @RequestBody PracticeRequest req,
                                 @RequestHeader(value = HttpHeaders.AUTHORIZATION, required = false) String authorization) {
        var me = auth.require(authorization);
        attending(id, me);
        var c = checkpoint(id, number);
        float from = sec(req == null ? null : req.fromSec(), "구간 시작"), to = sec(req == null ? null : req.toSec(), "구간 끝");
        int loops = req.loops() == null ? 0 : req.loops(), clean = req.cleanLoops() == null ? 0 : req.cleanLoops();
        if (to <= from || loops < 0 || loops > 10000 || clean < 0 || clean > loops) throw bad("연습 결과 값이 이상해요");
        var p = practices.findByCheckpointIdAndAccountId(c.getId(), me.getId()).orElseGet(() -> new Practice(c.getId(), me.getId()));
        p.add(from, to, loops, clean);
        return info(practices.save(p));
    }

    // ───────────────────────── 도우미 ─────────────────────────

    private LessonRoom room(String code) {
        String c = code == null ? "" : code.trim();
        var room = c.matches("^\\d{6}$") ? rooms.findById(c).orElse(null) : null;
        if (room == null) throw new ResponseStatusException(HttpStatus.NOT_FOUND, "없는 방 코드예요. 6자리 숫자를 확인해 주세요");
        return room;
    }

    private Lesson lesson(Long id) {
        return lessons.findById(id).orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "없는 수업이에요"));
    }

    /** 내가 강사인 수업 (아니면 403) */
    private Lesson teaching(Long id, Account me) {
        var l = lesson(id);
        if (!l.getTeacherId().equals(me.getId())) throw new ResponseStatusException(HttpStatus.FORBIDDEN, "이 수업의 강사만 할 수 있어요");
        return l;
    }

    /** 내가 강사이거나 들은 수업 (아니면 403) */
    private Lesson attending(Long id, Account me) {
        var l = lesson(id);
        if (!l.getTeacherId().equals(me.getId()) && !members.existsByLessonIdAndAccountId(id, me.getId()))
            throw new ResponseStatusException(HttpStatus.FORBIDDEN, "이 수업에 들어온 사람만 볼 수 있어요");
        return l;
    }

    private LessonCheckpoint checkpoint(Long lessonId, int number) {
        return checkpoints.findByLessonIdAndSeqNo(lessonId, number)
                .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "없는 체크포인트예요"));
    }

    private static String who(String who) {
        if ("teacher".equals(who) || "student".equals(who)) return who;
        throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "기록 이름은 teacher 또는 student예요");
    }

    private static float sec(Float v, String what) {
        if (v == null || v.isNaN() || v < 0f || v > MAX_SEC) throw bad(what + "이(가) 이상해요");
        return v;
    }

    private static ResponseStatusException bad(String message) {
        return new ResponseStatusException(HttpStatus.BAD_REQUEST, message);
    }

    private static String join(List<?> values) {
        var j = new StringJoiner(",");
        for (Object v : values) j.add(String.valueOf(v));
        return j.toString();
    }

    private static LessonInfo info(Lesson l, Account me) {
        return new LessonInfo(l.getId(), l.getRoomCode(), l.getTitle(),
                l.getTeacherId().equals(me.getId()) ? "instructor" : "student", l.getStartedAt(), l.getEndedAt());
    }

    private static RecordingInfo info(MotionRecording r) {
        return new RecordingInfo(r.getWho(), r.getBytes(), r.getFrames(), r.getPoseVersion(), r.getUploadedAt());
    }

    private static PinBody info(LessonPin p) {
        var joints = new ArrayList<Integer>();
        for (String s : p.getJoints().split(",")) joints.add(Integer.parseInt(s));
        var xyz = new ArrayList<Float>();
        for (String s : p.getXyz().split(",")) xyz.add(Float.parseFloat(s));
        return new PinBody(p.getAtSec(), joints, xyz);
    }

    private static PracticeInfo info(Practice p) {
        return new PracticeInfo(p.getFromSec(), p.getToSec(), p.getLoops(), p.getCleanLoops(), p.getPassedAt());
    }

    private CheckpointInfo info(LessonCheckpoint c, Account me) {
        var ps = c.getId() == null ? List.<PinBody>of() : pins.findByCheckpointIdOrderByAtSec(c.getId()).stream().map(LessonController::info).toList();
        var mine = c.getId() == null ? null : practices.findByCheckpointIdAndAccountId(c.getId(), me.getId()).map(LessonController::info).orElse(null);
        return new CheckpointInfo(c.getNumber(), c.getStartSec(), c.getEndSec(), ps, mine);
    }
}
