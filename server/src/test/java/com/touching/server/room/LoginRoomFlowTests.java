package com.touching.server.room;

import static org.assertj.core.api.Assertions.assertThat;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import com.jayway.jsonpath.JsonPath;
import java.nio.charset.StandardCharsets;
import java.util.Base64;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.setup.MockMvcBuilders;
import org.springframework.web.context.WebApplicationContext;

/** 가입 → 로그인 → 방 만들기 → 방 코드로 입장 → LiveKit 입장권 (#48). 메모리 DB로 서버 전체를 돌린다 */
@SpringBootTest(properties = "spring.datasource.url=jdbc:h2:mem:flow")
class LoginRoomFlowTests {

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

    private void signup(String user, String pw) throws Exception {
        mvc.perform(post("/api/auth/signup").contentType(MediaType.APPLICATION_JSON)
                        .content(json("{'username':'" + user + "','password':'" + pw + "'}")))
                .andExpect(status().isCreated());
    }

    private String login(String user, String pw) throws Exception {
        var res = mvc.perform(post("/api/auth/login").contentType(MediaType.APPLICATION_JSON)
                        .content(json("{'username':'" + user + "','password':'" + pw + "'}")))
                .andExpect(status().isOk())
                .andReturn().getResponse().getContentAsString(StandardCharsets.UTF_8);
        return JsonPath.read(res, "$.token");
    }

    private static String bearer(String token) {
        return "Bearer " + token;
    }

    private static String payload(String jwt) {
        return new String(Base64.getUrlDecoder().decode(jwt.split("\\.")[1]), StandardCharsets.UTF_8);
    }

    @Test
    void 가입부터_입장까지() throws Exception {
        signup("teacher1", "password-1");
        signup("student1", "password-2");
        String t = login("teacher1", "password-1");
        String s = login("Student1", "password-2");   // 대문자로 써도 같은 아이디

        mvc.perform(get("/api/auth/me").header("Authorization", bearer(t)))
                .andExpect(status().isOk()).andExpect(jsonPath("$.username").value("teacher1"));

        var created = mvc.perform(post("/api/rooms").header("Authorization", bearer(t)))
                .andExpect(status().isCreated())
                .andReturn().getResponse().getContentAsString(StandardCharsets.UTF_8);
        String code = JsonPath.read(created, "$.code");
        assertThat(code).matches("\\d{6}");

        mvc.perform(get("/api/rooms/mine").header("Authorization", bearer(t)))
                .andExpect(jsonPath("$[0].code").value(code));

        // 강사 입장
        var tj = mvc.perform(post("/api/rooms/" + code + "/join").header("Authorization", bearer(t))
                        .contentType(MediaType.APPLICATION_JSON).content(json("{'displayName':'민채 강사'}")))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.role").value("instructor"))
                .andExpect(jsonPath("$.room").value("lesson-" + code))
                .andExpect(jsonPath("$.displayName").value("민채 강사"))
                .andReturn().getResponse().getContentAsString(StandardCharsets.UTF_8);
        String jwt = JsonPath.read(tj, "$.token");
        assertThat(payload(jwt)).contains("\"room\":\"lesson-" + code + "\"", "\"canPublishData\":true");

        // 학생 입장
        mvc.perform(post("/api/rooms/" + code + "/join").header("Authorization", bearer(s))
                        .contentType(MediaType.APPLICATION_JSON).content(json("{'displayName':'체험객'}")))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.role").value("student"));
    }

    @Test
    void 가입할_때_고른_역할대로_들어간다() throws Exception {
        for (String[] u : new String[][]{{"rteacher", "instructor"}, {"rstudent", "student"}})
            mvc.perform(post("/api/auth/signup").contentType(MediaType.APPLICATION_JSON)
                            .content(json("{'username':'" + u[0] + "','password':'password-9','role':'" + u[1] + "'}")))
                    .andExpect(status().isCreated()).andExpect(jsonPath("$.role").value(u[1]));
        mvc.perform(post("/api/auth/signup").contentType(MediaType.APPLICATION_JSON)
                        .content(json("{'username':'rbad','password':'password-9','role':'admin'}")))
                .andExpect(status().isBadRequest());

        String t = login("rteacher", "password-9");
        String s = login("rstudent", "password-9");
        mvc.perform(post("/api/auth/login").contentType(MediaType.APPLICATION_JSON)
                        .content(json("{'username':'rstudent','password':'password-9'}")))
                .andExpect(jsonPath("$.role").value("student"));
        mvc.perform(get("/api/auth/me").header("Authorization", bearer(t))).andExpect(jsonPath("$.role").value("instructor"));

        // 수강생 계정은 방을 못 만든다
        mvc.perform(post("/api/rooms").header("Authorization", bearer(s))).andExpect(status().isForbidden());

        String code = JsonPath.read(mvc.perform(post("/api/rooms").header("Authorization", bearer(t)))
                .andReturn().getResponse().getContentAsString(), "$.code");
        String body = json("{'displayName':'이름'}");
        mvc.perform(post("/api/rooms/" + code + "/join").header("Authorization", bearer(t))
                .contentType(MediaType.APPLICATION_JSON).content(body)).andExpect(jsonPath("$.role").value("instructor"));
        mvc.perform(post("/api/rooms/" + code + "/join").header("Authorization", bearer(s))
                .contentType(MediaType.APPLICATION_JSON).content(body)).andExpect(jsonPath("$.role").value("student"));
    }

    @Test
    void 같은_계정으로_두_대가_들어와도_identity가_겹치지_않는다() throws Exception {
        signup("booth", "password-3");
        String a = login("booth", "password-3");
        String b = login("booth", "password-3");   // 노트북 두 대가 같은 계정으로 로그인
        var created = mvc.perform(post("/api/rooms").header("Authorization", bearer(a)))
                .andReturn().getResponse().getContentAsString(StandardCharsets.UTF_8);
        String code = JsonPath.read(created, "$.code");

        String body = json("{'displayName':'관람객'}");
        String ia = JsonPath.read(mvc.perform(post("/api/rooms/" + code + "/join").header("Authorization", bearer(a))
                .contentType(MediaType.APPLICATION_JSON).content(body)).andReturn().getResponse().getContentAsString(), "$.identity");
        String ib = JsonPath.read(mvc.perform(post("/api/rooms/" + code + "/join").header("Authorization", bearer(b))
                .contentType(MediaType.APPLICATION_JSON).content(body)).andReturn().getResponse().getContentAsString(), "$.identity");
        assertThat(ia).isNotEqualTo(ib);
    }

    @Test
    void 틀리면_막는다() throws Exception {
        signup("checker", "password-4");
        // 같은 아이디 다시 가입
        mvc.perform(post("/api/auth/signup").contentType(MediaType.APPLICATION_JSON)
                .content(json("{'username':'checker','password':'password-4'}"))).andExpect(status().isConflict());
        // 형식
        mvc.perform(post("/api/auth/signup").contentType(MediaType.APPLICATION_JSON)
                .content(json("{'username':'a','password':'password-4'}"))).andExpect(status().isBadRequest());
        mvc.perform(post("/api/auth/signup").contentType(MediaType.APPLICATION_JSON)
                .content(json("{'username':'shortpw','password':'1234'}"))).andExpect(status().isBadRequest());
        // 틀린 비밀번호
        mvc.perform(post("/api/auth/login").contentType(MediaType.APPLICATION_JSON)
                .content(json("{'username':'checker','password':'wrong-pass'}"))).andExpect(status().isUnauthorized());
        // 로그인 없이
        mvc.perform(post("/api/rooms")).andExpect(status().isUnauthorized());
        mvc.perform(get("/api/auth/me").header("Authorization", "Bearer not-a-token")).andExpect(status().isUnauthorized());

        String t = login("checker", "password-4");
        // 없는 방 · 빈 이름
        mvc.perform(post("/api/rooms/000000/join").header("Authorization", bearer(t))
                .contentType(MediaType.APPLICATION_JSON).content(json("{'displayName':'a'}"))).andExpect(status().isNotFound());
        var created = mvc.perform(post("/api/rooms").header("Authorization", bearer(t)))
                .andReturn().getResponse().getContentAsString(StandardCharsets.UTF_8);
        String code = JsonPath.read(created, "$.code");
        mvc.perform(post("/api/rooms/" + code + "/join").header("Authorization", bearer(t))
                .contentType(MediaType.APPLICATION_JSON).content(json("{'displayName':'   '}"))).andExpect(status().isBadRequest());

        // 로그아웃하면 출입증을 더 못 쓴다
        mvc.perform(post("/api/auth/logout").header("Authorization", bearer(t))).andExpect(status().isNoContent());
        mvc.perform(get("/api/auth/me").header("Authorization", bearer(t))).andExpect(status().isUnauthorized());
    }
}
