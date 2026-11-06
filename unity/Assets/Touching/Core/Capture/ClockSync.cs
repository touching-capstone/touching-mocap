// 폰 시계 → 노트북 시계 맞추기 (NTP 방식). 폰 → 노트북 같은 UDP 포트로 주고받는다.
//
// 패킷 (리틀 엔디언)
//   Ping  폰 → 노트북  12바이트: [0]'C'(0x43) [1]Version [2]Kind=0 [3]Cam [4..11] t0 double (폰 시계, 보낸 시각)
//   Pong  노트북 → 폰  28바이트: Ping 12바이트 그대로 + Kind=1 + [12..19] t1 (노트북 받은 시각) + [20..27] t2 (노트북 보낸 시각)
// 폰은 Pong을 받은 시각 t3로 계산한다:
//   왕복 = (t3 - t0) - (t2 - t1),  차이 = ((t1 - t0) + (t2 - t3)) / 2,  노트북 시각 = 폰 시각 + 차이
// 왕복이 가장 짧았던 샘플이 가장 정확하다 → 최근 Window개 중 왕복이 가장 짧은 것을 쓴다.
// 시계는 둘 다 단조 시계(초)를 쓴다 (Stopwatch 등). 시스템 시각은 중간에 바뀔 수 있어서 쓰지 않는다.
namespace Touching.Core
{
    public sealed class ClockSync
    {
        public const byte Magic = 0x43;
        public const byte Version = 1;
        public const int PingSize = 12, PongSize = 28;
        const byte KindPing = 0, KindPong = 1;

        /// <summary>몇 개의 최근 샘플 중에서 고를지 (1초에 4번 보내면 약 4초)</summary>
        public const int Window = 16;

        readonly double[] offsets = new double[Window];
        readonly double[] rtts = new double[Window];
        int count, next;

        /// <summary>노트북 시각 = 폰 시각 + Offset (초)</summary>
        public double Offset { get; private set; }

        /// <summary>지금 쓰는 샘플의 왕복 시간 (초). 오차는 많아야 이것의 절반</summary>
        public double Rtt { get; private set; } = double.PositiveInfinity;

        public bool Synced => count > 0;

        /// <summary>오차 추정 (ms) — Frame2D.ClockErrMs에 넣는다</summary>
        public float ErrorMs => Synced ? (float)(Rtt * 500.0) : 0f;

        public double ToServer(double localTime) => localTime + Offset;

        // ---- 폰 쪽 ----

        public static void WritePing(byte[] b, byte cam, double t0)
        {
            if (b.Length < PingSize) throw new System.ArgumentException("버퍼가 작습니다");
            b[0] = Magic; b[1] = Version; b[2] = KindPing; b[3] = cam;
            Bin.PutF64(b, 4, t0);
        }

        /// <summary>Pong을 받았을 때 호출. t3 = 받은 시각 (폰 시계). Pong이 아니면 false</summary>
        public bool OnPong(byte[] b, int length, double t3)
        {
            if (b == null || length < PongSize || b[0] != Magic || b[1] != Version || b[2] != KindPong) return false;
            double t0 = Bin.GetF64(b, 4), t1 = Bin.GetF64(b, 12), t2 = Bin.GetF64(b, 20);
            double rtt = (t3 - t0) - (t2 - t1);
            if (rtt < 0 || rtt > 1.0) return false; // 이상한 샘플 버림
            offsets[next] = ((t1 - t0) + (t2 - t3)) * 0.5;
            rtts[next] = rtt;
            next = (next + 1) % Window;
            if (count < Window) count++;
            int best = 0;
            for (int i = 1; i < count; i++) if (rtts[i] < rtts[best]) best = i;
            Offset = offsets[best];
            Rtt = rtts[best];
            return true;
        }

        public void Reset() { count = 0; next = 0; Offset = 0; Rtt = double.PositiveInfinity; }

        // ---- 노트북 쪽 ----

        public static bool IsPing(byte[] b, int length) =>
            b != null && length >= PingSize && b[0] == Magic && b[1] == Version && b[2] == KindPing;

        /// <summary>Ping을 받은 그 자리에서 Pong을 만든다. t1 = 받은 시각, t2 = 보내기 직전 시각 (노트북 시계)</summary>
        public static void WritePong(byte[] ping, byte[] pong, double t1, double t2)
        {
            if (pong.Length < PongSize) throw new System.ArgumentException("버퍼가 작습니다");
            System.Array.Copy(ping, pong, PingSize);
            pong[2] = KindPong;
            Bin.PutF64(pong, 12, t1);
            Bin.PutF64(pong, 20, t2);
        }

        public static byte CamOf(byte[] ping) => ping[3];
    }
}
