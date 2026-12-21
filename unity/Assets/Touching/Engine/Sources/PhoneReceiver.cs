// 폰 → 노트북 UDP 수신기 (포트 9870, 결정 0004) — Unity와 무관한 순수 C# (테스트·재사용용)
//
// 하는 일
//   1) Ping이 오면 받은 스레드에서 바로 Pong을 돌려준다 (ClockSync). 계산은 폰이 한다
//   2) Frame2D(709바이트)가 오면 카메라별로 "가장 최근 프레임 하나"만 남긴다 (밀린 것·순서가 뒤바뀐 것은 버림)
//   3) 카메라별 상태를 1초마다 계산한다: fps · 빠진 프레임 · 시계 오차 · 지연(찍음 → 노트북 도착)
// 메인 스레드는 TryTake로 새 프레임을, GetStatus로 상태를 가져간다. 둘 다 메모리를 새로 잡지 않는다.
//   TryTake는 3D 계산(PhoneMocap) 하나만 쓴다 (가져가면 "새 프레임" 표시가 지워짐). 화면에 그리기만 할 때는 TryPeek (#143)
//
// 노트북 시계 = LaptopClock.Now (단조 시계, 초). Frame2D.Time과 비교하는 모든 곳이 이 시계를 쓴다.
//
// 녹화·다시 틀기 (#117)
//   StartRecording(경로): 받은 패킷을 그대로 파일(.tmr)에 적는다 (PhoneRecording.cs). 받기는 그대로 계속된다
//   StartReplay(경로):    소켓 대신 녹화 파일을 녹화 때와 같은 간격으로 읽어 같은 길(OnPing·OnFrame)로 넣는다
//   다시 틀 때는 시계도 녹화 때의 시계로 흐른다 → Frame2D.Time과 비교할 때는 LaptopClock.Now 대신 receiver.Now를 쓴다
//
// 폰 연결 인사 (HELLO, #116 · 결정 0012)
//   SetConfirmCode("1234")를 부르면 "인사 필수"가 된다: 그 확인 번호로 인사한 폰의 Ping·Frame2D만 받는다.
//   부르지 않으면(기본) 지금까지처럼 인사 없이 다 받는다 (예전 폰 앱 · 다시 틀기 · 개발용)
//   카메라 번호 하나는 폰 하나(주소+포트)가 차지한다. 그 폰이 OwnerHoldSec 동안 조용하면 다른 폰이 가져갈 수 있다
using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Touching.Core;

namespace Touching.Sources
{
    /// <summary>노트북 시계 (초). 시스템 시각은 중간에 바뀔 수 있어서 쓰지 않는다</summary>
    public static class LaptopClock
    {
        public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    }

    /// <summary>카메라 1대의 상태 (보기용). GetStatus가 채워 준다</summary>
    public struct PhoneCamStatus
    {
        /// <summary>한 번이라도 패킷(Ping 포함)이 왔는가</summary>
        public bool Seen;
        /// <summary>마지막 패킷을 받은 지 몇 초 지났나</summary>
        public float SilentSec;
        /// <summary>폰 주소 (바뀔 때만 새로 만든다)</summary>
        public string Address;
        /// <summary>최근 1초에 받은 프레임 수</summary>
        public float Fps;
        /// <summary>빠진 프레임 수 (Seq가 건너뛴 만큼, 시작부터 누적)</summary>
        public uint Lost;
        /// <summary>최근 1초에 빠진 프레임 수. 계속 0이 아니면 와이파이가 나쁜 것, 누적만 크면 한 번 끊겼던 것</summary>
        public int LostLastSec;
        /// <summary>늦게 와서 버린 프레임 수 (누적)</summary>
        public uint Late;
        /// <summary>폰이 시계를 맞췄는가 (Frame2D.ClockSynced)</summary>
        public bool ClockSynced;
        /// <summary>폰이 알려 준 시계 오차 추정 (ms) = 왕복 시간의 절반</summary>
        public float ClockErrMs;
        /// <summary>폰 시계 → 노트북 시계 차이 (초, 대략). Ping의 (받은 시각 − 보낸 시각)이라 가는 길 시간만큼 크게 나온다</summary>
        public double ClockOffsetSec;
        /// <summary>최근 1초 지연 (ms): 찍은 시각 → 노트북 도착. 시계를 맞춘 뒤에만 의미가 있다 (아니면 -1)</summary>
        public float LatencyAvgMs, LatencyMinMs;
        /// <summary>폰 처리 시간 (ms, RTMW 포함): 찍은 시각 → 보내기 직전. 최근 1초 평균이라 지연과 바로 비교할 수 있다 (지연 ≥ 폰 처리여야 정상)</summary>
        public float ProcessMs;
        public bool PersonFound;
        /// <summary>이 번호를 인사(HELLO)로 차지한 폰이 있는가</summary>
        public bool HelloOk;
        public int Width, Height;
        public float Fx;

        /// <summary>왕복 시간 (ms). 폰은 오차를 왕복의 절반으로 보낸다</summary>
        public float RttMs => ClockErrMs * 2f;
    }

    public sealed class PhoneReceiver : IDisposable
    {
        public const int DefaultPort = 9870;
        /// <summary>카메라 번호 0~7을 받는다 (폰 앱은 1~3을 쓴다)</summary>
        public const int MaxCams = 8;

        /// <summary>순서가 뒤바뀐 프레임이 이만큼 연속으로 오면 폰이 다시 시작한 것으로 본다</summary>
        const int RestartAfterOld = 30;

        /// <summary>번호를 차지한 폰이 이 시간(초) 넘게 조용하면 다른 폰이 그 번호로 인사할 수 있다</summary>
        public const double OwnerHoldSec = 2.0;
        /// <summary>1초에 이만큼까지만 틀린 인사에 답한다 (확인 번호를 마구 넣어 보는 것 막기)</summary>
        const int MaxBadHelloPerSec = 5;
        /// <summary>인사 안 한 폰에게 "다시 인사하세요" 답장을 보내는 최소 간격 (초)</summary>
        const double RejectAckEverySec = 0.3;

        /// <summary>
        /// 0이 아니면 이 세션 번호의 프레임만 받는다. 인사 답장에 실어 폰에게 알려 준다.
        /// 인사 필수인데 0이면 SetConfirmCode가 난수로 정한다
        /// </summary>
        public volatile ushort Session;

        /// <summary>0이 아니면 인사의 방 번호가 이것과 같아야 한다 (방 코드 단계 #120)</summary>
        public volatile uint Room;

        /// <summary>인사(HELLO)를 한 폰만 받는가</summary>
        public bool HelloRequired => confirmCode >= 0;

        /// <summary>
        /// 확인 번호를 정한다 → 인사 필수. null·빈 문자열이면 인사 없이 받는다(기본).
        /// 번호를 바꿔도 이미 붙은 폰은 그대로 둔다 (새로 붙는 폰만 새 번호). 숫자가 아니면 false
        /// </summary>
        public bool SetConfirmCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) { confirmCode = -1; return true; }
            if (!Hello.TryParseCode(code, out uint v)) return false;
            if (Session == 0)
            {
                var b = new byte[2];
                using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
                    do rng.GetBytes(b); while (b[0] == 0 && b[1] == 0);
                Session = (ushort)(b[0] | (b[1] << 8));
            }
            confirmCode = (int)v;
            return true;
        }

        public volatile string Status = "대기";
        public bool Running => running;
        public int Port { get; private set; }

        /// <summary>
        /// Frame2D.Time과 같은 시계의 "지금" (초). 실시간이면 LaptopClock.Now, 다시 틀 때는 녹화 때의 시계.
        /// 프레임을 시간으로 묶거나 지연을 잴 때 이 값을 쓴다
        /// </summary>
        public double Now => replaying ? replayT0 + (LaptopClock.Now - replayR0) * replaySpeed : LaptopClock.Now;

        public bool Recording { get { var w = writer; return w != null && w.IsOpen; } }
        public string RecordingPath { get { var w = writer; return w != null ? w.Summary.Path : ""; } }
        public double RecordingSeconds { get { var w = writer; return w != null ? w.Seconds : 0; } }
        public long RecordedPackets { get { var w = writer; return w != null ? w.Packets : 0; } }
        public int RecordedFrames(int cam) { var w = writer; return w != null ? w.Frames(cam) : 0; }

        public bool Replaying => replaying;
        public string ReplayPath { get; private set; } = "";
        /// <summary>다시 틀기에서 지금 위치 (초, 녹화 시작부터)</summary>
        public double ReplaySeconds => replaying ? Math.Max(0, Now - replayT0) : 0;
        /// <summary>다시 틀기를 처음부터 다시 시작한 횟수</summary>
        public int ReplayLoops => replayLoops;

        /// <summary>형식이 다른 패킷 수 (버전이 다른 폰 앱 등)</summary>
        public int Unknown => unknown;
        public int WrongSession => wrongSession;
        /// <summary>거절한 인사 수 (확인 번호 틀림 · 번호 겹침 등)</summary>
        public int HelloRejected => helloRejected;
        /// <summary>인사를 안 한 폰이 보내서 버린 패킷 수 (인사 필수일 때)</summary>
        public int NotHello => notHello;
        public int Errors => errors;
        /// <summary>렌즈 값(fx, fy)이 0이라 버린 프레임 수 (폰이 렌즈 값을 읽기 전에 보낸 것. 쓰면 0으로 나눠 3D가 깨진다)</summary>
        public int BadLens => badLens;

        sealed class Cam
        {
            public readonly Frame2D Latest = new Frame2D();
            public bool HasNew, HasSeq, HasLatest;
            public uint LastSeq;
            public int OldInARow;
            public IPAddress Addr;
            public string AddrText = "";
            public IPAddress OwnerAddr;      // 인사로 이 번호를 차지한 폰
            public int OwnerPort;
            public double LastRecv;
            // 1초 창
            public int WinFrames, WinLat, WinLost;
            public double WinLatSum, WinLatMin, WinProcSum;
            public PhoneCamStatus S;
            // 미리보기용: 폰이 놓인 방향 (0 그대로 · 1 · 2 · 3 = 90°씩 돌림). 사람 몸통 방향으로 추정한다
            public int Turn, TurnCandidate, TurnVotes;
            public bool HasTurn;
            public uint TurnSeq;
        }

        readonly Cam[] cams = new Cam[MaxCams];
        readonly object gate = new object();
        Socket sock;
        Thread thread;
        volatile bool running;
        int unknown, wrongSession, errors, helloRejected, notHello, badLens;
        volatile int confirmCode = -1;       // -1 = 인사 없이 받음
        int badHelloInWin;
        double lastRejectAck;
        double winStart;
        volatile PhoneRecordingWriter writer;
        volatile bool replaying;
        double replayT0, replayR0, replaySpeed = 1.0;
        bool replayLoop;
        int replayLoops;

        public PhoneReceiver()
        {
            for (int i = 0; i < MaxCams; i++) cams[i] = new Cam();
        }

        /// <summary>포트를 열고 받기 시작한다. 포트를 다른 프로그램이 쓰고 있으면 false (Status에 이유)</summary>
        public bool Start(int port = DefaultPort)
        {
            Dispose();
            try
            {
                sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                sock.ReceiveBufferSize = 1 << 18;
                IgnoreWindowsUdpReset(sock);
                sock.Bind(new IPEndPoint(IPAddress.Any, port));
            }
            catch (SocketException e)
            {
                Status = e.SocketErrorCode == SocketError.AddressAlreadyInUse
                    ? "포트 " + port + "을 다른 프로그램이 쓰고 있음 (다른 수신기를 끄기)"
                    : "포트를 열지 못함: " + e.SocketErrorCode;
                if (sock != null) sock.Close();
                sock = null;
                return false;
            }
            Port = port;
            lock (gate)
            {
                for (int i = 0; i < MaxCams; i++) Clear(cams[i]);
                unknown = wrongSession = errors = helloRejected = notHello = badLens = 0;
                winStart = LaptopClock.Now;
            }
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "PhoneReceiver" };
            thread.Start();
            Status = "포트 " + port + "에서 기다리는 중";
            return true;
        }

        public void Dispose()
        {
            StopRecording();
            if (!running && sock == null && thread == null) return;
            running = false;
            if (sock != null) sock.Close();
            sock = null;
            if (thread != null && thread != Thread.CurrentThread) thread.Join(500);
            thread = null;
            replaying = false;
            lock (gate) { for (int i = 0; i < MaxCams; i++) cams[i].HasLatest = false; }   // 멈춘 뒤에는 TryPeek가 옛 프레임을 주지 않게
            Status = "정지";
        }

        // ---- 녹화 ----

        /// <summary>
        /// 지금부터 받는 패킷을 path(.tmr)에 적는다. 같은 이름의 파일이 있으면 덮어쓰지 않고 false.
        /// 받기는 그대로 계속된다. 디스크 쓰기는 받는 스레드에서 Pong을 보낸 뒤에 한다 (시계 맞추기에 영향 없음)
        /// </summary>
        public bool StartRecording(string path, string label = "", string note = "")
        {
            if (Recording) return false;
            if (replaying) { Status = "다시 트는 중에는 녹화하지 않음"; return false; }
            try
            {
                writer = new PhoneRecordingWriter(path, LaptopClock.Now, label, note);
                return true;
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                Status = "녹화 파일을 만들지 못함: " + e.Message;
                writer = null;
                return false;
            }
        }

        /// <summary>녹화를 끝내고 요약을 돌려준다 (옆에 .json도 쓴다). 녹화 중이 아니면 null</summary>
        public PhoneRecordingSummary StopRecording()
        {
            var w = writer;
            if (w == null) return null;
            writer = null;
            return w.Close();
        }

        // ---- 다시 틀기 ----

        /// <summary>
        /// 포트를 여는 대신 녹화 파일을 튼다. 녹화 때와 같은 간격(× speed)으로 패킷을 넣는다.
        /// 파일이 없거나 형식이 다르면 false (Status에 이유)
        /// </summary>
        public bool StartReplay(string path, bool loop = true, double speed = 1.0)
        {
            Dispose();
            PhoneRecordingReader reader;
            try { reader = new PhoneRecordingReader(path); }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                Status = "녹화 파일을 열지 못함: " + e.Message;
                return false;
            }
            ReplayPath = path;
            replayLoop = loop;
            replaySpeed = speed > 0.01 ? speed : 1.0;
            replayLoops = 0;
            replayT0 = reader.StartClock;
            replayR0 = LaptopClock.Now;
            Port = 0;
            lock (gate)
            {
                for (int i = 0; i < MaxCams; i++) Clear(cams[i]);
                unknown = wrongSession = errors = helloRejected = notHello = badLens = 0;
                winStart = replayT0;
            }
            replaying = true;
            running = true;
            thread = new Thread(() => ReplayLoop(reader)) { IsBackground = true, Name = "PhoneReceiver(replay)" };
            thread.Start();
            Status = "다시 트는 중";
            return true;
        }

        void ReplayLoop(PhoneRecordingReader reader)
        {
            var buf = new byte[PhoneRecordingFormat.MaxPacket];
            var from = new IPEndPoint(IPAddress.Any, 0);
            try
            {
                while (running)
                {
                    if (!reader.Next(out double t, out uint ip, out int port, buf, out int n))
                    {
                        if (!replayLoop) { Status = "다시 틀기 끝"; break; }
                        // 처음으로: 프레임 번호가 다시 작아지므로 "늦은 프레임"으로 버리지 않게 번호 기억을 지운다
                        string path = reader.Path;
                        reader.Dispose();
                        reader = new PhoneRecordingReader(path);
                        lock (gate)
                        {
                            for (int i = 0; i < MaxCams; i++) { cams[i].HasSeq = false; cams[i].OldInARow = 0; }
                            winStart = reader.StartClock;
                        }
                        replayT0 = reader.StartClock;
                        replayR0 = LaptopClock.Now;
                        replayLoops++;
                        continue;
                    }
                    // 녹화 때 받은 시각이 될 때까지 기다린다
                    while (running)
                    {
                        double wait = (t - replayT0) / replaySpeed - (LaptopClock.Now - replayR0);
                        if (wait <= 0) break;
                        Thread.Sleep(wait > 0.02 ? 10 : 1);
                    }
                    if (!running) break;
                    from.Address = new IPAddress(ip);
                    from.Port = port;
                    Handle(buf, n, t, from, null, null);
                    Tick(t);
                }
            }
            catch (Exception e) when (e is System.IO.IOException || e is System.IO.InvalidDataException)
            {
                Status = "녹화 파일을 읽다가 멈춤: " + e.Message;
            }
            finally { reader.Dispose(); }
        }

        /// <summary>이 카메라의 새 프레임이 있으면 into에 복사한다 (가장 최근 것 하나, 밀린 것은 이미 버려짐)</summary>
        public bool TryTake(int cam, Frame2D into)
        {
            if ((uint)cam >= MaxCams) return false;
            var c = cams[cam];
            lock (gate)
            {
                if (!c.HasNew) return false;
                c.HasNew = false;
                into.CopyFrom(c.Latest);
                return true;
            }
        }

        /// <summary>
        /// 이 카메라의 가장 최근 프레임을 into에 복사만 한다 ("새 프레임" 표시는 그대로 → TryTake가 놓치지 않는다).
        /// 화면에 2D 관절을 그릴 때처럼 보기만 하는 곳에서 쓴다 (#143). 같은 프레임이 여러 번 나올 수 있다 (Seq로 구분).
        /// 아직 받은 프레임이 없으면 false
        /// </summary>
        public bool TryPeek(int cam, Frame2D into)
        {
            if ((uint)cam >= MaxCams) return false;
            var c = cams[cam];
            lock (gate)
            {
                if (!c.HasLatest) return false;
                into.CopyFrom(c.Latest);
                if (PeekUpright)
                {
                    UpdateTurn(c, into);
                    Upright(into, c.Turn);
                }
                return true;
            }
        }

        /// <summary>TryPeek와 같지만 돌리지 않고 폰이 보낸 좌표 그대로 준다 (센서 기준)</summary>
        public bool TryPeekRaw(int cam, Frame2D into)
        {
            if ((uint)cam >= MaxCams) return false;
            var c = cams[cam];
            lock (gate)
            {
                if (!c.HasLatest) return false;
                into.CopyFrom(c.Latest);
                return true;
            }
        }

        /// <summary>
        /// TryPeek가 주는 2D를 "사람이 서 있는 방향이 위"가 되게 90° 단위로 돌려서 준다 (기본 켬).
        /// 폰은 관절을 늘 센서 기준(가로 1920×1440)으로 보내고 폰이 놓인 방향은 패킷에 없다 → 세로로 세운 폰은 미리보기에서 사람이 누워 보인다.
        /// 3D 계산(TryTake)과 녹화에는 영향이 없다. 보기만 하는 화면용
        /// </summary>
        public bool PeekUpright = true;

        /// <summary>이 카메라를 미리보기에서 몇 번 돌려 보여 주는가 (0~3, 한 번 = 시계 방향 90°). PeekUpright가 꺼져 있어도 추정값은 TryPeek 때 갱신된다</summary>
        public int PreviewTurn(int cam) => (uint)cam < MaxCams ? cams[cam].Turn : 0;

        const int LSh = 5, RSh = 6, LHip = 11, RHip = 12;   // COCO 몸 17점
        const float TurnMinScore = 0.3f;
        const int TurnVotesToSwitch = 12;                    // 같은 방향이 이만큼 이어져야 바꾼다 (허리를 숙이거나 눕는 동작에 흔들리지 않게)

        // 몸통(어깨 가운데 → 골반 가운데)이 화면 아래를 향하도록 돌리는 횟수를 정한다. gate 안에서 부른다
        static void UpdateTurn(Cam c, Frame2D f)
        {
            if (c.HasTurn && f.Seq == c.TurnSeq) return;     // 같은 프레임을 여러 번 보는 것은 한 표
            c.TurnSeq = f.Seq;
            var k = f.Kp;
            if (!f.PersonFound || k[LSh * 3 + 2] < TurnMinScore || k[RSh * 3 + 2] < TurnMinScore
                || k[LHip * 3 + 2] < TurnMinScore || k[RHip * 3 + 2] < TurnMinScore) return;
            float dx = (k[LHip * 3] + k[RHip * 3]) * 0.5f - (k[LSh * 3] + k[RSh * 3]) * 0.5f;
            float dy = (k[LHip * 3 + 1] + k[RHip * 3 + 1]) * 0.5f - (k[LSh * 3 + 1] + k[RSh * 3 + 1]) * 0.5f;
            float ax = dx < 0 ? -dx : dx, ay = dy < 0 ? -dy : dy;
            int want;
            if (ay >= ax * 1.5f) want = dy > 0 ? 0 : 2;       // 이미 서 있음 / 거꾸로
            else if (ax >= ay * 1.5f) want = dx > 0 ? 1 : 3;  // 몸통이 오른쪽 / 왼쪽을 향해 누움
            else return;                                      // 비스듬하면 판단하지 않는다
            if (!c.HasTurn) { c.Turn = want; c.HasTurn = true; c.TurnVotes = 0; return; }
            if (want == c.Turn) { c.TurnVotes = 0; return; }
            if (want != c.TurnCandidate) { c.TurnCandidate = want; c.TurnVotes = 1; return; }
            if (++c.TurnVotes >= TurnVotesToSwitch) { c.Turn = want; c.TurnVotes = 0; }
        }

        // 좌표(x 오른쪽, y 아래)를 turn번 돌린다. 1 = 오른쪽을 향하던 것이 아래를 향하게, 3 = 왼쪽을 향하던 것이 아래를 향하게, 2 = 뒤집기
        static void Upright(Frame2D f, int turn)
        {
            if (turn == 0) return;
            float w = f.Width, h = f.Height;
            var k = f.Kp;
            for (int i = 0; i < Frame2D.Keypoints; i++)
            {
                float x = k[i * 3], y = k[i * 3 + 1];
                if (turn == 1) { k[i * 3] = h - y; k[i * 3 + 1] = x; }
                else if (turn == 3) { k[i * 3] = y; k[i * 3 + 1] = w - x; }
                else { k[i * 3] = w - x; k[i * 3 + 1] = h - y; }
            }
            if (turn != 2)
            {
                int t = f.Width; f.Width = f.Height; f.Height = t;
                float fx = f.Fx; f.Fx = f.Fy; f.Fy = fx;
                float cx = f.Cx, cy = f.Cy;
                if (turn == 1) { f.Cx = h - cy; f.Cy = cx; } else { f.Cx = cy; f.Cy = w - cx; }
            }
            else { f.Cx = w - f.Cx; f.Cy = h - f.Cy; }
        }

        public void GetStatus(int cam, ref PhoneCamStatus s)
        {
            if ((uint)cam >= MaxCams) { s = default(PhoneCamStatus); return; }
            var c = cams[cam];
            double now = Now;
            lock (gate)
            {
                s = c.S;
                s.Address = c.AddrText;
                s.SilentSec = c.S.Seen ? (float)Math.Max(0, now - c.LastRecv) : 0f;
            }
        }

        // ---- 받는 스레드 ----

        void Loop()
        {
            var buf = new byte[PhoneRecordingFormat.MaxPacket];
            var pong = new byte[Math.Max(ClockSync.PongSize, Hello.AckSize)];   // Pong과 인사 답장에 같이 쓴다
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            var s = sock;
            while (running)
            {
                try
                {
                    if (!s.Poll(100000, SelectMode.SelectRead)) { Tick(LaptopClock.Now); continue; }
                    int n = s.ReceiveFrom(buf, 0, buf.Length, SocketFlags.None, ref from);
                    double t1 = LaptopClock.Now;
                    Handle(buf, n, t1, (IPEndPoint)from, s, pong);
                    Tick(t1);
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException e)
                {
                    if (!running) break;
                    Interlocked.Increment(ref errors);
                    Status = "소켓 오류: " + e.SocketErrorCode;
                }
            }
        }

        readonly Frame2D decoded = new Frame2D();   // 받는 스레드(실시간 또는 다시 틀기) 하나만 쓴다

        /// <summary>패킷 하나를 처리한다. 실시간이면 reply로 Pong을 돌려주고, 다시 틀 때는 reply가 null</summary>
        void Handle(byte[] buf, int n, double t1, IPEndPoint from, Socket reply, byte[] pong)
        {
            bool known = true;
            bool strict = reply != null && HelloRequired;   // 다시 틀 때는 인사를 따지지 않는다
            if (ClockSync.IsPing(buf, n))
            {
                if (strict && !IsOwner(ClockSync.CamOf(buf), from)) { Reject(ClockSync.CamOf(buf), t1, from, reply, pong); return; }
                if (reply != null)
                {
                    ClockSync.WritePong(buf, pong, t1, LaptopClock.Now);
                    reply.SendTo(pong, 0, ClockSync.PongSize, SocketFlags.None, from);
                }
                OnPing(buf, t1, from);
            }
            else if (Frame2DCodec.TryDecode(buf, n, decoded))
            {
                if (strict && !IsOwner(decoded.Cam, from)) { Reject(decoded.Cam, t1, from, reply, pong); return; }
                OnFrame(decoded, t1, from);
            }
            else if (Hello.IsHello(buf, n))
            {
                if (reply != null) OnHello(buf, n, t1, from, reply, pong);
                return;                                     // 인사는 녹화하지 않는다 (확인 번호가 들어 있다)
            }
            else { Interlocked.Increment(ref unknown); known = false; }

            // 녹화: 아는 패킷만, 받은 그대로 (세션이 달라 버린 것·늦게 온 것도 적는다 — 나중에 분석할 수 있게)
            var w = writer;
            if (known && w != null) w.Write(t1, from, buf, n);
        }

        /// <summary>인사를 확인하고 답장한다: 확인 번호 → 방 번호 → 카메라 번호(범위·겹침) 순</summary>
        void OnHello(byte[] buf, int n, double t1, IPEndPoint from, Socket reply, byte[] ack)
        {
            HelloResult result;
            byte cam = buf[3];
            uint nonce = 0;
            if (!Hello.TryReadHello(buf, n, out cam, out uint room, out uint code, out nonce))
            {
                cam = buf[3];
                result = HelloResult.VersionMismatch;
            }
            else
            {
                int want = confirmCode;
                uint wantRoom = Room;
                if (want >= 0 && code != (uint)want) result = HelloResult.WrongCode;
                else if (wantRoom != 0 && room != wantRoom) result = HelloResult.WrongRoom;
                else if (cam == 0 || cam >= MaxCams) result = HelloResult.BadCam;
                else
                {
                    lock (gate)
                    {
                        var c = cams[cam];
                        bool mine = IsOwnerLocked(c, from);
                        bool held = c.OwnerAddr != null && !mine && t1 - c.LastRecv <= OwnerHoldSec;
                        if (held) result = HelloResult.CamInUse;
                        else
                        {
                            // 같은 폰이 번호를 바꿔서 다시 인사했으면 예전 번호를 놓는다
                            for (int i = 0; i < MaxCams; i++)
                                if (i != cam && IsOwnerLocked(cams[i], from)) { cams[i].OwnerAddr = null; cams[i].S.HelloOk = false; }
                            if (!mine)
                            {
                                // 다른 폰이 이어받음: 프레임 번호가 1부터 다시 오므로 번호 기억을 지운다
                                c.HasSeq = false; c.OldInARow = 0;
                                c.OwnerAddr = from.Address; c.OwnerPort = from.Port;
                            }
                            c.S.HelloOk = true;
                            Touch(c, t1, from);
                            result = HelloResult.Ok;
                        }
                    }
                }
            }
            if (result != HelloResult.Ok)
            {
                // 틀린 인사에는 1초에 몇 번만 답한다 (나머지는 조용히 버림)
                Interlocked.Increment(ref helloRejected);
                if (Interlocked.Increment(ref badHelloInWin) > MaxBadHelloPerSec) return;
            }
            Hello.WriteAck(ack, cam, result, result == HelloResult.Ok ? Session : (ushort)0, nonce);
            reply.SendTo(ack, 0, Hello.AckSize, SocketFlags.None, from);
        }

        bool IsOwner(int cam, IPEndPoint from)
        {
            if ((uint)cam >= MaxCams) return false;
            lock (gate) return IsOwnerLocked(cams[cam], from);
        }

        static bool IsOwnerLocked(Cam c, IPEndPoint from) =>
            c.OwnerAddr != null && c.OwnerPort == from.Port && c.OwnerAddr.Equals(from.Address);

        /// <summary>인사 안 한 폰의 패킷: 버리고, 가끔 "다시 인사하세요"(SessionEnded)라고 알려 준다 (노트북을 다시 켠 경우 폰이 스스로 다시 붙게)</summary>
        void Reject(int cam, double t1, IPEndPoint from, Socket reply, byte[] ack)
        {
            Interlocked.Increment(ref notHello);
            if (t1 - lastRejectAck < RejectAckEverySec) return;
            lastRejectAck = t1;
            Hello.WriteAck(ack, (byte)cam, HelloResult.SessionEnded, 0, 0);
            reply.SendTo(ack, 0, Hello.AckSize, SocketFlags.None, from);
        }

        void OnPing(byte[] ping, double t1, EndPoint from)
        {
            int k = ClockSync.CamOf(ping);
            if (k >= MaxCams) return;
            double t0 = BitConverter.Int64BitsToDouble(ReadI64(ping, 4));
            var c = cams[k];
            lock (gate)
            {
                Touch(c, t1, from);
                c.S.ClockOffsetSec = t1 - t0;
            }
        }

        void OnFrame(Frame2D f, double t1, EndPoint from)
        {
            if (f.Cam >= MaxCams) return;
            ushort want = Session;
            // 다시 트는 녹화는 찍을 때의 세션 번호를 갖고 있다 → 번호를 보지 않는다 (12/17: 확인 번호를 정한 뒤에는 비상용 녹화 재생이 전부 버려졌다)
            if (want != 0 && !replaying && f.Session != want) { Interlocked.Increment(ref wrongSession); return; }
            var c = cams[f.Cam];
            lock (gate)
            {
                Touch(c, t1, from);
                if (c.HasSeq && !Frame2DCodec.IsNewer(f.Seq, c.LastSeq))
                {
                    // 늦게 온 프레임은 버린다. 계속 이러면 폰이 다시 시작해서 번호가 1부터 다시 온 것
                    if (++c.OldInARow < RestartAfterOld) { c.S.Late++; return; }
                    c.HasSeq = false;
                }
                if (c.HasSeq)
                {
                    uint gap = f.Seq - c.LastSeq - 1;
                    if (gap < 100000) { c.S.Lost += gap; c.WinLost += (int)gap; }
                }
                c.OldInARow = 0;
                c.HasSeq = true;
                c.LastSeq = f.Seq;
                if (!(f.Fx > 0f && f.Fy > 0f)) { Interlocked.Increment(ref badLens); return; }   // 렌즈 값이 없는 프레임 (NaN도 여기서 걸림)
                c.Latest.CopyFrom(f);
                c.HasNew = c.HasLatest = true;
                c.WinFrames++;
                c.WinProcSum += f.ProcessMs;
                c.S.ClockSynced = f.ClockSynced;
                c.S.ClockErrMs = f.ClockErrMs;
                c.S.PersonFound = f.PersonFound;
                c.S.Width = f.Width; c.S.Height = f.Height; c.S.Fx = f.Fx;
                if (f.ClockSynced)
                {
                    double lat = (t1 - f.Time) * 1000.0;
                    if (lat > -1000 && lat < 10000)
                    {
                        c.WinLatSum += lat;
                        if (c.WinLat == 0 || lat < c.WinLatMin) c.WinLatMin = lat;
                        c.WinLat++;
                    }
                }
            }
        }

        void Touch(Cam c, double t, EndPoint from)
        {
            c.S.Seen = true;
            c.LastRecv = t;
            var a = ((IPEndPoint)from).Address;
            if (c.Addr == null || !c.Addr.Equals(a)) { c.Addr = a; c.AddrText = a.ToString(); }
        }

        /// <summary>1초마다 카메라별 fps·지연을 계산한다</summary>
        void Tick(double now)
        {
            double dt = now - winStart;
            if (dt < 1.0) return;
            lock (gate)
            {
                bool any = false;
                for (int i = 0; i < MaxCams; i++)
                {
                    var c = cams[i];
                    c.S.Fps = (float)(c.WinFrames / dt);
                    c.S.LostLastSec = c.WinLost;
                    if (c.WinFrames > 0) c.S.ProcessMs = (float)(c.WinProcSum / c.WinFrames);
                    if (c.WinLat > 0)
                    {
                        c.S.LatencyAvgMs = (float)(c.WinLatSum / c.WinLat);
                        c.S.LatencyMinMs = (float)c.WinLatMin;
                    }
                    else { c.S.LatencyAvgMs = -1f; c.S.LatencyMinMs = -1f; }
                    if (c.WinFrames > 0) any = true;
                    c.WinFrames = 0; c.WinLat = 0; c.WinLost = 0; c.WinLatSum = 0; c.WinLatMin = 0; c.WinProcSum = 0;
                }
                winStart = now;
                Interlocked.Exchange(ref badHelloInWin, 0);
                Status = any ? "받는 중" : "포트 " + Port + "에서 기다리는 중";
            }
        }

        static void Clear(Cam c)
        {
            c.HasNew = c.HasSeq = c.HasLatest = false;
            c.LastSeq = 0; c.OldInARow = 0;
            c.Addr = null; c.AddrText = "";
            c.OwnerAddr = null; c.OwnerPort = 0;
            c.LastRecv = 0;
            c.WinFrames = c.WinLat = c.WinLost = 0; c.WinLatSum = c.WinLatMin = c.WinProcSum = 0;
            c.S = default(PhoneCamStatus);
            c.S.LatencyAvgMs = c.S.LatencyMinMs = -1f;
            c.Turn = c.TurnCandidate = c.TurnVotes = 0; c.HasTurn = false; c.TurnSeq = 0;
        }

        static long ReadI64(byte[] b, int o)
        {
            ulong v = 0;
            for (int k = 0; k < 8; k++) v |= (ulong)b[o + k] << (8 * k);
            return (long)v;
        }

        /// <summary>
        /// Windows는 Pong을 보낸 폰이 꺼져 있으면 다음 받기에서 "연결 끊김" 오류를 낸다 (UDP인데도).
        /// 시연 PC가 Windows라 이 동작을 끈다. 다른 OS에서는 아무것도 하지 않는다.
        /// </summary>
        static void IgnoreWindowsUdpReset(Socket s)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            try { s.IOControl(unchecked((int)0x9800000C), new byte[] { 0 }, null); }
            catch (Exception) { }
        }
    }
}
