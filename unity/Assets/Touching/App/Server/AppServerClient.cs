// 앱 서버(server/, Spring Boot) 부르기 — 로그인 · 레슨 방 (#48, 결정 0022)
//
//   가입      POST /api/auth/signup  {username, password, role}    → 201   role = "instructor" | "student"
//   로그인    POST /api/auth/login   {username, password}          → {token, username, expiresAt, role}
//   나 누구   GET  /api/auth/me      (Authorization: Bearer 출입증) → {username, role}
//   로그아웃  POST /api/auth/logout                                → 204
//   방 만들기 POST /api/rooms                                      → 201 {code, createdAt}
//   방 입장   POST /api/rooms/{code}/join {displayName}            → {serverUrl, token, room, code, identity, displayName, role}
//
// 출입증(로그인 토큰)과 서버 주소는 PlayerPrefs에 남겨 앱을 다시 켜도 로그인이 유지된다. 비밀번호는 저장하지 않는다.
// 오류는 서버가 보낸 한국어 이유(message)를 그대로 Error에 담는다.
// UnityWebRequest는 프로젝트 설정이 http://를 막아서 C# 기본 HttpClient를 쓴다 (AppServerTokenPanel과 같음).

using System;
using System.Collections;
using System.Net.Http;
using System.Text;
using UnityEngine;

namespace Touching.App.Server
{
    /// <summary>요청 하나의 결과. 코루틴에서 yield return client.Xxx(…, r => …) 로 받는다</summary>
    public class ServerResult<T>
    {
        public bool Ok;
        public int Status;     // HTTP 결과 번호 (0 = 서버에 닿지 못함)
        public string Error;   // 사람에게 보여 줄 한국어 이유
        public T Data;
    }

    public static class AppServerClient
    {
        // 12/4: 앱 서버를 인터넷에 올렸다 → 기본 주소로 쓰고, 예전에 칸에 쳐 둔 노트북 주소는 쓰지 않도록 저장 이름을 바꿨다
        const string KeyServer = "Touching.App.Server.Url2";
        const string KeyToken = "Touching.App.Auth.Token";
        const string KeyUser = "Touching.App.Auth.User";
        const string KeyRole = "Touching.App.Auth.Role";
        /// <summary>인터넷에 올린 앱 서버 주소 (12/4). LiveKit Cloud 입장권을 준다 → 서로 다른 와이파이끼리도 된다.
        /// 주소는 코드에 적지 않고 Assets/Resources/weiv_server.txt(git 제외, 한 줄)에서 읽는다 (#252).
        /// 파일이 없으면 빈 문자열 → 로그인 화면이 주소 칸을 보인다</summary>
        public static string DefaultServer => _defaultServer ??= ReadDefaultServer();
        static string _defaultServer;
        static string ReadDefaultServer()
        {
            var file = UnityEngine.Resources.Load<UnityEngine.TextAsset>("weiv_server");
            return file == null ? "" : file.text.Trim().TrimEnd('/');
        }

        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };

        [Serializable] public class Credentials { public string username; public string password; }
        [Serializable] public class SignupData { public string username; public string password; public string role; }
        [Serializable] public class LoginData { public string token; public string username; public string role; }
        [Serializable] public class MeData { public string username; public string role; }
        [Serializable] public class RoomData { public string code; }
        [Serializable] public class JoinRequest { public string displayName; }
        [Serializable] public class JoinData { public string serverUrl; public string token; public string room; public string code; public string identity; public string displayName; public string role; }
        [Serializable] class ErrorData { public string message; }
        [Serializable] public class Empty { }

        /// <summary>앱 서버 주소 (예: http://127.0.0.1:8080). 바꾸면 저장된다</summary>
        public static string ServerUrl
        {
            get => ExhibitMode.On ? ExhibitMode.Server : PlayerPrefs.GetString(KeyServer, DefaultServer);
            set { if (ExhibitMode.On) return; PlayerPrefs.SetString(KeyServer, (value ?? "").Trim().TrimEnd('/')); PlayerPrefs.Save(); }
        }

        /// <summary>출입증 (로그인 토큰). 없으면 빈 문자열</summary>
        public static string Token => ExhibitMode.On ? "exhibit" : PlayerPrefs.GetString(KeyToken, "");
        public static string Username => ExhibitMode.On ? ExhibitMode.Name : PlayerPrefs.GetString(KeyUser, "");
        public static bool LoggedIn => Token.Length > 0;
        /// <summary>가입할 때 고른 역할 "instructor" | "student". 12/4 전에 만든 계정은 "" (방을 만든 사람이 강사)</summary>
        public static string Role => ExhibitMode.On ? "student" : PlayerPrefs.GetString(KeyRole, "");
        /// <summary>강사 계정이면 true, 수강생 계정이면 false, 역할 없는 예전 계정이면 null</summary>
        /// <summary>강사 계정인가. 역할이 없는 예전 계정은 로그인 화면에서 고른 것(수강생 · 강사)을 따른다</summary>
        public static bool? IsInstructor => Role == "instructor" ? true : Role == "student" ? false
            : RoleChoice == "instructor" ? true : RoleChoice == "student" ? false : (bool?)null;
        const string KeyRoleChoice = "Touching.App.Auth.RoleChoice";
        static string RoleChoice => PlayerPrefs.GetString(KeyRoleChoice, "");
        /// <summary>로그인 화면에서 고른 역할을 남긴다 (역할 없는 계정에만 쓰인다)</summary>
        public static void SetRoleChoice(bool teacher)
        {
            PlayerPrefs.SetString(KeyRoleChoice, teacher ? "instructor" : "student");
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        /// <summary>로그인이 바뀔 때 (로그인 · 로그아웃 · 출입증 만료)</summary>
        public static event Action Changed;

        static void Save(string token, string user, string role)
        {
            if (ExhibitMode.On) return;   // 저장된 진짜 로그인을 건드리지 않는다
            PlayerPrefs.SetString(KeyToken, token ?? "");
            PlayerPrefs.SetString(KeyUser, user ?? "");
            PlayerPrefs.SetString(KeyRole, role ?? "");
            if (string.IsNullOrEmpty(token)) PlayerPrefs.DeleteKey(KeyRoleChoice);
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        /// <summary>이 노트북에서 로그인 정보를 지운다 (서버에는 묻지 않는다)</summary>
        public static void Forget() => Save("", "", "");

        // ───────────────────────── 요청 ─────────────────────────

        /// <summary>가입. role = "instructor"(강사) | "student"(수강생)</summary>
        public static IEnumerator Signup(string username, string password, string role, Action<ServerResult<Empty>> done)
            => Send("POST", "/api/auth/signup", new SignupData { username = username, password = password, role = role }, false, done);

        public static IEnumerator Login(string username, string password, Action<ServerResult<LoginData>> done)
            => Send<LoginData>("POST", "/api/auth/login", new Credentials { username = username, password = password }, false, r =>
            {
                if (r.Ok && r.Data != null) Save(r.Data.token, r.Data.username, r.Data.role);
                done?.Invoke(r);
            });

        /// <summary>저장된 출입증이 아직 쓸 수 있는지 확인. 만료됐으면 지운다</summary>
        public static IEnumerator Me(Action<ServerResult<MeData>> done)
            => Send<MeData>("GET", "/api/auth/me", null, true, r =>
            {
                if (r.Ok && r.Data != null && (r.Data.role ?? "") != Role) Save(Token, Username, r.Data.role);   // 역할을 서버 값으로 맞춘다
                done?.Invoke(r);
            });

        public static IEnumerator Logout(Action<ServerResult<Empty>> done)
            => Send<Empty>("POST", "/api/auth/logout", null, true, r => { Forget(); done?.Invoke(r); });

        public static IEnumerator CreateRoom(Action<ServerResult<RoomData>> done)
            => Send("POST", "/api/rooms", null, true, done);

        public static IEnumerator Join(string code, string displayName, Action<ServerResult<JoinData>> done)
            => Send("POST", "/api/rooms/" + Uri.EscapeDataString((code ?? "").Trim()) + "/join", new JoinRequest { displayName = displayName }, true, done);

        static IEnumerator Send<T>(string method, string path, object body, bool auth, Action<ServerResult<T>> done)
        {
            var result = new ServerResult<T>();
            var req = new HttpRequestMessage(new HttpMethod(method), ServerUrl + path);
            if (body != null) req.Content = new StringContent(JsonUtility.ToJson(body), Encoding.UTF8, "application/json");
            if (auth && LoggedIn) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Token);

            var task = Http.SendAsync(req);
            while (!task.IsCompleted) yield return null;   // 화면을 멈추지 않고 기다린다
            if (task.IsFaulted || task.IsCanceled)
            {
                result.Error = "앱 서버에 연결하지 못했어요. 서버가 켜져 있는지, 주소 · 포트가 맞는지 확인해 주세요";
                done?.Invoke(result);
                yield break;
            }

            using var res = task.Result;
            var read = res.Content.ReadAsStringAsync();
            while (!read.IsCompleted) yield return null;
            string text = read.IsCompletedSuccessfully ? read.Result : "";
            result.Status = (int)res.StatusCode;
            result.Ok = res.IsSuccessStatusCode;

            if (result.Ok)
            {
                if (!string.IsNullOrEmpty(text) && typeof(T) != typeof(Empty))
                {
                    try { result.Data = JsonUtility.FromJson<T>(text); }
                    catch (Exception) { result.Ok = false; result.Error = "서버 대답을 읽지 못했어요"; }
                }
            }
            else
            {
                string message = null;
                try { message = JsonUtility.FromJson<ErrorData>(text)?.message; } catch (Exception) { }
                result.Error = !string.IsNullOrEmpty(message) ? message
                    : result.Status == 404 ? "이 서버에는 로그인 기능이 없어요 (서버를 최신으로 켜 주세요)"
                    : $"요청이 실패했어요 (HTTP {result.Status})";
                // 출입증이 만료 · 로그아웃됨 → 이 노트북에서도 지워서 로그인 화면으로 돌아가게
                if (auth && result.Status == 401) Forget();
            }
            done?.Invoke(result);
        }
    }
}
