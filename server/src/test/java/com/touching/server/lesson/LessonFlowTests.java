package com.touching.server.lesson;

import static org.assertj.core.api.Assertions.assertThat;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.delete;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.put;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import com.jayway.jsonpath.JsonPath;
import java.nio.charset.StandardCharsets;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.setup.MockMvcBuilders;
import org.springframework.web.context.WebApplicationContext;

/** 수업 시작 → 체크포인트 → 핀 → 수업 기록 올리기 · 받기 → 연습 → 수업 끝 (결정 0023). 메모리 DB + build/ 아래 폴더로 서버 전체를 돌린다 */
@SpringBootTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:lesson",
        "touching.lesson.dir=build/test-lessons",
        "touching.lesson.max-recording-mb=1"})
class LessonFlowTests {

    @Autowired
    WebApplicationContext context;

    MockMvc mvc;

    @BeforeEach
    void setUp() {
        mvc = MockMvcBuilders.webAppContextSetup(context).build();
    }

    private static String json(String s) {
        return s.replace('\'', '"');
    }

    private String account(String user) throws Exception {
        mvc.perform(post("/api/auth/signup").contentType(MediaType.APPLICATION_JSON)
                .content(json("{'username':'" + user + "','password':'password-1'}"))).andExpect(status().isCreated());
        var res = mvc.perform(post("/api/auth/login").contentType(MediaType.APPLICATION_JSON)
                        .content(json("{'username':'" + user + "','password':'password-1'}")))
                .andReturn().getResponse().getContentAsString(StandardCharsets.UTF_8);
        return "Bearer " + JsonPath.read(res, "$.token");
    }

    private String room(String teacher) throws Exception {
        return JsonPath.read(mvc.perform(post("/api/rooms").header("Authorization", teacher))
                .andReturn().getResponse().getContentAsString(StandardCharsets.UTF_8), "$.code");
    }

    private int startLesson(String teacher, String code) throws Exception {
        return JsonPath.read(mvc.perform(post("/api/rooms/" + code + "/lessons").header("Authorization", teacher)
                        .contentType(MediaType.APPLICATION_JSON).content(json("{'title':'후렴 파트'}")))
                .andExpect(status().isCreated()).andExpect(jsonPath("$.role").value("instructor"))
                .andReturn().getResponse().getContentAsString(StandardCharsets.UTF_8), "$.id");
    }

    /** Unity의 PoseLog와 같은 머리(TPL1)에 칸 n개 */
    private static byte[] recording(int frames) {
        int record = 284;
        byte[] b = new byte[16 + frames * record];
        b[0] = 'T'; b[1] = 'P'; b[2] = 'L'; b[3] = '1';
        b[4] = 2;
        b[6] = (byte) (record & 0xFF); b[7] = (byte) (record >> 8);
        for (int i = 16; i < b.length; i++) b[i] = (byte) (i * 31);
        return b;
    }

    @Test
    void 수업_한_번의_흐름() throws Exception {
        String t = account("lteacher"), s = account("lstudent"), other = account("lother");
        String code = room(t);

        // 수업 시작 전에는 "지금 수업"이 없다. 수강생은 수업을 시작할 수 없다
        mvc.perform(get("/api/rooms/" + code + "/lessons/current").header("Authorization", s)).andExpect(status().isNotFound());
        mvc.perform(post("/api/rooms/" + code + "/lessons").header("Authorization", s)).andExpect(status().isForbidden());

        int id = startLesson(t, code);
        String base = "/api/lessons/" + id;

        // 수강생이 방 코드로 지금 수업을 찾는다 → 수강생으로 남는다. 방 코드를 모르는 사람은 못 본다
        mvc.perform(get(base).header("Authorization", s)).andExpect(status().isForbidden());
        mvc.perform(get("/api/rooms/" + code + "/lessons/current").header("Authorization", s))
                .andExpect(status().isOk()).andExpect(jsonPath("$.id").value(id)).andExpect(jsonPath("$.role").value("student"))
                .andExpect(jsonPath("$.title").value("후렴 파트"));
        mvc.perform(get(base).header("Authorization", other)).andExpect(status().isForbidden());

        // 체크포인트: 강사만. 같은 번호로 다시 보내면 고친다
        String cp = base + "/checkpoints/1";
        mvc.perform(put(cp).header("Authorization", s).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'startSec':10,'endSec':18}"))).andExpect(status().isForbidden());
        mvc.perform(put(cp).header("Authorization", t).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'startSec':18,'endSec':10}"))).andExpect(status().isBadRequest());
        mvc.perform(put(cp).header("Authorization", t).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'startSec':10,'endSec':18}"))).andExpect(status().isOk()).andExpect(jsonPath("$.number").value(1));
        mvc.perform(put(cp).header("Authorization", t).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'startSec':10.5,'endSec':22}"))).andExpect(status().isOk()).andExpect(jsonPath("$.endSec").value(22.0));
        mvc.perform(put(base + "/checkpoints/2").header("Authorization", t).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'startSec':40,'endSec':47}"))).andExpect(status().isOk());

        // 핀: 관절 번호와 자리. 같은 순간이면 고친다
        mvc.perform(put(cp + "/pins").header("Authorization", t).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'atSec':1.2,'joints':[7],'xyz':[0.1,1.5,0.2]}"))).andExpect(status().isOk());
        mvc.perform(put(cp + "/pins").header("Authorization", t).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'atSec':1.22,'joints':[6,7],'xyz':[0.1,1.3,0.2,0.1,1.6,0.2]}")))
                .andExpect(status().isOk()).andExpect(jsonPath("$.joints.length()").value(2));
        mvc.perform(put(cp + "/pins").header("Authorization", t).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'atSec':4,'joints':[10],'xyz':[0,1,0]}"))).andExpect(status().isOk());
        mvc.perform(put(cp + "/pins").header("Authorization", t).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'atSec':1,'joints':[7,7],'xyz':[0,0,0,0,0,0]}"))).andExpect(status().isBadRequest());
        mvc.perform(put(cp + "/pins").header("Authorization", t).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'atSec':1,'joints':[17],'xyz':[0,0,0]}"))).andExpect(status().isBadRequest());
        mvc.perform(put(cp + "/pins").header("Authorization", t).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'atSec':1,'joints':[7],'xyz':[0,0]}"))).andExpect(status().isBadRequest());
        mvc.perform(put(cp + "/pins").header("Authorization", t).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'atSec':99,'joints':[7],'xyz':[0,0,0]}"))).andExpect(status().isBadRequest());
        mvc.perform(put(cp + "/pins").header("Authorization", s).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'atSec':1,'joints':[7],'xyz':[0,0,0]}"))).andExpect(status().isForbidden());

        // 수업 기록: 강사가 두 파일을 올리고, 수강생이 받는다
        byte[] file = recording(50);
        mvc.perform(put(base + "/recordings/student").header("Authorization", t)
                        .contentType(MediaType.APPLICATION_OCTET_STREAM).content(file))
                .andExpect(status().isOk()).andExpect(jsonPath("$.frames").value(50)).andExpect(jsonPath("$.poseVersion").value(2))
                .andExpect(jsonPath("$.bytes").value(file.length));
        mvc.perform(put(base + "/recordings/teacher").header("Authorization", t)
                .contentType(MediaType.APPLICATION_OCTET_STREAM).content(recording(10))).andExpect(status().isOk());
        mvc.perform(put(base + "/recordings/teacher").header("Authorization", t)
                .contentType(MediaType.APPLICATION_OCTET_STREAM).content(recording(20))).andExpect(status().isOk());   // 다시 올리면 바뀐다
        byte[] back = mvc.perform(get(base + "/recordings/student").header("Authorization", s))
                .andExpect(status().isOk()).andReturn().getResponse().getContentAsByteArray();
        assertThat(back).isEqualTo(file);
        mvc.perform(get(base + "/recordings/student").header("Authorization", other)).andExpect(status().isForbidden());
        mvc.perform(put(base + "/recordings/student").header("Authorization", s)
                .contentType(MediaType.APPLICATION_OCTET_STREAM).content(file)).andExpect(status().isForbidden());
        mvc.perform(put(base + "/recordings/../x").header("Authorization", t)
                .contentType(MediaType.APPLICATION_OCTET_STREAM).content(file)).andExpect(status().is4xxClientError());
        mvc.perform(put(base + "/recordings/both").header("Authorization", t)
                .contentType(MediaType.APPLICATION_OCTET_STREAM).content(file)).andExpect(status().isBadRequest());
        // 형식이 아닌 것 · 잘린 것 · 너무 큰 것(시험에서는 1MB까지)
        mvc.perform(put(base + "/recordings/student").header("Authorization", t)
                .contentType(MediaType.APPLICATION_OCTET_STREAM).content("hello, not a recording".getBytes())).andExpect(status().isBadRequest());
        byte[] cut = java.util.Arrays.copyOf(file, file.length - 7);
        mvc.perform(put(base + "/recordings/student").header("Authorization", t)
                .contentType(MediaType.APPLICATION_OCTET_STREAM).content(cut)).andExpect(status().isBadRequest());
        mvc.perform(put(base + "/recordings/student").header("Authorization", t)
                .contentType(MediaType.APPLICATION_OCTET_STREAM).content(recording(4000))).andExpect(status().is(413));
        // 실패한 뒤에도 먼저 올린 파일이 그대로 있다
        assertThat(mvc.perform(get(base + "/recordings/student").header("Authorization", t))
                .andReturn().getResponse().getContentAsByteArray()).isEqualTo(file);

        // 연습: 수강생이 바퀴 수를 보낸다 (쌓인다). 다른 곳 없이 돈 바퀴가 있으면 통과
        mvc.perform(put(cp + "/practice").header("Authorization", s).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'fromSec':0,'toSec':8,'loops':3,'cleanLoops':0}")))
                .andExpect(status().isOk()).andExpect(jsonPath("$.loops").value(3)).andExpect(jsonPath("$.passedAt").isEmpty());
        mvc.perform(put(cp + "/practice").header("Authorization", s).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'fromSec':2,'toSec':5,'loops':2,'cleanLoops':1}")))
                .andExpect(status().isOk()).andExpect(jsonPath("$.loops").value(5)).andExpect(jsonPath("$.cleanLoops").value(1))
                .andExpect(jsonPath("$.passedAt").isNotEmpty());
        mvc.perform(put(cp + "/practice").header("Authorization", s).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'fromSec':2,'toSec':5,'loops':1,'cleanLoops':2}"))).andExpect(status().isBadRequest());
        mvc.perform(put(cp + "/practice").header("Authorization", other).contentType(MediaType.APPLICATION_JSON)
                .content(json("{'fromSec':0,'toSec':8,'loops':1,'cleanLoops':0}"))).andExpect(status().isForbidden());

        // 수업 자세히: 수강생에게는 자기 연습이, 강사에게는 연습 없이
        mvc.perform(get(base).header("Authorization", s)).andExpect(status().isOk())
                .andExpect(jsonPath("$.lesson.role").value("student"))
                .andExpect(jsonPath("$.recordings.length()").value(2))
                .andExpect(jsonPath("$.checkpoints.length()").value(2))
                .andExpect(jsonPath("$.checkpoints[0].number").value(1))
                .andExpect(jsonPath("$.checkpoints[0].startSec").value(10.5))
                .andExpect(jsonPath("$.checkpoints[0].pins.length()").value(2))
                .andExpect(jsonPath("$.checkpoints[0].pins[0].joints[1]").value(7))
                .andExpect(jsonPath("$.checkpoints[0].pins[0].xyz[4]").value(1.6))
                .andExpect(jsonPath("$.checkpoints[0].practice.loops").value(5))
                .andExpect(jsonPath("$.checkpoints[1].practice").isEmpty());
        mvc.perform(get(base).header("Authorization", t)).andExpect(status().isOk())
                .andExpect(jsonPath("$.lesson.role").value("instructor"))
                .andExpect(jsonPath("$.checkpoints[0].practice").isEmpty());

        // 핀 · 체크포인트 지우기
        mvc.perform(delete(cp + "/pins").param("atSec", "4.0").header("Authorization", s)).andExpect(status().isForbidden());
        mvc.perform(delete(cp + "/pins").param("atSec", "4.0").header("Authorization", t)).andExpect(status().isNoContent());
        mvc.perform(get(base).header("Authorization", t)).andExpect(jsonPath("$.checkpoints[0].pins.length()").value(1));
        mvc.perform(delete(cp).header("Authorization", t)).andExpect(status().isNoContent());
        mvc.perform(get(base).header("Authorization", s)).andExpect(jsonPath("$.checkpoints.length()").value(1))
                .andExpect(jsonPath("$.checkpoints[0].number").value(2));
        mvc.perform(delete(cp).header("Authorization", t)).andExpect(status().isNotFound());

        // 수업 목록 · 끝
        mvc.perform(get("/api/lessons").header("Authorization", t)).andExpect(jsonPath("$[0].id").value(id)).andExpect(jsonPath("$[0].role").value("instructor"));
        mvc.perform(get("/api/lessons").header("Authorization", s)).andExpect(jsonPath("$[0].id").value(id)).andExpect(jsonPath("$[0].role").value("student"));
        mvc.perform(get("/api/lessons").header("Authorization", other)).andExpect(jsonPath("$.length()").value(0));
        mvc.perform(post(base + "/end").header("Authorization", s)).andExpect(status().isForbidden());
        mvc.perform(post(base + "/end").header("Authorization", t)).andExpect(status().isOk()).andExpect(jsonPath("$.endedAt").isNotEmpty());
        mvc.perform(get("/api/rooms/" + code + "/lessons/current").header("Authorization", s)).andExpect(status().isNotFound());
        // 끝난 뒤에도 수강생은 기록을 본다
        mvc.perform(get(base).header("Authorization", s)).andExpect(status().isOk());
    }

    @Test
    void 새_수업을_시작하면_앞_수업은_끝난다() throws Exception {
        String t = account("lteacher2");
        String code = room(t);
        int first = startLesson(t, code);
        int second = startLesson(t, code);
        assertThat(second).isNotEqualTo(first);
        mvc.perform(get("/api/lessons/" + first).header("Authorization", t)).andExpect(jsonPath("$.lesson.endedAt").isNotEmpty());
        mvc.perform(get("/api/rooms/" + code + "/lessons/current").header("Authorization", t)).andExpect(jsonPath("$.id").value(second));
    }

    @Test
    void 로그인_없이는_안_된다() throws Exception {
        mvc.perform(get("/api/lessons")).andExpect(status().isUnauthorized());
        mvc.perform(get("/api/lessons/1")).andExpect(status().isUnauthorized());
        mvc.perform(put("/api/lessons/1/recordings/student").contentType(MediaType.APPLICATION_OCTET_STREAM).content(recording(1)))
                .andExpect(status().isUnauthorized());
        mvc.perform(post("/api/rooms/000000/lessons")).andExpect(status().isUnauthorized());
    }
}
