// 폰 → 노트북 UDP 수신기 (포트 9870, 결정 0004) — Unity와 무관한 순수 C# (테스트·재사용용)
//
// 하는 일
//   1) Ping이 오면 받은 스레드에서 바로 Pong을 돌려준다 (ClockSync). 계산은 폰이 한다
//   2) Frame2D(709바이트)가 오면 카메라별로 "가장 최근 프레임 하나"만 남긴다 (밀린 것·순서가 뒤바뀐 것은 버림)
//   3) 카메라별 상태를 1초마다 계산한다: fps · 빠진 프레임 · 시계 오차 · 지연(찍음 → 노트북 도착)
// 메인 스레드는 TryTake로 새 프레임을, GetStatus로 상태를 가져간다. 둘 다 메모리를 새로 잡지 않는다.
//
// 노트북 시계 = LaptopClock.Now (단조 시계, 초). Frame2D.Time과 비교하는 모든 곳이 이 시계를 쓴다.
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

        /// <summary>0이 아니면 이 세션 코드의 프레임만 받는다 (QR 단계에서 넣는다)</summary>
        public volatile ushort Session;

        public volatile string Status = "대기";
        public bool Running => running;
        public int Port { get; private set; }

        /// <summary>형식이 다른 패킷 수 (버전이 다른 폰 앱 등)</summary>
        public int Unknown => unknown;
        public int WrongSession => wrongSession;
        public int Errors => errors;

        sealed class Cam
        {
            public readonly Frame2D Latest = new Frame2D();
            public bool HasNew, HasSeq;
            public uint LastSeq;
            public int OldInARow;
            public IPAddress Addr;
            public string AddrText = "";
            public double LastRecv;
            // 1초 창
            public int WinFrames, WinLat, WinLost;
            public double WinLatSum, WinLatMin, WinProcSum;
            public PhoneCamStatus S;
        }

        readonly Cam[] cams = new Cam[MaxCams];
        readonly object gate = new object();
        Socket sock;
        Thread thread;
        volatile bool running;
        int unknown, wrongSession, errors;
        double winStart;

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
                unknown = wrongSession = errors = 0;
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
            if (!running && sock == null) return;
            running = false;
            if (sock != null) sock.Close();
            sock = null;
            if (thread != null && thread != Thread.CurrentThread) thread.Join(500);
            thread = null;
            Status = "정지";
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

        public void GetStatus(int cam, ref PhoneCamStatus s)
        {
            if ((uint)cam >= MaxCams) { s = default(PhoneCamStatus); return; }
            var c = cams[cam];
            lock (gate)
            {
                s = c.S;
                s.Address = c.AddrText;
                s.SilentSec = c.S.Seen ? (float)(LaptopClock.Now - c.LastRecv) : 0f;
            }
        }

        // ---- 받는 스레드 ----

        void Loop()
        {
            var buf = new byte[2048];
            var pong = new byte[ClockSync.PongSize];
            var frame = new Frame2D();
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            var s = sock;
            while (running)
            {
                try
                {
                    if (!s.Poll(100000, SelectMode.SelectRead)) { Tick(LaptopClock.Now); continue; }
                    int n = s.ReceiveFrom(buf, 0, buf.Length, SocketFlags.None, ref from);
                    double t1 = LaptopClock.Now;
                    if (ClockSync.IsPing(buf, n))
                    {
                        ClockSync.WritePong(buf, pong, t1, LaptopClock.Now);
                        s.SendTo(pong, 0, ClockSync.PongSize, SocketFlags.None, from);
                        OnPing(buf, t1, from);
                    }
                    else if (Frame2DCodec.TryDecode(buf, n, frame)) OnFrame(frame, t1, from);
                    else Interlocked.Increment(ref unknown);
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
            if (want != 0 && f.Session != want) { Interlocked.Increment(ref wrongSession); return; }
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
                c.Latest.CopyFrom(f);
                c.HasNew = true;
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
                Status = any ? "받는 중" : "포트 " + Port + "에서 기다리는 중";
            }
        }

        static void Clear(Cam c)
        {
            c.HasNew = c.HasSeq = false;
            c.LastSeq = 0; c.OldInARow = 0;
            c.Addr = null; c.AddrText = "";
            c.LastRecv = 0;
            c.WinFrames = c.WinLat = c.WinLost = 0; c.WinLatSum = c.WinLatMin = c.WinProcSum = 0;
            c.S = default(PhoneCamStatus);
            c.S.LatencyAvgMs = c.S.LatencyMinMs = -1f;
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
