// 위치 맞추기 화면에 보여 줄 숫자 (12/4 입장 화면 정리, #46). 순수 C# (UnityEngine은 Vector2만)
//
// 걷는 동안에는 아직 폰 자리를 모른다 → 위에서 본 자리는 알 수 없고, 폰마다 이것만 알 수 있다:
//   · 지금 사람이 보이는가 · 그 폰 화면에서 가로 어디쯤인가 · 녹화하는 동안 화면 가로 어디까지 지나갔나(칸 8개)
//   · 폰 3대가 동시에 본 시간 (정확도와 직접 이어지는 숫자)
// 계산이 끝난 뒤에는 위에서 본 그림을 그릴 수 있다:
//   · 계산된 폰 자리와 바라보는 방향 (보정 파일의 position · R)
//   · 방금 걸은 경로 (그 녹화를 새 보정으로 다시 풀어 골반 자리를 이은 것)
// 위에서 본 좌표 = 미터. x = 세계 X, y = 세계 Z (+ = 정면 폰 쪽). 보정 파일과 같은 세계 (원점 = 걸은 구역 가운데 바닥)
using System;
using System.Collections.Generic;
using System.IO;
using Touching.Core;
using Touching.Sources;
using UnityEngine;

namespace Touching.Triangulate
{
    public static class CalibrationView
    {
        /// <summary>폰 화면 가로를 나눈 칸 수 (화면에 찍힌 곳 막대)</summary>
        public const int Bins = 8;
        const float MinScore = 0.3f;
        const int MinBodyPoints = 6;          // 몸 17점 중 이만큼 보여야 "보임"
        const float FreshSec = 0.5f;          // 마지막 프레임이 이보다 오래됐으면 안 보임

        /// <summary>
        /// 이 폰이 지금 사람을 보는가. x = 그 폰 화면(세워 본 미리보기 기준)에서 사람 가운데의 가로 자리 0~1. 안 보이면 false
        /// </summary>
        public static bool Sees(PhoneReceiver rx, int cam, Frame2D scratch, out float x)
        {
            x = -1f;
            if (rx == null || scratch == null) return false;
            var st = default(PhoneCamStatus);
            rx.GetStatus(cam, ref st);
            if (!st.Seen || st.SilentSec > FreshSec) return false;
            if (!rx.TryPeek(cam, scratch) || !scratch.PersonFound || scratch.Width <= 0) return false;
            int n = 0; float sum = 0f;
            for (int k = 5; k < 17; k++)                                   // 어깨 ~ 발목 (얼굴은 빼고)
            {
                if (scratch.Kp[k * 3 + 2] < MinScore) continue;
                sum += scratch.Kp[k * 3]; n++;
            }
            if (n < MinBodyPoints) return false;
            x = Mathf.Clamp01(sum / n / scratch.Width);
            return true;
        }

        /// <summary>폰 화면 가로 자리 0~1 → 칸 번호 0~Bins-1</summary>
        public static int Bin(float x) => Mathf.Clamp((int)(x * Bins), 0, Bins - 1);

        // ───────────────────────── 계산이 끝난 뒤: 위에서 본 그림 ─────────────────────────

        public struct TopCam
        {
            public int Cam;
            /// <summary>폰 자리 (미터, x = 세계 X · y = 세계 Z)</summary>
            public Vector2 Pos;
            /// <summary>바라보는 방향 (길이 1)</summary>
            public Vector2 Forward;
            /// <summary>렌즈 높이 (미터)</summary>
            public float Height;
        }

        [Serializable] class CamDto { public int cam; public double[] R; public double[] t; public double[] position; }
        [Serializable] class FileDto { public string created; public double reproj_rms_px; public CamDto[] cameras; }

        /// <summary>보정 파일 요약: 만든 때 · 다시 비춘 오차(px) · 폰 자리들. 못 읽으면 false</summary>
        public static bool ReadCameras(string path, List<TopCam> into, out string created, out float errorPx)
        {
            created = ""; errorPx = -1f;
            into?.Clear();
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            FileDto f;
            try { f = JsonUtility.FromJson<FileDto>(File.ReadAllText(path)); }
            catch (Exception e) when (e is IOException || e is ArgumentException) { return false; }
            if (f == null || f.cameras == null) return false;
            created = f.created ?? ""; errorPx = (float)f.reproj_rms_px;
            foreach (var c in f.cameras)
            {
                if (c.R == null || c.R.Length != 9) continue;
                // 카메라가 보는 쪽(카메라 좌표 +Z)의 세계 방향 = R의 셋째 줄
                var fwd = new Vector2((float)c.R[6], (float)c.R[8]);
                if (fwd.sqrMagnitude > 1e-8f) fwd.Normalize();
                Vector2 pos; float h = 0f;
                if (c.position != null && c.position.Length == 3) { pos = new Vector2((float)c.position[0], (float)c.position[2]); h = (float)c.position[1]; }
                else
                {
                    var pose = new CameraPose(); pose.Set(c.R, c.t ?? new double[3]);
                    pos = new Vector2((float)pose.Center[0], (float)pose.Center[2]); h = (float)pose.Center[1];
                }
                into?.Add(new TopCam { Cam = c.cam, Pos = pos, Forward = fwd, Height = h });
            }
            return into == null || into.Count > 0;
        }

        /// <summary>
        /// 그 녹화(.tmr)를 그 보정으로 다시 풀어, 위에서 본 골반 자리를 시간 순서로 돌려준다 (걸은 경로). 오래 걸릴 수 있다 → 백그라운드에서 부른다.
        /// 녹화가 30초면 약 0.1~0.3초. maxPoints 넘으면 고르게 줄인다
        /// </summary>
        public static List<Vector2> WalkPath(string tmrPath, string camerasPath, int maxPoints = 400)
        {
            var path = new List<Vector2>();
            var rig = new CameraRig();
            try
            {
                var f = JsonUtility.FromJson<FileDto>(File.ReadAllText(camerasPath));
                foreach (var c in f.cameras) rig.Set(c.cam, c.R, c.t);
            }
            catch (Exception) { return path; }
            if (rig.Count < 2) return path;

            // 카메라마다: 찍은 시각 · 골반 가운데 2D(픽셀) · 신뢰도 · 렌즈 값
            var perCam = new Dictionary<int, List<Hip>>();
            var frame = new Frame2D();
            try
            {
                using (var fs = new FileStream(tmrPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var br = new BinaryReader(fs))
                {
                    if (fs.Length < PhoneRecordingFormat.FileHeader) return path;
                    var head = br.ReadBytes(PhoneRecordingFormat.FileHeader);
                    for (int i = 0; i < 4; i++) if (head[i] != PhoneRecordingFormat.Magic[i]) return path;
                    var rec = new byte[PhoneRecordingFormat.RecordHeader];
                    var pkt = new byte[PhoneRecordingFormat.MaxPacket];
                    while (fs.Position + PhoneRecordingFormat.RecordHeader <= fs.Length)
                    {
                        if (br.Read(rec, 0, rec.Length) != rec.Length) break;
                        int len = rec[14] | (rec[15] << 8);
                        if (len <= 0 || len > pkt.Length || fs.Position + len > fs.Length) break;
                        if (br.Read(pkt, 0, len) != len) break;
                        if (!Frame2DCodec.TryDecode(pkt, len, frame) || !frame.PersonFound || frame.Fx <= 0f) continue;
                        float s11 = frame.Kp[11 * 3 + 2], s12 = frame.Kp[12 * 3 + 2];
                        if (s11 < MinScore || s12 < MinScore || rig.Get(frame.Cam) == null) continue;
                        if (!perCam.TryGetValue(frame.Cam, out var list)) perCam[frame.Cam] = list = new List<Hip>();
                        list.Add(new Hip
                        {
                            T = frame.Time,
                            U = (frame.Kp[11 * 3] + frame.Kp[12 * 3]) * 0.5,
                            V = (frame.Kp[11 * 3 + 1] + frame.Kp[12 * 3 + 1]) * 0.5,
                            W = Math.Min(s11, s12), Fx = frame.Fx, Fy = frame.Fy, Cx = frame.Cx, Cy = frame.Cy,
                        });
                    }
                }
            }
            catch (IOException) { return path; }
            if (perCam.Count < 2) return path;

            int refCam = -1;
            foreach (var kv in perCam) { kv.Value.Sort((a, b) => a.T.CompareTo(b.T)); if (refCam < 0 || kv.Value.Count > perCam[refCam].Count) refCam = kv.Key; }
            var tri = new Triangulator();
            var raw = new List<Vector2>();
            foreach (var h in perCam[refCam])
            {
                tri.Begin();
                tri.Add(rig.Get(refCam), h.U, h.V, h.Fx, h.Fy, h.Cx, h.Cy, h.W, refCam);
                foreach (var kv in perCam)
                {
                    if (kv.Key == refCam) continue;
                    var o = Nearest(kv.Value, h.T);
                    if (o.HasValue) tri.Add(rig.Get(kv.Key), o.Value.U, o.Value.V, o.Value.Fx, o.Value.Fy, o.Value.Cx, o.Value.Cy, o.Value.W, kv.Key);
                }
                if (tri.Views < 2) continue;
                if (tri.Solve(40.0, out double x, out double y, out double z, out _, out _) && Math.Abs(x) < 10 && Math.Abs(z) < 10)
                    raw.Add(new Vector2((float)x, (float)z));
            }
            // 튀는 점을 줄이려고 앞뒤 2점씩 평균, 그다음 고르게 줄인다
            for (int i = 0; i < raw.Count; i++)
            {
                Vector2 s = Vector2.zero; int n = 0;
                for (int k = Math.Max(0, i - 2); k <= Math.Min(raw.Count - 1, i + 2); k++) { s += raw[k]; n++; }
                raw[i] = s / n;
            }
            int step = Math.Max(1, (raw.Count + maxPoints - 1) / maxPoints);
            for (int i = 0; i < raw.Count; i += step) path.Add(raw[i]);
            return path;
        }

        struct Hip { public double T, U, V, W, Fx, Fy, Cx, Cy; }

        // 시각이 가장 가까운 프레임 (40ms 안에서만)
        static Hip? Nearest(List<Hip> list, double t)
        {
            int lo = 0, hi = list.Count - 1;
            if (hi < 0) return null;
            while (lo < hi) { int mid = (lo + hi) >> 1; if (list[mid].T < t) lo = mid + 1; else hi = mid; }
            int best = lo;
            if (lo > 0 && Math.Abs(list[lo - 1].T - t) < Math.Abs(list[lo].T - t)) best = lo - 1;
            return Math.Abs(list[best].T - t) <= 0.04 ? list[best] : (Hip?)null;
        }
    }
}
