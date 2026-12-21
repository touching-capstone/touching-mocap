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

        [Serializable] class CamDto { public int cam; public double[] R; public double[] t; public double[] position; public int width; }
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

        // ───────── 추천 (12/16): 지금 배치로 잰 것 중 오차가 가장 작은 보정 ─────────
        const float SameDist = 0.6f;          // 카메라 사이 거리 차이(m)가 이 안이면 같은 배치. 12/14 같은 배치를 여러 번 잰 값이 0.46m까지 달랐다
        const float SameDeg = 25f;            // 카메라 사이 각도 차이(도)

        /// <summary>
        /// 가장 최근 보정과 같은 날 · 같은 카메라 배치로 잰 것 중 다시 비춘 오차(px)가 가장 작은 파일. 없으면 newest 그대로.
        /// px만 보면 다른 장소에서 잰 파일이 뽑힌다(그걸 쓰면 3D가 엉망) → 카메라끼리의 거리 · 각도 · 화면 너비로 배치를 견준다.
        /// 배치만으로는 카메라가 10도쯤 돌아간 것을 못 가린다 (12/14: 그런 보정을 쓰면 팔 길이가 40~60cm씩 흔들렸다)
        /// → 가장 최근 보정용 녹화를 그 보정으로 풀어 보고, 카메라 3대가 서로 맞는 점이 충분할 때만 고른다 (12/17). 녹화가 없으면 newest.
        /// 마지막 측정 뒤에 카메라를 옮긴 것은 여기서 알 수 없다 → 옮겼으면 새로 잰다
        /// </summary>
        public static string Recommend(string newest)
        {
            if (string.IsNullOrEmpty(newest) || !File.Exists(newest)) return newest;
            var all = new List<(string path, FileDto f)>();
            foreach (var p in Directory.GetFiles(Path.GetDirectoryName(newest), "*.cameras.json"))
            {
                var f = Load(p);
                if (f != null && f.reproj_rms_px > 0 && (f.created ?? "").Length >= 10) all.Add((p, f));
            }
            var top = Load(newest);
            if (top == null || (top.created ?? "").Length < 10) return newest;
            string day = top.created.Substring(0, 10);
            all.RemoveAll(a => a.f.created.Substring(0, 10) != day || string.CompareOrdinal(a.f.created, top.created) > 0);
            all.RemoveAll(a => a.path == newest || a.f.reproj_rms_px >= top.reproj_rms_px || !SameLayout(top, a.f));
            if (all.Count == 0) return newest;
            var body = ReadBody(newest.Substring(0, newest.Length - ".cameras.json".Length) + ".tmr");
            double need = Math.Max(MinAgree, 0.8 * Agree(body, top));
            all.Sort((a, b) => a.f.reproj_rms_px.CompareTo(b.f.reproj_rms_px));
            foreach (var a in all) if (Agree(body, a.f) >= need) return a.path;
            return newest;
        }

        // 12/14 녹화 10개로 잰 값: 카메라가 그대로면 50~78%, 정면 카메라가 10도쯤 돌아갔으면 0~16%
        const double MinAgree = 0.4;
        const int BodyFrom = 5, BodyTo = 17;   // 어깨 ~ 발목

        sealed class BodyShot { public double T; public float Fx, Fy, Cx, Cy; public float[] Kp; }

        static Dictionary<int, List<BodyShot>> ReadBody(string tmr)
        {
            var per = new Dictionary<int, List<BodyShot>>();
            if (!File.Exists(tmr)) return per;
            var frame = new Frame2D();
            try
            {
                foreach (var _ in Frames(tmr, frame))
                {
                    if (!frame.PersonFound || frame.Fx <= 0f) continue;
                    if (!per.TryGetValue(frame.Cam, out var list)) per[frame.Cam] = list = new List<BodyShot>();
                    var kp = new float[BodyTo * 3];
                    Array.Copy(frame.Kp, kp, kp.Length);
                    list.Add(new BodyShot { T = frame.Time, Fx = frame.Fx, Fy = frame.Fy, Cx = frame.Cx, Cy = frame.Cy, Kp = kp });
                }
            }
            catch (IOException) { }
            foreach (var l in per.Values) l.Sort((a, b) => a.T.CompareTo(b.T));
            return per;
        }

        /// <summary>이 보정으로 풀었을 때 카메라 3대가 서로 맞는(40px 안) 몸 점의 비율. 0.3초마다 한 번 본다. 카메라가 3대가 아니면 0</summary>
        static double Agree(Dictionary<int, List<BodyShot>> body, FileDto f)
        {
            var rig = new CameraRig();
            foreach (var c in f.cameras) rig.Set(c.cam, c.R, c.t);
            if (rig.Count < 3 || body.Count < 3) return 0;
            List<BodyShot> first = null;
            foreach (var l in body.Values) if (first == null || l.Count > first.Count) first = l;
            var tri = new Triangulator();
            int good = 0, total = 0;
            double next = double.NegativeInfinity;
            foreach (var shot in first)
            {
                if (shot.T < next) continue;
                next = shot.T + 0.3;
                for (int k = BodyFrom; k < BodyTo; k++)
                {
                    tri.Begin();
                    foreach (var kv in body)
                    {
                        var pose = rig.Get(kv.Key);
                        var o = pose != null ? NearestShot(kv.Value, shot.T) : null;
                        if (o != null && o.Kp[k * 3 + 2] >= MinScore) tri.Add(pose, o.Kp[k * 3], o.Kp[k * 3 + 1], o.Fx, o.Fy, o.Cx, o.Cy, o.Kp[k * 3 + 2], kv.Key);
                    }
                    if (tri.Views < 3) continue;
                    total++;
                    if (tri.Solve(40.0, out _, out _, out _, out _, out int used) && used >= 3) good++;
                }
            }
            return total > 0 ? (double)good / total : 0;
        }

        static BodyShot NearestShot(List<BodyShot> l, double t)
        {
            int lo = 0, hi = l.Count - 1;
            while (lo < hi) { int m = (lo + hi) / 2; if (l[m].T < t) lo = m + 1; else hi = m; }
            if (lo > 0 && t - l[lo - 1].T < l[lo].T - t) lo--;
            return Math.Abs(l[lo].T - t) <= 0.05 ? l[lo] : null;
        }

        /// <summary>녹화(.tmr)의 2D 프레임을 차례로 into에 푼다 (같은 객체를 다시 쓴다). 끝이 잘린 파일은 잘린 곳까지</summary>
        static IEnumerable<Frame2D> Frames(string tmrPath, Frame2D into)
        {
            using (var fs = new FileStream(tmrPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var br = new BinaryReader(fs))
            {
                if (fs.Length < PhoneRecordingFormat.FileHeader) yield break;
                var head = br.ReadBytes(PhoneRecordingFormat.FileHeader);
                for (int i = 0; i < 4; i++) if (head[i] != PhoneRecordingFormat.Magic[i]) yield break;
                var rec = new byte[PhoneRecordingFormat.RecordHeader];
                var pkt = new byte[PhoneRecordingFormat.MaxPacket];
                while (fs.Position + PhoneRecordingFormat.RecordHeader <= fs.Length)
                {
                    if (br.Read(rec, 0, rec.Length) != rec.Length) yield break;
                    int len = rec[14] | (rec[15] << 8);
                    if (len <= 0 || len > pkt.Length || fs.Position + len > fs.Length) yield break;
                    if (br.Read(pkt, 0, len) != len) yield break;
                    if (Frame2DCodec.TryDecode(pkt, len, into)) yield return into;
                }
            }
        }

        static FileDto Load(string path)
        {
            try
            {
                var f = JsonUtility.FromJson<FileDto>(File.ReadAllText(path));
                if (f == null || f.cameras == null || f.cameras.Length < 2) return null;
                foreach (var c in f.cameras) if (c.R == null || c.R.Length != 9 || c.t == null || c.t.Length != 3) return null;
                return f;
            }
            catch (Exception e) when (e is IOException || e is ArgumentException || e is UnauthorizedAccessException) { return null; }
        }

        static bool SameLayout(FileDto a, FileDto b)
        {
            if (a.cameras.Length != b.cameras.Length) return false;
            var m = new CamDto[a.cameras.Length];
            for (int i = 0; i < m.Length; i++)
            {
                m[i] = Array.Find(b.cameras, c => c.cam == a.cameras[i].cam);
                if (m[i] == null || m[i].width != a.cameras[i].width) return false;
            }
            for (int i = 0; i < m.Length; i++)
                for (int j = i + 1; j < m.Length; j++)
                {
                    Between(a.cameras[i], a.cameras[j], out double d1, out double g1);
                    Between(m[i], m[j], out double d2, out double g2);
                    if (Math.Abs(d1 - d2) > SameDist || Math.Abs(g1 - g2) > SameDeg) return false;
                }
            return true;
        }

        // 두 카메라 사이 거리(m)와 방향 차이(도). 원점을 어디로 잡았든 같다
        static void Between(CamDto a, CamDto b, out double dist, out double deg)
        {
            double d = 0, tr = 0;
            for (int k = 0; k < 3; k++)
            {
                double ca = 0, cb = 0;                                         // 렌즈 자리 = -Rᵀt
                for (int r = 0; r < 3; r++) { ca -= a.R[r * 3 + k] * a.t[r]; cb -= b.R[r * 3 + k] * b.t[r]; }
                d += (ca - cb) * (ca - cb);
            }
            for (int k = 0; k < 9; k++) tr += a.R[k] * b.R[k];
            dist = Math.Sqrt(d);
            deg = Math.Acos(Math.Max(-1, Math.Min(1, (tr - 1) / 2))) * 180 / Math.PI;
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
                foreach (var _ in Frames(tmrPath, frame))
                {
                    if (!frame.PersonFound || frame.Fx <= 0f) continue;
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
