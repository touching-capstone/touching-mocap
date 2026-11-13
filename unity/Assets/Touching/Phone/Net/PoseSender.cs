using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Touching.Core;
using Touching.Phone.Pose;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using Debug = UnityEngine.Debug;

namespace Touching.Phone.Net
{
    /// <summary>
    /// #32: RTMW 133점을 노트북으로 UDP 전송 (Frame2D, 결정 0004) + 노트북 시계 맞추기 (ClockSync Ping/Pong).
    /// 지금은 노트북 주소를 직접 입력한다 (livemocap 방식). QR(결정 0004)은 다음 단계에서 이 입력을 대신한다.
    ///
    /// 기준 (결정 0006)
    /// - 좌표·렌즈 정보·해상도 = 센서 원래 방향 CPU 이미지 (아이폰 1920×1440 가로). Runner 결과(세로 1440×1920)를 되돌려 넣는다.
    /// - 시계 = Stopwatch. ARKit 촬영 시각(초)도 같은 시계라 그대로 ClockSync로 노트북 시각으로 바꾼다.
    /// - 실시간 경로: 새 결과마다 한 번 보내고, 밀린 것은 보내지 않는다 (쌓지 않음).
    /// </summary>
    public class PoseSender : MonoBehaviour
    {
        public const int Port = 9870;
        const float PingInterval = 0.25f;          // 1초에 4번 (ClockSync.Window 16개 ≈ 4초)

        /// <summary>
        /// RTMW 점수(모델 점수 그대로, 사람 있으면 약 5)를 Frame2D의 0~1로 바꾸는 나눗수.
        /// 임시값: 점수/10. 엔진 쪽 기준과 B와 정해야 함 (STATUS A "신뢰도가 0~1이 아님").
        /// </summary>
        public float scoreScale = 10f;
        /// <summary>몸 17점 평균 점수가 이 값 이상이면 "사람 찾음" (PoseOverlay.visibleConf와 같은 기준)</summary>
        public float personConf = 4f;

        RtmwCoreMLRunner _runner;
        ARCameraManager _camera;
        Socket _sock;
        IPEndPoint _laptop;
        readonly ClockSync _clock = new ClockSync();
        readonly Frame2D _frame = new Frame2D();
        readonly byte[] _out = new byte[Frame2DCodec.Size];
        readonly byte[] _ping = new byte[ClockSync.PingSize];
        readonly byte[] _in = new byte[256];
        EndPoint _from = new IPEndPoint(IPAddress.Any, 0);

        string _host;
        int _cam;
        bool _running;
        int _lastSeq;
        uint _seq;
        float _nextPing;
        int _sent, _pongs, _errors;
        string _lastError = "";

        // 1초마다 갱신하는 보낸 fps
        int _sentThisSecond; float _secondStart, _sendFps;

        void Awake()
        {
            _runner = GetComponent<RtmwCoreMLRunner>();
            _host = PlayerPrefs.GetString("touching.laptop", "192.168.0.10");
            _cam = PlayerPrefs.GetInt("touching.cam", 1);
        }

        void Start() => _camera = FindAnyObjectByType<ARCameraManager>();

        void OnDestroy() => Stop();

        static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        void Begin()
        {
            Stop();
            if (!IPAddress.TryParse(_host.Trim(), out var ip)) { _lastError = "주소 형식이 틀림: " + _host; return; }
            try
            {
                _laptop = new IPEndPoint(ip, Port);
                _sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { Blocking = false };
                _sock.Bind(new IPEndPoint(IPAddress.Any, 0));
                _clock.Reset();
                _sent = _pongs = _errors = 0; _lastError = "";
                _lastSeq = _runner != null ? _runner.Seq : 0;
                _running = true;
                PlayerPrefs.SetString("touching.laptop", _host.Trim());
                PlayerPrefs.SetInt("touching.cam", _cam);
                PlayerPrefs.Save();
                Debug.Log($"[PoseSender] 시작 → {_laptop} · 카메라 {_cam}");
            }
            catch (Exception e) { _lastError = e.Message; Stop(); }
        }

        void Stop()
        {
            _running = false;
            _sock?.Close();
            _sock = null;
        }

        void Update()
        {
            if (!_running || _sock == null) return;
            ReceivePongs();

            if (Time.unscaledTime >= _nextPing)
            {
                _nextPing = Time.unscaledTime + PingInterval;
                ClockSync.WritePing(_ping, (byte)_cam, Now());
                SendBytes(_ping, ClockSync.PingSize);
            }

            if (_runner != null && _runner.Seq != _lastSeq && _runner.Seq > 0)
            {
                _lastSeq = _runner.Seq;
                if (Fill()) { Frame2DCodec.Encode(_frame, _out); if (SendBytes(_out, Frame2DCodec.Size)) { _sent++; _sentThisSecond++; } }
            }

            if (Time.unscaledTime - _secondStart >= 1f)
            {
                _sendFps = _sentThisSecond / (Time.unscaledTime - _secondStart);
                _sentThisSecond = 0; _secondStart = Time.unscaledTime;
            }
        }

        void ReceivePongs()
        {
            try
            {
                while (_sock.Available > 0)
                {
                    int n = _sock.ReceiveFrom(_in, ref _from);
                    if (_clock.OnPong(_in, n, Now())) _pongs++;
                }
            }
            catch (SocketException e) { _errors++; _lastError = e.SocketErrorCode.ToString(); }
        }

        bool SendBytes(byte[] b, int n)
        {
            try { _sock.SendTo(b, n, SocketFlags.None, _laptop); return true; }
            catch (SocketException e) { _errors++; _lastError = e.SocketErrorCode.ToString(); return false; }
        }

        /// <summary>Runner 결과(세로 1440×1920) → Frame2D(센서 가로 1920×1440, 결정 0006)</summary>
        bool Fill()
        {
            var p = _runner.Points;
            const int W = 1920, H = 1440;      // 센서 원래 방향 (세로 화면 = 센서 이미지를 시계 방향 90° 돌린 것)

            float body = 0;
            for (int i = 0; i < 17; i++) body += p[i * 3 + 2];
            bool found = body / 17f >= personConf;

            for (int i = 0; i < Frame2D.Keypoints; i++)
            {
                float px = p[i * 3], py = p[i * 3 + 1];
                _frame.Kp[i * 3] = py;             // 세로 → 가로: x_가로 = y_세로
                _frame.Kp[i * 3 + 1] = H - px;     //               y_가로 = 1440 − x_세로
                _frame.Kp[i * 3 + 2] = found ? Mathf.Clamp01(p[i * 3 + 2] / scoreScale) : 0f;
            }

            _frame.Cam = (byte)_cam;
            _frame.Session = 0;                    // QR 단계에서 세션 코드
            _frame.Seq = ++_seq;
            _frame.PersonFound = found;
            _frame.ClockSynced = _clock.Synced;
            _frame.Time = _clock.Synced ? _clock.ToServer(_runner.Timestamp) : _runner.Timestamp;
            _frame.ClockErrMs = _clock.ErrorMs;
            _frame.ProcessMs = (float)((Now() - _runner.Timestamp) * 1000.0);
            _frame.Width = W; _frame.Height = H;

            // 렌즈 정보: 매 프레임 (자동 초점으로 fx가 바뀜, 결정 0006). 기준 해상도가 1920×1440이 아니면 비율로 맞춘다
            if (_camera != null && _camera.TryGetIntrinsics(out var k) && k.resolution.x > 0)
            {
                float sx = (float)W / k.resolution.x, sy = (float)H / k.resolution.y;
                _frame.Fx = k.focalLength.x * sx; _frame.Fy = k.focalLength.y * sy;
                _frame.Cx = k.principalPoint.x * sx; _frame.Cy = k.principalPoint.y * sy;
            }
            return true;
        }

        void OnGUI()
        {
            var area = HudLayout.Sender;
            float x = area.x, y = area.y, w = area.width;
            var label = new GUIStyle(GUI.skin.label) { fontSize = 34 };
            label.normal.textColor = Color.white;
            var field = new GUIStyle(GUI.skin.textField) { fontSize = 38 };
            var btn = new GUIStyle(GUI.skin.button) { fontSize = 36 };

            GUI.color = new Color(0, 0, 0, 0.55f);
            GUI.DrawTexture(new Rect(x - 10, y - 10, w + 20, area.height + 10), Texture2D.whiteTexture);
            GUI.color = Color.white;
            y += 6;

            GUI.Label(new Rect(x, y, 230, 60), "노트북 주소", label);
            GUI.enabled = !_running;
            _host = GUI.TextField(new Rect(x + 230, y, w - 230, 64), _host, field);
            for (int c = 1; c <= 3; c++)
            {
                string name = c == 1 ? "1 정면" : c == 2 ? "2 왼쪽 뒤" : "3 오른쪽 뒤";
                var s = new GUIStyle(btn);
                if (_cam == c) s.normal.textColor = Color.green;
                if (GUI.Button(new Rect(x + (c - 1) * (w / 3), y + 74, w / 3 - 8, 70), name, s)) _cam = c;
            }
            GUI.enabled = true;
            if (GUI.Button(new Rect(x, y + 154, w, 70), _running ? "■ 보내기 멈춤" : "▶ 노트북으로 보내기 시작", btn))
            {
                if (_running) Stop(); else Begin();
            }

            string status = !_running ? (_lastError.Length > 0 ? "오류: " + _lastError : $"멈춤 · 포트 {Port}") :
                $"보냄 {_sent}개 · {_sendFps:F0}fps · " +
                (_clock.Synced ? $"시계 맞춤 ±{_clock.ErrorMs:F1}ms · 왕복 {_clock.Rtt * 1000:F0}ms" : $"시계 맞추는 중 (답 {_pongs})") +
                (_errors > 0 ? $" · 오류 {_errors} {_lastError}" : "");
            GUI.Label(new Rect(x, y + 230, w, 60), status, label);
        }
    }
}
