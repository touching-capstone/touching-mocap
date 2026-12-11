using System;
using System.Collections.Generic;
using System.Globalization;
using Touching.Core;
using Touching.Phone.Net;
using UnityEngine;
using UnityEngine.UIElements;
using static Touching.Phone.UI.UiKit;

namespace Touching.Phone.UI
{
    // 복습 영상 (수강생 시나리오 수정안5 10단계 "다시 보기", 쇼케이스 영상 1:35 · 12/10 테스트 컷 C12).
    // 구간 기록(Figma 903:1566) = 체크포인트 목록 → 구간 재생(Figma 903:1567) = 강사 동작과 내 동작을 나란히, 자주 틀린 뼈는 빨강
    // 데이터는 ReviewStore (앱 서버의 수업 기록, 노트북 앱과 같은 계정)

    /// <summary>구간 기록 · 안무 파트 목록 (Figma 903:1566)</summary>
    public class WeivReviewList : WeivScreen
    {
        static readonly Color[] CardBg = { C(0xF8E6EA, 0.91f), C(0xECE4F0, 0.91f) };
        static readonly string[] Profile = { "profile_pink", "profile_purple" };
        readonly Action<string, int> _go;
        readonly ScrollView _list;
        readonly VisualElement _lessonChip;
        readonly Label _lessonText;
        VisualElement _older, _newer;
        readonly string _back;

        public WeivReviewList(Action<string, int> go, string back)
        {
            _go = go; _back = back;
            Background(new Color(0.98f, 0.9f, 0.93f, 0.55f));
            _list = new ScrollView(ScrollViewMode.Vertical);
            _list.style.position = Position.Absolute;
            _list.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            Root.Add(_list);
            Brand();
            // 수업 칩 (Figma에는 없음, 뒤로와 로고 사이): ‹ 이전 수업 · [가운데 = 수업 고르기] · 다음 수업 › (12/10 범관)
            _lessonChip = Box(new Color(1, 1, 1, 0.95f), 22.5f, 1, LineC);
            _lessonChip.style.flexDirection = FlexDirection.Row;
            _older = StepBtn(true); _lessonChip.Add(_older);
            var mid = Button(Color.clear, 0, PickLesson);
            mid.style.flexGrow = 1; mid.style.justifyContent = Justify.Center;
            _lessonText = Text("", 13, C(0x1E1F22), "m", TextAnchor.MiddleCenter);
            _lessonText.style.overflow = Overflow.Hidden;
            _lessonText.style.textOverflow = TextOverflow.Ellipsis;
            _lessonText.style.whiteSpace = WhiteSpace.NoWrap;
            mid.Add(_lessonText);
            _lessonChip.Add(mid);
            _newer = StepBtn(false); _lessonChip.Add(_newer);
            Put(_lessonChip, 96.5f, 23.5f, 200, 45, 'C', 'T');
            Back(() => go(_back, 0), 45, 19, 0.95f, LineC, 20, 23.5f);   // Figma 910:6185 (12/10: 왼쪽 위)
        }

        public override void Enter()
        {
            ReviewStore.Changed += Rebuild;
            ReviewStore.Ensure();
            Rebuild();
        }

        public override void Leave() => ReviewStore.Changed -= Rebuild;

        protected override void Arrange()
        {
            // 12/10 범관: 카드 목록은 위 줄(뒤로 · 수업 칩 · 로고, 아래 끝 68.5) 밑에서 시작 → 안무 파트 ②③…을 내리며 볼 때 위 줄과 겹치지 않음
            float top = At(0, 68.5f + 8f, 10, 10, 'L', 'T').y;
            Pos(_list, 0, top, W, H - top);
        }

        void Rebuild()
        {
            _list.Clear();
            var c = _list.contentContainer;
            c.style.paddingTop = 10; c.style.paddingBottom = 40; c.style.alignItems = Align.Center;
            _lessonChip.style.display = ReviewStore.Lesson != null ? DisplayStyle.Flex : DisplayStyle.None;
            _lessonText.text = ReviewStore.LessonLabel(ReviewStore.Lesson);
            int at = LessonIndex();
            _older.style.opacity = at >= 0 && at < ReviewStore.Lessons.Count - 1 ? 1f : 0.25f;
            _newer.style.opacity = at > 0 ? 1f : 0.25f;

            switch (ReviewStore.St)
            {
                case ReviewStore.State.NeedLogin:
                    // 12/9: 로그인은 처음 화면의 카카오 · 구글 · 애플로 한 번만 (복습에서 다시 묻지 않게). 노트북 앱과 같은 방법으로 로그인해야 같은 수업이 보인다
                    Notice(string.IsNullOrEmpty(ReviewStore.Message) ? "로그인하면 수업의 체크포인트를\n다시 볼 수 있어요" : ReviewStore.Message,
                        "로그인하러 가기", () => _go("Login", 0));
                    return;
                case ReviewStore.State.Loading:
                    Notice(ReviewStore.Message, null, null);
                    return;
                case ReviewStore.State.Error:
                    Notice(ReviewStore.Message, "다시 시도", () => ReviewStore.Load(ReviewStore.Lesson?.id ?? -1));
                    return;
            }
            var parts = ReviewStore.Parts;
            if (parts.Count == 0)
            {
                Notice(string.IsNullOrEmpty(ReviewStore.Message) ? "이 수업에는 체크포인트가 없어요" : ReviewStore.Message, "새로 고침", () => ReviewStore.Load(ReviewStore.Lesson?.id ?? -1));
                return;
            }
            if (!string.IsNullOrEmpty(ReviewStore.Message)) Notice(ReviewStore.Message, null, null, 120);
            for (int i = 0; i < parts.Count; i++) _list.Add(Card(parts[i], i));
            var who = Text($"{LessonClient.User} 계정 · 로그아웃", 12, C(0x544A59, 0.8f), "r", TextAnchor.MiddleCenter);
            who.pickingMode = PickingMode.Position;
            who.style.marginTop = 18; who.style.height = 30;
            Click(who, () => { LessonClient.Logout(); ReviewStore.Reset(); _go("Login", 0); });
            _list.Add(who);
        }

        VisualElement Card(ReviewStore.Part p, int i)
        {
            var card = Button(CardBg[i % 2], 24, () => _go("ReviewPlay", i), 1, new Color(1, 1, 1, 0.95f));
            card.style.position = Position.Relative;
            card.style.width = 373; card.style.height = 388; card.style.marginBottom = 12; card.style.flexShrink = 0;
            card.style.overflow = Overflow.Hidden;

            // 미리 보기: 구간 가운데의 강사 자세 (없으면 Figma의 빈 프로필)
            var f = new PoseFrame();
            if (p.Teacher != null && p.Teacher.Sample((p.Start + p.End) / 2f, f))
            {
                var v = new PoseView { Interactive = false, pickingMode = PickingMode.Ignore };
                var xyz = new float[Joints17.Count * 3];
                PoseView.Prepare(f.Xyz, p.FloorT, p.FaceT, false, xyz);
                v.Teacher = xyz;
                Pos(v, 0, 40, 371, 260);
                card.Add(v);
            }
            else PicIn(card, Profile[i % 2], 129.5f - 1, 99 - 1, 112, 112);

            if (!string.IsNullOrEmpty(p.Worst))
            {
                var w = Text("자주 틀린 곳 · " + p.Worst, 12, C(0xB4232A), "m", TextAnchor.MiddleCenter);
                w.style.backgroundColor = new Color(1, 1, 1, 0.8f);
                Radius(w, 13);
                w.style.paddingLeft = 12; w.style.paddingRight = 12; w.style.height = 26;
                w.style.position = Position.Absolute; w.style.top = 311 - 26 - 10; w.style.left = 14;   // 12/10: 오른쪽 위는 로고(Brand)에 가려서 → 어두운 띠 바로 위 왼쪽
                card.Add(w);
            }

            var bar = Box(C(0x282D36)); Pos(bar, -1, 311 - 1, 373, 76); card.Add(bar);
            var chip = Box(); Pos(chip, 15 - 1, 324 - 1, 200, 50); card.Add(chip);
            PicIn(chip, "cp_bg_dark", 11, 9, 32, 32);
            PicIn(chip, "bookmark_white", 15, 13, 24, 24);
            var t = Text("안무 파트 " + ReviewStore.Circled(p.Number), 16, Color.white);
            Pos(t, 52, 13); chip.Add(t);
            var dur = Text($"{p.Duration:0.#}초", 12, new Color(1, 1, 1, 0.55f), "r");
            Pos(dur, 52 + 98, 17); chip.Add(dur);
            var play = Box(C(0x1E1F22), 29, 1, C(0xAEBCCB)); Pos(play, 298 - 1, 320 - 1, 58, 58); card.Add(play);
            PicIn(play, "play_big", 15.5f, 15.5f, 25, 25);
            return card;
        }

        void Notice(string msg, string button, Action a, float h = 200)
        {
            var box = Box(new Color(1, 1, 1, 0.72f), 24, 1, new Color(1, 1, 1, 0.95f));
            box.style.position = Position.Relative;
            box.style.width = 373; box.style.minHeight = h; box.style.marginBottom = 12; box.style.marginTop = h > 150 ? 96 : 84;   // 12/9 폰: 70이면 로고 바로 밑에 붙어 답답함
            box.style.alignItems = Align.Center; box.style.justifyContent = Justify.Center;
            box.style.paddingLeft = 24; box.style.paddingRight = 24; box.style.paddingTop = 20; box.style.paddingBottom = 20;
            var l = Text(msg, 15, Text1, "m", TextAnchor.MiddleCenter);
            box.Add(l);
            if (button != null)
            {
                var b = Button(Ink, 24, a);
                b.style.position = Position.Relative; b.style.marginTop = 18; b.style.width = 180; b.style.height = 48;
                var bt = Text(button, 16, Color.white, "m", TextAnchor.MiddleCenter); bt.style.flexGrow = 1; b.Add(bt);
                box.Add(b);
            }
            _list.Add(box);
        }

        /// <summary>‹ 이전(더 오래된) 수업 / › 다음(더 최근) 수업. 목록은 최근 순</summary>
        VisualElement StepBtn(bool older)
        {
            var b = Button(Color.clear, 0, () => StepLesson(older ? 1 : -1));
            b.style.width = 34; b.style.flexShrink = 0;
            var ic = PicIn(b, "chev31", older ? 12 : 2, 12.5f, 20, 20);
            if (older) ic.style.rotate = new Rotate(180);
            return b;
        }

        int LessonIndex()
        {
            var ls = ReviewStore.Lessons; var cur = ReviewStore.Lesson;
            if (cur == null) return -1;
            for (int i = 0; i < ls.Count; i++) if (ls[i].id == cur.id) return i;
            return -1;
        }

        void StepLesson(int d)
        {
            int n = LessonIndex() + d;
            if (LessonIndex() < 0 || n < 0 || n >= ReviewStore.Lessons.Count || ReviewStore.St == ReviewStore.State.Loading) return;
            ReviewStore.Load(ReviewStore.Lessons[n].id);
        }

        void PickLesson()
        {
            if (ReviewStore.Lessons.Count == 0) return;
            LessonCalendar.Open(Root, ReviewStore.Lessons, ReviewStore.Lesson?.id ?? -1, id => ReviewStore.Load(id));
        }
    }

    /// <summary>
    /// 구간 재생 · 강사와 내 동작 비교 (Figma 903:1567). 나란히(기본) / 겹쳐 보기, 거울 모드, 정면·옆·뒤.
    /// 손가락으로 3D를 끌어 돌린다 (두 칸이 같이 돈다). 아래 플레이어: 타임라인 · −2초 · 재생 · +2초 · 이전/다음 파트 · 보기 설정
    /// Figma의 3D 칸(253 높이)은 자리 표시라서, 위 버튼과 아래 플레이어 사이를 다 쓰게 키웠다
    /// </summary>
    public class WeivReviewPlay : WeivScreen
    {
        const string ModePref = "weiv.review.overlay", MirrorPref = "weiv.review.mirror";
        readonly Action<string, int> _go;
        int _index;
        ReviewStore.Part _p;
        float _t;
        bool _playing = true, _overlay, _mirror;

        readonly VisualElement _area, _divider, _bar, _fill, _knob, _track, _playIcon, _pauseIcon, _prev, _next, _minus;
        readonly PoseView _left, _right, _both;
        readonly Label _leftLabel, _rightLabel, _time, _cpText, _worst;
        readonly PoseFrame _ft = new PoseFrame(), _fs = new PoseFrame();
        readonly float[] _xt = new float[Joints17.Count * 3], _xs = new float[Joints17.Count * 3];

        public WeivReviewPlay(Action<string, int> go, int index)
        {
            _go = go; _index = index;
            _overlay = PlayerPrefs.GetInt(ModePref, 0) == 1;
            _mirror = PlayerPrefs.GetInt(MirrorPref, 1) == 1;      // 수정안5: 3D는 거울 모드가 기본
            Background(new Color(0.98f, 0.9f, 0.93f, 0.55f));

            // 3D 칸
            _area = Box(C(0xF6E8EC, 0.91f), 28, 1, new Color(1, 1, 1, 0.95f));
            _area.pickingMode = PickingMode.Position;
            _area.style.overflow = Overflow.Hidden;
            Root.Add(_area);
            _left = new PoseView(); _right = new PoseView(); _both = new PoseView { TeacherGhost = true };
            _area.Add(_left); _area.Add(_right); _area.Add(_both);
            _left.YawChanged += y => _right.SetYaw(y, false);
            _right.YawChanged += y => _left.SetYaw(y, false);
            _divider = Box(C(0xCBD6E5, 0.85f), 1); _area.Add(_divider);
            _leftLabel = AreaLabel("강사 동작"); _rightLabel = AreaLabel(ReviewStore.IAmTeacher ? "수강생 동작" : "내 동작");

            Brand();
            // 체크포인트 칩 (Figma 925:8513)
            var chip = Put(Box(new Color(1, 1, 1, 0.95f), 23, 1, LineC), 99, 26, 124, 45, 'L', 'T');
            PicIn(chip, "cp_bg_light", 7 - 1, 6 - 1, 30, 30);
            PicIn(chip, "bookmark_dark", 11 - 1, 10 - 1, 22, 22);
            _cpText = Text("", 14, C(0x1E1F22), "m", TextAnchor.MiddleLeft);
            Pos(_cpText, 44, 0, 80, 43); chip.Add(_cpText);
            Back(() => go("ReviewList", 0), 52, 22, 0.95f, LineC, 20, 20);   // Figma 1283:35231 "체크포인트 목록" (12/10: 왼쪽 위 ←)

            _worst = Text("", 13, C(0xB4232A), "m", TextAnchor.MiddleCenter);
            _worst.style.backgroundColor = new Color(1, 1, 1, 0.85f);
            Radius(_worst, 15);
            Put(_worst, 46.5f, 646, 300, 30, 'C', 'B');

            // 플레이어 (Figma 925:8490)
            _bar = Put(Box(C(0x282D36), 26, 1, C(0x424A57)), 16, 691, 361, 98, 'C', 'B');
            _bar.pickingMode = PickingMode.Position;
            _track = new VisualElement { pickingMode = PickingMode.Position }; Pos(_track, 10, 3.5f, 233, 36); _bar.Add(_track);
            var rail = Box(C(0x505A67), 4); Pos(rail, 8, 14, 217, 5); _track.Add(rail);
            _fill = Box(new Color(1, 1, 1, 0.9f), 4); Pos(_fill, 8, 14, 0, 5); _track.Add(_fill);
            _knob = Box(Color.white, 7); Pos(_knob, 1, 9.5f, 14, 14); _track.Add(_knob);
            _track.RegisterCallback<PointerDownEvent>(e => { _track.CapturePointer(e.pointerId); Seek(e.localPosition.x); });
            _track.RegisterCallback<PointerMoveEvent>(e => { if (_track.HasPointerCapture(e.pointerId)) Seek(e.localPosition.x); });
            _track.RegisterCallback<PointerUpEvent>(e => _track.ReleasePointer(e.pointerId));
            _time = Text("0:00 / 0:00", 13, Color.white, "m", TextAnchor.MiddleCenter);
            _time.RemoveFromClassList("f-noto-m"); _time.AddToClassList("f-outfit-m");
            Pos(_time, 241 - 1, 9 - 1 - 4, 100, 22); _bar.Add(_time);

            _prev = Round(9, 41, 44, null, () => Step(-1));
            PicIn(_prev, "chev_right_on", 10, 10, 24, 24).style.rotate = new Rotate(180);
            _minus = Pill(62, "−2초", () => Jump(-2f));
            var play = Box(C(0x1E1F22), 23.5f, 1, C(0xAEBCCB)); play.pickingMode = PickingMode.Position;
            Pos(play, 131 - 1, 40 - 1, 47, 47); _bar.Add(play);
            Click(play, () => _playing = !_playing);
            _playIcon = PicIn(play, "play", 12.5f, 12.5f, 20, 20);
            _pauseIcon = new VisualElement { pickingMode = PickingMode.Ignore };
            Pos(_pauseIcon, 15.5f, 14.5f, 14, 16);
            var b1 = Box(Color.white, 1.5f); Pos(b1, 0, 0, 4.5f, 16); _pauseIcon.Add(b1);
            var b2 = Box(Color.white, 1.5f); Pos(b2, 9.5f, 0, 4.5f, 16); _pauseIcon.Add(b2);
            play.Add(_pauseIcon);
            Pill(186, "+2초", () => Jump(2f));
            _next = Round(250, 41, 44, C(0x3B4350), () => Step(1));
            PicIn(_next, "chev_right_on", 10, 10, 24, 24);
            var opt = Round(306, 42, 44, C(0x414A58), Options);
            PicIn(opt, "compare", 10, 10, 24, 24);
        }

        Label AreaLabel(string s)
        {
            var l = Text(s, 13, C(0x544A59), "m", TextAnchor.MiddleCenter);
            l.style.position = Position.Absolute;
            _area.Add(l);
            return l;
        }

        VisualElement Round(float x, float y, float d, Color? bg, Action a)
        {
            var b = Button(bg ?? new Color(0, 0, 0, 0), d / 2f, a);
            Pos(b, x - 1, y - 1, d, d);
            _bar.Add(b);
            return b;
        }

        VisualElement Pill(float x, string s, Action a)
        {
            var b = Button(C(0x3B4350), 22, a);
            Pos(b, x - 1, 41 - 1, 55, 44);
            var t = Text(s, 14, Color.white, "m", TextAnchor.MiddleCenter); t.style.flexGrow = 1; b.Add(t);
            _bar.Add(b);
            return b;
        }

        public override void Enter()
        {
            ReviewStore.Changed += OnData;
            ReviewStore.Ensure();
            Load(_index);
            Arrange();
        }

        public override void Leave() { ReviewStore.Changed -= OnData; }

        void OnData() => Load(_index);

        void Load(int i)
        {
            var parts = ReviewStore.Parts;
            if (parts.Count == 0) { _p = null; _cpText.text = "안무 파트"; _worst.style.display = DisplayStyle.None; return; }
            _index = Mathf.Clamp(i, 0, parts.Count - 1);
            _p = parts[_index];
            _t = 0; _playing = true;
            _cpText.text = "안무 파트 " + ReviewStore.Circled(_p.Number);
            _worst.text = string.IsNullOrEmpty(_p.Worst) ? "" : "자주 틀린 곳 · " + _p.Worst;
            _worst.style.display = string.IsNullOrEmpty(_p.Worst) ? DisplayStyle.None : DisplayStyle.Flex;
            _rightLabel.text = ReviewStore.IAmTeacher ? "수강생 동작" : "내 동작";
            FitBodies();
            bool hasPrev = _index > 0, hasNext = _index < parts.Count - 1;
            _prev.style.opacity = hasPrev ? 1f : 0.35f;
            _prev.style.backgroundColor = hasPrev ? C(0x3B4350) : new Color(0, 0, 0, 0);
            _next.style.opacity = hasNext ? 1f : 0.35f;
            _next.style.backgroundColor = hasNext ? C(0x3B4350) : new Color(0, 0, 0, 0);
        }

        /// <summary>구간 전체에서 강사·나의 가장 큰 몸 크기를 재서 세 칸에 같이 넣는다 (뼈대가 칸 밖으로 잘리지 않게, 12/10)</summary>
        void FitBodies()
        {
            float r = 0.45f, h = 1.9f;
            const int N = 48;
            for (int k = 0; k <= N; k++)
            {
                float at = _p.Start + _p.Duration * k / N;
                if (_p.Teacher != null && _p.Teacher.Sample(at, _ft)) { PoseView.Prepare(_ft.Xyz, _p.FloorT, _p.FaceT, false, _xt); PoseView.Extent(_xt, ref r, ref h); }
                if (_p.Student != null && _p.Student.Sample(at, _fs)) { PoseView.Prepare(_fs.Xyz, _p.FloorS, _p.FaceS, false, _xs); PoseView.Extent(_xs, ref r, ref h); }
            }
            r = Mathf.Min(r, 1.0f); h = Mathf.Min(h, 2.4f);      // 잘못 잡힌 점 하나 때문에 너무 작아지지 않게 (점 거르기는 PoseView.Extent)
            foreach (var v in new[] { _left, _right, _both }) { v.FitR = r; v.FitH = h; v.MarkDirtyRepaint(); }
        }

        void Step(int d)
        {
            int n = _index + d;
            if (n < 0 || n >= ReviewStore.Parts.Count) return;
            Load(n);
        }

        void Jump(float s) { if (_p != null) _t = Mathf.Clamp(_t + s, 0, _p.Duration); }

        void Seek(float x)
        {
            if (_p == null) return;
            _t = Mathf.Clamp01((x - 8f) / 217f) * _p.Duration;
        }

        void Options()
        {
            var items = new List<(string, bool, Action)>
            {
                ("나란히 보기", !_overlay, () => SetOverlay(false)),
                ("겹쳐 보기 (강사 = 흐린 고스트)", _overlay, () => SetOverlay(true)),
                (_mirror ? "거울 모드 끄기" : "거울 모드 켜기", false, () => { _mirror = !_mirror; PlayerPrefs.SetInt(MirrorPref, _mirror ? 1 : 0); PlayerPrefs.Save(); }),
                ("정면에서 보기", false, () => SetYaw(0)),
                ("옆에서 보기", false, () => SetYaw(90)),
                ("뒤에서 보기", false, () => SetYaw(180)),
            };
            Sheet.Open(Root, "보기 설정", "3D를 손가락으로 끌어도 돌아가요. 두 번 톡하면 정면", items);
        }

        void SetOverlay(bool on)
        {
            _overlay = on;
            PlayerPrefs.SetInt(ModePref, on ? 1 : 0); PlayerPrefs.Save();
            Arrange();
        }

        void SetYaw(float y) { _left.SetYaw(y, false); _right.SetYaw(y, false); _both.SetYaw(y, false); }

        protected override void Arrange()
        {
            // 3D 칸: 위 버튼 줄 아래 ~ "자주 틀린 곳" 줄 위
            var top = At(9.39f, 92, 374.21f, 10, 'C', 'T');
            var bottom = At(0, 640, 10, 10, 'L', 'B');
            float h = Mathf.Max(160f, bottom.y - top.y - 8f);
            float w = Mathf.Min(374.21f, W - SafeL - SafeR - 18f);
            Pos(_area, (W - w) / 2f + (SafeL - SafeR) / 2f, top.y, w, h);
            float half = (w - 2) / 2f;
            _left.style.display = _right.style.display = _divider.style.display = _overlay ? DisplayStyle.None : DisplayStyle.Flex;
            _both.style.display = _overlay ? DisplayStyle.Flex : DisplayStyle.None;
            Pos(_left, 0, 0, half, h - 2);
            Pos(_right, half + 2, 0, half, h - 2);
            Pos(_divider, half, 9, 2, h - 20);
            Pos(_both, 0, 0, w - 2, h - 2);
            Pos(_leftLabel, 0, h - 36, half, 24);
            Pos(_rightLabel, half + 2, h - 36, half, 24);
            _leftLabel.text = _overlay ? "" : "강사 동작";
            _rightLabel.style.left = _overlay ? 0 : half + 2;
            _rightLabel.style.width = _overlay ? w - 2 : half;
            _rightLabel.text = _overlay ? "회색 = 강사 · 초록 = " + (ReviewStore.IAmTeacher ? "수강생" : "나") : ReviewStore.IAmTeacher ? "수강생 동작" : "내 동작";
        }

        public override void Tick()
        {
            if (_p == null)
            {
                _time.text = ReviewStore.St == ReviewStore.State.Loading ? "불러오는 중" : "0:00 / 0:00";
                _left.Teacher = _right.Student = _both.Teacher = _both.Student = null;
                return;
            }
            if (_playing)
            {
                _t += Time.unscaledDeltaTime;
                if (_t > _p.Duration) _t = 0;          // 구간을 되풀이
            }
            _playIcon.style.display = _playing ? DisplayStyle.None : DisplayStyle.Flex;
            _pauseIcon.style.display = _playing ? DisplayStyle.Flex : DisplayStyle.None;
            _minus.style.opacity = _t < 0.05f ? 0.45f : 1f;
            float k = _t / _p.Duration;
            _fill.style.width = 217f * k;
            _knob.style.left = 1 + 217f * k;
            _time.text = $"{Clock(_t)} / {Clock(_p.Duration)}";

            float at = _p.Start + _t;
            bool hasT = _p.Teacher != null && _p.Teacher.Sample(at, _ft);
            bool hasS = _p.Student != null && _p.Student.Sample(at, _fs);
            if (hasT) PoseView.Prepare(_ft.Xyz, _p.FloorT, _p.FaceT, _mirror, _xt);
            if (hasS) PoseView.Prepare(_fs.Xyz, _p.FloorS, _p.FaceS, _mirror, _xs);
            ushort now = hasT && hasS ? PoseCompare.DiffMask(_fs.Xyz, _ft.Xyz, PoseCompare.DefaultThresholdDeg, out _, out _, true, _fs.HeldMask, _ft.HeldMask) : (ushort)0;
            // 지금 틀린 뼈 중 자주 틀린 뼈만 띠로 (한 번에 2~3개)
            ushort shown = 0;
            for (int b = 0; b < PoseCompare.Bones; b++) if ((now & (1 << b)) != 0 && _p.Freq[b] > 0) shown |= (ushort)(1 << b);

            _left.Teacher = hasT ? _xt : null; _left.Student = null;
            _right.Teacher = null; _right.Student = hasS ? _xs : null; _right.Freq = _p.Freq; _right.Now = shown;
            _both.Teacher = hasT ? _xt : null; _both.Student = hasS ? _xs : null; _both.Freq = _p.Freq; _both.Now = shown;
            _left.MarkDirtyRepaint(); _right.MarkDirtyRepaint(); _both.MarkDirtyRepaint();
        }

        static string Clock(float s) { int t = Mathf.FloorToInt(s); return $"{t / 60}:{t % 60:00}"; }
    }

    /// <summary>앱 서버 로그인 창 (노트북 앱과 같은 계정). Figma에는 없는 창: 소셜 로그인이 아직 서버에 없어서</summary>
    public static class LoginSheet
    {
        /// <summary>아이디 로그인 창. signup이면 회원가입(/api/auth/signup → 바로 로그인), role = student · instructor</summary>
        public static void Open(VisualElement root, Action done, bool signup = false, string role = "student")
        {
            var dim = new VisualElement { pickingMode = PickingMode.Position };
            dim.style.position = Position.Absolute;
            dim.style.left = 0; dim.style.top = 0; dim.style.right = 0; dim.style.bottom = 0;
            dim.style.backgroundColor = new Color(0, 0, 0, 0.35f);
            dim.style.justifyContent = Justify.Center; dim.style.alignItems = Align.Center;
            root.Add(dim);

            var panel = new VisualElement { pickingMode = PickingMode.Position };
            panel.style.width = 345;
            panel.style.backgroundColor = C(0xFBFBF7);
            Radius(panel, 28);
            panel.style.paddingLeft = 22; panel.style.paddingRight = 22; panel.style.paddingTop = 24; panel.style.paddingBottom = 22;
            dim.Add(panel);
            var t = Lbl(signup ? "WEIV 회원가입" : "WEIV 계정으로 로그인", "b", 19, C(0x1F2022), 0); panel.Add(t);
            var d = Lbl(signup ? $"노트북 앱에서도 이 아이디로 로그인해요 · {(role == "instructor" ? "강사" : "수강생")} 계정" : "노트북 앱에서 쓰는 아이디·비밀번호를 넣어 주세요", "r", 13, C(0x575A56), 0);
            d.style.whiteSpace = WhiteSpace.Normal; d.style.marginTop = 6; d.style.marginBottom = 14; panel.Add(d);
            var id = Field("아이디", false, signup ? "" : LessonClient.User);
            var pw = Field("비밀번호", true, "");
            panel.Add(id); panel.Add(pw);
            var msg = Lbl("", "m", 13, C(0xB4232A), 0); msg.style.whiteSpace = WhiteSpace.Normal; msg.style.marginTop = 8; panel.Add(msg);

            var row = new VisualElement(); row.style.flexDirection = FlexDirection.Row; row.style.marginTop = 14; panel.Add(row);
            var cancel = Btn("취소", new Color(0, 0, 0, 0.06f), C(0x202124), () => dim.RemoveFromHierarchy());
            cancel.style.marginRight = 8;
            row.Add(cancel);
            bool busy = false;
            VisualElement ok = null;
            ok = Btn(signup ? "가입하기" : "로그인", C(0x1E1F22), Color.white, async () =>
            {
                if (busy) return;
                busy = true; msg.text = signup ? "가입하는 중…" : "로그인하는 중…"; msg.style.color = C(0x575A56);
                string err = signup ? await LessonClient.Signup(id.value, pw.value, role) : null;
                if (err == null) err = await LessonClient.Login(id.value, pw.value);
                busy = false;
                if (err != null) { msg.text = err; msg.style.color = C(0xB4232A); return; }
                dim.RemoveFromHierarchy();
                done?.Invoke();
            });
            row.Add(ok);
        }

        static TextField Field(string hint, bool password, string value)
        {
            var f = new TextField { isPasswordField = password, value = value, hideMobileInput = true, autoCorrection = false };
            if (!password) f.keyboardType = TouchScreenKeyboardType.EmailAddress;      // 아이디 첫 글자가 대문자로 바뀌지 않게
            f.textEdition.placeholder = hint;
            f.textEdition.hidePlaceholderOnFocus = true;
            f.style.height = 48; f.style.marginLeft = 0; f.style.marginRight = 0; f.style.marginTop = 8;
            f.AddToClassList("f-noto-r");
            var input = f.Q(TextField.textInputUssName);
            if (input != null)
            {
                input.style.backgroundColor = Color.white;
                Radius(input, 14);
                UiKit.Border(input, 1, C(0xCBD5E2));
                input.style.paddingLeft = 14; input.style.fontSize = 16; input.style.color = C(0x202124);
                input.AddToClassList("f-noto-r");
            }
            return f;
        }

        static VisualElement Btn(string s, Color bg, Color fg, Action a)
        {
            var b = new VisualElement { pickingMode = PickingMode.Position };
            b.style.flexGrow = 1; b.style.height = 50; b.style.backgroundColor = bg;
            Radius(b, 25);
            b.style.justifyContent = Justify.Center;
            var l = Lbl(s, "m", 16, fg, 0); l.style.unityTextAlign = TextAnchor.MiddleCenter; b.Add(l);
            Click(b, a);
            return b;
        }
    }

    /// <summary>
    /// 수업 달력 (12/10 범관): 수업 칩 가운데를 누르면 아래에서 올라온다.
    /// 수업 있는 날 = 초록 점, 지금 보는 수업의 날 = 검은 동그라미, 오늘 = 테두리. 수업 없는 날은 흐리고 안 눌림.
    /// 날짜를 누르면 수업이 하나면 바로 그 수업, 여럿이면 아래에 그날 수업 시간 목록. 위 ‹ › 로 달 바꾸기
    /// </summary>
    public static class LessonCalendar
    {
        static readonly Color Ink = C(0x1E1F22), Muted = C(0x68746F), Dot = C(0x8FB33A);

        public static void Open(VisualElement root, List<LessonClient.LessonInfo> lessons, long currentId, Action<long> pick)
        {
            var byDay = new Dictionary<DateTime, List<(LessonClient.LessonInfo l, DateTime t)>>();
            DateTime? curDay = null;
            foreach (var l in lessons)
            {
                if (!DateTime.TryParse(l.startedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d)) continue;
                var t = d.ToLocalTime();
                if (!byDay.TryGetValue(t.Date, out var list)) byDay[t.Date] = list = new List<(LessonClient.LessonInfo, DateTime)>();
                list.Add((l, t));
                if (l.id == currentId) curDay = t.Date;
            }
            foreach (var list in byDay.Values) list.Sort((a, b) => a.t.CompareTo(b.t));
            var focus = curDay ?? DateTime.Now.Date;
            var month = new DateTime(focus.Year, focus.Month, 1);

            // 어둡게 깐 바탕 + 아래 흰 창 (Sheet와 같은 모양)
            var dim = new VisualElement { pickingMode = PickingMode.Position };
            dim.style.position = Position.Absolute;
            dim.style.left = 0; dim.style.top = 0; dim.style.right = 0; dim.style.bottom = 0;
            dim.style.backgroundColor = new Color(0, 0, 0, 0.35f);
            dim.style.justifyContent = Justify.FlexEnd; dim.style.alignItems = Align.Center;
            root.Add(dim);
            Click(dim, () => dim.RemoveFromHierarchy());

            var panel = new VisualElement { pickingMode = PickingMode.Position };
            panel.style.width = Length.Percent(100); panel.style.maxWidth = 420;
            panel.style.backgroundColor = new Color(0.98f, 0.98f, 0.97f, 1f);
            panel.style.borderTopLeftRadius = 28; panel.style.borderTopRightRadius = 28;
            panel.style.paddingLeft = 18; panel.style.paddingRight = 18; panel.style.paddingTop = 22; panel.style.paddingBottom = 34;
            panel.RegisterCallback<PointerUpEvent>(e => e.StopPropagation());
            panel.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            dim.Add(panel);
            var grab = new VisualElement { pickingMode = PickingMode.Ignore };
            grab.style.width = 40; grab.style.height = 5; grab.style.alignSelf = Align.Center; grab.style.marginTop = -10; grab.style.marginBottom = 10;
            grab.style.backgroundColor = new Color(0, 0, 0, 0.15f);
            Radius(grab, 2.5f);
            panel.Add(grab);

            // 위 줄: "2026년 12월"  ‹ ›
            var head = new VisualElement(); head.style.flexDirection = FlexDirection.Row; head.style.alignItems = Align.Center; head.style.height = 40;
            var title = Lbl("", "b", 18, Ink, 0); title.style.flexGrow = 1; title.style.paddingLeft = 4; head.Add(title);
            panel.Add(head);
            var grid = new VisualElement(); grid.style.flexDirection = FlexDirection.Row; grid.style.flexWrap = Wrap.Wrap; grid.style.marginTop = 6;
            var day = new VisualElement(); day.style.marginTop = 8;
            Action<DateTime> showMonth = null;
            Action<DateTime> showDay = date =>
            {
                day.Clear();
                if (!byDay.TryGetValue(date, out var list)) return;
                var line = new VisualElement(); line.style.height = 1; line.style.backgroundColor = new Color(0, 0, 0, 0.08f); line.style.marginBottom = 10; day.Add(line);
                var h = Lbl($"{date.Month}/{date.Day} 수업 {list.Count}개", "b", 14, Ink, 0); h.style.paddingLeft = 4; h.style.marginBottom = 2; day.Add(h);
                var sv = new ScrollView(ScrollViewMode.Vertical); sv.style.maxHeight = 200; day.Add(sv);
                foreach (var (l, t) in list)
                {
                    bool on = l.id == currentId;
                    var row = new VisualElement { pickingMode = PickingMode.Position };
                    row.style.flexDirection = FlexDirection.Row; row.style.alignItems = Align.Center;
                    row.style.height = 46; row.style.paddingLeft = 16; row.style.paddingRight = 16; row.style.marginTop = 6;
                    Radius(row, 16);
                    row.style.backgroundColor = on ? Ink : new Color(0, 0, 0, 0.04f);
                    string name = string.IsNullOrWhiteSpace(l.title) ? "수업" : l.title;
                    var lb = Lbl($"{t:HH:mm}  {name}", "m", 15, on ? Color.white : C(0x202124), 0); lb.style.flexGrow = 1; row.Add(lb);
                    if (on) row.Add(Lbl("보는 중", "b", 13, Color.white, 0));
                    long id = l.id;
                    Click(row, () => { dim.RemoveFromHierarchy(); if (id != currentId) pick(id); });
                    sv.Add(row);
                }
            };
            showMonth = m =>
            {
                month = m;
                title.text = $"{m.Year}년 {m.Month}월";
                grid.Clear(); day.Clear();
                foreach (var w in new[] { "일", "월", "화", "수", "목", "금", "토" })
                {
                    var c = Lbl(w, "m", 12, Muted, 0); c.style.width = Length.Percent(100f / 7f); c.style.height = 24;
                    c.style.unityTextAlign = TextAnchor.MiddleCenter; grid.Add(c);
                }
                int offset = (int)m.DayOfWeek, days = DateTime.DaysInMonth(m.Year, m.Month);
                for (int i = 0; i < offset; i++) { var e = new VisualElement(); e.style.width = Length.Percent(100f / 7f); e.style.height = 44; grid.Add(e); }
                var today = DateTime.Now.Date;
                for (int dnum = 1; dnum <= days; dnum++)
                {
                    var date = new DateTime(m.Year, m.Month, dnum);
                    bool has = byDay.TryGetValue(date, out var list), sel = curDay == date;
                    var cell = new VisualElement { pickingMode = has ? PickingMode.Position : PickingMode.Ignore };
                    cell.style.width = Length.Percent(100f / 7f); cell.style.height = 44;
                    cell.style.alignItems = Align.Center; cell.style.justifyContent = Justify.Center;
                    var circle = new VisualElement { pickingMode = PickingMode.Ignore };
                    circle.style.width = 36; circle.style.height = 36; Radius(circle, 18);
                    circle.style.alignItems = Align.Center; circle.style.justifyContent = Justify.Center;
                    if (sel) circle.style.backgroundColor = Ink;
                    else if (date == today)
                    {
                        circle.style.borderTopWidth = circle.style.borderBottomWidth = circle.style.borderLeftWidth = circle.style.borderRightWidth = 1;
                        circle.style.borderTopColor = circle.style.borderBottomColor = circle.style.borderLeftColor = circle.style.borderRightColor = new Color(0, 0, 0, 0.35f);
                    }
                    var n = Lbl(dnum.ToString(), has ? "b" : "r", 15, sel ? Color.white : has ? Ink : new Color(0, 0, 0, 0.25f), 0);
                    n.style.unityTextAlign = TextAnchor.MiddleCenter;
                    circle.Add(n);
                    cell.Add(circle);
                    if (has)
                    {
                        var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                        dot.style.position = Position.Absolute; dot.style.bottom = 1; dot.style.width = 6; dot.style.height = 6; Radius(dot, 3);
                        dot.style.backgroundColor = Dot;
                        cell.Add(dot);
                        var dl = list;
                        Click(cell, () =>
                        {
                            if (dl.Count == 1) { dim.RemoveFromHierarchy(); if (dl[0].l.id != currentId) pick(dl[0].l.id); }
                            else showDay(date);
                        });
                    }
                    grid.Add(cell);
                }
                if (curDay.HasValue && curDay.Value.Year == m.Year && curDay.Value.Month == m.Month && byDay[curDay.Value].Count > 1) showDay(curDay.Value);
            };
            foreach (int dm in new[] { -1, 1 })
            {
                var b = new VisualElement { pickingMode = PickingMode.Position };
                b.style.width = 40; b.style.height = 40; Radius(b, 20);
                b.style.backgroundColor = new Color(0, 0, 0, 0.04f); b.style.marginLeft = 6;
                var ic = new VisualElement { pickingMode = PickingMode.Ignore };
                ic.AddToClassList("img"); ic.AddToClassList("i-sc-chev31");
                UiKit.Pos(ic, dm < 0 ? 9 : 11, 10, 20, 20);
                if (dm < 0) ic.style.rotate = new Rotate(180);
                b.Add(ic);
                int step = dm;
                Click(b, () => showMonth(month.AddMonths(step)));
                head.Add(b);
            }
            panel.Add(grid);
            panel.Add(day);
            showMonth(month);
        }
    }
}
