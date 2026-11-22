using System;
using UnityEngine;

namespace Touching.Phone.Pose
{
    /// <summary>
    /// #31 4단계: RTMW 133점을 카메라 화면 위에 점·뼈대로 그리고, 전신이 들어왔는지 표시한다.
    /// RtmwCoreMLRunner가 같은 오브젝트에 자동으로 붙인다 (씬에서 따로 붙일 필요 없음).
    /// 좌표: 결과는 센서 1920×1440 기준. ① 지금 <b>화면</b> 방향대로 돌리고 (AR 배경도 이 식으로 직접 맞춘다, LateUpdate)
    /// ② AR 배경처럼 화면을 꽉 채우고 넘치는 쪽을 잘라낸다(가운데 맞춤).
    /// 화면 방향(UI)과 모델에 넣는 방향(Swift, 중력)은 다를 수 있다: 회전 잠금을 켜면 화면은 세로인데 폰은 가로.
    /// </summary>
    public class PoseOverlay : MonoBehaviour
    {
        /// <summary>이 신뢰도 이상이면 "보임" (모델 점수 그대로, 0~1 아님. 사람 있을 때 몸 평균 약 5)</summary>
        public float visibleConf = 4f;
        const float SensorW = 1920f, SensorH = 1440f;

        // COCO-WholeBody 133점: 0~16 몸, 17~22 발, 23~90 얼굴, 91~111 왼손, 112~132 오른손
        static readonly int[] BodyBones =
        {
            15,13, 13,11, 16,14, 14,12, 11,12, 5,11, 6,12, 5,6, 5,7, 7,9, 6,8, 8,10,
            0,1, 0,2, 1,3, 2,4,
            15,17, 15,18, 15,19, 16,20, 16,21, 16,22,   // 발목 → 엄지발가락·새끼발가락·뒤꿈치
        };
        // 손 21점: 0 손목, 엄지 1~4, 검지 5~8, 중지 9~12, 약지 13~16, 새끼 17~20
        static readonly int[] HandBones =
        {
            0,1, 1,2, 2,3, 3,4,  0,5, 5,6, 6,7, 7,8,  0,9, 9,10, 10,11, 11,12,
            0,13, 13,14, 14,15, 15,16,  0,17, 17,18, 18,19, 19,20,
        };
        // 전신 판단에 쓰는 점: 코, 양 어깨, 양 엉덩이, 양 발목
        static readonly int[] FullBodyJoints = { 0, 5, 6, 11, 12, 15, 16 };
        static readonly string[] FullBodyNames = { "코", "왼어깨", "오른어깨", "왼엉덩이", "오른엉덩이", "왼발목", "오른발목" };

        RtmwCoreMLRunner _runner;
        float _scale, _offX, _offY;
        int _screenRot;                     // 센서 → 화면: 시계 방향 90°를 몇 번 (RtmwRotate와 같은 번호)

        /// <summary>지금 화면 방향 → 0 가로(홈 쪽이 오른쪽) · 1 세로 · 2 가로 반대 · 3 세로 거꾸로</summary>
        public static int ScreenRotation()
        {
            switch (Screen.orientation)
            {
                case ScreenOrientation.LandscapeLeft: return 0;        // Unity 이름: 세로에서 반시계로 돌림 = 홈 쪽이 오른쪽
                case ScreenOrientation.Portrait: return 1;
                case ScreenOrientation.LandscapeRight: return 2;
                case ScreenOrientation.PortraitUpsideDown: return 3;
                default: return Screen.width > Screen.height ? 0 : 1;  // 모를 때는 화면 모양으로만
            }
        }

        /// <summary>센서 좌표 → 화면 방향으로 돌린 좌표 (RtmwRotate.toSensor의 반대)</summary>
        public static Vector2 SensorToUpright(float x, float y, int rot)
        {
            switch (rot & 3)
            {
                case 1: return new Vector2(SensorH - y, x);
                case 2: return new Vector2(SensorW - x, SensorH - y);
                case 3: return new Vector2(y, SensorW - x);
                default: return new Vector2(x, y);
            }
        }

        /// <summary>센서 좌표 → 화면 픽셀 (OnGUI 좌표, 왼쪽 위 0,0). 매 그리기 전에 Fit()을 먼저 부른다</summary>
        public Vector2 SensorToScreen(float x, float y)
        {
            var u = SensorToUpright(x, y, _screenRot);
            return new Vector2(u.x * _scale + _offX, u.y * _scale + _offY);
        }

        /// <summary>화면 방향·크기에 맞춰 옮기는 값 정하기 (AR 배경처럼 꽉 채우기, 가운데 맞춤)</summary>
        void Fit()
        {
            _screenRot = ScreenRotation();
            float w = (_screenRot & 1) == 1 ? SensorH : SensorW, h = (_screenRot & 1) == 1 ? SensorW : SensorH;
            _scale = Mathf.Max(Screen.width / w, Screen.height / h);
            _offX = (Screen.width - w * _scale) * 0.5f;
            _offY = (Screen.height - h * _scale) * 0.5f;
        }

        void Awake() => _runner = GetComponent<RtmwCoreMLRunner>();

        // 센터 스테이지 영상 (Swift가 만든 Metal 텍스처를 복사 없이 그림)
        Texture2D _csTex;
        IntPtr _csPtr;
        readonly int[] _csInfo = new int[5];
        int _csLastCount, _csFrames; float _csSecond, _csFps;

        // AR 배경 방향 고치기: AR Foundation(ARKit 6.3.5)이 가로 화면에서도 세로용 행렬을 줘서 배경이 90° 돌아가 보였다
        // (진단 11/18: Screen.orientation LandscapeLeft인데 행렬 [0 −1 / −0.34 0] = 세로 화면용과 정확히 같음).
        // 뼈대와 같은 식(Fit + 화면 방향)으로 행렬을 만들어 덮어쓴다 → 배경·뼈대·모델이 늘 같은 방향.
        // AR Foundation이 카메라 화면마다(Update) 다시 쓰므로 그 뒤인 LateUpdate에서 쓴다.
        UnityEngine.XR.ARFoundation.ARCameraBackground _arBg;
        static readonly int DisplayTransformId = Shader.PropertyToID("_UnityDisplayTransform");

        void LateUpdate()
        {
            if (Application.platform != RuntimePlatform.IPhonePlayer) return;   // ARCore 셰이더는 행렬 형식이 다름
            if (_arBg == null) _arBg = FindAnyObjectByType<UnityEngine.XR.ARFoundation.ARCameraBackground>();
            var mat = _arBg != null ? _arBg.material : null;
            if (mat == null) return;
            Fit();
            Vector2 o = ScreenUvToSensorUv(0, 0), du = ScreenUvToSensorUv(1, 0) - o, dv = ScreenUvToSensorUv(0, 1) - o;
            var m = Matrix4x4.identity;     // 셰이더: 센서 uv = (화면 u, 화면 v, 1, 1) × 행렬
            m.m00 = du.x; m.m01 = du.y;
            m.m10 = dv.x; m.m11 = dv.y;
            m.m20 = o.x; m.m21 = o.y;
            mat.SetMatrix(DisplayTransformId, m);
        }

        /// <summary>화면 uv (왼쪽 아래 0,0) → 센서 uv (x/1920, y/1440, 왼쪽 위 0,0). Fit()을 먼저 부른다</summary>
        Vector2 ScreenUvToSensorUv(float u, float v)
        {
            float ux = (u * Screen.width - _offX) / _scale, uy = ((1f - v) * Screen.height - _offY) / _scale;
            var s = UprightToSensor(ux, uy, _screenRot);
            return new Vector2(s.x / SensorW, s.y / SensorH);
        }

        /// <summary>화면 방향으로 돌린 좌표 → 센서 좌표 (SensorToUpright의 반대, Swift RtmwRotate.toSensor와 같음)</summary>
        public static Vector2 UprightToSensor(float x, float y, int rot)
        {
            switch (rot & 3)
            {
                case 1: return new Vector2(y, SensorH - x);
                case 2: return new Vector2(SensorW - x, SensorH - y);
                case 3: return new Vector2(SensorW - y, x);
                default: return new Vector2(x, y);
            }
        }

        // #136 AV 카메라일 때 폰 화면 배경 (AR 배경 대신). Swift가 센서 방향 그대로 960×720으로 그린 Metal 텍스처를
        // 뼈대와 같은 식(Fit + 화면 방향)으로 돌려 꽉 채워 그린다 → 배경·뼈대가 늘 같은 자리
        Texture2D _pvTex;
        IntPtr _pvPtr;
        readonly int[] _pvInfo = new int[5];

        void UpdatePreview()
        {
            if (!RtmwCoreMLRunner.UsingAv) return;
            IntPtr p = RtmwCoreMLRunner.PreviewTexture(_pvInfo);
            if (p == IntPtr.Zero) return;
            int w = _pvInfo[0], h = _pvInfo[1];
            if (_pvTex == null || _pvTex.width != w || _pvTex.height != h)
                _pvTex = Texture2D.CreateExternalTexture(w, h, TextureFormat.BGRA32, false, false, p);   // sRGB (Linear 프로젝트)
            else if (p != _pvPtr)
                _pvTex.UpdateExternalTexture(p);
            _pvPtr = p;
        }

        void DrawPreview()
        {
            GUI.color = Color.black;
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
            if (_pvTex == null) return;
            Fit();
            float s = _scale * SensorW / _pvTex.width;                // 미리보기는 센서 크기의 절반
            float dw = _pvTex.width * s, dh = _pvTex.height * s;       // 돌리기 전 (센서 방향)
            var center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            var saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(_screenRot * 90f, center);   // 센서 → 화면 방향 (센터 스테이지 화면과 같은 방식)
            GUI.DrawTexture(new Rect(center.x - dw * 0.5f, center.y - dh * 0.5f, dw, dh), _pvTex);
            GUI.matrix = saved;
        }

        void Update()
        {
            UpdatePreview();
            if (_runner == null || !_runner.CenterStageView) return;
            IntPtr p = RtmwCoreMLRunner.CenterStageTexture(_csInfo);
            if (p == IntPtr.Zero) return;
            int w = _csInfo[0], h = _csInfo[1];
            if (_csTex == null || _csTex.width != w || _csTex.height != h)
                _csTex = Texture2D.CreateExternalTexture(w, h, TextureFormat.BGRA32, false, false, p);   // sRGB (Linear 프로젝트)
            else if (p != _csPtr)
                _csTex.UpdateExternalTexture(p);
            _csPtr = p;
            if (_csInfo[4] != _csLastCount) { _csFrames += _csInfo[4] - _csLastCount; _csLastCount = _csInfo[4]; }
            if (Time.unscaledTime - _csSecond >= 1f) { _csFps = _csFrames / (Time.unscaledTime - _csSecond); _csFrames = 0; _csSecond = Time.unscaledTime; }
        }

        /// <summary>
        /// 화면 전체를 센터 스테이지 영상으로 (= 노트북·상대가 볼 영상, #102). 영상은 중력 기준으로 똑바로 만들어져 있어서,
        /// 화면 방향(회전 잠금 등)과 다르면 그만큼 돌려 그린다.
        /// </summary>
        void DrawCenterStageView()
        {
            GUI.color = Color.black;
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
            var label = new GUIStyle(GUI.skin.label) { fontSize = 34, alignment = TextAnchor.LowerCenter };
            label.normal.textColor = Color.white;
            if (_csTex == null)
            {
                GUI.Label(new Rect(0, 0, Screen.width, Screen.height * 0.5f), "센터 스테이지 영상 기다리는 중…", label);
                return;
            }
            int turns = (ScreenRotation() - _csInfo[2]) & 3;          // 시계 방향 90°씩
            bool side = (turns & 1) == 1;
            float iw = side ? _csTex.height : _csTex.width, ih = side ? _csTex.width : _csTex.height;
            float s = Mathf.Min(Screen.width / iw, Screen.height / ih);
            float dw = _csTex.width * s, dh = _csTex.height * s;       // 돌리기 전 크기
            var center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            var saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(turns * 90f, center);
            GUI.DrawTexture(new Rect(center.x - dw * 0.5f, center.y - dh * 0.5f, dw, dh), _csTex);
            GUI.matrix = saved;
            string state = (_runner.CenterStageFlags & 2) != 0 ? "급하게 따라감" : (_runner.CenterStageFlags & 1) != 0 ? "다시 잡는 중" : "가만히";
            GUI.Label(new Rect(0, 0, Screen.width, Screen.height - Screen.safeArea.y - 380), 
                $"센터 스테이지 {_csInfo[0]}×{_csInfo[1]} · {_csFps:F0}fps · 그리기 {_csInfo[3] / 1000f:F1}ms · {state}", label);
        }

        void OnGUI()
        {
            if (!Touching.Phone.UI.PhoneScreens.DevHud) return;   // 디자인 화면일 땐 시험용 화면을 숨김 (세 손가락 톡으로 전환)
            if (_runner == null || Event.current.type != EventType.Repaint) return;
            GUI.depth = 1;                                   // 버튼(깊이 0)보다 뒤에 그림
            if (RtmwCoreMLRunner.UsingAv && !_runner.CenterStageView) DrawPreview();   // #136 AR 배경 대신
            if (_runner.Seq == 0) return;
            if (_runner.CenterStageView) { DrawCenterStageView(); return; }
            var p = _runner.Points;

            Fit();

            float t = Mathf.Max(3f, Mathf.Min(Screen.width, Screen.height) / 250f);   // 선 굵기 (가로여도 같게)
            DrawBones(p, BodyBones, 0, Color.cyan, t);
            DrawBones(p, HandBones, 91, Color.yellow, t * 0.6f);
            DrawBones(p, HandBones, 112, new Color(1f, 0.5f, 0f), t * 0.6f);
            for (int i = 0; i < 23; i++) DrawDot(p, i, Color.cyan, t * 2.2f);
            for (int i = 23; i < 91; i++) DrawDot(p, i, Color.white, t * 0.9f);
            for (int i = 91; i < 133; i++) DrawDot(p, i, i < 112 ? Color.yellow : new Color(1f, 0.5f, 0f), t * 1.3f);

            DrawCropBox(t);
            DrawCenterStageBox(t);
            DrawFullBodyBanner(p);
        }

        /// <summary>
        /// 자동 프레이밍: 이번 결과에 모델이 본 칸을 노란 테두리로 그린다 (이 칸만 잘라 288×384로 넣었다).
        /// 칸이 화면 전체면(사람을 찾는 중) 테두리 없이 글자만. 프레이밍을 끄면 아무것도 안 그린다.
        /// </summary>
        void DrawCropBox(float t)
        {
            if (!_runner.FramingOn) return;
            var c = _runner.Crop;
            if (c[2] - c[0] < 1f) return;                              // 아직 칸 없음
            bool full = c[2] - c[0] >= SensorW - 1f && c[3] - c[1] >= SensorH - 1f;
            Vector2 a = SensorToScreen(c[0], c[1]), b = SensorToScreen(c[2], c[3]);
            var r = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            var yellow = new Color(1f, 0.9f, 0f, 0.9f);
            if (!full)
            {
                GUI.color = yellow;
                GUI.DrawTexture(new Rect(r.x, r.y, r.width, t), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(r.x, r.yMax - t, r.width, t), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(r.x, r.y, t, r.height), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(r.xMax - t, r.y, t, r.height), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
            // 확대 배율 = 사람 찾을 때 쓰는 전체 칸 높이 ÷ 지금 칸 높이 (칸은 3:4라 긴 변 = 높이)
            // 전체 칸 높이: 세로 1920 · 가로 2560 (가로 화면 1920×1440 전체를 3:4에 담으려면 위아래를 검게 채움)
            float h = Mathf.Max(c[2] - c[0], c[3] - c[1]);
            float fullH = (_runner.Rotation & 1) == 1 ? SensorW : SensorW / 0.75f;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 32 };
            style.normal.textColor = yellow;
            string text = full ? "프레이밍: 화면 전체에서 사람 찾는 중" : $"프레이밍 {fullH / h:F1}배 확대";
            var pos = full ? new Rect(HudLayout.Banner.x, HudLayout.Sender.yMax + 8, 900, 50)
                           : new Rect(Mathf.Max(r.x, 0), Mathf.Max(r.y - 48, 0), 900, 50);
            GUI.Label(pos, text, style);
        }

        void DrawFullBodyBanner(float[] p)
        {
            string missing = "";
            for (int k = 0; k < FullBodyJoints.Length; k++)
                if (p[FullBodyJoints[k] * 3 + 2] < visibleConf)
                    missing += (missing.Length > 0 ? ", " : "") + FullBodyNames[k];

            bool full = missing.Length == 0;
            var rect = HudLayout.Banner;
            GUI.color = full ? new Color(0f, 0.6f, 0.2f, 0.85f) : new Color(0.75f, 0.1f, 0.1f, 0.85f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 38, alignment = TextAnchor.MiddleCenter };
            style.normal.textColor = Color.white;
            GUI.Label(rect, full ? "전신 들어옴" : $"전신 안 됨 · 안 보임: {missing}", style);
        }

        /// <summary>센터 스테이지 칸 (파란 테두리) = 노트북·상대에게 보낼 영상의 범위</summary>
        void DrawCenterStageBox(float t)
        {
            var c = _runner.CenterStage;
            if (c[2] - c[0] < 1f) return;
            Vector2 a = SensorToScreen(c[0], c[1]), b = SensorToScreen(c[2], c[3]);
            var r = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            float k = t * 0.7f;
            GUI.color = new Color(0.25f, 0.55f, 1f, 0.9f);
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, k), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.yMax - k, r.width, k), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.y, k, r.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.xMax - k, r.y, k, r.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        Vector2 ToScreen(float[] p, int i) => SensorToScreen(p[i * 3], p[i * 3 + 1]);

        bool Visible(float[] p, int i) => p[i * 3 + 2] >= visibleConf;

        void DrawDot(float[] p, int i, Color c, float size)
        {
            if (!Visible(p, i)) return;
            var s = ToScreen(p, i);
            GUI.color = c;
            GUI.DrawTexture(new Rect(s.x - size * 0.5f, s.y - size * 0.5f, size, size), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        void DrawBones(float[] p, int[] bones, int baseIndex, Color c, float thickness)
        {
            for (int b = 0; b < bones.Length; b += 2)
            {
                int i = baseIndex + bones[b], j = baseIndex + bones[b + 1];
                if (!Visible(p, i) || !Visible(p, j)) continue;
                DrawLine(ToScreen(p, i), ToScreen(p, j), c, thickness);
            }
        }

        // OnGUI에는 선 그리기가 없어서, 얇은 사각형을 두 점 방향으로 돌려 그린다 (셰이더 필요 없음)
        static void DrawLine(Vector2 a, Vector2 b, Color c, float thickness)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.5f) return;
            float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            var saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(angle, a);
            GUI.color = c;
            GUI.DrawTexture(new Rect(a.x, a.y - thickness * 0.5f, len, thickness), Texture2D.whiteTexture);
            GUI.matrix = saved;
            GUI.color = Color.white;
        }
    }
}
