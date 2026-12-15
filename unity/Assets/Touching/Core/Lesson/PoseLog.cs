// 수업 기록 (결정 0023): 수업 내내 받은 자세를 파일 하나에 차례로 쌓는다. 순수 C#
//
// 기록하는 것은 관절 좌표뿐이다 (영상 아님). 사람마다 파일 하나 (내 동작 · 상대 동작).
// 체크포인트는 이 파일을 복사하지 않고 "몇 초부터 몇 초까지"만 가리킨다 → 볼 때 그 구간만 PoseTrack으로 읽는다.
//
// 파일 형식 "TPL1" (리틀 엔디언)
//   머리 16바이트: [0..3] 'T','P','L','1' · [4] PoseCodec.Version · [5] 0 · [6..7] 한 칸 크기 ushort · [8..15] 시작 시각 double (유닉스 초)
//   그 뒤 한 칸씩:  [0..3] 수업 시작부터의 시각 float (초) · [4..] PoseCodec 바이트 그대로 (Version 3 = 346, 옛 Version 2 = 280)
// 칸 크기가 같아서 "몇 번째 칸"으로 바로 찾아갈 수 있다 (시각은 뒤로 갈수록 커진다 → 이분 탐색)
using System;
using System.Collections.Generic;
using System.IO;

namespace Touching.Core
{
    public static class PoseLog
    {
        public const int HeaderSize = 16;
        public const int RecordSize = 4 + PoseCodec.Size;

        internal static void PutFloat(byte[] b, int o, float f) { var x = new FU { F = f }; for (int k = 0; k < 4; k++) b[o + k] = (byte)(x.U >> (8 * k)); }
        internal static float GetFloat(byte[] b, int o) { uint v = 0; for (int k = 0; k < 4; k++) v |= (uint)b[o + k] << (8 * k); var x = new FU { U = v }; return x.F; }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
        struct FU
        {
            [System.Runtime.InteropServices.FieldOffset(0)] public float F;
            [System.Runtime.InteropServices.FieldOffset(0)] public uint U;
        }

        /// <summary>두 자세를 섞는다 (w = 0이면 a, 1이면 b). 손은 둘 다 값이 있을 때만 섞고 아니면 가까운 쪽</summary>
        public static void Lerp(PoseFrame a, PoseFrame b, float w, PoseFrame into)
        {
            var near = w < 0.5f ? a : b;
            into.Seq = near.Seq;
            into.Time = a.Time + (b.Time - a.Time) * w;
            into.HeldMask = near.HeldMask;
            for (int i = 0; i < into.Xyz.Length; i++) into.Xyz[i] = a.Xyz[i] + (b.Xyz[i] - a.Xyz[i]) * w;
            into.HandMask = near.HandMask;
            for (int side = 0; side < 2; side++)
            {
                bool both = a.HasHand(side) && b.HasHand(side);
                for (int i = side * PoseFrame.HandFloats; i < (side + 1) * PoseFrame.HandFloats; i++)
                    into.Hands[i] = both ? a.Hands[i] + (b.Hands[i] - a.Hands[i]) * w : near.Hands[i];
            }
            LerpExtra(a, b, w, into);
        }

        /// <summary>발 방향 · 손가락 굽힘 섞기 (Version 3). 양쪽 다 값이 있을 때만 섞고 아니면 가까운 쪽</summary>
        public static void LerpExtra(PoseFrame a, PoseFrame b, float w, PoseFrame into)
        {
            var near = w < 0.5f ? a : b;
            into.FootMask = near.FootMask;
            into.FingerMask = near.FingerMask;
            for (int side = 0; side < 2; side++)
            {
                bool feet = a.HasFoot(side) && b.HasFoot(side), fingers = a.HasFingers(side) && b.HasFingers(side);
                for (int i = side * PoseFrame.FootFloats; i < (side + 1) * PoseFrame.FootFloats; i++)
                    into.Feet[i] = feet ? a.Feet[i] + (b.Feet[i] - a.Feet[i]) * w : near.Feet[i];
                for (int i = side * PoseFrame.Fingers5; i < (side + 1) * PoseFrame.Fingers5; i++)
                    into.Fingers[i] = fingers ? a.Fingers[i] + (b.Fingers[i] - a.Fingers[i]) * w : near.Fingers[i];
            }
        }
    }

    /// <summary>수업 기록 쓰기. 한 스레드에서만 쓴다. 다 쓰면 Dispose</summary>
    public sealed class PoseLogWriter : IDisposable
    {
        readonly Stream stream;
        readonly byte[] rec = new byte[PoseLog.RecordSize];
        readonly byte[] pose = new byte[PoseCodec.Size];
        float last = float.NegativeInfinity;

        public int Count { get; private set; }
        /// <summary>마지막으로 쓴 시각 (아직 없으면 0)</summary>
        public float LastTime => Count == 0 ? 0f : last;

        public PoseLogWriter(Stream stream, double startUnixSeconds)
        {
            this.stream = stream ?? throw new ArgumentNullException(nameof(stream));
            var h = new byte[PoseLog.HeaderSize];
            h[0] = (byte)'T'; h[1] = (byte)'P'; h[2] = (byte)'L'; h[3] = (byte)'1';
            h[4] = PoseCodec.Version;
            h[6] = (byte)(PoseLog.RecordSize & 0xFF); h[7] = (byte)(PoseLog.RecordSize >> 8);
            ulong bits = (ulong)BitConverter.DoubleToInt64Bits(startUnixSeconds);
            for (int k = 0; k < 8; k++) h[8 + k] = (byte)(bits >> (8 * k));
            stream.Write(h, 0, h.Length);
        }

        /// <summary>자세 하나를 쌓는다. 시각이 직전보다 앞서면 버린다 (false)</summary>
        public bool Append(float seconds, PoseFrame f)
        {
            if (f == null || float.IsNaN(seconds) || seconds < last) return false;
            PoseLog.PutFloat(rec, 0, seconds);
            PoseCodec.Encode(f, pose);
            Buffer.BlockCopy(pose, 0, rec, 4, pose.Length);
            stream.Write(rec, 0, rec.Length);
            last = seconds;
            Count++;
            return true;
        }

        public void Flush() => stream.Flush();
        public void Dispose() { stream.Flush(); stream.Dispose(); }
    }

    public static class PoseLogReader
    {
        /// <summary>
        /// 기록 파일에서 from ~ to 초 구간을 읽는다 (앞뒤로 한 칸씩 더 읽어 구간 끝에서도 섞을 수 있게 한다).
        /// 형식이 다르면 null. 트랙의 시각은 수업 시각 그대로다 (0부터 다시 세지 않는다)
        /// </summary>
        public static PoseTrack Read(Stream s, float from, float to)
        {
            if (s == null || !s.CanSeek || s.Length < PoseLog.HeaderSize) return null;
            var h = new byte[PoseLog.HeaderSize];
            s.Position = 0;
            if (s.Read(h, 0, h.Length) != h.Length) return null;
            if (h[0] != 'T' || h[1] != 'P' || h[2] != 'L' || h[3] != '1') return null;
            int poseSize = PoseCodec.SizeOf(h[4]);                       // Version 2 기록(12/9 전)도 읽는다
            int recSize = 4 + poseSize;
            if (poseSize == 0 || (h[6] | (h[7] << 8)) != recSize) return null;

            int n = (int)((s.Length - PoseLog.HeaderSize) / recSize);
            var track = new PoseTrack();
            if (n == 0) return track;
            var four = new byte[4];
            Func<int, float> timeAt = i =>
            {
                s.Position = PoseLog.HeaderSize + (long)i * recSize;
                return s.Read(four, 0, 4) == 4 ? PoseLog.GetFloat(four, 0) : float.NaN;
            };
            // 시각이 from 이상인 첫 칸
            int lo = 0, hi = n;
            while (lo < hi) { int mid = (lo + hi) >> 1; if (timeAt(mid) < from) lo = mid + 1; else hi = mid; }
            int first = Math.Max(0, lo - 1);

            var rec = new byte[recSize];
            var pose = new byte[poseSize];
            var f = new PoseFrame();
            s.Position = PoseLog.HeaderSize + (long)first * recSize;
            for (int i = first; i < n; i++)
            {
                if (s.Read(rec, 0, rec.Length) != rec.Length) break;
                float t = PoseLog.GetFloat(rec, 0);
                Buffer.BlockCopy(rec, 4, pose, 0, pose.Length);
                if (!PoseCodec.TryDecode(pose, pose.Length, f)) continue;
                track.Add(t, f);
                if (t > to) break;   // 끝을 넘긴 첫 칸까지 넣고 멈춘다
            }
            return track;
        }
    }

    /// <summary>시각이 붙은 자세 묶음 (체크포인트 한 구간). 넣는 순서 = 시각 순서</summary>
    public sealed class PoseTrack
    {
        readonly List<float> times = new List<float>();
        readonly List<PoseFrame> frames = new List<PoseFrame>();

        public int Count => frames.Count;
        public float Start => frames.Count == 0 ? 0f : times[0];
        public float End => frames.Count == 0 ? 0f : times[times.Count - 1];
        /// <summary>i번째 칸의 시각 · 자세 (다듬기용. 자세는 그대로 고쳐 쓸 수 있다)</summary>
        public float TimeAt(int i) => times[i];
        public PoseFrame FrameAt(int i) => frames[i];

        public void Add(float seconds, PoseFrame f)
        {
            if (f == null || (times.Count > 0 && seconds < times[times.Count - 1])) return;
            var c = new PoseFrame();
            c.CopyFrom(f);
            times.Add(seconds);
            frames.Add(c);
        }

        /// <summary>그 시각의 자세 (앞뒤 두 칸을 섞는다). 범위 밖이면 가장 가까운 끝. 비었으면 false</summary>
        public bool Sample(float seconds, PoseFrame into)
        {
            int n = frames.Count;
            if (n == 0 || into == null) return false;
            if (seconds <= times[0]) { into.CopyFrom(frames[0]); return true; }
            if (seconds >= times[n - 1]) { into.CopyFrom(frames[n - 1]); return true; }
            int lo = 0, hi = n - 1;                    // times[lo] <= seconds < times[hi]
            while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (times[mid] <= seconds) lo = mid; else hi = mid; }
            float ta = times[lo], tb = times[hi];
            PoseLog.Lerp(frames[lo], frames[hi], tb > ta ? (seconds - ta) / (tb - ta) : 0f, into);
            return true;
        }
    }
}
