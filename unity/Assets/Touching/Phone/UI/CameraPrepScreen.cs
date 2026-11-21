using System;
using UnityEngine;
using UnityEngine.UIElements;
using Touching.Phone.Net;
using Touching.Phone.Pose;
using static Touching.Phone.UI.UiKit;

namespace Touching.Phone.UI
{
    /// <summary>
    /// 06 카메라·마이크 준비 (Figma 세로 29:15 · 가로 500:46668). 05 홈처럼 코드로 쌓는다.
    ///
    /// - 전신 인식 %: 폰이 지금 계산하는 RTMW 결과로, 몸 17점 중 잘 보이는 점의 비율. 다이얼 눈금 72개가 그만큼 진해진다
    /// - 가운데 원: 내 뼈대를 실시간으로 (사람이 안 보이면 옅은 예시 자세)
    /// - 카메라 스위치: Off면 관절·영상을 노트북으로 보내지 않음 (<see cref="PoseSender.Paused"/>, 계산은 계속)
    /// - 마이크 스위치·소리 크기 점: 실제 폰 마이크 입력 레벨만 (보내지 않음, 결정 0015 보류, <see cref="PhoneMic"/>). 처음 들어오면 iOS가 마이크 권한을 묻는다
    /// - ✕·뒤로 → 05 홈, ✓ → 07 장비 확인. 가로 Figma에는 아래 버튼 줄이 없어 오른쪽 칸 아래에 같은 줄을 둔다
    /// </summary>
    public class CameraPrepScreen
    {
        /// <summary>RTMW 점수(사람이 잘 보이면 약 5)가 이 값 이상이면 "보이는 점". PoseSender의 0~1 환산(÷10)으로 0.3 (임시값, B와 기준 맞출 때 같이)</summary>
        public const float VisibleScore = 3f;

        static readonly Color Ink3 = C(0x0E0D13);    // 오로라 카드 위 글자·뼈대
        readonly RtmwCoreMLRunner _runner;
        readonly VisualElement _header, _card, _tiles, _footer, _fade, _status;
        readonly PrepDial _dial;
        readonly PrepSkeleton _skel;
        readonly Label _pct;
        readonly Label _camSub, _pctSign, _offNote;
        readonly VisualElement[] _micDots = new VisualElement[20];
        readonly Label _micNote;
        int _lastSeq;
        float _lastSeqTime = -10f, _shownPct;

        public CameraPrepScreen(VisualElement tree, RtmwCoreMLRunner runner, Action back, Action next)
        {
            _runner = runner;
            var screen = tree.Q("screen");
            _status = tree.Q("statusbar");
            _footer = tree.Q("footer");

            // ── 위 제목 줄 (세로 18,72 · 357×54) ──
            _header = Header(screen, "Camera · Mic", "카메라 · 마이크 준비", 11, back);

            // ── 카메라 카드 (세로 18,135 · 356×403) ──
            _card = Section(screen, 356, 403);
            Img(_card, 0, 0, 356, 403, "card_aurora");
            CT(_card, 70, 29, 198, 23, "카메라에서 한 걸음 물러나", "m", 18.94f, Ink3);
            CT(_card, 79, 55, 181, 23, "전신이 보이게 서 주세요", "m", 18.94f, Ink3);
            _dial = new PrepDial(); Pos(_dial, 51, 88, 255, 255); _card.Add(_dial);
            Img(_card, 115 - 60, 152 - 60, 127.27f + 120, 127.27f + 120, "prep_knob");
            _skel = new PrepSkeleton(Ink3); Pos(_skel, 115, 152, 127.27f, 127.27f); _card.Add(_skel);
            _offNote = CT(_card, 115, 152, 127.27f, 127.27f, "카메라가\n꺼져 있습니다", "m", 12.5f, C(0x0E0D13, 0.55f), -0.125f);   // 카메라 Off일 때 원 안 안내
            _offNote.style.whiteSpace = WhiteSpace.Normal;
            _offNote.style.display = DisplayStyle.None;
            var chip = Box(_card, 122, 355, 112.87f, 30.54f); Radius(chip, 15.27f); chip.style.backgroundColor = White(0.5f);
            chip.style.flexDirection = FlexDirection.Row; chip.style.alignItems = Align.Center; chip.style.justifyContent = Justify.Center;
            chip.Add(Lbl("전신 인식", "r", 11.36f, Ink3, -0.136f));
            _pct = Lbl("0", "b", 12.22f, Ink3, 0, outfit: true); _pct.style.marginLeft = 6; chip.Add(_pct);
            _pctSign = Lbl("%", "r", 12.22f, Ink3, 0, outfit: true); _pctSign.style.marginLeft = 4; chip.Add(_pctSign);

            // ── 카메라·마이크 칸 (세로 18,553 · 357×130) ──
            _tiles = Section(screen, 357.08f, 130.32f);
            var t1 = Box(_tiles, 0, 0, 173, 130, "glass"); Radius(t1, 26.47f); t1.style.backgroundColor = GlassBg; Border(t1, 1, GlassLine);
            T(t1, 18, 31.5f, "카메라", "r", 12.31f, Ink2Alpha(0.95f), -0.148f);
            _camSub = T(t1, 18, 99, "", "r", 11.36f, Dim, -0.136f);
            new PrepSwitch(t1, 79, 17, !RtmwCoreMLRunner.CameraOff, on => { _runner?.SetCameraOn(on); PoseSender.Paused = !on; CamSub(); });
            CamSub();
            var t2 = Box(_tiles, 184, 0, 173, 130, "glass"); Radius(t2, 26.47f); t2.style.backgroundColor = GlassBg; Border(t2, 1, GlassLine);
            T(t2, 17, 31.5f, "마이크", "r", 12.31f, Ink2Alpha(0.95f), -0.148f);
            for (int i = 0; i < 20; i++) _micDots[i] = Circle(t2, 18 + 6.947f * i, 99, 4.29f, Green);
            _micNote = T(t2, 18, 92, "", "r", 11.36f, Dim, -0.136f);       // 권한 없음 등 (점 대신)
            new PrepSwitch(t2, 78, 17, PhoneMic.Enabled, PhoneMic.SetEnabled);

            // ── 아래 버튼 줄 (세로 화면 아래 393×79 · Figma y 773) ──
            _fade = Img(_footer, 0, 0, 393, 79, Pick("prep_fade", "prep_fade_light"));
            var x = Circle(_footer, 16, 8, 57, IsLight ? new Color(0, 0, 0, 0.08f) : White(0.49f));   // ✕: 다크 흰 49%, 라이트 검정 8%
            x.pickingMode = PickingMode.Position; x.AddToClassList("hot"); Click(x, back);
            Vec(_footer, 39.4f, 31.4f, 10.18f, 10.18f, (p, r) =>
            {
                p.strokeColor = C(0xFF3B4E); p.lineWidth = 1.83f; p.lineCap = LineCap.Round;
                p.BeginPath(); p.MoveTo(new Vector2(0, 0)); p.LineTo(new Vector2(r.width, r.height));
                p.MoveTo(new Vector2(r.width, 0)); p.LineTo(new Vector2(0, r.height)); p.Stroke();
            });
            var mid = Box(_footer, 83, 8, 226.03f, 57.02f); mid.style.overflow = Overflow.Hidden;
            Vec(mid, 5, 0, 384, 57, (p, r) =>                 // 눈금자 (6칸마다 긴 눈금, 흰색 .32)
            {
                p.strokeColor = IsLight ? C(0x0E0F12, 0.32f) : White(0.32f); p.lineWidth = 1.02f;
                p.BeginPath();
                for (int i = 0; i < 40; i++)
                {
                    float tx = i * 9.85f; bool big = i % 6 == 0;
                    p.MoveTo(new Vector2(tx, big ? 16 : 21)); p.LineTo(new Vector2(tx, big ? 40.4f : 35.3f));
                }
                p.Stroke();
            });
            var cap = Box(mid, 74, 12, 79, 33); Radius(cap, 16.29f); cap.style.backgroundColor = C(0xBBD47D);
            CT(cap, 0, 0, 79, 33, "준비 완료", "m", 11.84f, Ink, -0.14f);
            var ok = Circle(_footer, 320, 8, 57, IsLight ? C(0x0E0F12) : Color.white);   // ✓: 다크 흰 원 + 검은 체크, 라이트 검은 원 + 밝은 체크
            ok.pickingMode = PickingMode.Position; ok.AddToClassList("hot"); Click(ok, next);
            Vec(_footer, 342.9f, 32.4f, 11.2f, 8.15f, (p, r) =>
            {
                p.strokeColor = IsLight ? C(0xF6ECF2) : Color.black; p.lineWidth = 2.24f; p.lineCap = LineCap.Round; p.lineJoin = LineJoin.Round;
                p.BeginPath(); p.MoveTo(new Vector2(0, r.height * 0.5f)); p.LineTo(new Vector2(r.width * 0.36f, r.height)); p.LineTo(new Vector2(r.width, 0)); p.Stroke();
            });

            screen.schedule.Execute(Tick).Every(16);
            Tick();
        }

        /// <summary>06·07 위 제목 줄 (357×54): 뒤로 원 · 영문 제목 · 한글 설명 · MAIN FLOW 칩(위에서 chipY)</summary>
        public static VisualElement Header(VisualElement parent, string title, string sub, float chipY, Action back)
        {
            var h = Section(parent, 357, 54);
            var b = Circle(h, 0, 0, 47, GlassBg); Border(b, 1, GlassLine);
            b.pickingMode = PickingMode.Position; b.AddToClassList("hot"); Click(b, back);
            // 뒤로 화살표 ← (Figma 06·07: 11×9.16, 선 1.65. 03·04의 꺾쇠 ‹ 와 다름)
            Vec(h, 18, 19, 11, 9.16f, (p, r) =>
            {
                p.strokeColor = Ink2; p.lineWidth = 1.65f; p.lineCap = LineCap.Round; p.lineJoin = LineJoin.Round;
                float m = r.height / 2f;
                p.BeginPath();
                p.MoveTo(new Vector2(r.width, m)); p.LineTo(new Vector2(0, m));
                p.MoveTo(new Vector2(r.height / 2f, 0)); p.LineTo(new Vector2(0, m)); p.LineTo(new Vector2(r.height / 2f, r.height));
                p.Stroke();
            });
            T(h, 59, 3.4f, title, "b", 19.87f, Ink2, 0, outfit: true);
            T(h, 59, 39, sub, "r", 11.36f, Dim, -0.136f);
            var flow = Box(h, 260, chipY, 96.23f, 26.22f); Radius(flow, 13.1f); flow.style.backgroundColor = C(0xBBD47D);
            CT(flow, 0, 0, 96.23f, 26.22f, "MAIN FLOW", "b", 10.69f, Ink, 0, outfit: true);
            return h;
        }

        void CamSub() => _camSub.text = RtmwCoreMLRunner.CameraOff ? "카메라 꺼짐 · 인식 멈춤" : "3D 자세 추정";

        /// <summary>소리 크기 점 20개 = 실제 입력 레벨. 권한이 없으면 점 대신 안내</summary>
        void MicDots()
        {
            PhoneMic.Poll();
            int lit = PhoneMic.LitDots(_micDots.Length);
            string note = PhoneMic.State == -1 ? "마이크 권한 없음 · 설정에서 허용" : PhoneMic.State == -2 ? "마이크를 켜지 못함" : "";
            _micNote.text = note;
            for (int i = 0; i < _micDots.Length; i++)
            {
                _micDots[i].style.display = note.Length > 0 ? DisplayStyle.None : DisplayStyle.Flex;
                _micDots[i].style.opacity = i < lit ? 1f : 0.22f;
            }
        }

        // ───────────── 배치 ─────────────

        /// <summary>세로: Figma 세로 위치 그대로 · 가로: 왼쪽 칸 카드, 오른쪽 칸 제목·스위치·버튼 줄 (Figma 가로 배율)</summary>
        public void Arrange(bool portrait)
        {
            if (_status != null) _status.style.display = portrait ? DisplayStyle.Flex : DisplayStyle.None;
            _fade.style.display = portrait ? DisplayStyle.Flex : DisplayStyle.None;
            if (portrait)
            {
                Put(_header, 18, 72, 1);
                Put(_card, 18, 135, 1);
                Put(_tiles, 18, 553, 1);
                _footer.style.left = 0; _footer.style.top = StyleKeyword.Auto; _footer.style.bottom = 0;
            }
            else
            {
                Put(_header, 440, 12, 0.8125f);        // 47 → 38.19
                Put(_card, 88.52f, (393f - 403f * 0.7267f) / 2f, 0.7267f);   // 356 → 258.71, 화면 높이 가운데 (Figma는 y 76 · 11/21 범관 "중간에")
                Put(_tiles, 436, 76, 1.109f);          // 357 → 396
                _footer.style.left = 437.5f; _footer.style.top = 306; _footer.style.bottom = StyleKeyword.Auto;
            }
        }

        // ───────────── 실시간: 전신 인식 % · 내 뼈대 ─────────────

        void Tick()
        {
            float now = Time.unscaledTime;
            MicDots();
            // 카메라 Off: 인식 화면도 꺼짐 (뼈대 숨김, 다이얼 비움, "꺼짐")
            bool off = RtmwCoreMLRunner.CameraOff;
            _skel.style.display = off ? DisplayStyle.None : DisplayStyle.Flex;
            _offNote.style.display = off ? DisplayStyle.Flex : DisplayStyle.None;
            _pctSign.style.display = off ? DisplayStyle.None : DisplayStyle.Flex;
            _pct.EnableInClassList("f-outfit-b", !off);       // "꺼짐"은 한글이라 Noto (Outfit에는 한글이 없음)
            _pct.EnableInClassList("f-noto-b", off);
            if (off) { _shownPct = 0; _dial.Percent = 0; _pct.text = "꺼짐"; return; }
            bool fresh = false;
            int visible = 0;
            if (_runner != null && _runner.Seq > 0)
            {
                if (_runner.Seq != _lastSeq) { _lastSeq = _runner.Seq; _lastSeqTime = now; }
                fresh = now - _lastSeqTime < 1f;         // 1초 넘게 새 결과가 없으면 (앱 멈춤·카메라 꺼짐) 사람 없음으로
            }
            if (fresh)
            {
                var p = _runner.Points;
                for (int i = 0; i < 17; i++) if (p[i * 3 + 2] >= VisibleScore) visible++;
                _skel.SetLive(p, _runner.Rotation, VisibleScore);
            }
            else _skel.SetDemo();

            float target = visible * 100f / 17f;
            _shownPct += (target - _shownPct) * Mathf.Min(1f, Time.unscaledDeltaTime * 6f);
            int shown = Mathf.RoundToInt(_shownPct);
            _pct.text = shown.ToString();
            _dial.Percent = _shownPct;
        }
    }

    /// <summary>다이얼: 눈금 72개(5°마다, 30°마다 긴 눈금). 맨 위에서 시계 방향으로 % 만큼 진하게</summary>
    public class PrepDial : VisualElement
    {
        static readonly Color On = new Color(18 / 255f, 14 / 255f, 34 / 255f, 1f);
        static readonly Color Off = new Color(1f, 1f, 1f, 0.55f);
        float _pct;

        public PrepDial()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public float Percent
        {
            get => _pct;
            set { if (Mathf.Abs(value - _pct) > 0.05f) { _pct = value; MarkDirtyRepaint(); } }
        }

        void Draw(MeshGenerationContext mgc)
        {
            var p = mgc.painter2D;
            var c = contentRect.center;
            float s = contentRect.width / 255f;                 // Figma 다이얼 255 기준
            int lit = Mathf.RoundToInt(_pct / 100f * 72f);
            p.lineWidth = 2.24f * s; p.lineCap = LineCap.Round;
            for (int pass = 0; pass < 2; pass++)
            {
                p.strokeColor = pass == 0 ? Off : On;
                p.BeginPath();
                for (int i = 0; i < 72; i++)
                {
                    if ((i < lit) != (pass == 1)) continue;
                    float a = i * 5f * Mathf.Deg2Rad;
                    var dir = new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
                    float outer = 123.5f * s, inner = (i % 6 == 0 ? 108.2f : 115.5f) * s;
                    p.MoveTo(c + dir * inner); p.LineTo(c + dir * outer);
                }
                p.Stroke();
            }
        }
    }

    /// <summary>
    /// 가운데 원 안의 뼈대 (몸 17점, COCO 순서). 원 크기에 맞춰 키우고 가운데 둔다.
    /// 카메라가 본 그대로 그린다 (거울 아님)
    /// </summary>
    public class PrepSkeleton : VisualElement
    {
        static readonly int[] Bones = { 5, 7, 7, 9, 6, 8, 8, 10, 5, 6, 5, 11, 6, 12, 11, 12, 11, 13, 13, 15, 12, 14, 14, 16 };
        // 사람이 안 보일 때 보여 줄 예시 자세 (한 팔 든 모습, 위가 -)
        static readonly Vector2[] Demo =
        {
            new Vector2(0, -1.58f), Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(0.2f, -1.32f), new Vector2(-0.2f, -1.32f),
            new Vector2(0.45f, -1.2f), new Vector2(-0.38f, -1.55f),
            new Vector2(0.62f, -1.28f), new Vector2(-0.52f, -1.82f),
            new Vector2(0.12f, -0.72f), new Vector2(-0.12f, -0.72f),
            new Vector2(0.14f, -0.36f), new Vector2(-0.14f, -0.36f),
            new Vector2(0.15f, 0), new Vector2(-0.15f, 0),
        };
        static readonly bool[] DemoOn = { true, false, false, false, false, true, true, true, true, true, true, true, true, true, true, true, true };

        readonly Color _color;
        readonly Vector2[] _pts = new Vector2[17];       // 화면에 그릴 위치 (부드럽게 따라감)
        readonly Vector2[] _target = new Vector2[17];
        readonly bool[] _on = new bool[17];
        bool _demo = true, _hasPts;

        public PrepSkeleton(Color color)
        {
            _color = color;
            pickingMode = PickingMode.Ignore;
            style.overflow = Overflow.Hidden;
            generateVisualContent += Draw;
        }

        public void SetDemo()
        {
            if (_demo && _hasPts) return;
            _demo = true;
            Fit(Demo, DemoOn, snap: true);
        }

        /// <summary>센서 좌표(1920×1440) 결과 → 사람이 서 있는 방향으로 돌려서(RtmwRotate 번호) 원에 맞춤</summary>
        public void SetLive(float[] p, int rotation, float minScore)
        {
            var up = new Vector2[17];
            var on = new bool[17];
            int n = 0;
            for (int i = 0; i < 17; i++)
            {
                on[i] = p[i * 3 + 2] >= minScore;
                up[i] = PoseOverlay.SensorToUpright(p[i * 3], p[i * 3 + 1], rotation);
                if (on[i]) n++;
            }
            if (n < 2) { SetDemo(); return; }
            bool snap = _demo;
            _demo = false;
            Fit(up, on, snap);
        }

        void Fit(Vector2[] src, bool[] on, bool snap)
        {
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < 17; i++)
            {
                if (!on[i]) continue;
                minX = Mathf.Min(minX, src[i].x); maxX = Mathf.Max(maxX, src[i].x);
                minY = Mathf.Min(minY, src[i].y); maxY = Mathf.Max(maxY, src[i].y);
            }
            float d = 127.27f;
            float span = Mathf.Max(maxX - minX, maxY - minY, 1e-3f);
            float k = d * 0.62f / span;
            var mid = new Vector2((minX + maxX) / 2, (minY + maxY) / 2);
            var center = new Vector2(d / 2, d / 2);
            for (int i = 0; i < 17; i++)
            {
                _on[i] = on[i];
                _target[i] = center + (src[i] - mid) * k;         // 카메라가 본 그대로 (거울로 뒤집지 않음, 11/21 범관 결정)
                _pts[i] = snap || !_hasPts ? _target[i] : Vector2.Lerp(_pts[i], _target[i], 0.5f);
            }
            _hasPts = true;
            MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext mgc)
        {
            if (!_hasPts) return;
            var p = mgc.painter2D;
            float s = contentRect.width / 127.27f;
            var col = _demo ? new Color(_color.r, _color.g, _color.b, 0.22f) : _color;
            p.strokeColor = col; p.fillColor = col;
            p.lineWidth = 3.2f * s; p.lineCap = LineCap.Round;
            p.BeginPath();
            for (int b = 0; b < Bones.Length; b += 2)
            {
                int i = Bones[b], j = Bones[b + 1];
                if (!_on[i] || !_on[j]) continue;
                p.MoveTo(_pts[i] * s); p.LineTo(_pts[j] * s);
            }
            if (_on[0] && _on[5] && _on[6]) { p.MoveTo(_pts[0] * s); p.LineTo((_pts[5] + _pts[6]) * 0.5f * s); }   // 목
            p.Stroke();
            for (int i = 0; i < 17; i++)
            {
                if (!_on[i] || i >= 1 && i <= 4) continue;           // 눈·귀는 빼고
                p.BeginPath();
                p.Arc(_pts[i] * s, (i == 0 ? 5.5f : 2.6f) * s, Angle.Degrees(0), Angle.Degrees(360));
                p.Fill();
            }
        }
    }

    /// <summary>On/Off 스위치 (Figma prep / dev 1 · 77.38×40.73). On = 초록 + 오른쪽 흰 원, Off = 흰색 .16 + 왼쪽 흐린 원</summary>
    public class PrepSwitch
    {
        readonly VisualElement _track, _knob;
        readonly Label _label;
        readonly Color _onTrack, _offTrack, _onKnob, _offText;
        bool _on;

        /// <param name="onTrack">켰을 때 바탕 (기본 Figma 초록 #BBD47D). 07 녹화 동의는 흰색·검정 .22 등 색만 다름</param>
        public PrepSwitch(VisualElement parent, float x, float y, bool on, Action<bool> changed,
            Color? onTrack = null, Color? offTrack = null, Color? onKnob = null, Color? offText = null)
        {
            _onTrack = onTrack ?? (IsLight ? new Color(191 / 255f, 214 / 255f, 133 / 255f, 0.64f) : C(0xBBD47D));   // 라이트는 연한 초록 (Figma)
            _offTrack = offTrack ?? White(0.16f);
            _onKnob = onKnob ?? Color.white;
            _offText = offText ?? Ink2;
            _track = Box(parent, x, y, 77.38f, 40.73f); Radius(_track, 20.37f);
            _track.pickingMode = PickingMode.Position;
            _label = T(_track, 13, 14.5f, "On", "r", 13.24f, Ink, 0, outfit: true);
            _knob = Circle(_track, 41, 4, 32.58f, Color.white);
            Click(_track, () => { _on = !_on; Apply(); changed?.Invoke(_on); });
            _on = on;
            Apply();
        }

        void Apply()
        {
            _track.style.backgroundColor = _on ? _onTrack : _offTrack;
            _label.text = _on ? "On" : "Off";
            _label.style.left = _on ? 13 : 45;
            _label.style.color = _on ? Ink : _offText;
            _knob.style.left = _on ? 41 : 4;
            _knob.style.backgroundColor = _on ? _onKnob : White(0.6f);
        }
    }
}
