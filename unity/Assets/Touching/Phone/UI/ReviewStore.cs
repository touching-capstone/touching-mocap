using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Touching.Core;
using Touching.Phone.Net;
using UnityEngine;

namespace Touching.Phone.UI
{
    /// <summary>
    /// 복습 영상 데이터 (수강생 시나리오 수정안5 10단계 "다시 보기"): 앱 서버의 수업 하나 → 체크포인트(안무 파트)마다
    /// 강사 기록 · 수강생 기록 구간과 "자주 틀린 뼈"를 만들어 둔다. 목록 화면과 재생 화면이 같이 쓴다.
    /// 다른 곳 계산은 노트북 앱(Engine LessonRecord)과 같다: 같은 수업 시각의 두 자세를 PoseCompare.DiffMask (몸 방향 맞춤, 15°)
    /// "자주 틀린" = 구간을 1초 30번 나눠 본 중 그 뼈가 달랐던 비율. 한 번에 2~3개만 보여 준다 (안무가 인터뷰 11/26)
    /// </summary>
    public static class ReviewStore
    {
        public enum State { Idle, NeedLogin, Loading, Ready, Error }

        /// <summary>체크포인트 하나 (안무 파트)</summary>
        public class Part
        {
            public int Number;
            public float Start, End;
            public PoseTrack Teacher, Student;
            /// <summary>뼈마다 자주 틀린 비율 0~1 (위 3개만 남기고 나머지 0)</summary>
            public readonly float[] Freq = new float[PoseCompare.Bones];
            /// <summary>"왼팔 아래 · 오른쪽 무릎" (없으면 빈 글자)</summary>
            public string Worst = "";
            public float FloorT, FloorS, FaceT, FaceS;
            public float Duration => Mathf.Max(0.01f, End - Start);
        }

        public static State St { get; private set; } = State.Idle;
        public static string Message { get; private set; } = "";
        public static List<LessonClient.LessonInfo> Lessons { get; private set; } = new List<LessonClient.LessonInfo>();
        public static LessonClient.LessonInfo Lesson { get; private set; }
        public static List<Part> Parts { get; private set; } = new List<Part>();
        /// <summary>이 계정이 그 수업의 강사인가 (그러면 오른쪽 칸은 "수강생 동작")</summary>
        public static bool IAmTeacher => Lesson != null && Lesson.role == "teacher";
        public static event Action Changed;
        static int _gen;

        public static readonly string[] BoneNames =
        {
            "허리", "등", "목", "왼쪽 어깨", "왼팔 위", "왼팔 아래", "오른쪽 어깨", "오른팔 위", "오른팔 아래",
            "왼쪽 골반", "왼쪽 허벅지", "왼쪽 종아리", "오른쪽 골반", "오른쪽 허벅지", "오른쪽 종아리",
        };

        static void Set(State s, string msg = "")
        {
            St = s; Message = msg;
            Changed?.Invoke();
        }

        /// <summary>처음 들어오면 불러오기 (이미 있으면 그대로)</summary>
        public static void Ensure()
        {
            if (!LessonClient.LoggedIn) { Set(State.NeedLogin); return; }
            if (St == State.Idle || St == State.NeedLogin) Load(-1);
        }

        /// <summary>수업 목록 → lessonId 수업(-1 = 가장 최근)의 체크포인트 · 기록을 받는다</summary>
        public static async void Load(long lessonId)
        {
            int gen = ++_gen;
            if (!LessonClient.LoggedIn) { Set(State.NeedLogin); return; }
            Set(State.Loading, "수업 목록을 불러오는 중…");
            try
            {
                var lessons = await LessonClient.Lessons();
                if (gen != _gen) return;
                Lessons = lessons;
                if (lessons.Count == 0) { Lesson = null; Parts = new List<Part>(); Set(State.Ready, "아직 저장된 수업이 없어요"); return; }
                var pick = lessons[0];
                foreach (var l in lessons) if (l.id == lessonId) pick = l;
                Lesson = pick;
                Set(State.Loading, "체크포인트를 불러오는 중…");
                var detail = await LessonClient.Detail(pick.id);
                if (gen != _gen) return;
                var cps = detail?.checkpoints ?? Array.Empty<LessonClient.CheckpointInfo>();
                if (cps.Length == 0) { Parts = new List<Part>(); Set(State.Ready, "이 수업에는 체크포인트가 없어요"); return; }
                long tBytes = 0, sBytes = 0;
                bool hasT = false, hasS = false;
                foreach (var r in detail.recordings ?? Array.Empty<LessonClient.RecordingInfo>())
                {
                    if (r.who == "teacher") { hasT = true; tBytes = r.bytes; }
                    if (r.who == "student") { hasS = true; sBytes = r.bytes; }
                }
                Set(State.Loading, "수업 기록을 받는 중…");
                string tPath = hasT ? await LessonClient.Recording(pick.id, "teacher", tBytes) : null;
                if (gen != _gen) return;
                string sPath = hasS ? await LessonClient.Recording(pick.id, "student", sBytes) : null;
                if (gen != _gen) return;
                Set(State.Loading, "틀린 곳을 계산하는 중…");
                var parts = await Task.Run(() => Build(cps, tPath, sPath));
                if (gen != _gen) return;
                // 12/10 범관: 동작 기록이 하나도 없으면 빈 카드(프로필 그림)를 늘어놓지 않고 안내만 (목록 화면이 "새로 고침"을 붙임)
                if (tPath == null && sPath == null) { Parts = new List<Part>(); Set(State.Ready, "노트북이 아직 수업 기록을 올리지 않았어요\n강사 노트북에서 '수업 끝'을 누르면 올라가요"); return; }
                Parts = parts;
                Set(State.Ready, tPath == null ? "노트북이 아직 강사 동작 기록을 올리지 않았어요" : "");
            }
            catch (LessonClient.ServerError e)
            {
                if (gen != _gen) return;
                Set(e.Unauthorized ? State.NeedLogin : State.Error, e.Message);
            }
            catch (Exception e)
            {
                if (gen != _gen) return;
                Debug.LogWarning("[ReviewStore] " + e);
                Set(State.Error, "수업 기록을 읽지 못했어요");
            }
        }

        public static void Reset() { _gen++; St = State.Idle; Lessons = new List<LessonClient.LessonInfo>(); Lesson = null; Parts = new List<Part>(); Message = ""; }

        /// <summary>(다른 스레드) 체크포인트마다 두 기록의 구간을 읽고 자주 틀린 뼈를 센다</summary>
        static List<Part> Build(LessonClient.CheckpointInfo[] cps, string tPath, string sPath)
        {
            var list = new List<Part>();
            using var tf = tPath != null ? new FileStream(tPath, FileMode.Open, FileAccess.Read) : null;
            using var sf = sPath != null ? new FileStream(sPath, FileMode.Open, FileAccess.Read) : null;
            var a = new PoseFrame(); var b = new PoseFrame();
            var counts = new int[PoseCompare.Bones];
            foreach (var c in cps)
            {
                var p = new Part { Number = c.number, Start = c.startSec, End = c.endSec };
                p.Teacher = tf != null ? PoseLogReader.Read(tf, c.startSec, c.endSec) : null;
                p.Student = sf != null ? PoseLogReader.Read(sf, c.startSec, c.endSec) : null;
                if (p.Teacher != null && p.Teacher.Count == 0) p.Teacher = null;
                if (p.Student != null && p.Student.Count == 0) p.Student = null;
                if (p.Teacher != null) { p.FloorT = Floor(p.Teacher, p.Start, p.End, a); p.Teacher.Sample(p.Start, a); p.FaceT = PoseView.FaceYaw(a.Xyz); }
                if (p.Student != null) { p.FloorS = Floor(p.Student, p.Start, p.End, b); p.Student.Sample(p.Start, b); p.FaceS = PoseView.FaceYaw(b.Xyz); }
                if (p.Teacher != null && p.Student != null)
                {
                    Array.Clear(counts, 0, counts.Length);
                    int n = 0;
                    for (float t = p.Start; t <= p.End; t += 1f / 30f)
                    {
                        p.Teacher.Sample(t, a); p.Student.Sample(t, b);
                        ushort m = PoseCompare.DiffMask(b.Xyz, a.Xyz, PoseCompare.DefaultThresholdDeg, out _, out _, true, b.HeldMask, a.HeldMask);
                        for (int k = 0; k < PoseCompare.Bones; k++) if ((m & (1 << k)) != 0) counts[k]++;
                        n++;
                    }
                    TopThree(counts, n, p);
                }
                list.Add(p);
            }
            list.Sort((x, y) => x.Number.CompareTo(y.Number));
            return list;
        }

        static void TopThree(int[] counts, int n, Part p)
        {
            if (n == 0) return;
            var idx = new List<int>();
            for (int k = 0; k < counts.Length; k++) if (counts[k] >= n * 0.15f) idx.Add(k);
            idx.Sort((x, y) => counts[y].CompareTo(counts[x]));
            var names = new List<string>();
            for (int i = 0; i < idx.Count && i < 3; i++)
            {
                p.Freq[idx[i]] = counts[idx[i]] / (float)n;
                names.Add(BoneNames[idx[i]]);
            }
            p.Worst = string.Join(" · ", names);
        }

        /// <summary>구간에서 가장 낮은 발목 높이 = 바닥</summary>
        static float Floor(PoseTrack tr, float from, float to, PoseFrame f)
        {
            float lo = float.MaxValue;
            for (float t = from; t <= to; t += 0.25f)
            {
                tr.Sample(t, f);
                lo = Mathf.Min(lo, Mathf.Min(f.Xyz[Joints17.LAnkle * 3 + 1], f.Xyz[Joints17.RAnkle * 3 + 1]));
            }
            return lo == float.MaxValue ? 0f : lo - 0.08f;   // 발목은 바닥보다 약 8cm 위
        }

        /// <summary>"①" … "⑳" (넘으면 숫자)</summary>
        public static string Circled(int n) => n >= 1 && n <= 20 ? ((char)(0x2460 + n - 1)).ToString() : n.ToString();

        /// <summary>수업 이름 · 날짜 (목록 위 칩)</summary>
        public static string LessonLabel(LessonClient.LessonInfo l)
        {
            if (l == null) return "";
            string when = "";
            if (DateTime.TryParse(l.startedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d))
                when = d.ToLocalTime().ToString("M/d HH:mm", CultureInfo.InvariantCulture);
            string title = string.IsNullOrWhiteSpace(l.title) ? "수업" : l.title;
            return when.Length > 0 ? $"{title} · {when}" : title;
        }
    }
}
