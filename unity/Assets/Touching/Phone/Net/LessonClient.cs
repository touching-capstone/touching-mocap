using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Touching.Phone.Net
{
    /// <summary>
    /// 폰의 "복습 영상" (수강생 시나리오 수정안5 10단계)이 앱 서버에서 수업 기록을 받아 온다. 결정 0023의 서버 API (C, server/):
    ///   POST /api/auth/login {"username","password"} → 출입증(token)
    ///   GET  /api/lessons                       → 내가 가르쳤거나 들은 수업 (최근 순)
    ///   GET  /api/lessons/{id}                  → 수업 + 기록 목록 + 체크포인트
    ///   GET  /api/lessons/{id}/recordings/{who} → 관절 좌표 파일 (TPL1, 영상 아님). who = teacher | student
    /// 노트북 앱과 같은 계정으로 로그인한다 (노트북 앱이 수업 기록을 올린 계정). 출입증은 이 폰에만 저장.
    /// 기록 파일은 앱 데이터 폴더에 두고 크기가 같으면 다시 받지 않는다.
    /// UnityWebRequest는 프로젝트 설정이 http://를 막아서 C# HttpClient를 쓴다 (노트북 앱 AppServerClient와 같음).
    /// await 뒤는 Unity 메인 스레드로 돌아온다 (UnitySynchronizationContext)
    /// </summary>
    public static class LessonClient
    {
        /// <summary>노트북 앱의 기본 서버와 같다 (App/Server/AppServerClient.DefaultServer).
        /// 주소는 코드에 적지 않고 Assets/Resources/weiv_server.txt(git 제외, 한 줄)에서 읽는다 (#252). 없으면 빈 문자열</summary>
        public static string DefaultServer => _defaultServer ??= ReadDefaultServer();
        static string _defaultServer;
        static string ReadDefaultServer()
        {
            var file = Resources.Load<TextAsset>("weiv_server");
            return file == null ? "" : file.text.Trim().TrimEnd('/');
        }
        const string ServerPref = "weiv.server", TokenPref = "weiv.token", UserPref = "weiv.user";

        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };

        public static string Server
        {
            get => PlayerPrefs.GetString(ServerPref, DefaultServer).TrimEnd('/');
            set { PlayerPrefs.SetString(ServerPref, string.IsNullOrWhiteSpace(value) ? DefaultServer : value.Trim().TrimEnd('/')); PlayerPrefs.Save(); }
        }
        public static string Token => PlayerPrefs.GetString(TokenPref, "");
        public static string User => PlayerPrefs.GetString(UserPref, "");
        public static bool LoggedIn => Token.Length > 0;

        public static void Logout()
        {
            PlayerPrefs.DeleteKey(TokenPref);
            PlayerPrefs.Save();
        }

        // ── 서버 JSON (JsonUtility: 이름이 서버 record와 같아야 한다) ──
        [Serializable] public class LoginResponse { public string token; public string username; public string role; }
        [Serializable] public class LessonInfo { public long id; public string roomCode; public string title; public string role; public string startedAt; public string endedAt; }
        [Serializable] public class RecordingInfo { public string who; public long bytes; public long frames; public int poseVersion; }
        [Serializable] public class CheckpointInfo { public int number; public float startSec; public float endSec; }
        [Serializable] public class LessonDetail { public LessonInfo lesson; public RecordingInfo[] recordings; public CheckpointInfo[] checkpoints; }
        [Serializable] class LessonList { public LessonInfo[] items; }
        [Serializable] class ErrorBody { public string message; }

        /// <summary>서버가 실패 답에 넣어 준 한국어 이유(JSON "message"). 없거나 JSON이 아니면 fallback</summary>
        static string ServerMessage(string text, string fallback)
        {
            try
            {
                var e = JsonUtility.FromJson<ErrorBody>(text);
                if (e != null && !string.IsNullOrWhiteSpace(e.message)) return e.message.Trim();
            }
            catch (Exception) { }
            return fallback;
        }

        /// <summary>서버가 거절하면 (출입증이 낡았으면 Unauthorized = true)</summary>
        public class ServerError : Exception
        {
            public readonly bool Unauthorized;
            public ServerError(string msg, bool unauthorized = false) : base(msg) { Unauthorized = unauthorized; }
        }

        /// <summary>
        /// 소셜 로그인 (12/9, 서버 C에 요청한 약속): POST /api/auth/social
        ///   {"provider":"apple|kakao|google", "token":"…", "role":"student|instructor", "name":"(애플이 처음 한 번 주는 이름, 없으면 빈칸)"}
        ///   → /api/auth/login과 같은 답 {token, username, expiresAt, role}
        /// token = 애플 identityToken(JWT) · 구글 id_token(JWT) · 카카오 access_token. 서버가 그 회사에 진짜인지 확인하고
        /// "회사 + 그 회사의 사용자 번호"로 계정을 찾거나 만든다 → 노트북 앱도 같은 방법으로 로그인해야 같은 계정(같은 수업 기록)
        /// 성공하면 출입증을 저장하고 null, 아니면 사용자에게 보일 문구
        /// </summary>
        public static async Task<string> SocialLogin(string provider, string token, string role, string name)
        {
            try
            {
                string body = "{\"provider\":" + Json(provider) + ",\"token\":" + Json(token) + ",\"role\":" + Json(role ?? "") + ",\"name\":" + Json(name ?? "") + "}";
                using var res = await Http.PostAsync(Server + "/api/auth/social", new StringContent(body, Encoding.UTF8, "application/json"));
                string text = await res.Content.ReadAsStringAsync();
                if (res.StatusCode == HttpStatusCode.NotFound || res.StatusCode == HttpStatusCode.MethodNotAllowed)
                    return "서버가 아직 소셜 로그인을 받지 않아요 (서버 준비 중)";
                // 401·400·503은 서버(C, #238)가 message에 한국어 이유를 넣어 준다 → 그대로 보여 준다
                if (res.StatusCode == HttpStatusCode.Unauthorized || res.StatusCode == HttpStatusCode.BadRequest)
                    return ServerMessage(text, "로그인을 확인하지 못했어요. 다시 해 주세요");
                if (!res.IsSuccessStatusCode) return ServerMessage(text, $"서버가 답하지 않아요 ({(int)res.StatusCode})");
                var r = JsonUtility.FromJson<LoginResponse>(text);
                if (r == null || string.IsNullOrEmpty(r.token)) return "서버 답을 읽지 못했어요";
                PlayerPrefs.SetString(TokenPref, r.token);
                PlayerPrefs.SetString(UserPref, string.IsNullOrEmpty(r.username) ? provider : r.username);
                PlayerPrefs.Save();
                return null;
            }
            catch (Exception e) { return Offline(e); }
        }

        /// <summary>회원가입: POST /api/auth/signup {"username","password","role"} (201). 성공하면 null, 아니면 사용자에게 보일 문구. 로그인은 따로</summary>
        public static async Task<string> Signup(string username, string password, string role)
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)) return "아이디와 비밀번호를 넣어 주세요";
            try
            {
                string body = "{\"username\":" + Json(username.Trim()) + ",\"password\":" + Json(password) + ",\"role\":" + Json(role ?? "student") + "}";
                using var res = await Http.PostAsync(Server + "/api/auth/signup", new StringContent(body, Encoding.UTF8, "application/json"));
                if (res.StatusCode == HttpStatusCode.Conflict) return "이미 있는 아이디예요";
                if (res.StatusCode == HttpStatusCode.BadRequest) return "아이디는 영문 소문자·숫자·_ 3~20자예요. 비밀번호 길이도 확인해 주세요";
                if (!res.IsSuccessStatusCode) return $"서버가 답하지 않아요 ({(int)res.StatusCode})";
                return null;
            }
            catch (Exception e) { return Offline(e); }
        }

        /// <summary>로그인. 성공하면 출입증을 저장하고 null, 아니면 사용자에게 보일 문구</summary>
        public static async Task<string> Login(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)) return "아이디와 비밀번호를 넣어 주세요";
            try
            {
                string body = "{\"username\":" + Json(username.Trim()) + ",\"password\":" + Json(password) + "}";
                using var res = await Http.PostAsync(Server + "/api/auth/login", new StringContent(body, Encoding.UTF8, "application/json"));
                string text = await res.Content.ReadAsStringAsync();
                if (res.StatusCode == HttpStatusCode.Unauthorized || res.StatusCode == HttpStatusCode.BadRequest || res.StatusCode == HttpStatusCode.NotFound)
                    return "아이디나 비밀번호가 맞지 않아요";
                if (!res.IsSuccessStatusCode) return $"서버가 답하지 않아요 ({(int)res.StatusCode})";
                var r = JsonUtility.FromJson<LoginResponse>(text);
                if (r == null || string.IsNullOrEmpty(r.token)) return "서버 답을 읽지 못했어요";
                PlayerPrefs.SetString(TokenPref, r.token);
                PlayerPrefs.SetString(UserPref, r.username ?? username.Trim());
                PlayerPrefs.Save();
                return null;
            }
            catch (Exception e) { return Offline(e); }
        }

        public static async Task<List<LessonInfo>> Lessons()
        {
            string text = await GetText("/api/lessons");
            var list = JsonUtility.FromJson<LessonList>("{\"items\":" + text + "}");
            return list?.items != null ? new List<LessonInfo>(list.items) : new List<LessonInfo>();
        }

        public static async Task<LessonDetail> Detail(long id)
        {
            string text = await GetText("/api/lessons/" + id);
            return JsonUtility.FromJson<LessonDetail>(text);
        }

        /// <summary>
        /// 수업 기록 파일을 받아 앱 폴더에 둔다 (이미 같은 크기면 그대로). 경로를 돌려준다. 서버에 아직 없으면 null
        /// </summary>
        public static async Task<string> Recording(long lessonId, string who, long expectBytes)
        {
            string dir = Path.Combine(Application.persistentDataPath, "lessons");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"{lessonId}_{who}.tpl");
            if (expectBytes > 0 && File.Exists(path) && new FileInfo(path).Length == expectBytes) return path;
            using var req = new HttpRequestMessage(HttpMethod.Get, Server + $"/api/lessons/{lessonId}/recordings/{who}");
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Token);
            HttpResponseMessage res;
            try { res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead); }
            catch (Exception e) { throw new ServerError(Offline(e)); }
            using (res)
            {
                if (res.StatusCode == HttpStatusCode.NotFound) return null;
                Check(res);
                string tmp = path + ".part";
                using (var src = await res.Content.ReadAsStreamAsync())
                using (var dst = File.Create(tmp))
                    await src.CopyToAsync(dst);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                return path;
            }
        }

        static async Task<string> GetText(string path)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Server + path);
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Token);
            HttpResponseMessage res;
            try { res = await Http.SendAsync(req); }
            catch (Exception e) { throw new ServerError(Offline(e)); }
            using (res)
            {
                Check(res);
                return await res.Content.ReadAsStringAsync();
            }
        }

        static void Check(HttpResponseMessage res)
        {
            if (res.StatusCode == HttpStatusCode.Unauthorized) { Logout(); throw new ServerError("로그인이 끝났어요. 다시 로그인해 주세요", true); }
            if (res.StatusCode == HttpStatusCode.Forbidden) throw new ServerError("이 수업을 볼 수 없는 계정이에요");
            if (!res.IsSuccessStatusCode) throw new ServerError($"서버가 답하지 않아요 ({(int)res.StatusCode})");
        }

        internal static string Offline(Exception e)
        {
            Debug.LogWarning("[LessonClient] " + e.GetType().Name + ": " + e.Message);
            return e is TaskCanceledException ? "서버가 너무 늦게 답해요. 인터넷 연결을 확인해 주세요" : "서버에 닿지 못했어요. 인터넷 연결을 확인해 주세요";
        }

        internal static string Json(string s)
        {
            var b = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c < 0x20) b.Append("\\u").Append(((int)c).ToString("x4"));
                else b.Append(c);
            }
            return b.Append('"').ToString();
        }
    }
}
