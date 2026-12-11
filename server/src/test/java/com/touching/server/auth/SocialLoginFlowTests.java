package com.touching.server.auth;

import static org.assertj.core.api.Assertions.assertThat;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import com.jayway.jsonpath.JsonPath;
import java.nio.charset.StandardCharsets;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.boot.test.context.TestConfiguration;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Primary;
import org.springframework.http.HttpStatus;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.ResultActions;
import org.springframework.test.web.servlet.setup.MockMvcBuilders;
import org.springframework.web.context.WebApplicationContext;
import org.springframework.web.server.ResponseStatusException;

/**
 * POST /api/auth/social (#238): 처음이면 계정 만들기 → 다음부터 같은 계정 → 출입증으로 /me.
 * 회사 확인은 가짜(증표 "ok:<사용자 번호>"만 통과)로 바꿔 끼운다. 진짜 서명 확인은 JwtIdTokenCheckerTests
 */
@SpringBootTest(properties = "spring.datasource.url=jdbc:h2:mem:social")
class SocialLoginFlowTests {

    @TestConfiguration
    static class FakeCompanies {
        @Bean
        @Primary
        SocialChecks fakeChecks() {
            return new SocialChecks() {
                public String appleSubject(String t) { return check(t); }
                public String googleSubject(String t) { return check(t); }
                public String kakaoSubject(String t) { return check(t); }

                String check(String t) {
                    if (t == null || !t.startsWith("ok:")) throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "로그인을 확인하지 못했어요");
                    return t.substring(3);
                }
            };
        }
    }

    @Autowired
    WebApplicationContext context;

    MockMvc mvc;

    @BeforeEach
    void setUp() {
        mvc = MockMvcBuilders.webAppContextSetup(context).build();
    }

    ResultActions social(String provider, String token, String role) throws Exception {
        String body = "{\"provider\":\"" + provider + "\",\"token\":\"" + token + "\",\"role\":\"" + role + "\",\"name\":\"\"}";
        return mvc.perform(post("/api/auth/social").contentType(MediaType.APPLICATION_JSON).content(body));
    }

    static String read(ResultActions r, String path) throws Exception {
        return JsonPath.read(r.andReturn().getResponse().getContentAsString(StandardCharsets.UTF_8), path);
    }

    @Test
    void 처음이면_계정을_만들고_다음엔_같은_계정() throws Exception {
        var first = social("apple", "ok:001234.abcdef0123456789.0042", "student").andExpect(status().isOk());
        String user = read(first, "$.username");
        assertThat(user).startsWith("apple_").hasSizeLessThanOrEqualTo(20).matches(AuthService.USERNAME_RULE);
        assertThat(read(first, "$.role")).isEqualTo("student");

        // 두 번째: 역할을 다르게 보내도 처음 정한 역할 그대로, 아이디도 같음
        var second = social("apple", "ok:001234.abcdef0123456789.0042", "instructor").andExpect(status().isOk());
        assertThat(read(second, "$.username")).isEqualTo(user);
        assertThat(read(second, "$.role")).isEqualTo("student");

        // 받은 출입증은 아이디 로그인과 똑같이 쓴다
        mvc.perform(get("/api/auth/me").header("Authorization", "Bearer " + read(second, "$.token")))
                .andExpect(status().isOk()).andExpect(jsonPath("$.username").value(user));
    }

    @Test
    void 회사가_다르면_다른_계정() throws Exception {
        String kakao = read(social("kakao", "ok:4242", "instructor").andExpect(status().isOk()), "$.username");
        String google = read(social("google", "ok:4242", "student").andExpect(status().isOk()), "$.username");
        assertThat(kakao).startsWith("kakao_");
        assertThat(google).startsWith("google_");
        assertThat(kakao).isNotEqualTo(google);
    }

    @Test
    void 틀린_증표는_401() throws Exception {
        social("kakao", "forged", "student").andExpect(status().isUnauthorized());
    }

    @Test
    void 모르는_회사나_틀린_역할은_400() throws Exception {
        social("naver", "ok:1", "student").andExpect(status().isBadRequest());
        social("google", "ok:new-person", "admin").andExpect(status().isBadRequest());
    }

    @Test
    void 소셜_계정은_비밀번호로_로그인_못함() throws Exception {
        String user = read(social("google", "ok:pw-test", "").andExpect(status().isOk()), "$.username");
        mvc.perform(post("/api/auth/login").contentType(MediaType.APPLICATION_JSON)
                        .content("{\"username\":\"" + user + "\",\"password\":\"anything-123\"}"))
                .andExpect(status().isUnauthorized());
    }
}
