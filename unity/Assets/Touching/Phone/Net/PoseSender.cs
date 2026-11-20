using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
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
    /// - 좌표·렌즈 정보·해상도 = 센서 원래 방향 CPU 이미지 (아이폰 1920×1440 가로). Runner 결과가 이미 이 좌표라 그대로 넣는다
    ///   (폰을 세로·가로 어떻게 들어도 같음. 돌리기·잘라 넣기는 Swift가 하고 되돌려 준다, RtmwFraming.swift)
    /// - 시계 = Stopwatch. ARKit 촬영 시각(초)도 같은 시계라 그대로 ClockSync로 노트북 시각으로 바꾼다.
    /// - 실시간 경로: 새 결과마다 한 번 보내고, 밀린 것은 보내지 않는다 (쌓지 않음).
    ///
    /// #36 전송 전용 스레드: 화면 프레임(Update)과 상관없이 약 2ms마다 Swift 결과를 직접 확인해서 바로 보낸다.
    /// 11/16 스튜디오 녹화에서 폰이 따뜻해지면 화면이 정확히 30fps로 떨어지고(iOS 열 관리), 전송도 따라서 30fps ·
    /// 시계 오차 8 → 16ms · 지연 60 → 120ms가 됐다. Pong도 받자마자 시각을 찍어 시계 오차가 화면 속도와 무관해진다.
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
        /// <summary>몸 17점 평균 점수가 이 값 이상이면 "사람 찾음" 표시(Flags)만 켠다. 신뢰도 값은 지우지 않는다 (#139)</summary>
        public float personConf = 4f;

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
        volatile bool _running;
        Thread _thread;
        uint _seq;
        int _sent, _pongs, _errors;             // 전송 스레드가 쓰고 화면이 읽는다 (숫자 표시용이라 lock 없음)
        volatile string _lastError = "";

        // 렌즈 정보: ARCameraManager는 메인 스레드에서만 읽을 수 있어서 Update에서 읽어 두고 스레드가 쓴다
        readonly object _lensLock = new object();
        float _fx, _fy, _cx, _cy;
        // 렌즈 값을 한 번 읽기 전에는 관절을 보내지 않는다 (PR #146 리뷰: fx = 0이면 노트북이 0으로 나눠 3D가 깨짐)
        RtmwCoreMLRunner.CamSource _lensSource;   // 렌즈 값을 읽은 카메라. 카메라를 바꾸면 값을 비우고 새로 읽을 때까지 기다림 (#136)
        int _noLens;                              // 렌즈 값이 없어서 안 보낸 결과 수 (화면 표시용)

        /// <summary>
        /// 06 카메라·마이크 준비 화면의 "카메라 Off": true면 관절을 노트북으로 보내지 않는다.
        /// 관절 계산과 시계 맞추기(Ping)는 그대로 → 다시 켜면 바로 이어서 보냄. 앱을 새로 켜면 항상 On
        /// </summary>
        public static volatile bool Paused;
        int _paused;                              // 카메라 Off라서 안 보낸 결과 수 (화면 표시용)

        // 1초마다 갱신하는 보낸 fps (화면 표시용)
        int _sentAtSecond; float _secondStart, _sendFps;

        const int PollMicros = 2000;            // 새 결과·Pong을 확인하는 간격 (2ms → 전송이 늦어지는 건 최대 2ms)

        // #102 VideoSender가 같은 노트북 주소·카메라 번호·시계를 쓴다 (전송 스레드에서 불러도 됨)
        public string Host => (_host ?? "").Trim();
        public int Cam => _cam;
        public bool ClockSynced => _clock.Synced;
        /// <summary>노트북으로 보내기를 시작했는지 (07 장비 확인의 연결 상태 표시용)</summary>
        public bool Running => _running;
        /// <summary>폰 시계(촬영 시각, 초) → 노트북 시계. 아직 못 맞췄으면 그대로 (Frame2D.Time과 같은 규칙)</summary>
        public double ToLaptopTime(double phoneTime) => _clock.Synced ? _clock.ToServer(phoneTime) : phoneTime;

        void Awake()
        {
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
                _sent = _pongs = _errors = _noLens = _paused = 0; _lastError = "";
                _sentAtSecond = 0; _secondStart = Time.unscaledTime;
                _running = true;
                _thread = new Thread(SendLoop) { IsBackground = true, Name = "Touching.PoseSender", Priority = System.Threading.ThreadPriority.AboveNormal };
                _thread.Start();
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
            if (_thread != null && _thread.IsAlive) _thread.Join(200);
            _thread = null;
            _sock?.Close();
            _sock = null;
        }

        // 메인 스레드: 렌즈 정보 읽어 두기 + 보낸 fps 계산만 한다. 전송은 SendLoop가 한다
        void Update()
        {
            if (!_running) return;
            const int W = 1920, H = 1440;
            if (RtmwCoreMLRunner.Source != _lensSource)
            {
                _lensSource = RtmwCoreMLRunner.Source;
                lock (_lensLock) { _fx = 0; _fy = 0; _cx = 0; _cy = 0; }   // 다른 렌즈의 값이 섞이지 않게
            }
            if (RtmwCoreMLRunner.UsingAv)
            {
                // #136 AV 카메라: 렌즈 값은 Swift가 그림마다 받은 값 (이미 1920×1440 기준). 멈춘 AR 카메라 값은 쓰지 않는다
                if (RtmwCoreMLRunner.TryGetAvIntrinsics(out var afx, out var afy, out var acx, out var acy))
                    lock (_lensLock) { _fx = afx; _fy = afy; _cx = acx; _cy = acy; }
            }
            else if (_camera != null && _camera.TryGetIntrinsics(out var k) && k.resolution.x > 0)
            {
                float sx = (float)W / k.resolution.x, sy = (float)H / k.resolution.y;
                lock (_lensLock)
                {
                    _fx = k.focalLength.x * sx; _fy = k.focalLength.y * sy;
                    _cx = k.principalPoint.x * sx; _cy = k.principalPoint.y * sy;
                }
            }
            if (Time.unscaledTime - _secondStart >= 1f)
            {
                int sent = _sent;
                _sendFps = (sent - _sentAtSecond) / (Time.unscaledTime - _secondStart);
                _sentAtSecond = sent; _secondStart = Time.unscaledTime;
            }
        }

        // 전송 전용 스레드: 새 결과 즉시 전송 · Ping 1초에 4번 · Pong 받자마자 시각 기록
        void SendLoop()
        {
            var pts = new float[Frame2D.Keypoints * 3];
            var times = new double[11];
            int lastSeq = RtmwCoreMLRunner.ReadLatest(pts, times);   // 시작 전 결과는 보내지 않음
            double nextPing = 0;
            while (_running)
            {
                var sock = _sock;
                if (sock == null) break;
                double now = Now();
                if (now >= nextPing)
                {
                    nextPing = now + PingInterval;
                    ClockSync.WritePing(_ping, (byte)_cam, Now());
                    SendBytes(sock, _ping, ClockSync.PingSize);
                }

                int seq = RtmwCoreMLRunner.ReadLatest(pts, times);
                if (seq > 0 && seq != lastSeq)     // 밀려서 여러 개가 지나갔어도 가장 최근 것 하나만 보낸다
                {
                    lastSeq = seq;
                    bool lens;
                    lock (_lensLock) lens = _fx > 0 && _fy > 0;
                    if (Paused) Interlocked.Increment(ref _paused);   // 06 화면에서 카메라 Off → 보내지 않음 (계산·Ping은 계속)
                    else if (!lens) Interlocked.Increment(ref _noLens);   // 렌즈 값을 아직 못 읽음 → 이번 결과는 버림 (Ping은 계속)
                    else
                    {
                        Fill(pts, times[0]);
                        Frame2DCodec.Encode(_frame, _out);
                        if (SendBytes(sock, _out, Frame2DCodec.Size)) Interlocked.Increment(ref _sent);
                    }
                }

                try
                {
                    if (sock.Poll(PollMicros, SelectMode.SelectRead))
                        while (sock.Available > 0)
                        {
                            int n = sock.ReceiveFrom(_in, ref _from);
                            double t3 = Now();                     // 받자마자 (화면 프레임을 기다리지 않음)
                            if (_clock.OnPong(_in, n, t3)) Interlocked.Increment(ref _pongs);
                        }
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException e) { Interlocked.Increment(ref _errors); _lastError = e.SocketErrorCode.ToString(); Thread.Sleep(5); }
            }
        }

        bool SendBytes(Socket sock, byte[] b, int n)
        {
            try { sock.SendTo(b, n, SocketFlags.None, _laptop); return true; }
            catch (ObjectDisposedException) { return false; }
            catch (SocketException e) { Interlocked.Increment(ref _errors); _lastError = e.SocketErrorCode.ToString(); return false; }
        }

        /// <summary>Runner 결과(센서 가로 1920×1440) → Frame2D (결정 0006). 전송 스레드에서 부른다</summary>
        void Fill(float[] p, double captureTime)
        {
            const int W = 1920, H = 1440;      // 센서 원래 방향

            float body = 0;
            for (int i = 0; i < 17; i++) body += p[i * 3 + 2];
            bool found = body / 17f >= personConf;

            for (int i = 0; i < Frame2D.Keypoints; i++)
            {
                _frame.Kp[i * 3] = p[i * 3];
                _frame.Kp[i * 3 + 1] = p[i * 3 + 1];
                // #139: "사람 없음"이어도 점마다 신뢰도는 그대로 보낸다. 몸 평균이 기준(4) 근처를 오르내려
                // 잘 보이는 순간에도 카메라가 통째로 빠지고 3D가 튀었다. 관절별 거르기는 노트북이 한다(기준 0.3)
                float sc = p[i * 3 + 2] / scoreScale;
                _frame.Kp[i * 3 + 2] = sc < 0f ? 0f : sc > 1f ? 1f : sc;   // Mathf 대신 (스레드에서 안전하게)
            }

            _frame.Cam = (byte)_cam;
            _frame.Session = 0;                    // QR 단계에서 세션 코드
            _frame.Seq = ++_seq;
            _frame.PersonFound = found;
            _frame.ClockSynced = _clock.Synced;
            _frame.Time = _clock.Synced ? _clock.ToServer(captureTime) : captureTime;
            _frame.ClockErrMs = _clock.ErrorMs;
            _frame.ProcessMs = (float)((Now() - captureTime) * 1000.0);
            _frame.Width = W; _frame.Height = H;

            // 렌즈 정보: 매 프레임 (자동 초점으로 fx가 바뀜, 결정 0006). Update가 읽어 둔 값
            lock (_lensLock)
            {
                _frame.Fx = _fx; _frame.Fy = _fy; _frame.Cx = _cx; _frame.Cy = _cy;
            }
        }

        void OnGUI()
        {
            if (!Touching.Phone.UI.PhoneScreens.DevHud) return;   // 디자인 화면일 땐 시험용 화면을 숨김 (세 손가락 톡으로 전환)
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
                (_errors > 0 ? $" · 오류 {_errors} {_lastError}" : "") +
                (_noLens > 0 ? $" · 렌즈 값 기다리며 안 보냄 {_noLens}" : "") +
                (Paused ? $" · 카메라 Off(06 화면)라 안 보냄 {_paused}" : "");
            GUI.Label(new Rect(x, y + 230, w, 60), status, label);
        }
    }
}
