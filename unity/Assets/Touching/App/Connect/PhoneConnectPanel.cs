// #116 폰 연결 화면 (노트북 쪽, C).
//
// 폰 앱에서 입력할 두 가지를 크게 보여 주고, 폰 3대가 붙었는지 카메라별로 보여 준다.
//   1) 이 노트북 주소 (와이파이 IP) — 폰 앱의 "노트북 주소" 칸
//   2) 확인 번호 4자리 — 아무 폰이나 붙지 못하게, 이 화면을 보는 사람만 아는 번호 (블루투스 연결 확인 숫자처럼)
//   3) 카메라 1 정면 · 2 왼쪽 뒤 · 3 오른쪽 뒤 — 기다리는 중 / 연결됨(fps, 사람 잡힘) / 끊김
//
// 받기는 B의 수신기(Engine/Sources/PhoneReceiverView, #32)가 한다. 이 화면은 그 상태를 읽기만 한다.
// 확인 번호 검사 (#160, 인사 HELLO 결정 0012): "인사 필수"(requireHello)를 켜면 이 확인 번호로 인사한 폰만 받는다.
//   기본은 꺼짐 = 지금처럼 인사 없이 다 받는다 (A 폰 앱이 인사를 보내게 되는 날 켠다).
//   확인 번호는 노트북에 저장한다 (PlayerPrefs) → 앱을 다시 켜도 같은 번호라 폰에 다시 입력하지 않아도 된다.
// 화면 모양은 임시(IMGUI). D 와이어프레임(#67)이 오면 Desktop 화면으로 옮긴다.

using System;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using Touching.App.Dev;
using Touching.Sources;
using UnityEngine;

namespace Touching.App.Connect
{
    [RequireComponent(typeof(PhoneReceiverView))]
    public class PhoneConnectPanel : MonoBehaviour
    {
        /// <summary>카메라 번호와 이름 (결정 0009 · #116). 폰 앱이 같은 번호를 쓴다</summary>
        public static readonly (int cam, string name)[] Cameras = { (1, "정면"), (2, "왼쪽 뒤"), (3, "오른쪽 뒤") };

        [Tooltip("관절이 이 시간(초) 넘게 안 오면 '끊김'")]
        [SerializeField] float lostAfterSec = 1f;
        [Tooltip("화면에 그린다")]
        [SerializeField] bool showOnScreen = true;
        [Tooltip("수신기의 자세한 글씨(fps·시계·지연)도 같이 보여 준다 (개발용)")]
        [SerializeField] bool showDetail;
        [Tooltip("인사 필수: 켜면 화면의 확인 번호로 인사(HELLO)한 폰만 받는다. 끄면 인사 없이 다 받는다 (예전 폰 앱 · 가짜 폰 --code 없이)")]
        [SerializeField] bool requireHello;

        const string CodeKey = "Touching.App.ConfirmCode";

        /// <summary>지금 확인 번호 (4자리). 인사(HELLO) 검사에 쓴다</summary>
        public string ConfirmCode { get; private set; }
        /// <summary>확인 번호가 바뀌면 (새 번호 버튼) 알린다 → 수신기가 기억한 번호를 바꾼다</summary>
        public event Action<string> CodeChanged;
        /// <summary>폰 앱에 입력할 이 노트북 주소 (와이파이 우선). 못 찾으면 빈 문자열</summary>
        public string LaptopAddress { get; private set; } = "";
        /// <summary>폰이 보낼 포트 (결정 0004)</summary>
        public int Port => _view != null ? _view.port : PhoneReceiver.DefaultPort;

        PhoneReceiverView _view;
        PhoneCamStatus _s;
        int _rejectSeen;
        float _lastRejectTime = -999f;
        float _nextRefresh;
        readonly string[] _camLine = new string[Cameras.Length];
        readonly Color[] _camColor = new Color[Cameras.Length];
        readonly bool[] _camOk = new bool[Cameras.Length];
        GUIStyle _big, _code, _row;

        void Awake()
        {
            _view = GetComponent<PhoneReceiverView>();
            _view.showOnScreen = false;          // 이 화면이 대신 그린다
            string saved = PlayerPrefs.GetString(CodeKey, "");
            if (IsCode(saved)) ConfirmCode = saved;
            else NewCode();
        }

        void Start() => ApplyCode();   // 수신기가 켜진 뒤 (Awake 순서와 상관없이)

        /// <summary>인사 필수 (Inspector 스위치와 같다). 바꾸면 바로 수신기에 반영</summary>
        public bool RequireHello
        {
            get => requireHello;
            set { requireHello = value; ApplyCode(); }
        }

        /// <summary>틀린 인사(확인 번호 틀림 · 카메라 번호 겹침 등)가 최근 몇 초 안에 있었나 → 화면 안내용</summary>
        public bool RecentlyRejected(float withinSec = 10f) => Time.unscaledTime - _lastRejectTime < withinSec;

        static bool IsCode(string c) => c != null && c.Length == 4 && int.TryParse(c, out _);

        /// <summary>지금 확인 번호를 수신기에 넣는다 (인사 필수가 꺼져 있으면 빈 번호 = 인사 없이 받기)</summary>
        void ApplyCode()
        {
            if (_view == null) return;
            if (!_view.SetConfirmCode(requireHello ? ConfirmCode : ""))
                Debug.LogWarning("[폰 연결] 확인 번호를 수신기에 넣지 못했어요: " + ConfirmCode);
        }

        void OnValidate()
        {
            if (Application.isPlaying && _view != null) ApplyCode();   // Play 중에 Inspector 스위치를 바꿔도 반영
        }

        void OnEnable()
        {
            LaptopAddress = FindLaptopAddress();
            _nextRefresh = 0;
        }

        /// <summary>확인 번호를 새로 만든다 (0000~9999, 예측하기 어려운 난수)</summary>
        public void NewCode()
        {
            var bytes = new byte[4];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            ConfirmCode = (BitConverter.ToUInt32(bytes, 0) % 10000).ToString("D4");
            PlayerPrefs.SetString(CodeKey, ConfirmCode);
            PlayerPrefs.Save();
            ApplyCode();   // 이미 붙은 폰은 그대로, 새로 붙는 폰만 새 번호
            CodeChanged?.Invoke(ConfirmCode);
        }

        /// <summary>카메라 상태 (디자인 Page 4 "상태 안내" 4가지 + 관절 없음)</summary>
        public enum CamState { Waiting, Connected, NoPerson, NoJoints, Lost, ReceiverOff }

        /// <summary>화면에 쓰는 카메라 상태 이름 (디자인 문구 그대로)</summary>
        public static string Label(CamState s) => s switch
        {
            CamState.Connected => "연결됨",
            CamState.NoPerson => "사람 안 잡힘",
            CamState.NoJoints => "관절 안 옴",
            CamState.Lost => "연결 끊김",
            CamState.ReceiverOff => "수신기 꺼짐",
            _ => "기다리는 중",
        };

        /// <summary>카메라 하나의 지금 상태와 fps · 해상도 (다른 화면이 읽는 곳)</summary>
        public CamState GetCamState(int cam, out float fps, out int width, out int height)
        {
            fps = 0; width = 0; height = 0;
            var r = _view != null ? _view.Receiver : null;
            if (r == null) return CamState.ReceiverOff;
            r.GetStatus(cam, ref _s);
            fps = _s.Fps; width = _s.Width; height = _s.Height;
            if (!_s.Seen) return CamState.Waiting;
            if (_s.SilentSec > lostAfterSec) return CamState.Lost;
            if (_s.Width == 0) return CamState.NoJoints;
            return _s.PersonFound ? CamState.Connected : CamState.NoPerson;
        }

        /// <summary>카메라 하나가 지금 관절을 보내고 있나 (화면 밖 코드용)</summary>
        public bool IsCameraLive(int cam)
        {
            var st = GetCamState(cam, out _, out _, out _);
            return st == CamState.Connected || st == CamState.NoPerson;
        }

        /// <summary>디자인 IMGUI 대신 다른 화면(UI Toolkit)이 그릴 때 끈다</summary>
        public bool ShowOnScreen { get => showOnScreen; set => showOnScreen = value; }

        /// <summary>폰 관절을 받는 B 수신기 (화면이 2D 관절을 그릴 때)</summary>
        public PhoneReceiver Receiver => _view != null ? _view.Receiver : null;

        void Update()
        {
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;   // 1초에 4번만 글씨를 다시 만든다
            if (LaptopAddress.Length == 0) LaptopAddress = FindLaptopAddress();   // 와이파이를 늦게 켠 경우

            var r = _view != null ? _view.Receiver : null;
            if (r != null && r.HelloRejected != _rejectSeen)
            {
                if (r.HelloRejected > _rejectSeen) _lastRejectTime = Time.unscaledTime;
                _rejectSeen = r.HelloRejected;   // 수신기를 다시 켜면 0부터
            }
            for (int i = 0; i < Cameras.Length; i++)
            {
                int cam = Cameras[i].cam;
                _camOk[i] = false;
                if (r == null) { _camLine[i] = "수신기 꺼짐"; _camColor[i] = Grey; continue; }
                r.GetStatus(cam, ref _s);
                if (!_s.Seen) { _camLine[i] = "기다리는 중"; _camColor[i] = Grey; }
                else if (_s.SilentSec > lostAfterSec) { _camLine[i] = $"끊김 ({_s.SilentSec:F0}초)"; _camColor[i] = Red; }
                else if (_s.Width == 0) { _camLine[i] = "붙었지만 관절이 안 옴 (폰에서 카메라가 켜졌는지)"; _camColor[i] = Yellow; }
                else
                {
                    _camOk[i] = true;
                    _camLine[i] = $"연결됨 · {_s.Fps:F0}fps · 사람 {(_s.PersonFound ? "잡힘" : "안 잡힘 — 화면 안에 들어오세요")}";
                    _camColor[i] = _s.PersonFound ? Green : Yellow;
                }
            }
        }

        static readonly Color Green = new Color(0.35f, 0.85f, 0.45f);
        static readonly Color Yellow = new Color(0.95f, 0.78f, 0.25f);
        static readonly Color Red = new Color(0.95f, 0.35f, 0.35f);
        static readonly Color Grey = new Color(0.65f, 0.65f, 0.68f);

        void OnGUI()
        {
            if (!showOnScreen) return;
            if (_big == null)
            {
                _big = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
                _code = new GUIStyle(GUI.skin.label) { fontSize = 40, fontStyle = FontStyle.Bold };
                _row = new GUIStyle(GUI.skin.label) { fontSize = 15 };
            }

            const float w = 520;
            float h = showDetail ? 560 : 370;
            GUILayout.BeginArea(new Rect((Screen.width - w) * 0.5f, Screen.height - h - 10, w, h));
            GUILayout.BeginVertical(DevGui.Panel);

            GUILayout.Label("<b>폰 연결 (#116)</b>", new GUIStyle(GUI.skin.label) { richText = true, fontSize = 16 });
            GUILayout.Label("폰 앱에 아래 두 가지를 입력하세요. 폰과 노트북은 같은 와이파이여야 해요.", _row);

            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical();
            GUILayout.Label("이 노트북 주소", _row);
            GUILayout.Label(LaptopAddress.Length > 0 ? LaptopAddress : "못 찾음 — 와이파이 확인", _big);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            GUILayout.BeginVertical();
            GUILayout.Label("확인 번호", _row);
            GUILayout.BeginHorizontal();
            GUILayout.Label(ConfirmCode, _code);
            if (GUILayout.Button("새 번호", GUILayout.Width(70), GUILayout.Height(30))) NewCode();
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            GUILayout.Space(6);
            int ok = 0;
            for (int i = 0; i < Cameras.Length; i++) if (_camOk[i]) ok++;
            GUILayout.Label($"카메라 {ok} / {Cameras.Length} 연결됨", _row);
            for (int i = 0; i < Cameras.Length; i++)
            {
                GUILayout.BeginHorizontal();
                var prev = GUI.contentColor;
                GUI.contentColor = _camColor[i];
                GUILayout.Label("●", _row, GUILayout.Width(18));
                GUI.contentColor = prev;
                GUILayout.Label($"{Cameras[i].cam} {Cameras[i].name}", _row, GUILayout.Width(90));
                GUILayout.Label(_camLine[i] ?? "", _row);
                GUILayout.EndHorizontal();
            }

            if (RecentlyRejected()) GUILayout.Label("붙지 못한 폰이 있어요. 폰에 입력한 확인 번호와 카메라 번호를 확인하세요", _row);
            GUILayout.Space(4);
            bool hello = GUILayout.Toggle(requireHello, " 인사 필수 (확인 번호가 맞는 폰만)");
            if (hello != requireHello) RequireHello = hello;
            showDetail = GUILayout.Toggle(showDetail, " 자세히 (fps · 시계 · 지연)");
            if (showDetail && _view != null) GUILayout.Label(_view.detail, _row);

            GUILayout.EndVertical();
            GUILayout.EndArea();
        }

        /// <summary>폰이 찾아올 주소 하나: 와이파이 → 유선 → 그 밖. VPN(100.x)·자기 자신(127.x)·자동 주소(169.254.x)는 뺀다</summary>
        static string FindLaptopAddress()
        {
            string wifi = null, wired = null, other = null;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (ni.GetIPProperties().GatewayAddresses.Count == 0) continue;   // 공유기에 안 붙은 가상 어댑터 제외
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string a = ua.Address.ToString();
                        if (a.StartsWith("127.") || a.StartsWith("169.254.") || a.StartsWith("100.")) continue;
                        if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) wifi ??= a;
                        else if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet) wired ??= a;
                        else other ??= a;
                    }
                }
            }
            catch (Exception) { }
            return wifi ?? wired ?? other ?? "";
        }
    }
}
