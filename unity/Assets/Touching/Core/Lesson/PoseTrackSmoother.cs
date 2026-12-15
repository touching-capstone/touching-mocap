// 녹화된 자세 다듬기 (12/11): 체크포인트를 볼 때는 녹화가 다 있으니 앞뒤를 모두 보고 다듬는다. 순수 C#
//
// 실시간은 지난 프레임만 보고 다듬어서 늦거나 떨린다. 녹화는 미래 프레임도 있으니:
//   1) 빈 곳 메우기: 못 본 관절(Held)과 튄 점(앞뒤 spikeWindow초 중앙값에서 spikeMeters 넘게 벗어남)을 앞뒤 정상 값으로 잇는다
//   2) 매끄럽게: 앞뒤 대칭 가우시안(sigma초) → 늦어지지 않는다
//   3) 뼈 길이 고정: 뼈마다 구간 전체 중앙값 길이로, 방향은 그대로 두고 골반부터 바깥으로 다시 잇는다
//   손 · 발 방향 · 손가락 굽힘도 값이 있는 칸끼리 같은 가우시안으로 섞는다
// 12/10 안무가 녹화로 잰 결과 (scratchpad 시험): 5cm 넘는 튐 구간1 50→0 · 구간3 475→29, 뼈 길이 흔들림 1.6~6.8cm → 0
using System;
using System.Collections.Generic;

namespace Touching.Core
{
    public static class PoseTrackSmoother
    {
        public sealed class Options
        {
            public float SpikeWindow = 0.25f;   // 튐을 가늠하는 앞뒤 범위 (초)
            public float SpikeMeters = 0.15f;   // 중앙값에서 이만큼 벗어나면 튄 점
            public float Sigma = 0.035f;        // 매끄럽게 하는 정도 (초). 60fps에서 약 2칸
            public float MaxGap = 0.6f;         // 이보다 긴 빈 곳은 메우지 않고 못 본 관절로 남긴다
            public bool FixBones = true;
        }

        static readonly Options Default = new Options();

        /// <summary>트랙의 자세를 그 자리에서 다듬는다</summary>
        public static void Smooth(PoseTrack track, Options o = null)
        {
            if (track == null || track.Count < 3) return;
            o = o ?? Default;
            int n = track.Count, J = Joints17.Count;
            var t = new float[n];
            var x = new float[n, J * 3];
            var held = new uint[n];
            for (int i = 0; i < n; i++)
            {
                t[i] = track.TimeAt(i);
                var f = track.FrameAt(i);
                held[i] = f.HeldMask;
                for (int k = 0; k < J * 3; k++) x[i, k] = f.Xyz[k];
            }

            // 1) 빈 곳 · 튄 점 메우기
            var ok = new bool[n];
            var win = new List<float>[3] { new List<float>(), new List<float>(), new List<float>() };
            var newHeld = new uint[n];
            for (int j = 0; j < J; j++)
            {
                int lo = 0, hi = 0;
                for (int i = 0; i < n; i++)
                {
                    while (t[lo] < t[i] - o.SpikeWindow) lo++;
                    while (hi < n && t[hi] <= t[i] + o.SpikeWindow) hi++;
                    float d2 = 0f;
                    for (int a = 0; a < 3; a++)
                    {
                        var w = win[a]; w.Clear();
                        for (int q = lo; q < hi; q++) w.Add(x[q, j * 3 + a]);
                        w.Sort();
                        float m = w.Count % 2 == 1 ? w[w.Count / 2] : 0.5f * (w[w.Count / 2 - 1] + w[w.Count / 2]);
                        float e = x[i, j * 3 + a] - m; d2 += e * e;
                    }
                    ok[i] = (held[i] & (1u << j)) == 0 && d2 <= o.SpikeMeters * o.SpikeMeters;
                }
                int prev = -1;
                for (int i = 0; i < n; i++)
                {
                    if (ok[i]) { prev = i; continue; }
                    int next = i + 1; while (next < n && !ok[next]) next++;
                    for (int q = i; q < next; q++)
                    {
                        bool longGap = (prev >= 0 && next < n ? t[next] - t[prev] : float.MaxValue) > o.MaxGap;
                        if (prev < 0 && next >= n) { newHeld[q] |= held[q] & (1u << j); continue; }
                        int a0 = prev >= 0 ? prev : next, b0 = next < n ? next : prev;
                        float w = a0 == b0 || t[b0] <= t[a0] ? 0f : (t[q] - t[a0]) / (t[b0] - t[a0]);
                        for (int a = 0; a < 3; a++) x[q, j * 3 + a] = x[a0, j * 3 + a] + (x[b0, j * 3 + a] - x[a0, j * 3 + a]) * w;
                        if (longGap) newHeld[q] |= held[q] & (1u << j);
                    }
                    i = next - 1;
                }
            }

            // 2) 앞뒤 대칭 가우시안
            var y = new float[n, J * 3];
            {
                int lo = 0, hi = 0;
                float r = 3f * o.Sigma, inv = 1f / (2f * o.Sigma * o.Sigma);
                for (int i = 0; i < n; i++)
                {
                    while (t[lo] < t[i] - r) lo++;
                    while (hi < n && t[hi] <= t[i] + r) hi++;
                    float sw = 0f;
                    for (int q = lo; q < hi; q++)
                    {
                        float dt = t[q] - t[i], w = (float)Math.Exp(-dt * dt * inv);
                        sw += w;
                        for (int k = 0; k < J * 3; k++) y[i, k] += w * x[q, k];
                    }
                    for (int k = 0; k < J * 3; k++) y[i, k] /= sw;
                }
            }

            // 3) 뼈 길이 고정 (부모 번호가 언제나 자식보다 작다)
            if (o.FixBones)
            {
                var len = new float[J];
                var tmp = new float[n];
                for (int j = 1; j < J; j++)
                {
                    int p = Joints17.Parent[j];
                    for (int i = 0; i < n; i++) tmp[i] = Dist(y, i, j, p);
                    Array.Sort(tmp);
                    len[j] = tmp[n / 2];
                }
                for (int i = 0; i < n; i++)
                {
                    var src = new float[J * 3];
                    for (int k = 0; k < J * 3; k++) src[k] = y[i, k];
                    for (int j = 1; j < J; j++)
                    {
                        int p = Joints17.Parent[j];
                        float dx = src[j * 3] - src[p * 3], dy = src[j * 3 + 1] - src[p * 3 + 1], dz = src[j * 3 + 2] - src[p * 3 + 2];
                        float d = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                        if (d < 1e-6f) { for (int a = 0; a < 3; a++) y[i, j * 3 + a] = y[i, p * 3 + a] + (src[j * 3 + a] - src[p * 3 + a]); continue; }
                        float s = len[j] / d;
                        y[i, j * 3] = y[i, p * 3] + dx * s; y[i, j * 3 + 1] = y[i, p * 3 + 1] + dy * s; y[i, j * 3 + 2] = y[i, p * 3 + 2] + dz * s;
                    }
                }
            }

            // 손 · 발 · 손가락: 값이 있는 칸끼리 가우시안 (방향은 다시 길이 1로)
            var hands = SmoothExtra(track, t, o.Sigma, PoseFrame.HandFloats, f => f.Hands, (f, s) => f.HasHand(s), new[] { 0, 3 });
            var feet = SmoothExtra(track, t, o.Sigma, PoseFrame.FootFloats, f => f.Feet, (f, s) => f.HasFoot(s), new[] { 0 });
            var fingers = SmoothExtra(track, t, o.Sigma, PoseFrame.Fingers5, f => f.Fingers, (f, s) => f.HasFingers(s), new int[0]);

            for (int i = 0; i < n; i++)
            {
                var f = track.FrameAt(i);
                for (int k = 0; k < J * 3; k++) f.Xyz[k] = y[i, k];
                f.HeldMask = newHeld[i];
                Array.Copy(hands[i], f.Hands, f.Hands.Length);
                Array.Copy(feet[i], f.Feet, f.Feet.Length);
                Array.Copy(fingers[i], f.Fingers, f.Fingers.Length);
            }
        }

        static float Dist(float[,] y, int i, int a, int b)
        {
            float dx = y[i, a * 3] - y[i, b * 3], dy = y[i, a * 3 + 1] - y[i, b * 3 + 1], dz = y[i, a * 3 + 2] - y[i, b * 3 + 2];
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // 왼쪽 · 오른쪽 따로. 그 쪽 값이 없는 칸은 원래 값 그대로. dirs = 길이 1로 되돌릴 3칸 묶음의 시작 자리
        static float[][] SmoothExtra(PoseTrack track, float[] t, float sigma, int per, Func<PoseFrame, float[]> get, Func<PoseFrame, int, bool> has, int[] dirs)
        {
            int n = track.Count;
            var outv = new float[n][];
            for (int i = 0; i < n; i++) outv[i] = (float[])get(track.FrameAt(i)).Clone();
            float r = 3f * sigma, inv = 1f / (2f * sigma * sigma);
            var acc = new float[per];
            for (int side = 0; side < 2; side++)
            {
                int lo = 0, hi = 0;
                for (int i = 0; i < n; i++)
                {
                    while (t[lo] < t[i] - r) lo++;
                    while (hi < n && t[hi] <= t[i] + r) hi++;
                    if (!has(track.FrameAt(i), side)) continue;
                    Array.Clear(acc, 0, per);
                    float sw = 0f;
                    for (int q = lo; q < hi; q++)
                    {
                        var fq = track.FrameAt(q);
                        if (!has(fq, side)) continue;
                        float dt = t[q] - t[i], w = (float)Math.Exp(-dt * dt * inv);
                        sw += w;
                        var v = get(fq);
                        for (int k = 0; k < per; k++) acc[k] += w * v[side * per + k];
                    }
                    if (sw <= 0f) continue;
                    for (int k = 0; k < per; k++) outv[i][side * per + k] = acc[k] / sw;
                    foreach (int d in dirs)
                    {
                        int b = side * per + d;
                        float m = (float)Math.Sqrt(outv[i][b] * outv[i][b] + outv[i][b + 1] * outv[i][b + 1] + outv[i][b + 2] * outv[i][b + 2]);
                        if (m > 1e-6f) { outv[i][b] /= m; outv[i][b + 1] /= m; outv[i][b + 2] /= m; }
                    }
                }
            }
            return outv;
        }
    }
}
