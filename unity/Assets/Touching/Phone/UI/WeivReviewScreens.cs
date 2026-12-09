using System;
using System.Collections.Generic;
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
            _lessonChip = Button(new Color(1, 1, 1, 0.95f), 22.5f, PickLesson, 1, LineC);
            _lessonText = Text("", 13, C(0x1E1F22), "m", TextAnchor.MiddleCenter);
            _lessonText.style.flexGrow = 1;
            _lessonText.style.overflow = Overflow.Hidden;
            _lessonText.style.textOverflow = TextOverflow.Ellipsis;
            _lessonText.style.whiteSpace = WhiteSpace.NoWrap;
            _lessonChip.style.paddingLeft = 12; _lessonChip.style.paddingRight = 12;
            _lessonChip.Add(_lessonText);
            Put(_lessonChip, 96, 23, 222, 45, 'C', 'T');
            Put(RoundIcon(45, "arrow_left", 19, () => go(_back, 0)), 328, 23, 45, 45, 'R', 'T');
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
            float top = Mathf.Max(SafeT, 0f);
            Pos(_list, 0, top, W, H - top);
        }

        void Rebuild()
        {
            _list.Clear();
            var c = _list.contentContainer;
            c.style.paddingTop = 10; c.style.paddingBottom = 40; c.style.alignItems = Align.Center;
            _lessonChip.style.display = ReviewStore.Lesson != null ? DisplayStyle.Flex : DisplayStyle.None;
            _lessonText.text = ReviewStore.LessonLabel(ReviewStore.Lesson);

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
                w.style.position = Position.Absolute; w.style.top = 14; w.style.right = 14;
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

        void PickLesson()
        {
            var items = new List<(string, bool, Action)>();
            foreach (var l in ReviewStore.Lessons)
            {
                long id = l.id;
                items.Add((ReviewStore.LessonLabel(l), ReviewStore.Lesson != null && ReviewStore.Lesson.id == id, () => ReviewStore.Load(id)));
            }
            Sheet.Open(Root, "수업 고르기", "내가 듣거나 가르친 수업 (최근 순)", items);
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
            Put(RoundIcon(52, "list_video", 22, () => go("ReviewList", 0)), 317, 24, 52, 52, 'R', 'T');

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
        }

        public override void Leave() => ReviewStore.Changed -= OnData;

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
            bool hasPrev = _index > 0, hasNext = _index < parts.Count - 1;
            _prev.style.opacity = hasPrev ? 1f : 0.35f;
            _prev.style.backgroundColor = hasPrev ? C(0x3B4350) : new Color(0, 0, 0, 0);
            _next.style.opacity = hasNext ? 1f : 0.35f;
            _next.style.backgroundColor = hasNext ? C(0x3B4350) : new Color(0, 0, 0, 0);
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
        public static void Open(VisualElement root, Action done)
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
            var t = Lbl("WEIV 계정으로 로그인", "b", 19, C(0x1F2022), 0); panel.Add(t);
            var d = Lbl("노트북 앱에서 쓰는 아이디·비밀번호를 넣어 주세요", "r", 13, C(0x575A56), 0);
            d.style.whiteSpace = WhiteSpace.Normal; d.style.marginTop = 6; d.style.marginBottom = 14; panel.Add(d);
            var id = Field("아이디", false, LessonClient.User);
            var pw = Field("비밀번호", true, "");
            panel.Add(id); panel.Add(pw);
            var msg = Lbl("", "m", 13, C(0xB4232A), 0); msg.style.whiteSpace = WhiteSpace.Normal; msg.style.marginTop = 8; panel.Add(msg);

            var row = new VisualElement(); row.style.flexDirection = FlexDirection.Row; row.style.marginTop = 14; panel.Add(row);
            var cancel = Btn("취소", new Color(0, 0, 0, 0.06f), C(0x202124), () => dim.RemoveFromHierarchy());
            cancel.style.marginRight = 8;
            row.Add(cancel);
            bool busy = false;
            VisualElement ok = null;
            ok = Btn("로그인", C(0x1E1F22), Color.white, async () =>
            {
                if (busy) return;
                busy = true; msg.text = "로그인하는 중…"; msg.style.color = C(0x575A56);
                string err = await LessonClient.Login(id.value, pw.value);
                busy = false;
                if (err != null) { msg.text = err; msg.style.color = C(0xB4232A); return; }
                dim.RemoveFromHierarchy();
                done?.Invoke();
            });
            row.Add(ok);
        }

        static TextField Field(string hint, bool password, string value)
        {
            var f = new TextField { isPasswordField = password, value = value };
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
}
