using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.Phone.UI
{
    /// <summary>
    /// 05 홈 · 마이페이지 (Figma 세로 184:906 · 가로 500:46297).
    /// 카드·목록이 많아 UXML 대신 코드로 쌓는다. 위치·크기·색은 Figma 값 그대로 (단위 pt).
    ///
    /// 구성: 화면을 7조각으로 나눠 한 번 만들고, 폰 방향에 따라 조각을 옮겨 붙인다.
    /// - 세로: 한 줄로 길게 스크롤 (393×1960) + 아래 고정 "레슨 입장 준비" 버튼·아래 메뉴
    /// - 가로: 위 메뉴 고정 + 왼쪽 칸(인사·프로필·연습 자료) / 오른쪽 칸(다음 레슨·이번 주 계획·레슨 노트) 따로 스크롤, 모두 0.9배
    /// 값: 이름·역할만 03·04에서 입력한 실제 값, 나머지(레벨·일정·노트 등)는 Figma 데모 값 (서버가 생기면 C와 연결)
    /// </summary>
    public class HomeScreen
    {
        /// <summary>버튼이 갈 곳. PhoneScreens가 화면을 바꾼다</summary>
        public enum Go { Prep, Room, Settings, Chat, Lesson, Practice, Notes, Plan }

        const float LandScale = 0.9f;

        readonly Action<Go, string> _go;
        readonly ScrollView _main, _left, _right;
        readonly VisualElement _mainPage, _leftPage, _rightPage, _navSlot, _footer, _status;
        readonly VisualElement _nav, _header, _profile, _lesson, _plan, _notes, _practice;
        readonly ScrollView _notesScroll, _practiceScroll;

        public HomeScreen(VisualElement tree, string name, string role, Action<Go, string> go)
        {
            _go = go;
            _main = tree.Q<ScrollView>("scroll-main");
            _left = tree.Q<ScrollView>("scroll-left");
            _right = tree.Q<ScrollView>("scroll-right");
            _navSlot = tree.Q("nav-slot");
            _footer = tree.Q("footer");
            _status = tree.Q("statusbar");
            foreach (var sv in new[] { _main, _left, _right }) SetupScroll(sv, ScrollViewMode.Vertical);

            _mainPage = Page(_main, 393, 1960, "home__page-main");
            _leftPage = Page(_left, 396, 700, null);
            _rightPage = Page(_right, 396, 847, null);

            _nav = BuildNav();
            _header = BuildHeader(name);
            _profile = BuildProfile(role);
            _lesson = BuildLesson();
            _plan = BuildPlan();
            _notes = BuildNotes(out _notesScroll);
            _practice = BuildPractice(out _practiceScroll);
            BuildFooter();
        }

        // ───────────── 배치 (방향이 바뀔 때마다) ─────────────

        /// <summary>세로 = 긴 한 줄, 가로 = 두 칸</summary>
        public void Arrange(bool portrait)
        {
            Show(_main, portrait); Show(_footer, portrait); Show(_status, portrait);
            Show(_left, !portrait); Show(_right, !portrait); Show(_navSlot, !portrait);
            if (portrait)
            {
                Put(_nav, _mainPage, 18, 64, 1);
                Put(_header, _mainPage, 16, 132, 1);
                Put(_profile, _mainPage, 16, 204, 1);
                Put(_lesson, _mainPage, 16, 512, 1);
                Put(_plan, _mainPage, 16, 808, 1);
                Put(_notes, _mainPage, 0, 1196, 1);
                Put(_practice, _mainPage, 0, 1444, 1);
                _notesScroll.style.width = 393;
                _practiceScroll.style.width = 393;
            }
            else
            {
                // Figma 가로: 위 메뉴 (20,12) · 왼쪽 칸 (20,76) · 오른쪽 칸 (436,76), 칸 안은 세로 배치의 0.9배
                Put(_nav, _navSlot, 0, 0, LandScale);
                Put(_header, _leftPage, 0, 0, LandScale);
                Put(_profile, _leftPage, 0, 101.7f, LandScale);
                Put(_practice, _leftPage, 0, 380f, LandScale);
                Put(_lesson, _rightPage, 0, 0, LandScale);
                Put(_plan, _rightPage, 0, 273.6f, LandScale);
                Put(_notes, _rightPage, 0, 630f, LandScale);
                _notesScroll.style.width = 430;      // ×0.9 = Figma 387
                _practiceScroll.style.width = 430;
            }
        }

        static void Show(VisualElement e, bool on) { if (e != null) e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None; }

        static void Put(VisualElement section, VisualElement parent, float x, float y, float scale)
        {
            if (section.parent != parent) parent.Add(section);
            section.style.left = x;
            section.style.top = y;
            section.style.scale = new Scale(new Vector3(scale, scale, 1));
        }

        static void SetupScroll(ScrollView sv, ScrollViewMode mode)
        {
            sv.mode = mode;
            sv.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.touchScrollBehavior = ScrollView.TouchScrollBehavior.Elastic;
        }

        static VisualElement Page(ScrollView sv, float w, float h, string cls)
        {
            var page = new VisualElement();
            page.style.width = w;
            page.style.height = h;
            if (cls != null) page.AddToClassList(cls);
            sv.Add(page);
            return page;
        }

        static VisualElement Section(float w, float h)
        {
            var s = new VisualElement { pickingMode = PickingMode.Ignore };
            s.style.position = Position.Absolute;
            s.style.width = w;
            s.style.height = h;
            s.style.transformOrigin = new TransformOrigin(new Length(0), new Length(0), 0);
            return s;
        }

        // ───────────── 조각들 (좌표는 조각 왼쪽 위 기준, 세로 Figma에서 뺀 값) ─────────────

        /// <summary>위 메뉴 (세로 18,64 · 357×48): 홈 / 입장 준비 / 레슨 룸 / 설정</summary>
        VisualElement BuildNav()
        {
            var s = Section(357, 48);
            var bar = Box(s, 0, 0, 357, 48, "glass"); Radius(bar, 24);
            var pill = Box(s, 4, 4, 85, 40); Radius(pill, 20); pill.style.backgroundColor = Ink2;
            T(s, 40.5f, 15, "홈", "m", 13, Ink, -0.13f);
            T(s, 108.25f, 15, "입장 준비", "r", 13, Dim, -0.13f);
            T(s, 201.5f, 15, "레슨 룸", "r", 13, Dim, -0.13f);
            T(s, 296.25f, 15, "설정", "r", 13, Dim, -0.13f);
            Hot(s, 91, 4, 87, 40, Go.Prep, "입장 준비");
            Hot(s, 178, 4, 87, 40, Go.Room, "레슨 룸");
            Hot(s, 266, 4, 87, 40, Go.Settings, "설정");
            return s;
        }

        /// <summary>인사 (세로 16,132): 아바타 · 안녕하세요 · 김지우님의 마이페이지 · 알림</summary>
        VisualElement BuildHeader(string name)
        {
            var s = Section(361, 54);
            Img(s, 0, 0, 54, 54, "avatar_green");
            CT(s, 0, 0, 54, 54, Initials(name), "b", 16, Leaf, -0.16f);
            T(s, 66, 3, "안녕하세요,", "r", 13, Dim, -0.13f);
            T(s, 66, 22, name + "님의 마이페이지", "b", 22, Ink2, -0.66f);
            var bell = Circle(s, 315, 4, 44, Color.clear); bell.AddToClassList("glass");
            Img(s, 325, 14, 24, 24, "icon_bell");
            var badge = Circle(s, 343, 10, 9, Pink); Border(badge, 2, Bg);
            return s;
        }

        /// <summary>프로필 카드 + 숫자 3칸 (세로 16,204 · 361×282)</summary>
        VisualElement BuildProfile(string role)
        {
            var s = Section(361, 282);
            var card = Box(s, 0, 0, 361, 150, "glass"); Radius(card, 28);

            var chips = Row(s, 18, 18, 6);
            Chip(chips, role == "teacher" ? "강사" : "수강생", "b", 11.5f, Ink, Green, null, 26);
            Chip(chips, "K-pop · 중급", "m", 11.5f, Ink2, White(0.05f), White(0.1f), 26);
            Chip(chips, "데모 강사 반", "m", 11.5f, Ink2, White(0.05f), White(0.1f), 26);
            Img(s, 321, 18, 22, 22, "icon_edit");

            T(s, 18, 58, "LEVEL", "m", 10, Dim, 1.4f, outfit: true);
            Dots(s, 18, 76, 36.4f, "07", Ink2, 0.12f);
            T(s, 116, 58, "이번 달 목표", "r", 12, Dim, -0.12f);
            T(s, 279, 58, "출석 11 / 16회", "r", 12, Dim, -0.12f);
            var track = Box(s, 116, 82, 227, 8); Radius(track, 4); track.style.backgroundColor = White(0.1f);
            var fill = Box(s, 116, 82, 154.36f, 8); Radius(fill, 4); fill.style.backgroundColor = Green;
            T(s, 116, 100, "68%", "sb", 20, Ink2, -0.4f, outfit: true);
            T(s, 234, 105, "다음 레벨까지 320 XP", "r", 12, Dim, -0.12f);

            // 숫자 3칸 (y 162, 115×120)
            var a = Box(s, 0, 162, 115, 120); Radius(a, 24); a.style.backgroundColor = Ink2;
            Stat(a, "연습 시간", new Color(0.04f, 0.04f, 0.04f, 0.55f), Black(0.078f), "icon_ur_ink", "34.5h", 23.8f, Ink, 0.1f, "이번 달 +4.2h", C(0x5E7A22));
            var b = Img(s, 123, 162, 115, 120, "card_stat_green");
            Stat(b, "정렬도", LeafA(0.65f), Black(0.078f), "icon_ur_dark", "92%", 28, Leaf, 0.1f, "지난주 대비 +7%", Leaf);
            var c = Box(s, 246, 162, 115, 120, "glass"); Radius(c, 24);
            Stat(c, "연속 연습", Dim, White(0.12f), "icon_ur_light", "12", 28, Green, 0.1f, "최고 기록 18일", Dim);
            T(c, 63, 62, "일", "b", 13, Ink2, -0.13f);
            return s;
        }

        void Stat(VisualElement card, string label, Color labelColor, Color circle, string icon, string value, float h, Color on, float dim, string sub, Color subColor)
        {
            T(card, 14, 14, label, "m", 11.5f, labelColor, -0.115f);
            Circle(card, 77, 8, 26, circle);
            Img(card, 83, 14, 14, 14, icon);
            Dots(card, 14, 48, h, value, on, dim);
            T(card, 14, 92, sub, "m", 10.5f, subColor, -0.105f);
        }

        /// <summary>다음 레슨 카드 + 오늘 일정 막대 (세로 16,512 · 361×264)</summary>
        VisualElement BuildLesson()
        {
            var s = Section(361, 264);
            T(s, 2, 0, "다음 레슨", "b", 19, Ink2, -0.38f);
            T(s, 262, 5, "오늘 · 11월 10일 (화)", "r", 12.5f, Dim, -0.125f);

            Img(s, -48, 34 - 48, 361 + 96, 168 + 96, "card_next_lesson_shadow");
            var card = Img(s, 0, 34, 361, 168, "card_next_lesson");
            card.pickingMode = PickingMode.Position;
            Click(card, () => _go(Go.Prep, "입장 준비"));
            T(card, 20, 20, "PRIVATE LESSON · 비공개", "b", 10.5f, LeafA(0.66f), 1.26f);
            Dots(card, 20, 44, 43.4f, "19:00", Leaf, 0.1f);
            T(card, 20, 102, "After LIKE · 후렴 파트", "b", 16, Leaf, -0.16f);
            T(card, 20, 126, "데모 강사 · 45분 · 녹화 기본 OFF", "r", 12.5f, LeafA(0.7f), -0.125f);
            var t = Circle(card, 287, 20, 30, Ink); Border(t, 2, C(0xE4EFC4));
            CT(card, 287, 20, 30, 30, "강", "b", 12, Green, -0.12f);
            var me = Circle(card, 309, 20, 30, Ink2); Border(me, 2, C(0xE4EFC4));
            CT(card, 309, 20, 30, 30, "나", "b", 12, Ink, -0.12f);
            Circle(card, 297, 104, 44, Ink);
            Img(card, 308, 115, 22, 22, "icon_ur_green");

            // 오늘 일정 (막대 y 212)
            var bar = Box(s, 0, 212, 361, 52); Radius(bar, 26); bar.style.backgroundColor = Ink2;
            T(s, 20, 229, "Today", "sb", 13, Ink, -0.13f, outfit: true);
            T(s, 84, 231, "18:00", "r", 10.5f, Black(0.45f), -0.105f, outfit: true);
            var slot = Box(s, 124, 217, 168, 42); Radius(slot, 21); slot.style.backgroundColor = Green;
            CT(s, 124, 217, 168, 42, "19:00 – 19:45 레슨", "b", 13, Ink, -0.13f);
            var now = Box(s, 154, 208, 2, 60); Radius(now, 1); now.style.backgroundColor = Pink;
            Circle(s, 150, 204, 10, Pink);
            Circle(s, 309, 217, 42, Ink);
            Img(s, 319, 227, 22, 22, "icon_cal");
            return s;
        }

        /// <summary>이번 주 계획 (세로 16,808 · 361×364): 요일 7칸 + 할 일 4개</summary>
        VisualElement BuildPlan()
        {
            var s = Section(361, 364);
            T(s, 2, 0, "이번 주 계획", "b", 19, Ink2, -0.38f);
            T(s, 266, 5, "2 / 4 완료", "m", 12.5f, Dim, -0.125f);
            var more = Circle(s, 323, -4, 36, Color.clear); more.AddToClassList("glass");
            Img(s, 331, 4, 20, 20, "icon_plus");
            var card = Box(s, 0, 42, 361, 322, "glass"); Radius(card, 28);

            string[] wd = { "월", "화", "수", "목", "금", "토", "일" };
            for (int i = 0; i < 7; i++)
            {
                float x = 18 + 47.8f * i;
                CT(s, x, 60, 36, 14, wd[i], "m", 11, i == 1 ? Green : Dim, -0.11f);
                switch (i)
                {
                    case 0:   // 월: 끝남
                        Circle(s, x, 80, 36, Ink2);
                        Img(s, x + 9, 89, 18, 18, "icon_done");
                        break;
                    case 1:   // 화: 오늘
                        var ring = Circle(s, x - 3, 77, 42, Color.clear); Border(ring, 1.5f, Green); ring.style.opacity = 0.6f;
                        Circle(s, x, 80, 36, Green);
                        CT(s, x, 80, 36, 36, "10", "b", 14, Ink, 0, outfit: true);
                        break;
                    case 3:   // 목: 레슨 있는 날
                        var d = Circle(s, x, 80, 36, White(0.05f)); Border(d, 1.5f, Pink);
                        CT(s, x, 80, 36, 36, "12", "sb", 14, Ink2, 0, outfit: true);
                        Circle(s, x + 15, 120, 6, Pink);
                        break;
                    default:
                        var g = Circle(s, x, 80, 36, White(0.05f)); Border(g, 1, White(0.1f));
                        CT(s, x, 80, 36, 36, (9 + i).ToString(), "m", 14, i >= 5 ? Ink2Alpha(0.3f) : Ink2, 0, outfit: true);
                        break;
                }
            }
            var div = Box(s, 18, 138, 325, 1); div.style.backgroundColor = White(0.12f);

            Task(s, 154, true, "기본 스텝 8카운트 3회 반복", "연습 자료 01 · 완료", null);
            Task(s, 204, true, "후렴 훅 동작 0.5배속 따라하기", "연습 자료 04 · 완료", null);
            var c1 = Task(s, 254, false, "2절 왼팔 라인 교정", "강사 코멘트 · 2절 8카운트", "+18°");
            if (c1 != null) c1.style.backgroundColor = Pink;
            var c2 = Task(s, 304, false, "레슨 전 카메라·마이크 점검", "오늘 19:00 전까지", "D-0");
            if (c2 != null) { c2.style.backgroundColor = White(0.05f); Border(c2, 1, White(0.1f)); c2.Q<Label>().style.color = Ink2; }
            return s;
        }

        VisualElement Task(VisualElement s, float y, bool done, string title, string sub, string chip)
        {
            if (done)
            {
                Circle(s, 18, y + 4, 24, Green);
                Img(s, 22, y + 8, 16, 16, "icon_check_ink");
            }
            else
            {
                var r = Circle(s, 18, y + 4, 24, Color.clear); Border(r, 1.5f, Ink2Alpha(0.35f));
            }
            T(s, 54, y, title, "m", 14.5f, done ? Dim : Ink2, -0.145f);
            T(s, 54, y + 21, sub, "r", 11.5f, Ink2Alpha(0.3f), -0.115f);
            if (chip == null) return null;
            var c = Box(s, 297, y + 4, 46, 26); Radius(c, 13);
            c.style.alignItems = Align.Center; c.style.justifyContent = Justify.Center;
            var l = Lbl(chip, "sb", 11.5f, Ink, -0.115f, outfit: true);
            c.Add(l);
            return c;
        }

        /// <summary>레슨 노트 (세로 0,1196 · 393×216): 가로로 넘기는 카드 3장</summary>
        VisualElement BuildNotes(out ScrollView scroll)
        {
            var s = Section(393, 216);
            T(s, 18, 0, "레슨 노트", "b", 19, Ink2, -0.38f);
            var add = Box(s, 296, 0, 79, 30); Radius(add, 15); add.style.backgroundColor = White(0.05f); Border(add, 1, White(0.1f));
            Img(add, 12, 8, 14, 14, "icon_note");
            T(add, 31, 6, "새 노트", "m", 12, Ink2, -0.12f);

            scroll = new ScrollView();
            SetupScroll(scroll, ScrollViewMode.Horizontal);
            Pos(scroll, 0, 40, 393, 176);
            s.Add(scroll);
            var page = Page(scroll, 806, 176, null);

            // 1 강사 코멘트 (밝은 초록)
            var n1 = Img(page, 16, 0, 250, 172, "card_note_green");
            NoteChips(n1, ("강사 코멘트", Color.white, Ink, 79), ("+18°", Green, Ink, 52));
            Circle(n1, 206, 12, 32, Ink); Img(n1, 213, 19, 18, 18, "icon_ur_green");
            NoteBody(n1, "왼팔을 조금 더 뒤로,\n어깨 높이는 유지해 주세요", Leaf);
            Circle(n1, 16, 130, 26, Ink); CT(n1, 16, 130, 26, 26, "강", "b", 10.5f, Green, -0.105f);
            T(n1, 50, 135, "데모 강사 · 2절 8카운트", "m", 11.5f, LeafA(0.65f), -0.115f);

            // 2 내 메모 (흰색)
            var n2 = Box(page, 278, 0, 250, 172); Radius(n2, 28); n2.style.backgroundColor = Ink2;
            NoteChips(n2, ("내 메모", Ink, Green, 58));
            Circle(n2, 206, 12, 32, Ink); Img(n2, 213, 19, 18, 18, "icon_ur_white");
            NoteBody(n2, "후렴 들어갈 때 시선은\n정면, 턱은 살짝 아래로", Ink);
            Circle(n2, 16, 130, 26, Ink); CT(n2, 16, 130, 26, 26, "나", "b", 10.5f, Green, -0.105f);
            T(n2, 50, 135, "11.08 · 개인 연습", "m", 11.5f, Black(0.55f), -0.115f);

            // 3 AI 요약 (분홍)
            var n3 = Img(page, 540, 0, 250, 172, "card_note_pink");
            NoteChips(n3, ("AI 요약", Color.white, White(0.2f), 59), ("0.3s", Color.white, White(0.2f), 52));
            Circle(n3, 206, 12, 32, White(0.18f)); Img(n3, 213, 19, 18, 18, "icon_ur_white");
            NoteBody(n3, "상체 회전이 0.3초 늦어요.\n브릿지 구간을 반복해 보세요", Color.white);
            Circle(n3, 16, 130, 26, White(0.2f)); CT(n3, 16, 130, 26, 26, "AI", "b", 10.5f, Color.white, -0.105f, outfit: true);
            T(n3, 50, 135, "레슨 #3 자동 분석", "m", 11.5f, White(0.7f), -0.115f);

            foreach (var n in new[] { n1, n2, n3 }) { n.pickingMode = PickingMode.Position; Click(n, () => _go(Go.Notes, "레슨 노트")); }
            return s;
        }

        void NoteChips(VisualElement card, params (string text, Color fg, Color bg, float w)[] chips)
        {
            float x = 16;
            foreach (var c in chips)
            {
                var b = Box(card, x, 16, c.w, 26); Radius(b, 13); b.style.backgroundColor = c.bg;
                b.style.alignItems = Align.Center; b.style.justifyContent = Justify.Center;
                b.Add(Lbl(c.text, "sb", 11.5f, c.fg, -0.115f, outfit: true));
                x += c.w + 6;
            }
        }

        void NoteBody(VisualElement card, string text, Color color)
        {
            var l = T(card, 16, 56, text, "b", 15.5f, color, -0.155f);
            l.style.width = 220;
        }

        /// <summary>수업 전 연습 자료 (세로 0,1444 · 393×330): 가로로 넘기는 카드 5장</summary>
        VisualElement BuildPractice(out ScrollView scroll)
        {
            var s = Section(393, 330);
            T(s, 18, 0, "수업 전 연습 자료", "b", 19, Ink2, -0.38f);
            Circle(s, 170, 2, 26, Green); CT(s, 170, 2, 26, 26, "5", "b", 11.5f, Ink, 0, outfit: true);
            T(s, 309, 5, "전체 보기", "m", 12.5f, Dim, -0.125f);
            Img(s, 359, 6, 16, 16, "icon_chev");
            Hot(s, 300, 0, 80, 26, Go.Practice, "연습 자료");
            T(s, 18, 30, "레슨 전에 기본 동작을 미리 따라 해 보세요", "r", 13, Dim, -0.13f);

            scroll = new ScrollView();
            SetupScroll(scroll, ScrollViewMode.Horizontal);
            Pos(scroll, 0, 62, 393, 268);
            s.Add(scroll);
            var page = Page(scroll, 1080, 268, null);

            var items = new[]
            {
                (n: 1, kick: "01 · 영상", title: "기본 스텝\n8카운트", dur: "02:30", level: 1, skel: new Rect(132.96f, 145.78f, 48.48f, 67.584f)),
                (n: 2, kick: "02 · 영상", title: "아이솔레이션\n웨이브", dur: "03:10", level: 2, skel: new Rect(134.64f, 145.78f, 37.944f, 67.8f)),
                (n: 3, kick: "03 · 3D 따라하기", title: "팔 라인\n정렬 체크", dur: "01:45", level: 1, skel: new Rect(140.64f, 139.44f, 33.6f, 74.136f)),
                (n: 4, kick: "04 · 영상", title: "후렴 훅\n동작 분해", dur: "04:20", level: 3, skel: new Rect(147.36f, 145.78f, 31.2f, 67.104f)),
                (n: 5, kick: "05 · PDF 자료", title: "카운트 시트\nAfter LIKE", dur: "12P", level: 0, skel: Rect.zero),
            };
            foreach (var it in items)
            {
                bool dark = it.n == 3;                 // 3번만 밝은 초록 카드 → 글자가 진한 색
                bool pdf = it.n == 5;
                Color fg = dark ? Leaf : Color.white;
                Color fg70 = dark ? LeafA(0.7f) : White(0.7f);
                var c = Img(page, 16 + 212 * (it.n - 1), 0, 200, 264, "card_practice_" + it.n);
                c.pickingMode = PickingMode.Position;
                string title = it.title.Replace("\n", " ");
                Click(c, () => _go(Go.Practice, title));

                T(c, 16, 16, it.kick, "m", 11, fg70, -0.11f);
                Img(c, 168, 15, 16, 16, dark ? "icon_v_dark" : "icon_v_white");
                var tl = T(c, 16, 36, it.title, "b", 18, fg, -0.18f);
                tl.style.width = 170;
                Img(c, 13.6f, 167.4f, 172.8f, 41.04f, dark ? "arc_dark" : "arc_white");
                Circle(c, 96, 164, 8, dark ? Leaf : Color.white);
                Dots(c, 16, 96, pdf ? 37.8f : 30.8f, it.dur, fg, 0.16f);
                if (pdf) Img(c, 134, 148, 44, 44, "icon_doc");
                else Img(c, it.skel.x, it.skel.y, it.skel.width, it.skel.height, "skel_" + it.n);
                Circle(c, 16, 208, 40, dark ? Ink : Color.white);
                Img(c, 25, 217, 22, 22, pdf ? "icon_dl" : dark ? "icon_play_green" : "icon_play_ink");
                T(c, 66, 212, pdf ? "다운로드" : "따라하기", "b", 12.5f, fg, -0.125f);
                if (pdf) T(c, 66, 230, "PDF · 12쪽", "r", 10.5f, fg70, -0.105f);
                else Level(c, 66, 230, it.level, fg70);
            }
            return s;
        }

        /// <summary>"난이도 ●○○" (●○는 글꼴에 없어 점으로 그림)</summary>
        static void Level(VisualElement card, float x, float y, int level, Color color)
        {
            var row = Row(card, x, y, 0);
            row.style.alignItems = Align.Center;
            row.Add(Lbl("난이도", "r", 10.5f, color, -0.105f));
            for (int i = 0; i < 3; i++)
            {
                var d = new VisualElement { pickingMode = PickingMode.Ignore };
                d.style.width = 7; d.style.height = 7; d.style.marginLeft = i == 0 ? 4 : 1.5f;
                Radius(d, 3.5f);
                if (i < level) d.style.backgroundColor = color;
                else Border(d, 1, color);
                row.Add(d);
            }
        }

        /// <summary>세로 아래 고정: 흐림 + "레슨 입장 준비" + 아래 메뉴 5칸 (393×157)</summary>
        void BuildFooter()
        {
            if (_footer == null) return;
            var f = _footer;
            Img(f, 0, 0, 393, 157, "footer_fade");

            // 큰 버튼 (03·04 화면과 같은 초록 버튼)
            var cta = Box(f, 16, 8, 361, 58, "cta");
            cta.style.position = Position.Absolute;
            var sh = new VisualElement { pickingMode = PickingMode.Ignore }; sh.AddToClassList("cta__shadow"); cta.Add(sh);
            var btn = new VisualElement(); btn.AddToClassList("cta__btn"); cta.Add(btn);
            Click(btn, () => _go(Go.Prep, "입장 준비"));
            T(btn, 26, 17, "레슨 입장 준비", "m", 16, Ink, -0.16f);
            var chip = Box(btn, 197.8f, 13, 105.2f, 32); Radius(chip, 16); chip.style.backgroundColor = White(0.3f);
            chip.style.alignItems = Align.Center; chip.style.justifyContent = Justify.Center;
            chip.Add(Lbl("19:00 · D-0", "sb", 12, Ink, 0.24f, outfit: true));
            var circle = Box(btn, 310, 7, 44, 44, "cta__circle");
            var arrow = new VisualElement { pickingMode = PickingMode.Ignore }; arrow.AddToClassList("cta__arrow"); circle.Add(arrow);

            // 아래 메뉴 (16,78 · 360×65)
            var nav = Box(f, 16, 78, 360, 65, "glass"); Radius(nav, 32.5f); nav.style.backgroundColor = White(0.06f);
            var pill = Box(f, 24, 86, 71, 49); Radius(pill, 24.4f); pill.style.backgroundColor = C(0xBBD47D);
            Img(f, 43.2f, 103.2f, 14.1f, 14.1f, "nav_home");
            T(f, 64, 101, "홈", "r", 12.31f, Ink, -0.15f);
            Img(f, 132.2f, 103.2f, 13.7f, 14.1f, "nav_prep");
            Img(f, 200.2f, 103.2f, 14.1f, 14.1f, "nav_chat");
            Img(f, 210f, 91f, 16.3f, 16.3f, "nav_badge");
            CT(f, 210f, 91f, 16.3f, 16.3f, "2", "r", 10.18f, Color.white, 0, outfit: true);
            Img(f, 268.2f, 104.2f, 16f, 12.3f, "nav_lesson");
            Img(f, 337f, 103f, 14.7f, 14.7f, "nav_settings");
            Hot(f, 93, 85, 69, 51, Go.Prep, "입장 준비");
            Hot(f, 162, 85, 69, 51, Go.Chat, "채팅");
            Hot(f, 231, 85, 69, 51, Go.Lesson, "레슨");
            Hot(f, 300, 85, 69, 51, Go.Settings, "설정");
        }

        // ───────────── 이름 ─────────────

        /// <summary>아바타 글자: 한글 이름은 뒤 두 글자(김지우 → 지우), 영문은 첫 글자</summary>
        static string Initials(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "";
            if (HasHangul(name)) return name.Length <= 2 ? name : name.Substring(name.Length - 2);
            return name.Substring(0, 1).ToUpperInvariant();
        }

        static bool HasHangul(string s)
        {
            foreach (char c in s) if (c >= 0xAC00 && c <= 0xD7A3 || c >= 0x3131 && c <= 0x318E) return true;
            return false;
        }

        // ───────────── 그리기 도우미 ─────────────

        static readonly Color Ink = C(0x0A0A0A), Ink2 = C(0xF4F4F1), Green = C(0xBCD77A), Pink = C(0xF46AAC), Bg = C(0x050505);
        static readonly Color Dim = Ink2Alpha(0.55f);
        static readonly Color Leaf = C(0x0B1200);                // 초록 카드 위 진한 글자
        static Color LeafA(float a) => C(0x0B1200, a);
        static Color Ink2Alpha(float a) => C(0xF4F4F1, a);
        static Color White(float a) => new Color(1, 1, 1, a);
        static Color Black(float a) => new Color(0.04f, 0.04f, 0.04f, a);
        static Color C(uint rgb, float a = 1f) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a);

        static void Pos(VisualElement e, float x, float y, float w = -1, float h = -1)
        {
            e.style.position = Position.Absolute;
            e.style.left = x; e.style.top = y;
            if (w >= 0) e.style.width = w;
            if (h >= 0) e.style.height = h;
        }

        static VisualElement Box(VisualElement p, float x, float y, float w, float h, string cls = null)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            Pos(e, x, y, w, h);
            if (cls != null) e.AddToClassList(cls);
            p.Add(e);
            return e;
        }

        static VisualElement Img(VisualElement p, float x, float y, float w, float h, string image)
        {
            var e = Box(p, x, y, w, h, "img");
            e.AddToClassList("i-" + image.Replace('_', '-'));
            return e;
        }

        static VisualElement Circle(VisualElement p, float x, float y, float d, Color fill)
        {
            var e = Box(p, x, y, d, d);
            Radius(e, d / 2);
            e.style.backgroundColor = fill;
            return e;
        }

        static void Radius(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r;
        }

        static void Border(VisualElement e, float w, Color c)
        {
            e.style.borderTopWidth = w; e.style.borderBottomWidth = w; e.style.borderLeftWidth = w; e.style.borderRightWidth = w;
            e.style.borderTopColor = c; e.style.borderBottomColor = c; e.style.borderLeftColor = c; e.style.borderRightColor = c;
        }

        static VisualElement Row(VisualElement p, float x, float y, float gap)
        {
            var r = Box(p, x, y, -1, -1);
            r.style.flexDirection = FlexDirection.Row;
            if (gap > 0) r.userData = gap;
            return r;
        }

        /// <summary>둥근 칩 (글자 양옆 12, 칩 사이 6)</summary>
        static void Chip(VisualElement row, string text, string weight, float size, Color fg, Color bg, Color? border, float h)
        {
            var c = new VisualElement { pickingMode = PickingMode.Ignore };
            c.style.height = h;
            c.style.paddingLeft = 12; c.style.paddingRight = 12;
            c.style.justifyContent = Justify.Center;
            if (row.childCount > 0 && row.userData is float gap) c.style.marginLeft = gap;
            Radius(c, h / 2);
            c.style.backgroundColor = bg;
            if (border.HasValue) Border(c, 1, border.Value);
            c.Add(Lbl(text, weight, size, fg, -size / 100f));
            row.Add(c);
        }

        /// <summary>글자. Figma가 한글에 Outfit을 써도 Outfit에는 한글이 없어 Noto로 (SemiBold → Bold)</summary>
        static Label Lbl(string text, string weight, float size, Color color, float ls, bool outfit = false)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            bool useOutfit = outfit && !HasHangul(text);
            l.AddToClassList(useOutfit ? "f-outfit-" + weight : "f-noto-" + (weight == "sb" ? "b" : weight));
            l.style.fontSize = size;
            l.style.color = color;
            if (ls != 0) l.style.letterSpacing = ls;
            return l;
        }

        static Label T(VisualElement p, float x, float y, string text, string weight, float size, Color color, float ls = 0, bool outfit = false)
        {
            var l = Lbl(text, weight, size, color, ls, outfit);
            Pos(l, x, y);
            p.Add(l);
            return l;
        }

        /// <summary>상자 가운데 글자</summary>
        static Label CT(VisualElement p, float x, float y, float w, float h, string text, string weight, float size, Color color, float ls = 0, bool outfit = false)
        {
            var l = T(p, x, y, text, weight, size, color, ls, outfit);
            l.style.width = w; l.style.height = h;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            return l;
        }

        static DotMatrix Dots(VisualElement p, float x, float y, float h, string text, Color on, float dim)
        {
            var d = new DotMatrix(text, on, dim);
            Pos(d, x, y, DotMatrix.WidthFor(text, h), h);
            p.Add(d);
            return d;
        }

        void Hot(VisualElement p, float x, float y, float w, float h, Go go, string title)
        {
            var e = new VisualElement();
            Pos(e, x, y, w, h);
            e.AddToClassList("hot");
            p.Add(e);
            Click(e, () => _go(go, title));
        }

        static void Click(VisualElement e, Action a) => e.AddManipulator(new Clickable(a));
    }
}
