// 앱 서버의 수업 API 부르기 (결정 0023). 서버 쪽 설명: server/README.md "수업 · 수업 기록 · 체크포인트 · 핀 · 연습"
//
// 쓰는 법
//   var api = new LessonApi { BaseUrl = "http://192.168.0.12:8080" };
//   if (!await api.Login("teacher1", "비밀번호")) 화면에 api.LastError;     // 로그인 화면이 생기면 api.Token에 출입증만 넣어도 된다
//   var lesson = await api.StartLesson("482913", "후렴");                    // 강사. 수강생은 api.CurrentLesson(방 코드)
// 모든 함수는 실패하면 null(또는 false)을 돌려주고, 사람에게 보여 줄 이유를 LastError에 남긴다 (서버가 한국어로 준다).
// UnityWebRequest는 프로젝트 설정이 http://를 막아서 C# 기본 HttpClient를 쓴다 (LessonRoomScreen과 같음).
using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Touching.App.Lesson
{
    public sealed class LessonApi
    {
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };

        /// <summary>앱 서버 주소 (예: http://192.168.0.12:8080)</summary>
        public string BaseUrl = "http://127.0.0.1:8080";
        /// <summary>로그인 출입증. Login이 채운다</summary>
        public string Token;
        /// <summary>마지막 실패 이유 (사람에게 보여 줄 문구). 성공하면 빈 글자</summary>
        public string LastError { get; private set; } = "";
        public bool IsLoggedIn => !string.IsNullOrEmpty(Token);

        // ── 서버와 주고받는 모양 (JsonUtility용: 이름이 서버의 JSON과 같아야 한다) ──
        [Serializable] public class LessonInfo { public long id; public string roomCode; public string title; public string role; public string startedAt; public string endedAt; public bool IsTeacher => role == "instructor"; }
        [Serializable] public class RecordingInfo { public string who; public long bytes; public long frames; public int poseVersion; public string uploadedAt; }
        [Serializable] public class PinBody { public float atSec; public int[] joints; public float[] xyz; }
        [Serializable] public class PracticeInfo { public float fromSec; public float toSec; public int loops; public int cleanLoops; public string passedAt; }
        [Serializable] public class CheckpointInfo { public int number; public float startSec; public float endSec; public PinBody[] pins; public PracticeInfo practice; }
        [Serializable] public class LessonDetail { public LessonInfo lesson; public RecordingInfo[] recordings; public CheckpointInfo[] checkpoints; }
        [Serializable] public class RoomInfo { public string code; public string createdAt; }
        [Serializable] class LessonList { public LessonInfo[] items; }
        [Serializable] class Credentials { public string username; public string password; }
        [Serializable] class LoginResult { public string token; public string username; }
        [Serializable] class StartBody { public string title; }
        [Serializable] class RangeBody { public float startSec; public float endSec; }
        [Serializable] class PracticeBody { public float fromSec; public float toSec; public int loops; public int cleanLoops; }
        [Serializable] class ErrorBody { public string message; }
        [Serializable] class Nothing { }

        // ── 로그인 · 방 (#48) ──
        public async Task<bool> Signup(string username, string password)
            => await Send<Nothing>(HttpMethod.Post, "/api/auth/signup", new Credentials { username = username, password = password }, false) != null;

        public async Task<bool> Login(string username, string password)
        {
            var r = await Send<LoginResult>(HttpMethod.Post, "/api/auth/login", new Credentials { username = username, password = password }, false);
            if (r == null || string.IsNullOrEmpty(r.token)) return false;
            Token = r.token;
            return true;
        }

        public Task<RoomInfo> CreateRoom() => Send<RoomInfo>(HttpMethod.Post, "/api/rooms", null);

        // ── 수업 ──
        /// <summary>수업 시작 (강사만)</summary>
        public Task<LessonInfo> StartLesson(string roomCode, string title = null)
            => Send<LessonInfo>(HttpMethod.Post, "/api/rooms/" + Uri.EscapeDataString(roomCode ?? "") + "/lessons", new StartBody { title = title ?? "" });

        /// <summary>그 방에서 지금 하는 수업. 아직 없으면 null (LastError = "아직 시작한 수업이 없어요")</summary>
        public Task<LessonInfo> CurrentLesson(string roomCode)
            => Send<LessonInfo>(HttpMethod.Get, "/api/rooms/" + Uri.EscapeDataString(roomCode ?? "") + "/lessons/current", null);

        public Task<LessonInfo> EndLesson(long lessonId) => Send<LessonInfo>(HttpMethod.Post, "/api/lessons/" + lessonId + "/end", null);
        public Task<LessonDetail> GetLesson(long lessonId) => Send<LessonDetail>(HttpMethod.Get, "/api/lessons/" + lessonId, null);

        /// <summary>내가 가르쳤거나 들은 수업 (최근 순)</summary>
        public async Task<LessonInfo[]> MyLessons()
        {
            string json = await SendRaw(HttpMethod.Get, "/api/lessons", null, true);
            return json == null ? null : JsonUtility.FromJson<LessonList>("{\"items\":" + json + "}").items;   // JsonUtility는 맨 바깥이 목록이면 못 읽는다
        }

        // ── 체크포인트 · 핀 · 연습 ──
        public Task<CheckpointInfo> PutCheckpoint(long lessonId, int number, float startSec, float endSec)
            => Send<CheckpointInfo>(HttpMethod.Put, $"/api/lessons/{lessonId}/checkpoints/{number}", new RangeBody { startSec = startSec, endSec = endSec });

        public async Task<bool> DeleteCheckpoint(long lessonId, int number)
            => await SendRaw(HttpMethod.Delete, $"/api/lessons/{lessonId}/checkpoints/{number}", null, true) != null;

        public Task<PinBody> PutPin(long lessonId, int number, PinBody pin)
            => Send<PinBody>(HttpMethod.Put, $"/api/lessons/{lessonId}/checkpoints/{number}/pins", pin);

        public async Task<bool> DeletePin(long lessonId, int number, float atSec)
            => await SendRaw(HttpMethod.Delete, $"/api/lessons/{lessonId}/checkpoints/{number}/pins?atSec=" + atSec.ToString("R", System.Globalization.CultureInfo.InvariantCulture), null, true) != null;

        /// <summary>내 연습 결과 (바퀴 수는 서버에서 쌓인다 → 지난번 보낸 뒤로 늘어난 만큼만 보낸다)</summary>
        public Task<PracticeInfo> PutPractice(long lessonId, int number, float fromSec, float toSec, int loops, int cleanLoops)
            => Send<PracticeInfo>(HttpMethod.Put, $"/api/lessons/{lessonId}/checkpoints/{number}/practice",
                new PracticeBody { fromSec = fromSec, toSec = toSec, loops = loops, cleanLoops = cleanLoops });

        // ── 수업 기록 파일 (관절 좌표만) ──
        /// <summary>수업 기록 파일을 올린다 (강사만). who = "teacher" | "student"</summary>
        public async Task<RecordingInfo> UploadRecording(long lessonId, string who, string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) { LastError = "올릴 수업 기록 파일이 없어요"; return null; }
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var body = new StreamContent(fs);
                body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                string json = await SendContent(HttpMethod.Put, $"/api/lessons/{lessonId}/recordings/{who}", body, true);
                return json == null ? null : JsonUtility.FromJson<RecordingInfo>(json);
            }
            catch (IOException e) { LastError = "수업 기록 파일을 읽지 못했어요: " + e.Message; return null; }
        }

        /// <summary>수업 기록 파일을 받아 path에 쓴다</summary>
        public async Task<bool> DownloadRecording(long lessonId, string who, string path)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, Url($"/api/lessons/{lessonId}/recordings/{who}"));
                Authorize(req);
                using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                if (!res.IsSuccessStatusCode) { LastError = Reason(res, await res.Content.ReadAsStringAsync()); return false; }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".part";
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                    await res.Content.CopyToAsync(fs);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                LastError = "";
                return true;
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException || e is IOException)
            {
                LastError = e is IOException ? "수업 기록 파일을 쓰지 못했어요: " + e.Message : Unreachable;
                return false;
            }
        }

        // ── 보내는 부분 ──
        const string Unreachable = "앱 서버에 연결하지 못했어요. 서버가 켜져 있는지, 주소·포트가 맞는지 확인해 주세요";

        string Url(string path) => (BaseUrl ?? "").Trim().TrimEnd('/') + path;

        void Authorize(HttpRequestMessage req)
        {
            if (IsLoggedIn) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        }

        async Task<T> Send<T>(HttpMethod method, string path, object body, bool auth = true) where T : class, new()
        {
            string json = await SendRaw(method, path, body, auth);
            if (json == null) return null;
            if (string.IsNullOrWhiteSpace(json)) return new T();
            try { return JsonUtility.FromJson<T>(json) ?? new T(); }
            catch (ArgumentException) { LastError = "앱 서버의 답을 읽지 못했어요"; return null; }
        }

        Task<string> SendRaw(HttpMethod method, string path, object body, bool auth)
            => SendContent(method, path, body == null ? null : new StringContent(JsonUtility.ToJson(body), Encoding.UTF8, "application/json"), auth);

        // 성공하면 답의 글자(없으면 빈 글자), 실패하면 null + LastError
        async Task<string> SendContent(HttpMethod method, string path, HttpContent content, bool auth)
        {
            if (auth && !IsLoggedIn) { LastError = "로그인이 필요해요"; return null; }
            try
            {
                using var req = new HttpRequestMessage(method, Url(path)) { Content = content };
                if (auth) Authorize(req);
                using var res = await Http.SendAsync(req);
                string text = await res.Content.ReadAsStringAsync();
                if (!res.IsSuccessStatusCode) { LastError = Reason(res, text); return null; }
                LastError = "";
                return text ?? "";
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException || e is InvalidOperationException || e is UriFormatException)
            {
                LastError = Unreachable;
                return null;
            }
        }

        // 서버는 오류 답의 message에 한국어 이유를 실어 준다
        static string Reason(HttpResponseMessage res, string text)
        {
            try
            {
                var e = string.IsNullOrWhiteSpace(text) ? null : JsonUtility.FromJson<ErrorBody>(text);
                if (e != null && !string.IsNullOrEmpty(e.message)) return e.message;
            }
            catch (ArgumentException) { }
            return $"앱 서버가 요청을 받지 않았어요 (HTTP {(int)res.StatusCode})";
        }
    }
}
