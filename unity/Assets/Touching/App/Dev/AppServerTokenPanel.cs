// #34 앱 서버(Spring Boot)에서 LiveKit 입장권(토큰) 받기 — 개발용 패널.
// LiveKitConnectionTest 가 자동으로 붙인다. 화면 오른쪽 아래에 보이고, 방에 들어가면 숨는다.
//
//   앱 서버 주소(예: http://192.168.0.10:8080) + 방 + 내 이름 → POST /api/livekit/token
//   → 받은 LiveKit 주소와 토큰을 연결 테스트의 입력 칸에 채운다 → "방에 들어가기"
//
// 앱은 LiveKit 시크릿을 갖지 않는다. 시크릿은 서버에만 있다 (server/README.md).

using System.Collections;
using System.Net.Http;
using System.Text;
using UnityEngine;

namespace Touching.App.Dev
{
    public class AppServerTokenPanel : MonoBehaviour
    {
        [SerializeField] string appServerUrl = "http://127.0.0.1:8080";
        [SerializeField] string room = "touching-dev";
        [SerializeField] string identity = "instructor";

        [System.Serializable] class TokenRequest { public string room; public string identity; }
        [System.Serializable] class TokenResponse { public string serverUrl; public string token; }

        static readonly HttpClient Http = new HttpClient { Timeout = System.TimeSpan.FromSeconds(5) };

        LiveKitConnectionTest _test;
        bool _busy;
        string _message = "";
        Texture2D _bg;
        GUIStyle _panel;

        void Awake() => _test = GetComponent<LiveKitConnectionTest>();

        IEnumerator Fetch()
        {
            _busy = true;
            _message = "받는 중…";
            var body = JsonUtility.ToJson(new TokenRequest { room = room.Trim(), identity = identity.Trim() });
            var url = appServerUrl.Trim().TrimEnd('/') + "/api/livekit/token";

            // UnityWebRequest 는 프로젝트 설정(insecureHttpOption = 허용 안 함)이 http:// 를 막는다.
            // 팀 공용 설정을 바꾸지 않으려고 C# 기본 HttpClient 를 쓴다 (노트북 앱 = Windows·Mac 이라 문제없음).
            var task = Http.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));
            while (!task.IsCompleted) yield return null;   // 화면을 멈추지 않고 기다림

            if (task.IsFaulted || task.IsCanceled)
            {
                var e = task.Exception?.GetBaseException();
                _message = $"실패: {e?.Message ?? "시간 초과"} — 앱 서버가 켜져 있는지, 주소가 맞는지 확인";
                _busy = false;
                yield break;
            }

            using var res = task.Result;
            var read = res.Content.ReadAsStringAsync();
            while (!read.IsCompleted) yield return null;

            if (res.IsSuccessStatusCode)
            {
                var data = JsonUtility.FromJson<TokenResponse>(read.Result);
                _test.SetConnection(data.serverUrl, data.token);
                _message = $"받음 → {data.serverUrl}. 이제 '방에 들어가기'";
            }
            else if ((int)res.StatusCode == 400)
                _message = "이름 형식이 틀림 (영문·숫자·-·_ 1~64자)";
            else
                _message = $"실패: HTTP {(int)res.StatusCode}";
            _busy = false;
        }

        void OnGUI()
        {
            if (_test == null || _test.IsInRoom) return;

            if (_panel == null)
            {
                _bg = new Texture2D(1, 1);
                _bg.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.65f));
                _bg.Apply();
                _panel = new GUIStyle { padding = new RectOffset(12, 12, 10, 10) };
                _panel.normal.background = _bg;
            }

            const float w = 420, h = 240;
            GUILayout.BeginArea(new Rect(Screen.width - w - 10, Screen.height - h - 10, w, h));
            GUILayout.BeginVertical(_panel);
            GUILayout.Label("<b>앱 서버에서 토큰 받기 (#34)</b>", new GUIStyle(GUI.skin.label) { richText = true });
            GUILayout.Label("앱 서버 주소");
            appServerUrl = GUILayout.TextField(appServerUrl);
            GUILayout.BeginHorizontal();
            GUILayout.Label("방", GUILayout.Width(24));
            room = GUILayout.TextField(room);
            GUILayout.Label("내 이름", GUILayout.Width(52));
            identity = GUILayout.TextField(identity);
            GUILayout.EndHorizontal();
            GUI.enabled = !_busy;
            if (GUILayout.Button("토큰 받기", GUILayout.Height(28))) StartCoroutine(Fetch());
            GUI.enabled = true;
            if (_message.Length > 0) GUILayout.Label(_message);
            GUILayout.EndVertical();
            GUILayout.EndArea();
        }

        void OnDestroy()
        {
            if (_bg != null) Destroy(_bg);
        }
    }
}
