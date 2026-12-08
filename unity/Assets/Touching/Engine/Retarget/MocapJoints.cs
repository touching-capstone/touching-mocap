// mocap.py 출력(COCO-WholeBody 133점, 뷰어 좌표) → 리타게터 17관절(bodycheck 순서)
//
// 좌표: mocap.py의 to_viewer() 결과 = 미터, y 위, z는 카메라0 쪽, 오른손 좌표계.
//       bodycheck(Apple 카메라 좌표)과 같은 규칙이라 축 변환 없이 그대로 쓴다.
// 관절: 이름으로 찾는다(hello 메시지의 joints / CSV 헤더). 순서가 바뀌어도 안전.
// 빈칸: 못 잡은 관절(NaN/null)은 직전 프레임 값을 유지하고 held에 표시한다.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Touching.Retarget
{
    public static class MocapJoints
    {
        public const int Out = 17;
        const float HeadHalfWidth = 0.075f;   // 귀 → 머리 중심 (m)
        const float NoseDepth = 0.09f;        // 코 → 머리 중심 (m)
        const float HeadReach = 0.45f;        // 어깨 가운데 → 귀·코 최대 거리 (m)
        const float HeadBiasRate = 0.1f;      // 머리 대체 계산 보정값 학습 속도 (프레임당)
        const int HeadHoldFrames = 6;         // 양 귀가 이 프레임 수 이하로 빠지면 직전 목 방향 유지 (30fps에서 0.2초)
        // bodycheck 17관절의 부모 (부모 번호가 항상 더 작음)
        static readonly int[] Parent = { 0, 0, 1, 2, 3, 2, 5, 6, 2, 8, 9, 0, 11, 12, 0, 14, 15 };
        // 뼈 최대 길이(m). 성인 평균의 약 1.5배 — 이보다 길면 측정 오류로 본다. 부모→자식 순서
        static readonly (int child, int parent, float m)[] MaxLen =
        {
            (3, 2, 0.45f),                                   // 머리 중심 ← 어깨 가운데
            (6, 5, 0.45f), (7, 6, 0.42f), (9, 8, 0.45f), (10, 9, 0.42f),     // 위팔, 아래팔
            (12, 11, 0.65f), (13, 12, 0.62f), (15, 14, 0.65f), (16, 15, 0.62f), // 허벅지, 정강이
        };

        /// <summary>133점 이름 목록에서 필요한 관절 위치(열 번호)를 찾아 둔 것.</summary>
        public class Layout
        {
            public int count;
            public int nose, lEar, rEar, lSh, rSh, lEl, rEl, lWr, rWr, lHip, rHip, lKn, rKn, lAn, rAn;
            /// <summary>손 21점이 시작하는 번호 (없으면 -1). 133점 표준 순서에서 왼손 91, 오른손 112</summary>
            public int lHand = -1, rHand = -1;
            /// <summary>발 3점(엄지발가락 · 새끼발가락 · 발뒤꿈치)이 시작하는 번호 (없으면 -1). 133점 표준 순서에서 왼발 17, 오른발 20</summary>
            public int lFoot = -1, rFoot = -1;

            // 머리 대체 계산(0 왼귀만, 1 오른귀만, 2 코만)이 '양 귀 가운데'와 어긋나는 양 (몸 기준 좌표, 스트림마다 학습)
            internal readonly Vector3[] headBias = new Vector3[3];
            internal readonly bool[] hasHeadBias = new bool[3];
            internal int headMiss;   // 양 귀가 연속으로 안 보인 프레임 수

            public static Layout FromNames(IList<string> names)
            {
                var ix = new Dictionary<string, int>();
                for (int i = 0; i < names.Count; i++) ix[names[i]] = i;
                Func<string, int> F = n => { int v; return ix.TryGetValue(n, out v) ? v : -1; };
                var L = new Layout
                {
                    count = names.Count,
                    nose = F("nose"), lEar = F("left_ear"), rEar = F("right_ear"),
                    lSh = F("left_shoulder"), rSh = F("right_shoulder"),
                    lEl = F("left_elbow"), rEl = F("right_elbow"),
                    lWr = F("left_wrist"), rWr = F("right_wrist"),
                    lHip = F("left_hip"), rHip = F("right_hip"),
                    lKn = F("left_knee"), rKn = F("right_knee"),
                    lAn = F("left_ankle"), rAn = F("right_ankle"),
                };
                if (L.lSh < 0 || L.rSh < 0 || L.lHip < 0 || L.rHip < 0)
                    throw new ArgumentException("관절 이름에 어깨·골반이 없습니다 (mocap.py skeleton.py와 다른 형식).");
                if (names.Count == 133) { L.lHand = 91; L.rHand = 112; L.lFoot = 17; L.rFoot = 20; }   // COCO-WholeBody: 몸 17 · 발 6 · 얼굴 68 · 왼손 21 · 오른손 21
                return L;
            }
        }

        static bool Get(float[] xyz, int i, out Vector3 v)
        {
            v = default(Vector3);
            if (i < 0 || i * 3 + 2 >= xyz.Length) return false;
            float x = xyz[i * 3], y = xyz[i * 3 + 1], z = xyz[i * 3 + 2];
            if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z)) return false;
            v = new Vector3(x, y, z);
            return true;
        }

        static void Put(float[] o, int j, Vector3 v) { o[j * 3] = v.x; o[j * 3 + 1] = v.y; o[j * 3 + 2] = v.z; }
        static Vector3 Mid(Vector3 a, Vector3 b) => (a + b) * 0.5f;

        /// <summary>
        /// 한 프레임 변환. xyz133: 관절별 x,y,z (없으면 NaN).
        /// prev: 직전 결과(없으면 null) — 빈 관절은 이 값을 유지.
        /// 반환: 변환 성공 여부(첫 프레임에 어깨·골반이 없으면 false). held[j] = 직전 값을 유지한 관절.
        /// </summary>
        public static bool To17(Layout L, float[] xyz133, float[] prev, float[] out51, bool[] held)
        {
            var got = new bool[Out];
            Vector3 lSh, rSh, lHip, rHip, a, b;
            bool sh = Get(xyz133, L.lSh, out lSh) & Get(xyz133, L.rSh, out rSh);
            bool hip = Get(xyz133, L.lHip, out lHip) & Get(xyz133, L.rHip, out rHip);

            if (hip) { Put(out51, 0, Mid(lHip, rHip)); got[0] = true; }                    // root
            if (sh) { Put(out51, 2, Mid(lSh, rSh)); got[2] = true; }                       // center_shoulder
            if (hip && sh) { Put(out51, 1, Vector3.Lerp(Mid(lHip, rHip), Mid(lSh, rSh), 0.4f)); got[1] = true; } // spine

            // 머리 중심: 양 귀 가운데가 기본. 한쪽만 보이면 어깨 좌우축으로 머리 반폭(7.5cm)만큼 안쪽,
            // 귀가 다 안 보이면 코에서 9cm 뒤. (한쪽 귀를 그대로 쓰면 목이 25~30° 옆으로 꺾임)
            // 대체 계산은 실제 '양 귀 가운데'와 평균 5~9cm 어긋나서, 귀가 가끔 빠지면 방식이 바뀔 때마다 머리가 튄다
            // → 잠깐(HeadHoldFrames 이하) 빠지면 직전 목 방향 유지(Hold), 오래 빠지면 대체 계산을 쓰되
            //   양 귀가 보이는 동안 학습해 둔 차이(몸 기준 좌표)를 더해 준다
            //   (yechan 녹화 + 관절 15% 빠짐, 목 각도 프레임간 변화 p95: 기존 25.1° → 3.8°, 빠짐 없을 때 2.8°)
            Vector3 head = default(Vector3);
            bool hasHead = false;
            Vector3 left = sh ? (lSh - rSh).normalized : Vector3.zero;
            // 귀·코가 어깨 가운데에서 45cm 넘게 떨어졌으면 측정 오류 → 그 점만 버리고 다른 점으로 대체
            Vector3 csm = sh ? Mid(lSh, rSh) : Vector3.zero;
            bool le = Get(xyz133, L.lEar, out a) && (!sh || Vector3.Distance(a, csm) < HeadReach);
            bool re = Get(xyz133, L.rEar, out b) && (!sh || Vector3.Distance(b, csm) < HeadReach);
            if (sh)
            {
                // 몸 기준 축: 왼쪽, (세계 위를 왼쪽에 직교하게), 앞
                Vector3 bu = Vector3.up - left * Vector3.Dot(Vector3.up, left);
                bu = bu.sqrMagnitude > 1e-6f ? bu.normalized : Vector3.up;
                Vector3 bf = Vector3.Cross(left, bu);
                var est = new Vector3[3];
                var has = new bool[3];
                if (le) { est[0] = a - left * HeadHalfWidth; has[0] = true; }
                if (re) { est[1] = b + left * HeadHalfWidth; has[1] = true; }
                Vector3 n;
                if (Get(xyz133, L.nose, out n) && Vector3.Distance(n, csm) < HeadReach)
                {
                    Vector3 up = (n - csm).normalized;
                    Vector3 fwd = Vector3.Cross(left, up).normalized;    // 오른손 좌표계: 왼쪽 × 위 = 앞
                    est[2] = n - fwd * NoseDepth; has[2] = true;
                }
                if (le && re) L.headMiss = 0;
                else L.headMiss++;
                if (le && re)
                {
                    head = Mid(a, b); hasHead = true;
                    for (int m = 0; m < 3; m++)
                    {
                        if (!has[m]) continue;
                        Vector3 d = head - est[m];
                        var local = new Vector3(Vector3.Dot(d, left), Vector3.Dot(d, bu), Vector3.Dot(d, bf));
                        L.headBias[m] = L.hasHeadBias[m] ? Vector3.Lerp(L.headBias[m], local, HeadBiasRate) : local;
                        L.hasHeadBias[m] = true;
                    }
                }
                else if (prev == null || L.headMiss > HeadHoldFrames)
                {
                    // 잠깐 빠진 것은 아래 Hold가 직전 목 방향을 유지한다 (가장 안 튐: 목 각도 p95 3.8°, 빠짐 없을 때 2.8°)
                    // 오래 가려지면(고개 돌림 등) 머리가 어깨에 굳지 않게 보정된 대체 계산으로 따라간다
                    for (int m = 0; m < 3 && !hasHead; m++)
                    {
                        if (!has[m]) continue;
                        head = est[m];
                        if (L.hasHeadBias[m])
                        {
                            Vector3 o = L.headBias[m];
                            head += left * o.x + bu * o.y + bf * o.z;
                        }
                        hasHead = true;
                    }
                }
            }
            else if (le && re) { head = Mid(a, b); hasHead = true; }
            if (hasHead)
            {
                Put(out51, 3, head); got[3] = true;                                        // center_head
                if (sh)
                {
                    Vector3 up = (head - Mid(lSh, rSh)).normalized;
                    Put(out51, 4, head + up * 0.1f); got[4] = true;                        // top_head (표시용)
                }
            }

            int[] src = { -1, -1, -1, -1, -1, L.lSh, L.lEl, L.lWr, L.rSh, L.rEl, L.rWr, L.lHip, L.lKn, L.lAn, L.rHip, L.rKn, L.rAn };
            for (int j = 5; j < Out; j++)
                if (Get(xyz133, src[j], out a)) { Put(out51, j, a); got[j] = true; }

            // 처음엔 어깨·골반만 있으면 시작. 직전 값이 없는 관절은 부모 관절 위치에 둔다
            // → 뼈 길이 0 → 리타게터가 그 뼈를 기본 자세로 둠 (잡히는 순간부터 따라감)
            if (prev == null && !(sh && hip)) return false;
            for (int j = 0; j < Out; j++)
            {
                held[j] = !got[j];
                if (got[j]) continue;
                Hold(j, prev, out51);
            }

            // 길이 검사: 사람 몸에서 불가능한 길이면 그 관절은 '못 잡음'으로 처리 (삼각측량 튐 제거)
            // 부모→자식 순서로 보므로 부모가 고쳐진 뒤에 자식을 검사한다
            for (int k = 0; k < MaxLen.Length; k++)
            {
                int c = MaxLen[k].child, p = MaxLen[k].parent;
                float dx = out51[c * 3] - out51[p * 3], dy = out51[c * 3 + 1] - out51[p * 3 + 1], dz = out51[c * 3 + 2] - out51[p * 3 + 2];
                if (dx * dx + dy * dy + dz * dz <= MaxLen[k].m * MaxLen[k].m) continue;
                int cnt = c == 3 ? 2 : 1;                       // 머리 중심이 틀리면 머리 끝도 같이
                for (int q = c; q < c + cnt; q++)
                {
                    held[q] = true;
                    Hold(q, prev, out51);
                }
            }
            return true;
        }

        // ── 손 (결정 0021): 손바닥 뒤집힘 + 주먹. 손가락 하나하나는 보지 않는다 ──
        // 손 21점: 0 손목 · 1~4 엄지 · 5~8 검지 · 9~12 중지 · 13~16 약지 · 17~20 새끼 (뿌리 → 끝)
        const float PalmMin = 0.04f, PalmMax = 0.14f;   // 손목 → 손가락 뿌리 길이(m). 벗어나면 잘못 잡은 것
        const float WristMaxCos = -0.17f;               // 손이 아래팔 방향에서 100° 넘게 꺾이면 잘못 잡은 것
        /// <summary>펴짐 비율(손가락 끝↔뿌리 거리 ÷ 마디 길이 합)이 이 값 이상이면 편 손(0), FistClosed 이하면 주먹(1). 시작값 — 주먹 녹화로 확정한다</summary>
        public const float FistOpen = 0.90f, FistClosed = 0.55f;

        /// <summary>
        /// 손 한쪽 값. into[o..o+6] = 손가락 방향 xyz · 손바닥 방향 xyz · 주먹(0~1, 이번에 못 구했으면 NaN).
        /// 손목 · 검지 뿌리 · 새끼 뿌리가 다 있어야 한다. 없거나 사람 손으로 볼 수 없으면 false
        /// </summary>
        public static bool Hand(Layout L, float[] xyz133, bool right, float[] into, int o)
        {
            int h = right ? L.rHand : L.lHand;
            if (h < 0) return false;
            Vector3 w, idx, pky, mid, el;
            if (!Get(xyz133, h, out w) && !Get(xyz133, right ? L.rWr : L.lWr, out w)) return false;
            if (!Get(xyz133, h + 5, out idx) || !Get(xyz133, h + 17, out pky)) return false;
            Vector3 knuckle = Get(xyz133, h + 9, out mid) ? (idx + pky + mid) / 3f : Mid(idx, pky);
            Vector3 dir = knuckle - w;
            float len = dir.magnitude;
            if (len < PalmMin || len > PalmMax) return false;
            dir /= len;
            // 손바닥이 향하는 쪽. 오른손 좌표계에서 왼손은 (새끼 - 손목) × (검지 - 손목), 오른손은 반대
            Vector3 n = right ? Vector3.Cross(idx - w, pky - w) : Vector3.Cross(pky - w, idx - w);
            if (n.sqrMagnitude < 1e-10f) return false;
            n = (n - dir * Vector3.Dot(n, dir)).normalized;
            if (Get(xyz133, right ? L.rEl : L.lEl, out el))
            {
                Vector3 fore = w - el;
                if (fore.sqrMagnitude > 1e-6f && Vector3.Dot(fore.normalized, dir) < WristMaxCos) return false;
            }
            into[o] = dir.x; into[o + 1] = dir.y; into[o + 2] = dir.z;
            into[o + 3] = n.x; into[o + 4] = n.y; into[o + 5] = n.z;

            // 주먹: 엄지를 뺀 손가락 4개의 펴짐 비율 중 가운데 값 (점 하나가 튀어도 덜 흔들린다). 2개 이상 구해져야 한다
            float r0 = 0, r1 = 0, r2 = 0, r3 = 0;
            int cnt = 0;
            for (int f = 0; f < 4; f++)
            {
                int b = h + 5 + f * 4;
                Vector3 p0, p1, p2, p3;
                if (!Get(xyz133, b, out p0) || !Get(xyz133, b + 1, out p1) || !Get(xyz133, b + 2, out p2) || !Get(xyz133, b + 3, out p3)) continue;
                float seg = Vector3.Distance(p0, p1) + Vector3.Distance(p1, p2) + Vector3.Distance(p2, p3);
                if (seg < 0.02f || seg > 0.16f) continue;
                float r = Vector3.Distance(p0, p3) / seg;
                // 작은 값부터 차례로 끼워 넣는다
                if (cnt == 0) r0 = r;
                else if (cnt == 1) { if (r < r0) { r1 = r0; r0 = r; } else r1 = r; }
                else if (cnt == 2) { if (r < r0) { r2 = r1; r1 = r0; r0 = r; } else if (r < r1) { r2 = r1; r1 = r; } else r2 = r; }
                else { if (r < r0) { r3 = r2; r2 = r1; r1 = r0; r0 = r; } else if (r < r1) { r3 = r2; r2 = r1; r1 = r; } else if (r < r2) { r3 = r2; r2 = r; } else r3 = r; }
                cnt++;
            }
            if (cnt < 2) into[o + 6] = float.NaN;
            else
            {
                float open = cnt == 2 ? (r0 + r1) * 0.5f : cnt == 3 ? r1 : (r1 + r2) * 0.5f;
                into[o + 6] = Mathf.Clamp01((FistOpen - open) / (FistOpen - FistClosed));
            }
            return true;
        }

        /// <summary>엄지의 펴짐 비율 기준 (엄지는 마디가 짧고 덜 굽어서 따로). 시작값 — 녹화로 확정 전 (12/9)</summary>
        public const float ThumbOpen = 0.88f, ThumbClosed = 0.62f;

        /// <summary>
        /// 손가락별 굽힘 (12/9): 엄지 · 검지 · 중지 · 약지 · 새끼 5개를 into[o..o+4]에 0(폄)~1(다 굽힘). 못 구한 손가락은 NaN.
        /// 굽힘 = 펴짐 비율(끝↔뿌리 ÷ 마디 길이 합)을 주먹 기준(FistOpen · FistClosed, 엄지는 ThumbOpen · ThumbClosed)으로 바꾼 값.
        /// 3개 이상 구해지면 true
        /// </summary>
        public static bool Fingers(Layout L, float[] xyz133, bool right, float[] into, int o)
        {
            int h = right ? L.rHand : L.lHand;
            if (h < 0) return false;
            int got = 0;
            for (int f = 0; f < 5; f++)
            {
                int b = h + 1 + f * 4;   // 엄지 1~4, 검지 5~8, 중지 9~12, 약지 13~16, 새끼 17~20
                Vector3 p0, p1, p2, p3;
                into[o + f] = float.NaN;
                if (!Get(xyz133, b, out p0) || !Get(xyz133, b + 1, out p1) || !Get(xyz133, b + 2, out p2) || !Get(xyz133, b + 3, out p3)) continue;
                float seg = Vector3.Distance(p0, p1) + Vector3.Distance(p1, p2) + Vector3.Distance(p2, p3);
                if (seg < 0.02f || seg > 0.16f) continue;
                float r = Vector3.Distance(p0, p3) / seg;
                float open = f == 0 ? ThumbOpen : FistOpen, closed = f == 0 ? ThumbClosed : FistClosed;
                into[o + f] = Mathf.Clamp01((open - r) / (open - closed));
                got++;
            }
            return got >= 3;
        }

        /// <summary>
        /// 발끝 방향 (12/9): 발뒤꿈치 → 엄지 · 새끼발가락 가운데 (길이 1, 데이터 좌표). 발뒤꿈치가 꼭 있어야 한다
        /// (발목 → 발가락은 아래로 기울어서 리타게터의 수평 기준과 안 맞는다).
        /// 발 길이가 사람 발이 아니면(8~35cm 밖) false
        /// </summary>
        public static bool Foot(Layout L, float[] xyz133, bool right, out Vector3 dir)
        {
            dir = Vector3.zero;
            int f = right ? L.rFoot : L.lFoot;
            if (f < 0) return false;
            Vector3 big, small, heel;
            bool hb = Get(xyz133, f, out big), hs = Get(xyz133, f + 1, out small);
            if (!hb && !hs) return false;
            Vector3 toe = hb && hs ? Mid(big, small) : hb ? big : small;
            if (!Get(xyz133, f + 2, out heel)) return false;
            Vector3 d = toe - heel;
            float len = d.magnitude;
            if (len < 0.08f || len > 0.35f) return false;
            dir = d / len;
            return true;
        }

        // 못 잡은 관절: 지금 부모 위치 + 직전 프레임의 '부모→자식' 벡터 (뼈 방향·길이 유지, 몸이 움직여도 따라옴)
        // 직전 값이 없으면 부모 위치(뼈 길이 0 → 리타게터가 기본 자세로 둠). 부모가 항상 먼저 처리된다.
        static void Hold(int j, float[] prev, float[] o)
        {
            int p = Parent[j];
            for (int ax = 0; ax < 3; ax++)
            {
                if (prev == null) o[j * 3 + ax] = o[p * 3 + ax];
                else if (j == 0) o[ax] = prev[ax];
                else o[j * 3 + ax] = o[p * 3 + ax] + prev[j * 3 + ax] - prev[p * 3 + ax];
            }
        }

        /// <summary>mocap.py 녹화 CSV(recordings/mocap_*.csv) → 재생용 클립.</summary>
        public static BodycheckClip ClipFromCsv(string text, string label = "mocap")
        {
            var lines = text.Replace("\r", "").Split('\n');
            var head = lines[0].Split(',');
            int tCol = Array.IndexOf(head, "t");
            var names = new List<string>();
            var xCol = new List<int>();
            for (int c = 0; c < head.Length; c++)
                if (head[c].EndsWith("_x")) { names.Add(head[c].Substring(0, head[c].Length - 2)); xCol.Add(c); }
            if (tCol < 0 || names.Count == 0) throw new ArgumentException("mocap.py 녹화 CSV 형식이 아닙니다.");
            var L = Layout.FromNames(names);

            var frames = new List<BodycheckFrame>();
            var xyz = new float[names.Count * 3];
            var held = new bool[Out];
            float[] prev = null;
            float t0 = float.NaN;
            for (int r = 1; r < lines.Length; r++)
            {
                if (lines[r].Length == 0) continue;
                var v = lines[r].Split(',');
                for (int k = 0; k < names.Count; k++)
                    for (int ax = 0; ax < 3; ax++)
                        xyz[k * 3 + ax] = Num(v, xCol[k] + ax);
                var o = new float[Out * 3];
                if (!To17(L, xyz, prev, o, held)) continue;          // 처음 몸이 잡힐 때까지 건너뜀
                float t = Num(v, tCol);
                if (float.IsNaN(t0)) t0 = t;
                frames.Add(new BodycheckFrame { t = t - t0, vision = o });
                prev = o;
            }
            return new BodycheckClip { label = label, joints = BodycheckRetargeter.JointNames, frames = frames.ToArray() };
        }

        static float Num(string[] v, int c)
        {
            float f;
            return c < v.Length && float.TryParse(v[c], NumberStyles.Float, CultureInfo.InvariantCulture, out f) ? f : float.NaN;
        }
    }
}
