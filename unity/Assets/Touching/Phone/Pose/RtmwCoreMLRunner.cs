using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace Touching.Phone.Pose
{
    /// <summary>
    /// #31 · 결정 0008: 아이폰 Core ML(Neural Engine)로 RTMW 실행 (Swift 쪽: Plugins/iOS/RtmwCoreML.swift).
    /// 2단계: 카메라 새 화면마다 Swift에 "AR 세션 주소"만 넘기고, 결과(133×(x, y, 신뢰도))를 받아 숫자로 보여 준다.
    /// 모델 파일: StreamingAssets/Models/{modelName} (git 제외, 만드는 법: ml/coreml/README.md)
    /// 좌표: 센서 원래 방향 1920×1440 px (왼쪽 위가 0,0, 폰을 어떻게 들어도 같음). 신뢰도는 0~1이 아니라 모델 점수 그대로(사람이 있으면 5 근처).
    /// 폰 방향은 Swift가 ARKit 중력으로 자동으로 정하고(돌려서 사람이 서 있게 넣음), 사람 칸만 잘라 넣는다 (RtmwFraming.swift).
    /// </summary>
    public class RtmwCoreMLRunner : MonoBehaviour
    {
        public const int Joints = 133;
        public string modelName = "rtmw-l-384x288-img.mlmodelc";

        /// <summary>가장 최근 결과: 관절 i의 x = Points[i*3], y = [i*3+1], 신뢰도 = [i*3+2]</summary>
        public readonly float[] Points = new float[Joints * 3];
        /// <summary>가장 최근 결과의 촬영 시각 (ARKit 시계, 초)</summary>
        public double Timestamp { get; private set; }
        /// <summary>새 결과가 올 때마다 +1</summary>
        public int Seq { get; private set; }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern double Rtmw_Load(string path);
        [DllImport("__Internal")] static extern int Rtmw_Submit(IntPtr nativeSession);
        [DllImport("__Internal")] static extern int Rtmw_StartAuto(IntPtr nativeSession);
        [DllImport("__Internal")] static extern void Rtmw_StopAuto();
        [DllImport("__Internal")] static extern int Rtmw_GetLatest(float[] outPoints, double[] times);
#endif

        /// <summary>
        /// 가장 최근 결과를 바로 읽는다 (#36). <b>다른 스레드에서 불러도 된다</b> (Swift 쪽이 lock으로 보호).
        /// 화면 프레임(Update)을 기다리지 않으므로, 화면이 30fps로 떨어져도 전송은 결과가 나오는 대로 할 수 있다.
        /// points = 133×3 (센서 1920×1440 기준 x, y, 점수), times = 11개 (times[0] = 촬영 시각, 초). 반환 = 결과 번호, 없으면 0
        /// </summary>
        public static int ReadLatest(float[] points, double[] times)
        {
#if UNITY_IOS && !UNITY_EDITOR
            return Rtmw_GetLatest(points, times);
#else
            return 0;
#endif
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void Rtmw_SetComputeUnits(int mode);
        [DllImport("__Internal")] static extern int Rtmw_GetPlanText(byte[] buf, int cap);
        [DllImport("__Internal")] static extern void Rtmw_SetRotation(int mode);
        [DllImport("__Internal")] static extern int Rtmw_GetRotation();
        [DllImport("__Internal")] static extern void Rtmw_SetFraming(int on);
        [DllImport("__Internal")] static extern int Rtmw_GetCrop(float[] out4);
        [DllImport("__Internal")] static extern void Rtmw_SetCenterStageView(int on);
        [DllImport("__Internal")] static extern int Rtmw_GetCenterStage(float[] out4);
        [DllImport("__Internal")] static extern IntPtr Rtmw_GetCenterStageTexture(int[] info5);
#endif

        // 센터 스테이지 (RtmwCenterStage.swift): 영상통화용 가상 카메라. 관절 좌표와 상관없음
        /// <summary>가상 카메라 칸 (센서 1920×1440 좌표 x0, y0, x1, y1)</summary>
        public readonly float[] CenterStage = new float[4];
        /// <summary>1 = 다시 잡는 중, 2 = 급하게 따라가는 중</summary>
        public int CenterStageFlags { get; private set; }
        /// <summary>폰 화면 전체를 센터 스테이지 영상으로 (버튼)</summary>
        public bool CenterStageView { get; private set; }

        /// <summary>센터 스테이지 영상의 Metal 텍스처 주소. info = 가로, 세로, 방향, 그린 µs, 장 번호. 없으면 IntPtr.Zero</summary>
        /// <summary>
        /// 07 장비 확인 화면이 "내 카메라" 칸에 센터 스테이지 영상을 쓰는 동안 true.
        /// 개발자 화면의 "센터 스테이지 보기"와 둘 중 하나라도 켜져 있으면 영상을 만든다 (꺼야 GPU를 안 씀)
        /// </summary>
        public void RequestCenterStageTexture(bool on)
        {
            _csForUi = on;
            ApplyCenterStageView();
        }
        bool _csForUi;

        void ApplyCenterStageView()
        {
#if UNITY_IOS && !UNITY_EDITOR
            Rtmw_SetCenterStageView(CenterStageView || _csForUi ? 1 : 0);
#endif
        }

        public static IntPtr CenterStageTexture(int[] info)
        {
#if UNITY_IOS && !UNITY_EDITOR
            return Rtmw_GetCenterStageTexture(info);
#else
            return IntPtr.Zero;
#endif
        }

        // #136 카메라 입력 고르기: 기본은 지금 그대로 ARKit(1×). AV는 AVFoundation으로 직접 연 카메라 (RtmwCamera.swift)
        //   AV 1×  = 렌즈는 같고 길만 다름 → 새 길이 ARKit과 같은 결과를 내는지 확인용
        //   AV 0.5× = 광각 (ARKit은 광각 영상을 주지 않음, 11/19 확인)
        // 카메라는 한 번에 한쪽만 → AV를 켜기 전에 AR 세션을 멈추고, ARKit으로 돌아올 땐 AV를 끈 뒤 AR 세션을 켠다.
        public enum CamSource { ArKit1x = 0, Av1x = 1, Av05x = 2 }
        static readonly string[] CamNames = { "ARKit 1×", "AV 1×", "AV 0.5×" };
        const string CamPref = "touching.camsource";
        /// <summary>지금 카메라 입력</summary>
        public static CamSource Source { get; private set; } = CamSource.ArKit1x;
        public static bool UsingAv => Source != CamSource.ArKit1x;
        static readonly float[] _camInfo = new float[6];   // AV: fx, fy, cx, cy, 받은 fps, 화각
        static int _camState;                               // AV: 0 꺼짐 · 1 켜는 중 · 2 도는 중 · -1 오류
        static string _camError = "";
        readonly byte[] _camErrBuf = new byte[512];
        bool _avAutoFocus = true, _switching;
        string _fxLabel = "fx --";

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int Rtmw_CamStart(int ultraWide, int autoFocus);
        [DllImport("__Internal")] static extern void Rtmw_CamStop();
        [DllImport("__Internal")] static extern void Rtmw_CamSetAutoFocus(int on);
        [DllImport("__Internal")] static extern int Rtmw_CamGetInfo(float[] out6);
        [DllImport("__Internal")] static extern int Rtmw_CamGetError(byte[] buf, int cap);
        [DllImport("__Internal")] static extern IntPtr Rtmw_GetPreviewTexture(int[] info5);
#endif

        /// <summary>
        /// AV 카메라의 렌즈 값 (센서 1920×1440 기준 px). AV가 아니거나 아직 값이 없으면 false.
        /// AV일 때는 반드시 이걸 쓴다: 멈춘 AR 카메라는 예전 1× 렌즈 값을 계속 주므로 섞이면 삼각측량이 틀어진다.
        /// </summary>
        public static bool TryGetAvIntrinsics(out float fx, out float fy, out float cx, out float cy)
        {
            fx = _camInfo[0]; fy = _camInfo[1]; cx = _camInfo[2]; cy = _camInfo[3];
            return UsingAv && fx > 0;
        }

        /// <summary>AV일 때 폰 화면 배경(미리보기)의 Metal 텍스처. info = 가로, 세로, 방향(0 = 센서 방향), 그린 µs, 장 번호</summary>
        public static IntPtr PreviewTexture(int[] info)
        {
#if UNITY_IOS && !UNITY_EDITOR
            return Rtmw_GetPreviewTexture(info);
#else
            return IntPtr.Zero;
#endif
        }

        /// <summary>06·07 화면의 "카메라 Off": 카메라 자체를 끈다 (앱을 새로 켜면 항상 On)</summary>
        public static bool CameraOff { get; private set; }

        /// <summary>
        /// 카메라 켜기·끄기 (06·07 스위치). 끄면 카메라·관절 계산·센터 스테이지·영상이 모두 멈춘다 (iOS 초록 점도 꺼짐).
        /// 켜면 고른 카메라(ARKit 1× / AV)로 다시 시작. 노트북 전송은 PoseSender.Paused로 함께 멈춘다
        /// </summary>
        public void SetCameraOn(bool on)
        {
            if (CameraOff == !on) return;
            CameraOff = !on;
            Net.PoseSender.Paused = !on;
            ApplyCamera();
        }

        /// <summary>
        /// 지금 화면이 카메라·관절 계산을 쓰는가 (PhoneScreens가 정함: 06·07·거치 모드 또는 개발자 화면).
        /// 01~05에서는 아무도 안 쓰므로 꺼서 발열을 줄인다 (11/21 폰 발열). 사용자 스위치(CameraOff)와 따로
        /// </summary>
        public void SetCameraNeeded(bool needed)
        {
            _needed = needed;
            ApplyCamera();
        }
        bool _needed = true, _camRunning = true;

        /// <summary>쓰는 화면이고 + 사용자가 끄지 않았을 때만 카메라·관절 계산을 돌린다</summary>
        void ApplyCamera()
        {
            bool run = _needed && !CameraOff;
            if (run == _camRunning) return;
            _camRunning = run;
#if UNITY_IOS && !UNITY_EDITOR
            if (!run)
            {
                Rtmw_StopAuto(); _auto = false;
                if (UsingAv) Rtmw_CamStop();
                else if (_session != null) _session.enabled = false;   // ARKit 세션을 멈추면 카메라도 꺼짐
            }
            else if (UsingAv) StartCoroutine(SwitchSource(Source));      // AV 카메라 다시 열기
            else if (_session != null) { _session.enabled = true; _auto = false; }   // 새 화면이 오면 OnFrame이 자동 넣기를 다시 켬
#endif
        }

        System.Collections.IEnumerator SwitchSource(CamSource to)
        {
            _switching = true;
#if UNITY_IOS && !UNITY_EDITOR
            Rtmw_CamStop();                                  // 끝날 때까지 기다림 (AV → AV 렌즈 바꿀 때도)
            if (to == CamSource.ArKit1x)
            {
                if (_session != null) _session.enabled = _camRunning;   // AR 세션 다시 켬 (카메라를 쓰는 화면일 때만) → 새 화면이 오면 OnFrame이 자동 넣기를 다시 켬
                _auto = false;
            }
            else
            {
                Rtmw_StopAuto(); _auto = false;
                if (_session != null) _session.enabled = false;  // ARKit이 카메라를 놓게
                yield return new WaitForSeconds(0.3f);
                if (_camRunning) Rtmw_CamStart(to == CamSource.Av05x ? 1 : 0, _avAutoFocus ? 1 : 0);   // 그사이 꺼졌으면 안 켬
            }
#endif
            Source = to;
            PlayerPrefs.SetInt(CamPref, (int)to); PlayerPrefs.Save();
            ResetStats();
            _fxHist.Clear();                                 // 렌즈가 바뀌면 fx 흔들림을 처음부터
            _switching = false;
            yield break;
        }

        void DrawCameraButton()
        {
            var btn = new GUIStyle(GUI.skin.button) { fontSize = 32 };
            btn.normal.textColor = UsingAv ? Color.cyan : Color.white;
            int next = ((int)Source + 1) % CamNames.Length;
            string state = !UsingAv ? "" : _camState == 2 ? $" · {_camInfo[4]:F0}fps" : _camState == 1 ? " · 켜는 중" : _camState < 0 ? " · 오류" : "";
            GUI.enabled = !_switching && _loaded;
            if (GUI.Button(HudLayout.CameraButton, $"카메라: {CamNames[(int)Source]}{state}\n→ {CamNames[next]}", btn))
                StartCoroutine(SwitchSource((CamSource)next));
            GUI.enabled = true;
        }

        // 가로 모드 + 자동 프레이밍 (RtmwFraming.swift)
        static readonly string[] RotNames = { "가로", "세로", "가로 반대", "세로 거꾸로" };
        int _rotMode = -1;                       // -1 자동 (ARKit 중력), 0~3 고정
        bool _framing = true;
        /// <summary>지금 쓰는 폰 방향: 0 가로(홈 쪽이 오른쪽) · 1 세로 · 2 가로(홈 쪽이 왼쪽) · 3 세로 거꾸로</summary>
        public int Rotation { get; private set; } = 1;
        /// <summary>가장 최근 결과에 쓴 칸 (센서 1920×1440 좌표 x0, y0, x1, y1)</summary>
        public readonly float[] Crop = new float[4];
        public bool FramingOn => _framing;

        ARSession _session;
        ARCameraManager _camera;
        bool _loaded;
        bool _auto;                              // #36 Swift 자동 넣기가 켜졌는가 (Submit 3 = 자동)
        readonly double[] _times = new double[11];
        string _status = "준비 중…";
        int _frames, _noSub, _lastSubmit = 999;   // 진단: 카메라 화면 수, 세션 없음, 마지막 Submit 반환값

        // #31 속도 실험 ①: 계산 장치 (위쪽 버튼으로 바꿈). 원인 찾으면 정한 설정만 남기고 지운다.
        static readonly string[] UnitNames = { "전부(.all)", "ANE+CPU", "GPU+CPU", "CPU만" };
        const int WarmUp = 10;                 // 바꾼 뒤 처음 결과 10개는 빼고 잰다 (불러온 직후는 느림)
        int _unitsMode = 1, _statN, _statSkip;   // 기본 1 = ANE+CPU (Swift RtmwState.units와 같게)
        double _statSum, _statMin = double.MaxValue;

        void SetUnits(int mode)
        {
            _unitsMode = mode;
            ResetStats();
#if UNITY_IOS && !UNITY_EDITOR
            Rtmw_SetComputeUnits(mode);
#endif
        }

        readonly byte[] _planBuf = new byte[2048];
        string _planText = "";

        void ResetStats() { _statN = 0; _statSkip = WarmUp; _statSum = 0; _statMin = double.MaxValue; }

        void AddStat(double inferMs)
        {
            if (_times[5] == -2 || (int)_times[6] != _unitsMode) return;   // 아직 불러오는 중
            if (_statSkip > 0) { _statSkip--; return; }
            _statN++; _statSum += inferMs; if (inferMs < _statMin) _statMin = inferMs;
        }

        // 처리 fps 계산 (1초마다)
        int _resultsThisSecond;
        float _secondStart;
        float _fps;
        double _latSum, _latAvg; int _latN;   // 지연(찍음 → 결과) 1초 평균

        void Start()
        {
            _session = FindAnyObjectByType<ARSession>();
            _camera = FindAnyObjectByType<ARCameraManager>();
            if (GetComponent<PoseOverlay>() == null) gameObject.AddComponent<PoseOverlay>();   // 4단계: 점·뼈대·전신 표시
            if (GetComponent<Net.PoseSender>() == null) gameObject.AddComponent<Net.PoseSender>();   // #32: 노트북으로 전송
            if (GetComponent<Net.VideoSender>() == null) gameObject.AddComponent<Net.VideoSender>(); // #102: 영상 보내기 (시험)
            if (GetComponent<UI.PhoneScreens>() == null) gameObject.AddComponent<UI.PhoneScreens>(); // Figma 01~07 화면 (UI Toolkit)
#if UNITY_IOS && !UNITY_EDITOR
            string path = Path.Combine(Application.streamingAssetsPath, "Models", modelName);
            double ms = Rtmw_Load(path);
            _loaded = ms >= 0;
            ResetStats();
            _status = _loaded ? $"Core ML 모델 불러옴 · {ms:F0}ms · 카메라 기다리는 중" : $"모델 불러오기 실패: {path}";
            if (_loaded && _camera != null) _camera.frameReceived += OnFrame;
            var saved = (CamSource)PlayerPrefs.GetInt(CamPref, 0);   // #136 지난번에 고른 카메라
            if (_loaded && saved != CamSource.ArKit1x) StartCoroutine(SwitchSource(saved));
#else
            _status = "Core ML은 아이폰에서만 (에디터·안드로이드는 Sentis 예정)";
#endif
            if (_camera == null) _status = "ARCameraManager가 씬에 없음";
            Debug.Log("[RtmwCoreML] " + _status);
        }

        void OnDestroy()
        {
#if UNITY_IOS && !UNITY_EDITOR
            Rtmw_StopAuto();
            if (UsingAv) Rtmw_CamStop();
#endif
            if (_camera != null) _camera.frameReceived -= OnFrame;
        }

        // 카메라 새 화면 → Swift에 넘기기 (계산 중이면 Swift가 버림)
        void OnFrame(ARCameraFrameEventArgs e)
        {
#if UNITY_IOS && !UNITY_EDITOR
            _frames++;
            var sub = _session != null ? _session.subsystem : null;
            if (sub == null || sub.nativePtr == IntPtr.Zero) { _noSub++; return; }
            // #36: 처음 한 번 Swift 자동 넣기를 켠다 → 그 뒤로는 화면 프레임과 상관없이 카메라 속도대로 돈다.
            // 자동 넣기가 안 켜지면 예전처럼 화면 프레임마다 넣는다
            if (!_auto) { _auto = Rtmw_StartAuto(sub.nativePtr) > 0; if (_auto) { _lastSubmit = 3; return; } }
            if (!_auto) _lastSubmit = Rtmw_Submit(sub.nativePtr);
#endif
        }

        void Update()
        {
            if (!_loaded) return;
#if UNITY_IOS && !UNITY_EDITOR
            int seq = Rtmw_GetLatest(Points, _times);
            if (seq != Seq && seq > 0)
            {
                Rotation = Rtmw_GetRotation();
                Rtmw_GetCrop(Crop);
                CenterStageFlags = Rtmw_GetCenterStage(CenterStage);
                _resultsThisSecond += Mathf.Max(1, seq - Seq);
                Seq = seq;
                Timestamp = _times[0];
                AddStat(_times[2]);
                int n = Rtmw_GetPlanText(_planBuf, _planBuf.Length);
                _planText = n > 0 ? System.Text.Encoding.UTF8.GetString(_planBuf, 0, n) : "";
                _latSum += _times[7]; _latN++;
            }
#endif
            if (Time.unscaledTime - _secondStart >= 1f)
            {
                _fps = _resultsThisSecond / (Time.unscaledTime - _secondStart);
                _resultsThisSecond = 0;
                _latAvg = _latN > 0 ? _latSum / _latN : 0; _latSum = 0; _latN = 0;
                _secondStart = Time.unscaledTime;
            }
#if UNITY_IOS && !UNITY_EDITOR
            if (UsingAv)
            {
                _camState = Rtmw_CamGetInfo(_camInfo);
                int n = Rtmw_CamGetError(_camErrBuf, _camErrBuf.Length);
                _camError = n > 0 ? System.Text.Encoding.UTF8.GetString(_camErrBuf, 0, n) : "";
            }
#endif
            if (Seq > 0) _status = MakeStatus();
            else if (UsingAv)
                _status = $"결과 없음 · 카메라 {CamNames[(int)Source]} 상태 {_camState} · {_camInfo[4]:F0}fps {_camError}";
            else if (_frames > 0)
                _status = $"결과 없음 · 카메라 화면 {_frames} · 세션 없음 {_noSub} · Submit {_lastSubmit}\n" +
                          "(1 넣음, 0 버림, 3 자동, -2 세션 주소 없음, -3 세션 못 찾음, -4 화면 없음)";
        }

        string MakeStatus()
        {
            float nose = Points[2], best = 0, bodyAvg = 0;
            for (int i = 0; i < Joints; i++) best = Mathf.Max(best, Points[i * 3 + 2]);
            for (int i = 0; i < 17; i++) bodyAvg += Points[i * 3 + 2];
            bodyAvg /= 17;
            string unit = _times[5] == -2 ? "불러오는 중…" :
                _statN == 0 ? $"재는 중 (불러옴 {_times[5]:F0}ms)" :
                $"모델 평균 {_statSum / _statN:F1}ms · 최소 {_statMin:F1}ms · {_statN}개";
            string cam = !UsingAv ? $"카메라 {CamNames[0]}" :
                $"카메라 {CamNames[(int)Source]} · 받음 {_camInfo[4]:F0}fps · 화각 {_camInfo[5]:F0}° · fx {_camInfo[0]:F0} fy {_camInfo[1]:F0} · cx {_camInfo[2]:F0} cy {_camInfo[3]:F0}" +
                (_camError.Length > 0 ? $" · {_camError}" : "");
            return cam + "\n" +
                   $"[① {UnitNames[_unitsMode]}] {unit}\n" +
                   $"지연(찍음 → 결과) {_times[7]:F0}ms · 1초 평균 {_latAvg:F0}ms\n" +
                   (_times[8] >= 0 ? $"연산 계획  ANE {_times[8]:F0} · GPU {_times[9]:F0} · CPU {_times[10]:F0}\n" : "") +
                   $"처리 {_fps:F0}fps · Submit {_lastSubmit} · 버린 화면 {_times[4]:F0}\n" +
                   $"돌리기·줄이기 {_times[1]:F1}ms · 모델 {_times[2]:F1}ms · 답 읽기 {_times[3]:F1}ms\n" +
                   $"신뢰도  코 {nose:F2} · 몸 평균 {bodyAvg:F2} · 최고 {best:F2}\n" +
                   $"코 위치 ({Points[0]:F0}, {Points[1]:F0}) / 센서 1920×1440 · 칸 {Crop[2] - Crop[0]:F0}×{Crop[3] - Crop[1]:F0}";
        }

        /// <summary>
        /// #87 자동 초점 켬/끔 비교용 (스튜디오 11/16). 켜져 있으면 초점이 움직일 때 fx가 바뀐다 (결정 0006: 10초에 약 12%).
        /// 버튼에 지금 fx를 같이 보여 줘서 폰 화면만 보고 흔들림을 비교한다. 결정이 나면 정한 쪽만 남긴다.
        /// </summary>
        // #87 현수 부탁: 초점 고정으로 30초 동안 fx 변화가 1% 이하인지 → 최근 30초 fx 흔들림을 버튼에 같이 보여 준다
        readonly System.Collections.Generic.Queue<(float t, float fx)> _fxHist = new System.Collections.Generic.Queue<(float, float)>();
        float _fxNextSample;

        /// <summary>최근 30초 fx의 (최대 − 최소) ÷ 평균 (%). 값이 모자라면 음수</summary>
        float FxSpreadPercent(float fx)
        {
            float now = Time.unscaledTime;
            if (fx > 0 && now >= _fxNextSample) { _fxHist.Enqueue((now, fx)); _fxNextSample = now + 0.2f; }
            while (_fxHist.Count > 0 && now - _fxHist.Peek().t > 30f) _fxHist.Dequeue();
            if (_fxHist.Count < 10) return -1;
            float lo = float.MaxValue, hi = 0, sum = 0;
            foreach (var h in _fxHist) { lo = Mathf.Min(lo, h.fx); hi = Mathf.Max(hi, h.fx); sum += h.fx; }
            return (hi - lo) / (sum / _fxHist.Count) * 100f;
        }

        string FxLabel(float fx)
        {
            if (fx <= 0) return "fx --";
            float spread = FxSpreadPercent(fx);
            return spread < 0 ? $"fx {fx:F0}" : $"fx {fx:F0} · 30초 {spread:F1}%";
        }

        void DrawFocusButton()
        {
            var btn = new GUIStyle(GUI.skin.button) { fontSize = 36 };
            if (UsingAv)                                     // #136 AV 카메라: 고정 = 한 번 맞추고 그대로
            {
                btn.normal.textColor = _avAutoFocus ? Color.white : Color.cyan;
                string afx = Event.current.type == EventType.Repaint ? FxLabel(_camInfo[0]) : _fxLabel;
                _fxLabel = afx;
                if (GUI.Button(HudLayout.FocusButton, $"초점 {(_avAutoFocus ? "자동" : "고정")}\n{afx}", btn))
                {
                    _avAutoFocus = !_avAutoFocus;
                    _fxHist.Clear();
#if UNITY_IOS && !UNITY_EDITOR
                    Rtmw_CamSetAutoFocus(_avAutoFocus ? 1 : 0);
#endif
                }
                return;
            }
            if (_camera == null) return;
            string fx = Event.current.type == EventType.Repaint
                ? FxLabel(_camera.TryGetIntrinsics(out var k) ? k.focalLength.x : 0) : _fxLabel;
            _fxLabel = fx;
            bool on = _camera.autoFocusEnabled;
            btn.normal.textColor = on ? Color.white : Color.cyan;
            if (GUI.Button(HudLayout.FocusButton, $"초점 {(on ? "자동" : "고정")}\n{fx}", btn))
            {
                _camera.autoFocusRequested = !on;
                _fxHist.Clear();
            }
        }

        /// <summary>방향: 자동 → 가로 → 세로 → 가로 반대 → 세로 거꾸로 → 자동 (자동이 틀릴 때 고정용) · 프레이밍 켬/끔 (비교용)</summary>
        void DrawFramingButtons()
        {
            var btn = new GUIStyle(GUI.skin.button) { fontSize = 32 };
            string rot = _rotMode < 0 ? $"방향 자동 ({RotNames[Rotation]})" : $"방향 고정: {RotNames[_rotMode]}";
            btn.normal.textColor = _rotMode < 0 ? Color.white : Color.cyan;
            if (GUI.Button(HudLayout.RotateButton, rot + "\n→ 누르면 바꿈", btn))
            {
                _rotMode = _rotMode >= 3 ? -1 : _rotMode + 1;
#if UNITY_IOS && !UNITY_EDITOR
                Rtmw_SetRotation(_rotMode);
#endif
            }
            btn.normal.textColor = _framing ? Color.white : Color.cyan;
            if (GUI.Button(HudLayout.FramingButton, $"프레이밍 {(_framing ? "켬" : "끔")}\n(모델 입력)", btn))
            {
                _framing = !_framing;
#if UNITY_IOS && !UNITY_EDITOR
                Rtmw_SetFraming(_framing ? 1 : 0);
#endif
            }
            btn.normal.textColor = CenterStageView ? Color.cyan : Color.white;
            if (GUI.Button(HudLayout.CenterStageButton, CenterStageView ? "센터 스테이지\n보는 중" : "센터 스테이지\n보기", btn))
            {
                CenterStageView = !CenterStageView;
                ApplyCenterStageView();
            }
        }

        void OnGUI()
        {
            if (!Touching.Phone.UI.PhoneScreens.DevHud) return;   // 디자인 화면일 땐 시험용 화면을 숨김 (세 손가락 톡으로 전환)
            if (_loaded)
            {
                var btn = new GUIStyle(GUI.skin.button) { fontSize = 32 };
                int next = (_unitsMode + 1) % UnitNames.Length;
                if (GUI.Button(HudLayout.UnitsButton,
                        $"계산: {UnitNames[_unitsMode]}\n→ {UnitNames[next]}", btn))
                    SetUnits(next);
                DrawCameraButton();
            }
            DrawFocusButton();
            DrawFramingButtons();
            var style = new GUIStyle(GUI.skin.label) { fontSize = 36 };
            style.normal.textColor = Color.yellow;
            GUI.Label(HudLayout.Status, _status, style);
            if (_planText.Length > 0)   // #31 ANE 실험: ANE 밖으로 간 연산 (화면 가운데)
            {
                var ps = new GUIStyle(GUI.skin.box) { fontSize = 34, alignment = TextAnchor.UpperLeft, wordWrap = true };
                ps.normal.textColor = Color.white;
                GUI.Box(HudLayout.Middle, "ANE 밖 연산:\n" + _planText, ps);
            }
        }
    }
}
