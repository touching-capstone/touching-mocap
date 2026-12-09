using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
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
    /// 노트북 주소·확인 번호는 개발자 화면에서 직접 넣거나, "QR 읽기"로 노트북 화면의 QR을 비추면 채워지고 바로 시작한다 (#119).
    ///
    /// #170 연결 인사 (HELLO, 결정 0012): 보내기를 시작하면 먼저 인사(확인 번호 + 희망 카메라 번호)를 보내고,
    /// 노트북이 승인해야 시계 맞추기·관절 전송을 시작한다. 받은 세션 번호를 Frame2D.Session에 넣는다.
    /// - 답이 올 때까지 0.5초마다 같은 인사. 3초 동안 답이 없으면 "노트북을 찾지 못함"을 보여 주고, 1초마다 계속 찾는다
    ///   (노트북 앱을 나중에 켜도 저절로 붙게)
    /// - 거절(확인 번호·카메라 번호)이면 멈추고 Hello.Message를 보여 준다 → 고쳐서 다시 시작
    /// - 전송 중 "다시 인사하세요"(SessionEnded)가 오면 노트북이 다시 켜진 것 → 같은 값으로 스스로 다시 인사
    /// - 확인 번호를 비워 두면 0으로 인사한다. 노트북이 확인 번호를 안 켰으면 그래도 승인된다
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
        const double SearchRetrySec = 1.0;         // "노트북을 찾지 못함" 뒤에는 1초마다 인사

        /// <summary>노트북과의 연결 단계 (#170 인사)</summary>
        public enum LinkState { Off, Hello, NotFound, Rejected, Joined }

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
        string _code;                            // 확인 번호 (노트북 화면의 4자리, 결정 0012)
        int _cam;
        // 인사: 전송 스레드가 쓰고 화면이 읽는다
        volatile int _link;                      // LinkState
        volatile int _rejected;                  // 마지막 거절 이유 (HelloResult)
        volatile int _helloCount;                // 인사를 다시 한 횟수 (노트북이 다시 켜진 경우 등, 화면 표시용)
        ushort _session;
        uint _nonce;
        readonly byte[] _hello = new byte[Hello.HelloSize];
        readonly System.Random _rand = new System.Random();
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
        /// <summary>노트북 승인까지 받았는지. 영상(#102)은 이때만 보낸다 (결정 0012)</summary>
        public bool Joined => _running && _link == (int)LinkState.Joined;
        public LinkState Link => _running ? (LinkState)_link : LinkState.Off;
        /// <summary>거절됐을 때 화면에 보여 줄 말 (Core의 Hello.Message, 가짜 폰과 같은 말)</summary>
        public string RejectMessage => Hello.Message((HelloResult)_rejected);
        /// <summary>거절 이유 (07 칸처럼 좁은 곳에 짧게 쓸 때)</summary>
        public HelloResult RejectResult => (HelloResult)_rejected;
        public string ConfirmCode => _code ?? "";
        /// <summary>마지막 오류 (주소 형식 등, 화면 표시용)</summary>
        public string LastError => _lastError;

        /// <summary>
        /// 고를 수 있는 카메라 번호 1~MaxCam. 1~3 = 기본 배치(결정 0009·0025).
        /// 12/9 범관: 카메라는 3대로 하므로 4번(카메라 수 실험의 오른앞 45°, #189, docs/experiments/2026-11-26-camera-count.md)은
        /// 고르는 칸에서 뺐다. 다시 필요하면 MaxCam을 4로 올린다 (이름은 CamName에 남아 있음). 노트북(엔진·녹화)은 1~7번까지 받는다.
        /// </summary>
        public const int MaxCam = 3;

        /// <summary>카메라 번호 → 자리 이름 (1 정면 · 2 왼쪽 뒤 · 3 오른쪽 뒤 · 4 오른쪽 앞)</summary>
        public static string CamName(int cam) => cam switch
        {
            1 => "정면", 2 => "왼쪽 뒤", 3 => "오른쪽 뒤", 4 => "오른쪽 앞", _ => "",
        };

        /// <summary>
        /// #178 사용자 화면(07)에서 카메라 자리 고르기: 저장하고, 노트북 주소가 있으면 바로 인사부터 (다시) 시작.
        /// 노트북 주소·확인 번호는 개발자 화면에서 넣어 둔 값(폰에 저장됨)을 쓴다. 반환 = 연결을 시작했는지
        /// </summary>
        public bool ChooseCam(int cam)
        {
            if (cam < 1 || cam > MaxCam) return false;
            _cam = cam;
            PlayerPrefs.SetInt("touching.cam", cam);
            PlayerPrefs.Save();
            if (!IPAddress.TryParse(Host, out _)) { Stop(); _lastError = "노트북 주소가 없어요"; return false; }
            Begin();                                   // Begin이 먼저 Stop → 새 번호로 다시 인사
            return _running;
        }

        /// <summary>카메라 번호만 바꿔 둔다 (연결은 시작하지 않음). 다음 QR 연결부터 이 번호 (QR에 c=가 있으면 그 번호)</summary>
        public void SetCam(int cam)
        {
            if (cam < 1 || cam > MaxCam) return;
            _cam = cam;
            PlayerPrefs.SetInt("touching.cam", cam);
            PlayerPrefs.Save();
        }

        // #119 QR 읽기 (Swift RtmwQr: 카메라 화면에서 Vision으로 찾음)
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void Rtmw_QrScan(int on);
        [DllImport("__Internal")] static extern int Rtmw_QrTake(byte[] buf, int cap, out int other);
#endif
        readonly byte[] _qrBuf = new byte[512];
        bool _scanning;
        string _qrMsg = "";
        /// <summary>QR을 찾는 중인지 (개발자 화면 표시용)</summary>
        public bool Scanning => _scanning;
        /// <summary>QR 안내 문구 (찾는 중 · 다른 QR · 읽음 · 틀린 형식). 07 화면에도 쓴다</summary>
        public string QrMessage => _qrMsg;

        /// <summary>QR 찾기 켜기·끄기. 찾으면 주소·확인 번호(·카메라 번호)를 채우고 바로 보내기 시작</summary>
        public void ScanQr(bool on)
        {
            _scanning = on;
            _qrMsg = on ? "노트북 화면의 QR을 카메라로 비춰 주세요" : "";
#if UNITY_IOS && !UNITY_EDITOR
            Rtmw_QrScan(on ? 1 : 0);
#else
            if (on) { _qrMsg = "QR 읽기는 아이폰에서만 돼요"; _scanning = false; }
#endif
        }

        /// <summary>QR로 연결을 시작한 횟수 (QR 스캔 화면이 "읽었다 → 촬영 화면으로"를 알아차리는 데 씀)</summary>
        public int QrConnects { get; private set; }

        /// <summary>노트북 연결 끊기 (촬영 화면의 멈춤 버튼). 다시 붙으려면 QR을 다시 읽거나 카메라 자리를 고른다</summary>
        public void Disconnect() { Stop(); if (_scanning) ScanQr(false); }

        /// <summary>QR 글자로 연결 (Swift가 찾은 것, 또는 시험용으로 직접 넣은 것). 성공하면 true</summary>
        public bool ConnectFromQr(string text)
        {
            if (!QrLink.TryParse(text, out var host, out var code, out int cam, out var err)) { _qrMsg = err; return false; }
            Stop();
            QrConnects++;
            _host = host; _code = code;
            if (cam > 0) _cam = cam;
            _qrMsg = $"QR 읽음 · {host}" + (code.Length > 0 ? " · 확인 번호 있음" : " · 확인 번호 없음");
            Debug.Log($"[PoseSender] QR → {host} · 카메라 {_cam} · 확인 번호 {(code.Length > 0 ? "있음" : "없음")}");
            Begin();
            return true;
        }

        void PollQr()
        {
#if UNITY_IOS && !UNITY_EDITOR
            int n = Rtmw_QrTake(_qrBuf, _qrBuf.Length, out int other);
            if (n > 0)
            {
                _scanning = false;                       // Swift도 찾으면 스스로 꺼진다
                if (!ConnectFromQr(System.Text.Encoding.UTF8.GetString(_qrBuf, 0, n))) ScanQr(true);   // 틀린 QR이면 계속 찾기
            }
            else if (other > 0) _qrMsg = "다른 QR이 보여요. 노트북 화면의 WEIV QR을 비춰 주세요";
#endif
        }
        /// <summary>폰 시계(촬영 시각, 초) → 노트북 시계. 아직 못 맞췄으면 그대로 (Frame2D.Time과 같은 규칙)</summary>
        public double ToLaptopTime(double phoneTime) => _clock.Synced ? _clock.ToServer(phoneTime) : phoneTime;

        void Awake()
        {
            _host = PlayerPrefs.GetString("touching.laptop", "192.168.0.10");
            _code = PlayerPrefs.GetString("touching.code", "");
            _cam = PlayerPrefs.GetInt("touching.cam", 1);
        }

        void Start() => _camera = FindAnyObjectByType<ARCameraManager>();

        void OnDestroy() { Stop(); if (_scanning) ScanQr(false); }

        static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        void Begin(bool roomSearch = false)
        {
            Stop();
            if (!roomSearch) { _roomMode = false; _room = 0; }
            IPAddress ip = null;
            if (!roomSearch && !IPAddress.TryParse(_host.Trim(), out ip)) { _lastError = "주소 형식이 틀림: " + _host; return; }
            uint code = 0;
            if (!roomSearch && _code.Trim().Length > 0 && !Hello.TryParseCode(_code, out code)) { _lastError = "확인 번호는 숫자만 넣어 주세요"; return; }
            try
            {
                _laptop = roomSearch ? null : new IPEndPoint(ip, Port);
                _sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { Blocking = false };
                _sock.Bind(new IPEndPoint(IPAddress.Any, 0));
                _clock.Reset();
                _sent = _pongs = _errors = _noLens = _paused = _helloCount = 0; _lastError = "";
                _link = (int)LinkState.Hello; _session = 0; _helloCode = code;
                _sentAtSecond = 0; _secondStart = Time.unscaledTime;
                _running = true;
                _thread = new Thread(SendLoop) { IsBackground = true, Name = "Touching.PoseSender", Priority = System.Threading.ThreadPriority.AboveNormal };
                _thread.Start();
                if (!roomSearch)
                {
                    PlayerPrefs.SetString("touching.laptop", _host.Trim());
                    PlayerPrefs.SetString("touching.code", _code.Trim());
                }
                PlayerPrefs.SetInt("touching.cam", _cam);
                PlayerPrefs.Save();
                Debug.Log(roomSearch ? $"[PoseSender] 시작 → 방 {_room:D6} 찾기 · 카메라 {_cam}" : $"[PoseSender] 시작 → {_laptop} · 카메라 {_cam} · 인사부터");
            }
            catch (Exception e) { _lastError = e.Message; Stop(); }
        }

        uint _helloCode;

        // ───── 방 코드로 찾기 (Figma 1060:1359 "방 코드 직접 입력", 12/9) ─────
        // 노트북 주소를 모를 때: 같은 와이파이(/24)의 모든 주소에 방 번호를 넣은 인사를 보낸다(브로드캐스트가 아니라 하나씩 →
        // iOS 멀티캐스트 권한이 필요 없음). 승인 답장을 보낸 곳이 내 노트북. 다른 노트북의 거절(방 번호·확인 번호 틀림)은 무시하고 계속 찾는다.
        // 노트북이 방 번호(Hello.Room)로 승인해 줘야 붙는다 (PhoneReceiver.Room = 레슨 방 코드 · 방 번호가 맞으면 확인 번호 없이 승인)
        volatile bool _roomMode;
        uint _room;
        IPAddress[] _scan;                      // 찾을 주소들 (내 주소 빼고 같은 /24)
        /// <summary>방 코드로 찾는 중인지 (화면 표시용)</summary>
        public bool RoomSearching => _running && _roomMode && _link != (int)LinkState.Joined;
        /// <summary>마지막으로 넣은 방 코드 (6자리, 없으면 "")</summary>
        public string RoomCode => _room == 0 ? "" : _room.ToString("D6");

        /// <summary>방 코드(6자리 숫자)로 같은 와이파이의 노트북을 찾아 인사한다. 틀린 형식이면 false + LastError</summary>
        public bool ConnectFromRoom(string digits)
        {
            digits = (digits ?? "").Trim();
            if (digits.Length != 6 || !uint.TryParse(digits, out uint room) || room == 0) { _lastError = "방 코드 6자리를 넣어 주세요"; return false; }
            var me = LocalIPv4();
            if (me == null) { _lastError = "와이파이 주소를 찾지 못했어요. 와이파이를 확인해 주세요"; return false; }
            Stop();
            var b = me.GetAddressBytes();
            var list = new System.Collections.Generic.List<IPAddress>(253);
            for (int i = 1; i < 255; i++)
                if (i != b[3]) list.Add(new IPAddress(new byte[] { b[0], b[1], b[2], (byte)i }));
            _scan = list.ToArray();
            _room = room;
            _roomMode = true;
            QrConnects++;                       // QR 스캔 화면과 같이 "연결 시작됨"으로 센다 → 촬영 화면으로
            Debug.Log($"[PoseSender] 방 코드 {digits}로 {b[0]}.{b[1]}.{b[2]}.x 찾기 · 카메라 {_cam}");
            Begin(roomSearch: true);
            return true;
        }

        /// <summary>이 폰의 와이파이 IPv4 (UDP connect는 패킷을 보내지 않고 나가는 주소만 정한다)</summary>
        static IPAddress LocalIPv4()
        {
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect(new IPEndPoint(IPAddress.Parse("10.255.255.255"), 9));
                    var a = ((IPEndPoint)s.LocalEndPoint).Address;
                    return IPAddress.IsLoopback(a) || a.Equals(IPAddress.Any) ? null : a;
                }
            }
            catch { return null; }
        }

        void Stop()
        {
            _running = false;
            _link = (int)LinkState.Off;
            if (_thread != null && _thread.IsAlive) _thread.Join(200);
            _thread = null;
            _sock?.Close();
            _sock = null;
        }

        // 메인 스레드: 렌즈 정보 읽어 두기 + 보낸 fps 계산만 한다. 전송은 SendLoop가 한다
        void Update()
        {
            if (_scanning) PollQr();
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
            double nextPing = 0, helloStart = 0, nextHello = 0;
            NewHello(Now(), ref helloStart, ref nextHello);
            while (_running)
            {
                var sock = _sock;
                if (sock == null) break;
                double now = Now();
                int link = _link;

                // ① 인사: 승인 전에는 인사만 보낸다 (시계 맞추기·관절은 승인 뒤)
                if (link == (int)LinkState.Hello || link == (int)LinkState.NotFound)
                {
                    if (link == (int)LinkState.Hello && now - helloStart > Hello.GiveUpSec)
                        _link = link = (int)LinkState.NotFound;      // 화면에 "노트북을 찾지 못함" (계속 찾음)
                    if (now >= nextHello)
                    {
                        nextHello = now + (link == (int)LinkState.NotFound ? SearchRetrySec : Hello.RetrySec);
                        if (_roomMode && _laptop == null)
                        {
                            // 방 코드로 찾기: 같은 /24에 하나씩 (253개 × 16바이트 = 4KB, 0.5~1초에 한 번)
                            Hello.WriteHello(_hello, (byte)_cam, _room, 0, _nonce);
                            var scan = _scan;
                            if (scan != null)
                                foreach (var a in scan)
                                    try { sock.SendTo(_hello, Hello.HelloSize, SocketFlags.None, new IPEndPoint(a, Port)); }
                                    catch (SocketException) { }   // 없는 주소 등은 무시
                        }
                        else
                        {
                            Hello.WriteHello(_hello, (byte)_cam, _room, _helloCode, _nonce);
                            SendBytes(sock, _hello, Hello.HelloSize);
                        }
                    }
                }

                bool joined = link == (int)LinkState.Joined;
                if (joined && now >= nextPing)
                {
                    nextPing = now + PingInterval;
                    ClockSync.WritePing(_ping, (byte)_cam, Now());
                    SendBytes(sock, _ping, ClockSync.PingSize);
                }

                int seq = RtmwCoreMLRunner.ReadLatest(pts, times);
                if (!joined) lastSeq = seq;        // 승인 전 결과는 보내지 않고 넘김
                else if (seq > 0 && seq != lastSeq)     // 밀려서 여러 개가 지나갔어도 가장 최근 것 하나만 보낸다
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
                            if (Hello.TryReadAck(_in, n, out byte ackCam, out HelloResult result, out ushort session, out uint ackNonce))
                                OnAck(ackCam, result, session, ackNonce, t3, ref helloStart, ref nextHello, _from as IPEndPoint);
                            else if (_clock.OnPong(_in, n, t3)) Interlocked.Increment(ref _pongs);
                        }
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException e) { Interlocked.Increment(ref _errors); _lastError = e.SocketErrorCode.ToString(); Thread.Sleep(5); }
            }
        }

        /// <summary>새 인사 시작: 새 난수(Nonce) → 예전 인사의 늦은 답장은 버려진다</summary>
        void NewHello(double now, ref double helloStart, ref double nextHello)
        {
            uint nonce;
            lock (_rand) nonce = (uint)_rand.Next(1, int.MaxValue);
            _nonce = nonce;
            helloStart = now; nextHello = now;
            _link = (int)LinkState.Hello;
            Interlocked.Increment(ref _helloCount);
        }

        /// <summary>노트북 답장 (전송 스레드)</summary>
        void OnAck(byte cam, HelloResult result, ushort session, uint nonce, double now, ref double helloStart, ref double nextHello, IPEndPoint from)
        {
            if (_roomMode && _laptop == null)
            {
                // 방 코드로 찾는 중: 승인한 노트북만 내 노트북. 다른 노트북의 거절은 무시 (같은 와이파이에 부스가 둘)
                if (nonce != _nonce || from == null) return;
                if (result != HelloResult.Ok)
                {
                    if (result == HelloResult.CamInUse || result == HelloResult.BadCam) { _rejected = (int)result; _link = (int)LinkState.Rejected; }
                    return;
                }
                _laptop = new IPEndPoint(from.Address, Port);
                _host = from.Address.ToString();        // 영상(VideoSender)도 이 주소로
                Debug.Log($"[PoseSender] 방 {_room:D6}의 노트북 찾음 → {_host}");
            }
            int link = _link;
            if (result == HelloResult.SessionEnded)
            {
                // 노트북이 다시 켜져서 이 폰을 모름 → 같은 주소·번호로 다시 인사. 시계도 새로 맞춘다
                if (link == (int)LinkState.Joined)
                {
                    _clock.Reset();
                    NewHello(now, ref helloStart, ref nextHello);
                    Debug.Log("[PoseSender] 노트북이 다시 켜짐 → 다시 인사");
                }
                return;
            }
            if (link != (int)LinkState.Hello && link != (int)LinkState.NotFound) return;
            if (nonce != _nonce) return;                // 예전 인사의 늦은 답장
            if (result == HelloResult.Ok)
            {
                _session = session;
                if (cam >= 1 && cam <= MaxCam) _cam = cam;   // 노트북이 확정한 번호
                _link = (int)LinkState.Joined;
                Debug.Log($"[PoseSender] 인사 승인 · 카메라 {_cam} · 세션 {session}");
            }
            else
            {
                _rejected = (int)result;
                _link = (int)LinkState.Rejected;        // 멈춤: 사용자가 번호를 고쳐서 다시 시작
                Debug.Log($"[PoseSender] 인사 거절: {Hello.Message(result)}");
            }
        }

        bool SendBytes(Socket sock, byte[] b, int n)
        {
            var to = _laptop;
            if (to == null) return false;               // 방 코드로 아직 찾는 중
            try { sock.SendTo(b, n, SocketFlags.None, to); return true; }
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
            _frame.Session = _session;             // 인사 승인 때 노트북이 준 세션 번호 (결정 0012)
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
            GUI.Label(new Rect(x, y + 74, 230, 60), "확인 번호", label);
            _code = GUI.TextField(new Rect(x + 230, y + 74, 200, 64), _code, 9, field);
            GUI.Label(new Rect(x + 450, y + 74, w - 450, 60), "노트북 화면의 4자리", label);
            for (int c = 1; c <= MaxCam; c++)
            {
                string name = c + " " + CamName(c).Replace("쪽 ", "");    // 1 정면 · 2 왼뒤 · 3 오른뒤 · 4 오른앞 (한 줄에 들어가게)
                var s = new GUIStyle(btn);
                if (_cam == c) s.normal.textColor = Color.green;
                if (GUI.Button(new Rect(x + (c - 1) * (w / MaxCam), y + 148, w / MaxCam - 8, 70), name, s)) _cam = c;
            }
            GUI.enabled = true;
            var qrBtn = new GUIStyle(btn);
            if (_scanning) qrBtn.normal.textColor = Color.cyan;
            if (GUI.Button(new Rect(x, y + 228, w * 0.36f, 70), _scanning ? "■ QR 멈춤" : "QR 읽기", qrBtn))
                ScanQr(!_scanning);
            if (GUI.Button(new Rect(x + w * 0.36f + 8, y + 228, w * 0.64f - 8, 70), _running ? "■ 보내기 멈춤" : "▶ 노트북으로 보내기 시작", btn))
            {
                if (_running) Stop(); else Begin();
            }

            var link = Link;
            string status = _scanning || (!_running && _qrMsg.Length > 0) ? _qrMsg :
                !_running ? (_lastError.Length > 0 ? "오류: " + _lastError : $"멈춤 · 포트 {Port}") :
                link == LinkState.Hello ? "노트북에 인사하는 중…" :
                link == LinkState.NotFound ? "노트북을 찾지 못함 · 주소·와이파이 확인 (계속 찾는 중)" :
                link == LinkState.Rejected ? "거절: " + RejectMessage :
                $"승인 · 세션 {_session} · 보냄 {_sent}개 · {_sendFps:F0}fps · " +
                (_clock.Synced ? $"시계 맞춤 ±{_clock.ErrorMs:F1}ms · 왕복 {_clock.Rtt * 1000:F0}ms" : $"시계 맞추는 중 (답 {_pongs})") +
                (_errors > 0 ? $" · 오류 {_errors} {_lastError}" : "") +
                (_noLens > 0 ? $" · 렌즈 값 기다리며 안 보냄 {_noLens}" : "") +
                (Paused ? $" · 카메라 Off(06 화면)라 안 보냄 {_paused}" : "");
            GUI.Label(new Rect(x, y + 304, w, 60), status, label);
        }
    }
}
