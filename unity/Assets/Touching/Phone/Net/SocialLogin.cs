using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Touching.Phone.Net
{
    /// <summary>
    /// 로그인 화면(Figma 903:1535)의 카카오 · 구글 · 애플 버튼 (12/9). 순서:
    ///   ① 폰에서 그 회사 로그인 창 (Plugins/iOS/RtmwLogin.swift) → ② 증표(토큰) 받기 → ③ 우리 서버 POST /api/auth/social → 출입증 저장 (LessonClient)
    /// - 애플: 애플 창이 identityToken을 바로 준다
    /// - 카카오 · 구글: 회사 SDK 없이 웹 로그인 창 + PKCE(일회용 비밀값)로 코드를 받고, 그 코드를 토큰으로 바꾼다 (비밀 키 없이 되는 방식)
    ///   카카오 = 네이티브 앱 키(redirect kakao{키}://oauth, 카카오 SDK와 같은 주소) → access_token
    ///   구글 = iOS용 OAuth 클라이언트 ID(redirect com.googleusercontent.apps.{…}:/oauth2redirect) → id_token
    /// - 키는 <c>UI/Resources/WeivUI/LoginKeys.json</c> (앱 안에 들어가는 공개 식별자라 비밀 키가 아님. 비어 있으면 그 버튼은 "키가 없어요")
    /// - 결과: done(null) 성공 · done("") 사용자가 닫음 · done(문구) 실패
    /// 매 프레임 <see cref="Poll"/>을 불러야 한다 (로그인 화면 Tick)
    /// </summary>
    public static class SocialLogin
    {
        public enum Provider { Kakao, Google, Apple }

        [Serializable] class Keys { public string kakaoNativeAppKey = ""; public string googleIosClientId = ""; }
        [Serializable] class TokenAnswer { public string access_token; public string id_token; public string error; public string error_description; }

        static Keys _keys;
        static Keys K
        {
            get
            {
                if (_keys != null) return _keys;
                var t = Resources.Load<TextAsset>("WeivUI/LoginKeys");
                _keys = t != null ? JsonUtility.FromJson<Keys>(t.text) ?? new Keys() : new Keys();
                return _keys;
            }
        }

        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        static Provider _who;
        static string _role, _verifier, _redirect;
        static Action<string> _done;
        static readonly byte[] _buf = new byte[16384];

        /// <summary>로그인 창이 떠 있거나 서버에 묻는 중</summary>
        public static bool Busy { get; private set; }

        public static string Name(Provider p) => p == Provider.Kakao ? "카카오" : p == Provider.Google ? "구글" : "애플";

#if UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern void Rtmw_LoginApple();
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern void Rtmw_LoginWeb(string url, string scheme);
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern int Rtmw_LoginPoll(byte[] buf, int cap);
        const bool Native = true;
#else
        static void Rtmw_LoginApple() { }
        static void Rtmw_LoginWeb(string url, string scheme) { }
        static int Rtmw_LoginPoll(byte[] buf, int cap) => 0;
        const bool Native = false;
#endif

        /// <param name="role">"student" | "instructor" (처음 만드는 계정에만 쓰임)</param>
        public static void Start(Provider p, string role, Action<string> done)
        {
            if (Busy) return;
            if (!Native) { done?.Invoke("소셜 로그인은 아이폰 앱에서만 돼요"); return; }
            _who = p; _role = role; _done = done;
            switch (p)
            {
                case Provider.Apple:
                    Busy = true;
                    Rtmw_LoginApple();
                    break;
                case Provider.Kakao:
                {
                    string key = (K.kakaoNativeAppKey ?? "").Trim();
                    if (key.Length == 0) { done?.Invoke("카카오 로그인 키가 아직 없어요 (Kakao Developers 등록 필요)"); return; }
                    _verifier = Verifier();
                    _redirect = $"kakao{key}://oauth";
                    string url = "https://kauth.kakao.com/oauth/authorize?response_type=code"
                        + "&client_id=" + Uri.EscapeDataString(key)
                        + "&redirect_uri=" + Uri.EscapeDataString(_redirect)
                        + "&code_challenge=" + Challenge(_verifier) + "&code_challenge_method=S256";
                    Busy = true;
                    Rtmw_LoginWeb(url, $"kakao{key}");
                    break;
                }
                case Provider.Google:
                {
                    string id = (K.googleIosClientId ?? "").Trim();
                    if (id.Length == 0) { done?.Invoke("구글 로그인 키가 아직 없어요 (Google Cloud 등록 필요)"); return; }
                    // "123-abc.apps.googleusercontent.com" → 거꾸로 쓴 주소 "com.googleusercontent.apps.123-abc"
                    string scheme = "com.googleusercontent.apps." + id.Replace(".apps.googleusercontent.com", "");
                    _verifier = Verifier();
                    _redirect = scheme + ":/oauth2redirect";
                    string url = "https://accounts.google.com/o/oauth2/v2/auth?response_type=code"
                        + "&client_id=" + Uri.EscapeDataString(id)
                        + "&redirect_uri=" + Uri.EscapeDataString(_redirect)
                        + "&scope=" + Uri.EscapeDataString("openid profile")
                        + "&prompt=select_account"
                        + "&code_challenge=" + Challenge(_verifier) + "&code_challenge_method=S256";
                    Busy = true;
                    Rtmw_LoginWeb(url, scheme);
                    break;
                }
            }
        }

        /// <summary>매 프레임 (로그인 창 결과 가져오기)</summary>
        public static void Poll()
        {
            if (!Busy) return;
            int n = Rtmw_LoginPoll(_buf, _buf.Length);
            if (n == 0) return;
            if (n < 0) { Finish("로그인 답이 너무 길어요"); return; }
            var parts = Encoding.UTF8.GetString(_buf, 0, n).Split('\t');
            if (parts[0] == "cancel") { Finish(""); return; }
            if (parts[0] != "ok" || parts.Length < 2) { Finish(parts.Length > 1 && parts[1].Length > 0 ? parts[1] : "로그인하지 못했어요"); return; }
            _ = Continue(parts);
        }

        static async Task Continue(string[] parts)
        {
            string err;
            try
            {
                switch (_who)
                {
                    case Provider.Apple:
                        err = await LessonClient.SocialLogin("apple", parts[1], _role, parts.Length > 2 ? parts[2] : "");
                        break;
                    case Provider.Kakao:
                    {
                        string code = Query(parts[1], "code");
                        if (code == null) { err = "카카오가 로그인을 거절했어요 · " + (Query(parts[1], "error_description") ?? Query(parts[1], "error") ?? ""); break; }
                        var form = new Dictionary<string, string>
                        {
                            ["grant_type"] = "authorization_code", ["client_id"] = K.kakaoNativeAppKey.Trim(),
                            ["redirect_uri"] = _redirect, ["code"] = code, ["code_verifier"] = _verifier,
                        };
                        var (tok, e) = await Exchange("https://kauth.kakao.com/oauth/token", form, kakao: true);
                        err = e ?? await LessonClient.SocialLogin("kakao", tok.access_token, _role, "");
                        break;
                    }
                    default:
                    {
                        string code = Query(parts[1], "code");
                        if (code == null) { err = "구글이 로그인을 거절했어요 · " + (Query(parts[1], "error") ?? ""); break; }
                        var form = new Dictionary<string, string>
                        {
                            ["grant_type"] = "authorization_code", ["client_id"] = K.googleIosClientId.Trim(),
                            ["redirect_uri"] = _redirect, ["code"] = code, ["code_verifier"] = _verifier,
                        };
                        var (tok, e) = await Exchange("https://oauth2.googleapis.com/token", form, kakao: false);
                        err = e ?? (string.IsNullOrEmpty(tok.id_token) ? "구글 답에 id_token이 없어요" : await LessonClient.SocialLogin("google", tok.id_token, _role, ""));
                        break;
                    }
                }
            }
            catch (Exception ex) { err = LessonClient.Offline(ex); }
            Finish(err);
        }

        /// <summary>코드 → 토큰 (카카오 · 구글 토큰 주소, 폼 전송)</summary>
        static async Task<(TokenAnswer, string)> Exchange(string url, Dictionary<string, string> form, bool kakao)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) };
            // 카카오는 네이티브 앱 키를 쓸 때 앱 정보 머리말(KA)로 등록된 iOS 번들 ID인지 본다 (카카오 SDK와 같은 형식)
            if (kakao) req.Headers.TryAddWithoutValidation("KA",
                $"sdk/2.22.0 sdk_type/swift os/ios-{SystemInfo.operatingSystem.Replace("iOS ", "").Replace(' ', '_')} lang/ko-KR device/iPhone origin/{Application.identifier} app_ver/{Application.version}");
            using var res = await Http.SendAsync(req);
            string text = await res.Content.ReadAsStringAsync();
            var t = JsonUtility.FromJson<TokenAnswer>(text) ?? new TokenAnswer();
            if (!res.IsSuccessStatusCode || (string.IsNullOrEmpty(t.access_token) && string.IsNullOrEmpty(t.id_token)))
            {
                Debug.LogWarning($"[SocialLogin] {url} {(int)res.StatusCode} {text}");
                return (t, $"로그인 확인에 실패했어요 ({(int)res.StatusCode} {t.error})");
            }
            return (t, null);
        }

        static void Finish(string err)
        {
            Busy = false;
            var d = _done; _done = null;
            d?.Invoke(err);
        }

        // ── PKCE: 로그인 창마다 새 일회용 비밀값. 창에는 그 해시만 보내고, 토큰을 받을 때 원래 값을 보여 준다 ──
        static string Verifier()
        {
            var b = new byte[48];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return B64Url(b);
        }

        static string Challenge(string verifier)
        {
            using var sha = SHA256.Create();
            return B64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
        }

        static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        /// <summary>돌아온 주소의 ?a=b&amp;c=d에서 값 하나</summary>
        static string Query(string url, string key)
        {
            int q = url.IndexOf('?');
            if (q < 0) return null;
            int hash = url.IndexOf('#', q);
            string qs = hash < 0 ? url.Substring(q + 1) : url.Substring(q + 1, hash - q - 1);
            foreach (var kv in qs.Split('&'))
            {
                int eq = kv.IndexOf('=');
                if (eq > 0 && kv.Substring(0, eq) == key) return Uri.UnescapeDataString(kv.Substring(eq + 1).Replace('+', ' '));
            }
            return null;
        }
    }
}
