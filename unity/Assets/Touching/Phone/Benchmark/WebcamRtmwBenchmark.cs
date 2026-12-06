using System.Collections.Generic;
using System.Diagnostics;
using Unity.InferenceEngine;
using UnityEngine;

namespace Touching.Phone.Benchmark
{
    /// <summary>
    /// 웹캠 → RTMW 속도 측정 (폰 1대 + 웹캠 2~3대 계획 확인용).
    /// Sandbox_A 씬의 빈 오브젝트에 붙이고 Play. 에디터에서는 모델(rtmw-m-256x192.onnx)을 비워 둬도 기본 위치에서 찾는다.
    /// 맥(내장 카메라)·시연 PC(Windows, Kiyo X) 둘 다에서 돌린다.
    ///
    /// 한 번 = 웹캠 화면 → 사람 칸 3:4 자르기·줄이기(GPU) → 색 맞추기(mean/std) → RTMW → 관절 133개 읽기 완료.
    /// 사람 칸은 폰과 같은 자동 프레이밍(RtmwFraming.swift를 옮김): 직전 결과의 사람 상자 × 1.25, 칸 높이 최소 = 화면 긴 변의 35%,
    /// 3번 연속 놓치면 화면 전체(남는 곳은 검게). [A] 키로 끄면 가운데 고정 칸.
    /// "카메라 수"(1~4)만큼 한 프레임에 이걸 여러 번 한다 (폰 없이 웹캠 3대만 쓰는 경우도 3으로 잰다).
    /// 웹캠이 모자라면 1번 웹캠 화면을 같이 넣는다(계산량은 같다). 1번 웹캠에 새 화면이 올 때마다 전부 처리한다.
    /// 화면: 왼쪽 위 숫자 · 오른쪽 1번 웹캠 전체 화면 + 노란 칸(RTMW 입력) + 관절 · 아래 칸마다 같은 그림.
    /// 계산 방식 [B]: 하나씩 = 카메라마다 따로 계산 · 묶어서 = N장을 한 묶음(batch)으로 한 번에 계산하고 한 번만 기다림.
    /// 어느 쪽이든 칸·결과·좌표는 카메라마다 따로다 (묶는 건 계산뿐).
    /// </summary>
    public class WebcamRtmwBenchmark : MonoBehaviour
    {
        public ModelAsset modelAsset;
        public BackendType backend = BackendType.GPUCompute;
        public int inputWidth = 192;
        public int inputHeight = 256;
        [Tooltip("웹캠에 요청할 크기·fps (웹캠이 지원하는 가장 가까운 값으로 열림)")]
        public int requestWidth = 1280, requestHeight = 720, requestFps = 60;
        [Range(1, 4)] public int cameras = 1;
        [Tooltip("이름에 이 글자가 들어간 웹캠만 쓴다 (비우면 전부). 맞는 게 없으면 전부")]
        public string deviceNameFilter = "Kiyo";
        [Tooltip("켜면 모든 칸에 1번 웹캠 화면을 같이 넣는다 (웹캠이 1대뿐일 때, 또는 맥에 아이폰 연속성 카메라가 잡힐 때)")]
        public bool reuseFirstWebcam = false;
        [Tooltip("폰과 같은 자동 프레이밍 (끄면 가운데 고정 칸)")]
        public bool autoFraming = true;
        [Tooltip("자동 프레이밍에서 '보이는 점'으로 칠 점수. 아이폰 Core ML은 3.0이지만 Sentis(onnx) 점수는 0~1 근처라 0.3")]
        public float framingConf = 0.3f;
        [Tooltip("모델에 들어간 그림이 위아래 뒤집혀 보이면 켠다")]
        public bool flipInput = false;
        [Tooltip("켜면 카메라 N대의 그림을 한 묶음(batch)으로 한 번에 계산한다. 끄면 카메라마다 따로 계산")]
        public bool batch = false;

        static readonly float[] Mean = { 123.675f, 116.28f, 103.53f };   // RGB, ml/coreml 변환과 같은 값
        static readonly float[] Std = { 58.395f, 57.12f, 57.375f };

        class Cam
        {
            public WebCamTexture tex;   // 같은 웹캠을 여러 칸이 같이 쓸 수 있음
            public RenderTexture crop;
            public Tensor<float> input;
            public Worker worker;                                // 하나씩 계산할 때만 (묶어서면 null)
            public Framing framing;
            public int newFrames;                               // 1초 동안 받은 새 화면 수
            public float fps;
            public Rect used;                                   // 이번에 잘라 넣은 칸 (웹캠 화면 픽셀, 왼쪽 위 0,0)
            public readonly float[] kp = new float[133 * 3];   // 관절 (웹캠 화면 픽셀 x, y, 점수)
        }

        Model _src, _model;                           // 원본 RTMW · 한 장용(색 맞추기 + 결과 줄이기 붙인 것)
        Worker _batchWorker;                          // 묶어서 계산할 때 (N장 입력 하나)
        Tensor[] _batchInputs;
        readonly List<WebCamTexture> _webcams = new();
        readonly List<Cam> _cams = new();
        readonly Queue<double> _times = new();       // 최근 처리 시간 (ms)
        readonly Queue<double> _tPut = new(), _tWait = new(), _tLoop = new();   // 넣기 · 기다림+꺼내기 · Unity 한 바퀴
        bool _builtBatch, _processedLast;
        string _batchError;                           // 묶음 모델을 못 만든 이유 (화면에 보임)
        readonly Stopwatch _sw = new();
        int _camFrames, _doneFrames;
        float _secStart;
        float _camFps, _doneFps;
        string _status = "준비 중…";
        readonly HashSet<string> _names = new();
        bool _sameName;   // 같은 이름 웹캠이 여러 대 (같은 모델) → 아래 작은 그림이 서로 다른지 확인
        int _openedFps;
        float _playStart;
        int _builtCams = -1;
        bool _builtReuse;
        float _nextStatusFile;

        System.Collections.IEnumerator Start()
        {
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;   // 화면 fps에 묶이지 않게

            // 카메라 권한을 한 번 요청한다. 에디터(빌드 대상 iOS)에서는 허용돼 있어도 false가 나올 수 있어서 멈추지 않고 계속한다
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
            {
                _status = "카메라 권한 요청 중… (macOS 창이 뜨면 허용)";
                yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
            }

#if UNITY_EDITOR
            if (modelAsset == null)   // 에디터에서는 비워 둬도 기본 위치에서 찾는다
                modelAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<ModelAsset>("Assets/Touching/Phone/Models/rtmw-m-256x192.onnx");
#endif
            if (modelAsset == null) { _status = "modelAsset이 비어 있음 → rtmw-m-256x192.onnx를 넣어 주세요 (받는 법: StreamingAssets/Models/README.md)"; yield break; }
            if (WebCamTexture.devices.Length == 0) { _status = "웹캠을 찾지 못함 (macOS: 시스템 설정 → 개인정보 → 카메라에서 Unity 허용)"; yield break; }

            _src = ModelLoader.Load(modelAsset);
            _model = BuildModel(_src, 1);
            OpenWebcams(requestFps);
            Rebuild();
        }

        void OpenWebcams(int fps)
        {
            foreach (var t in _webcams) t.Stop();
            _webcams.Clear(); _names.Clear(); _sameName = false;
            // 이름에 deviceNameFilter가 들어간 웹캠만 쓴다 (맥 내장·아이폰 카메라 빼기). 하나도 없으면 전부
            var devs = new List<WebCamDevice>();
            foreach (var d in WebCamTexture.devices)
                if (string.IsNullOrEmpty(deviceNameFilter) || d.name.Contains(deviceNameFilter)) devs.Add(d);
            if (devs.Count == 0) devs.AddRange(WebCamTexture.devices);
            foreach (var d in devs)
            {
                _webcams.Add(new WebCamTexture(d.name, requestWidth, requestHeight, fps));
                if (!_names.Add(d.name)) _sameName = true;
            }
            _openedFps = fps;
        }

        /// RTMW 앞에 색 맞추기, 뒤에 SimCC → 칸 번호·점수를 붙여 GPU에서 끝내고 작은 결과만 읽는다.
        /// n장 입력(카메라마다 1×3×H×W)을 받아 안에서 N×3×H×W 한 묶음으로 이어 붙인다 (RTMW onnx의 batch 크기는 정해져 있지 않음).
        /// 결과는 [n, 133]: n번째 줄 = n번째 카메라.
        Model BuildModel(Model src, int n)
        {
            int ox = 0, oy = 1;
            for (int i = 0; i < src.outputs.Count; i++)
            {
                if (src.outputs[i].name.Contains("simcc_x")) ox = i;
                if (src.outputs[i].name.Contains("simcc_y")) oy = i;
            }
            var g = new FunctionalGraph();
            var ins = new FunctionalTensor[n];
            for (int i = 0; i < n; i++) ins[i] = g.AddInput(DataType.Float, new TensorShape(1, 3, inputHeight, inputWidth));
            var x = n == 1 ? ins[0] : Functional.Concat(ins, 0);
            var mean = Functional.Constant(new TensorShape(1, 3, 1, 1), Mean);
            var invStd = Functional.Constant(new TensorShape(1, 3, 1, 1), new[] { 1f / Std[0], 1f / Std[1], 1f / Std[2] });
            // Forward는 원본 모델을 망가뜨린다 → 한 장용·묶음용을 같은 원본으로 여러 번 만들므로 복사본으로
            var y = Functional.ForwardWithCopy(src, (x * 255f - mean) * invStd);
            return g.Compile(
                Functional.ArgMax(y[ox], 2), Functional.ArgMax(y[oy], 2),
                Functional.ReduceMax(y[ox], 2), Functional.ReduceMax(y[oy], 2));
        }

        void Rebuild()
        {
            DisposeCams();
            _builtCams = cameras; _builtReuse = reuseFirstWebcam; _builtBatch = batch;
            var used = new HashSet<WebCamTexture>();
            for (int i = 0; i < cameras; i++)
            {
                // 웹캠이 모자라거나 reuseFirstWebcam이면 1번 웹캠 화면을 같이 씀 (계산량은 같다)
                var tex = reuseFirstWebcam || i >= _webcams.Count ? _webcams[0] : _webcams[i];
                used.Add(tex);
                if (!tex.isPlaying) tex.Play();
                _cams.Add(new Cam
                {
                    tex = tex,
                    crop = new RenderTexture(inputWidth, inputHeight, 0, RenderTextureFormat.ARGB32),
                    input = new Tensor<float>(new TensorShape(1, 3, inputHeight, inputWidth)),
                    worker = batch ? null : new Worker(_model, backend),
                    framing = new Framing { aspect = (float)inputWidth / inputHeight, conf = framingConf },
                });
            }
            if (batch)
            {
                try
                {
                    _batchWorker = new Worker(BuildModel(_src, cameras), backend);
                    _batchInputs = new Tensor[cameras];
                    for (int i = 0; i < cameras; i++) _batchInputs[i] = _cams[i].input;
                    _batchError = null;
                }
                catch (System.Exception e)
                {
                    // 묶음 모델을 못 만들면 하나씩으로 되돌리고 이유를 화면에 보인다 (다음 바퀴에 다시 만듦)
                    _batchError = e.GetType().Name + ": " + e.Message;
                    UnityEngine.Debug.LogException(e);
                    batch = false;
                }
            }
            foreach (var t in _webcams)   // 안 쓰는 웹캠은 끈다
                if (!used.Contains(t) && t.isPlaying) t.Stop();
            _times.Clear(); _tPut.Clear(); _tWait.Clear(); _tLoop.Clear();
            _playStart = Time.unscaledTime;
        }

        void DisposeCams()
        {
            foreach (var c in _cams) { c.input.Dispose(); c.worker?.Dispose(); c.crop.Release(); }
            _cams.Clear();
            _batchWorker?.Dispose(); _batchWorker = null; _batchInputs = null;
        }

        static void Push(Queue<double> q, double v) { q.Enqueue(v); while (q.Count > 120) q.Dequeue(); }

        static double Median(Queue<double> q)
        {
            if (q.Count == 0) return 0;
            var a = new List<double>(q); a.Sort();
            return a[a.Count / 2];
        }

        void Update()
        {
            if (_cams.Count == 0) return;
            if (_builtCams != cameras || _builtReuse != reuseFirstWebcam || _builtBatch != batch) { Rebuild(); return; }
            // 계산한 바퀴의 길이 (계산 + 그리기 + 에디터). deltaTime은 바로 앞 바퀴의 길이라서 앞 바퀴에서 계산했을 때만 센다
            if (_processedLast) Push(_tLoop, Time.unscaledDeltaTime * 1000.0);
            _processedLast = false;
            // 웹캠이 요청 fps를 못 내면(맥북 내장 카메라는 최대 30fps) 안 켜지고 16x16에 멈춘다 → 3초 뒤 30fps로 다시 연다
            if (_cams[0].tex.width < 32 && _openedFps > 30 && Time.unscaledTime - _playStart > 3f)
            {
                OpenWebcams(30);
                Rebuild();
                return;
            }

            var first = _cams[0].tex;
            if (Time.unscaledTime - _secStart >= 1f)
            {
                float dt = Time.unscaledTime - _secStart;
                _camFps = _camFrames / dt; _doneFps = _doneFrames / dt;
                _camFrames = _doneFrames = 0; _secStart = Time.unscaledTime;
                foreach (var c in _cams) { c.fps = c.newFrames / dt; c.newFrames = 0; }
            }
            // 웹캠마다 새 화면을 센다. Unity는 한 바퀴에 한 번만 웹캠 화면을 바꾸므로 한 바퀴 속도(화면 fps)보다 높게 나올 수 없다
            foreach (var c in _cams) if (c.tex.didUpdateThisFrame) c.newFrames++;
            if (!first.didUpdateThisFrame || first.width < 32) { UpdateStatus(); return; }
            _camFrames++;

            _sw.Restart();
            // 1) 모든 카메라를 먼저 GPU에 넣고 (서로 기다리지 않게)
            foreach (var c in _cams)
            {
                var size = new Vector2(c.tex.width, c.tex.height);
                c.framing.enabled = autoFraming;
                c.used = autoFraming ? c.framing.Crop(size) : c.framing.CenterBox(size);
                DrawCrop(c.tex, c.crop, c.used, flipInput);
                TextureConverter.ToTensor(c.crop, c.input);
                if (!batch) c.worker.Schedule(c.input);
            }
            if (batch) _batchWorker.Schedule(_batchInputs);   // N장을 한 번에
            double put = _sw.Elapsed.TotalMilliseconds;
            // 2) 결과를 읽는다 (GPU가 끝날 때까지 기다림) → 웹캠 화면 좌표로 바꾸고 다음 칸을 정한다
            if (batch) ReadResults(_batchWorker, 0, _cams.Count);
            else for (int i = 0; i < _cams.Count; i++) ReadResults(_cams[i].worker, i, 1);
            _sw.Stop();
            double all = _sw.Elapsed.TotalMilliseconds;
            _doneFrames++;
            Push(_times, all);
            Push(_tPut, put);
            Push(_tWait, all - put);
            _processedLast = true;
            UpdateStatus();
        }

        /// worker 결과 [count, 133]의 b번째 줄 → _cams[first + b] (웹캠 화면 좌표로 바꾸고 다음 칸을 정함)
        void ReadResults(Worker w, int first, int count)
        {
            using var ix = (w.PeekOutput(0) as Tensor<int>).ReadbackAndClone();
            using var iy = (w.PeekOutput(1) as Tensor<int>).ReadbackAndClone();
            using var vx = (w.PeekOutput(2) as Tensor<float>).ReadbackAndClone();
            using var vy = (w.PeekOutput(3) as Tensor<float>).ReadbackAndClone();
            for (int b = 0; b < count; b++)
            {
                var c = _cams[first + b];
                float kx = c.used.width / inputWidth, ky = c.used.height / inputHeight;
                for (int j = 0; j < 133; j++)
                {
                    c.kp[j * 3] = c.used.x + ix[b, j] * 0.5f * kx;   // SimCC는 한 픽셀을 2칸으로 나눔
                    c.kp[j * 3 + 1] = c.used.y + iy[b, j] * 0.5f * ky;
                    c.kp[j * 3 + 2] = Mathf.Min(vx[b, j], vy[b, j]);
                }
                c.framing.Update(c.kp, c.used);
            }
        }

        /// 웹캠 화면에서 box(왼쪽 위 기준 픽셀) 부분을 dst 크기로 그린다. box가 화면 밖으로 나간 곳은 검정 (폰과 같게)
        static void DrawCrop(WebCamTexture src, RenderTexture dst, Rect box, bool flip)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = dst;
            GL.Clear(false, true, Color.black);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, dst.width, dst.height, 0);   // 왼쪽 위 0,0 (GUI와 같은 방향)
            float s = dst.height / box.height;
            var r = new Rect(-box.x * s, -box.y * s, src.width * s, src.height * s);
            bool v = src.videoVerticallyMirrored ^ flip;
            Graphics.DrawTexture(r, src, v ? new Rect(0, 1, 1, -1) : new Rect(0, 0, 1, 1), 0, 0, 0, 0);
            GL.PopMatrix();
            RenderTexture.active = prev;
        }

        void UpdateStatus()
        {
            var first = _cams[0].tex;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"{SystemInfo.graphicsDeviceName} / {backend} / RTMW {inputWidth}x{inputHeight}");
            sb.AppendLine($"웹캠 {_webcams.Count}대 발견 · 1번 {first.deviceName} {first.width}x{first.height} · 요청 {_openedFps}fps · 켜짐 {first.isPlaying} · 들어오는 화면 {_camFps:F0}fps");
            if (first.width < 32 && Time.unscaledTime - _playStart > 3f && _openedFps <= 30)
                sb.AppendLine("화면이 안 들어옴 → 다른 앱(FaceTime·Zoom 등)이 카메라를 쓰는지, 시스템 설정 → 카메라에서 Unity가 켜져 있는지 확인");
            if (_sameName) sb.AppendLine("주의: 이름이 같은 웹캠이 여러 대 → 아래 작은 그림이 칸마다 다른 화면인지 확인");
            sb.Append($"카메라 수 {cameras}:");
            for (int i = 0; i < _cams.Count; i++)
                sb.Append($"  {i + 1}번={_cams[i].tex.deviceName}({_cams[i].tex.width}x{_cams[i].tex.height})");
            sb.AppendLine(reuseFirstWebcam ? "  [1번 웹캠 같이 쓰기 켜짐]" : "");
            var fr = _cams[0].framing;
            sb.AppendLine(autoFraming
                ? $"자동 프레이밍: {(fr.Following ? "사람 따라감" : "화면 전체")} · 몸 17점 중 {fr.LastBody}개 보임 · 몸 점수 중앙값 {fr.LastBodyScore:F1} (기준 {fr.conf:F1})"
                : "자동 프레이밍 꺼짐 (가운데 고정 칸)");
            sb.AppendLine(batch
                ? $"계산 방식: 묶어서 ({cameras}장을 한 번에 계산 · 한 번만 기다림)"
                : $"계산 방식: 하나씩 (카메라마다 따로 계산 · 따로 기다림)");
            if (_batchError != null) sb.AppendLine($"묶어 계산 실패 → 하나씩으로 되돌림: {_batchError}");
            if (_times.Count >= 10)
            {
                var a = new List<double>(_times); a.Sort();
                double med = a[a.Count / 2], p90 = a[(int)(a.Count * 0.9)];
                sb.AppendLine($"한 프레임 처리(카메라 {cameras}대 전부): 중앙값 {med:F1}ms · p90 {p90:F1}ms");
                double loop = Median(_tLoop);
                sb.AppendLine($"  나눠 보기: 넣기 {Median(_tPut):F1}ms · GPU 기다림+꺼내기 {Median(_tWait):F1}ms · 그 밖(그리기·에디터) {System.Math.Max(0, loop - med):F1}ms → 한 바퀴 {loop:F1}ms");
                sb.AppendLine($"→ 낼 수 있는 최대 약 {1000.0 / med:F0}fps · 지금 실제 처리 {_doneFps:F0}fps (웹캠 fps보다 높을 수 없음)");
            }
            else sb.AppendLine("재는 중…");
            sb.Append("웹캠마다 받은 새 화면:");
            for (int i = 0; i < _cams.Count; i++) sb.Append($"  {i + 1}번 {_cams[i].fps:F0}fps");
            sb.AppendLine("  (Unity 한 바퀴 속도보다 높을 수 없음)");
            sb.Append("[1]~[4] 카메라 수 · [B] 묶어 계산 · [S] 1번 웹캠 같이 쓰기 · [A] 자동 프레이밍 · [F] 입력 위아래 뒤집기");
            _status = sb.ToString();
#if UNITY_EDITOR
            // 터미널에서 읽을 수 있게 1초마다 unity/Temp/bench_status.txt에도 쓴다 (Temp/은 git 제외)
            if (Time.unscaledTime >= _nextStatusFile)
            {
                _nextStatusFile = Time.unscaledTime + 1f;
                try { System.IO.File.WriteAllText(System.IO.Path.Combine(Application.dataPath, "../Temp/bench_status.txt"), _status); }
                catch { }
            }
#endif
        }

        void OnGUI()
        {
            int fs = Mathf.Max(14, Screen.height / 45);
            var style = new GUIStyle(GUI.skin.label) { fontSize = fs, wordWrap = true };
            style.normal.textColor = Color.white;
            GUI.color = new Color(0, 0, 0, 0.6f);
            GUI.DrawTexture(new Rect(10, 10, Screen.width * 0.55f, fs * 19), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(20, 15, Screen.width * 0.53f, fs * 18.5f), _status, style);

            var bs = new GUIStyle(GUI.skin.button) { fontSize = fs };
            float by = fs * 19 + 20;
            for (int n = 1; n <= 4; n++)
                if (GUI.Button(new Rect(20 + (n - 1) * fs * 4, by, fs * 3.5f, fs * 2), $"{n}대", bs)) cameras = n;
            if (GUI.Button(new Rect(20 + 4 * fs * 4, by, fs * 8f, fs * 2), reuseFirstWebcam ? "같이 쓰기 끄기" : "1번 같이 쓰기", bs))
                reuseFirstWebcam = !reuseFirstWebcam;
            if (GUI.Button(new Rect(20 + 4 * fs * 4 + fs * 8.5f, by, fs * 8f, fs * 2), autoFraming ? "따라가기 끄기" : "따라가기 켜기", bs))
                autoFraming = !autoFraming;
            if (GUI.Button(new Rect(20 + 4 * fs * 4 + fs * 17f, by, fs * 8f, fs * 2), batch ? "하나씩 계산" : "묶어 계산", bs))
                batch = !batch;
            var e = Event.current;
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode >= KeyCode.Alpha1 && e.keyCode <= KeyCode.Alpha4) cameras = e.keyCode - KeyCode.Alpha0;
                if (e.keyCode == KeyCode.S) reuseFirstWebcam = !reuseFirstWebcam;
                if (e.keyCode == KeyCode.A) autoFraming = !autoFraming;
                if (e.keyCode == KeyCode.F) flipInput = !flipInput;
                if (e.keyCode == KeyCode.B) batch = !batch;
            }

            if (_cams.Count == 0 || _cams[0].tex.width < 32) return;
            // 오른쪽 큰 그림: 1번 웹캠 전체 화면 + 노란 칸(RTMW에 넣는 부분) + 찾은 관절
            float bw = Screen.width * 0.42f;
            var big = new Rect(Screen.width - bw - 20, 20, bw, bw * _cams[0].tex.height / _cams[0].tex.width);
            DrawFullFrame(big, _cams[0], 1f);
            GUI.Label(new Rect(big.x, big.yMax + 4, big.width, fs * 3),
                $"1번 전체 화면 {_cams[0].tex.width}x{_cams[0].tex.height} · 노란 칸 = RTMW에 넣는 부분 ({(autoFraming ? "사람 따라감" : "가운데 고정")})", style);
            // 그 아래: 1번이 실제로 모델에 들어간 그림 (192x256)
            float ih = Screen.height - (big.yMax + fs * 3) - 20, iw = ih * inputWidth / inputHeight;
            if (ih > 60)
                GUI.DrawTexture(new Rect(Screen.width - iw - 20, big.yMax + fs * 3, iw, ih), _cams[0].crop, ScaleMode.StretchToFill, false);

            // 아래 작은 그림: 칸마다 전체 화면 + 관절 (같은 모델 웹캠 여러 대가 서로 다른 화면을 내는지도 여기서 확인)
            float th = Screen.height * 0.22f;
            float x = 20;
            for (int i = 0; i < _cams.Count; i++)
            {
                var c = _cams[i];
                if (c.tex.width < 32) continue;
                float tw = th * c.tex.width / c.tex.height;
                var tr = new Rect(x, Screen.height - th - 20 - fs * 1.5f, tw, th);
                DrawFullFrame(tr, c, 0.6f);
                GUI.Label(new Rect(tr.x, tr.yMax, tw, fs * 1.5f), $"{i + 1}번", style);
                x += tw + 10;
            }
        }

        /// 웹캠 전체 화면을 그리고, 그 위에 RTMW에 넣은 칸(노란 테두리)과 관절을 겹친다
        void DrawFullFrame(Rect r, Cam c, float dot)
        {
            var uv = c.tex.videoVerticallyMirrored ? new Rect(0, 1, 1, -1) : new Rect(0, 0, 1, 1);
            GUI.DrawTextureWithTexCoords(r, c.tex, uv);
            float k = r.width / c.tex.width;
            var box = new Rect(r.x + c.used.x * k, r.y + c.used.y * k, c.used.width * k, c.used.height * k);
            GUI.color = Color.yellow;
            float t = Mathf.Max(1f, 2f * dot);
            GUI.DrawTexture(new Rect(box.x, box.y, box.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.x, box.yMax - t, box.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.x, box.y, t, box.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(box.xMax - t, box.y, t, box.height), Texture2D.whiteTexture);
            // 관절: 몸 17 초록(크게) · 발 하늘 · 얼굴 노랑 · 손 분홍
            for (int j = 0; j < 133; j++)
            {
                if (c.kp[j * 3 + 2] < 0.3f) continue;
                float s = (j < 17 ? 8 : 4) * dot;
                GUI.color = j < 17 ? Color.green : j < 23 ? Color.cyan : j < 91 ? Color.yellow : Color.magenta;
                GUI.DrawTexture(new Rect(r.x + c.kp[j * 3] * k - s / 2, r.y + c.kp[j * 3 + 1] * k - s / 2, s, s), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
        }

        void OnDestroy()
        {
            DisposeCams();
            foreach (var t in _webcams) t.Stop();
        }

        /// 폰 RtmwFraming.swift를 그대로 옮긴 사람 따라가는 칸 (웹캠 화면 픽셀, 왼쪽 위 0,0). 모델 입력과 같은 3:4 모양
        class Framing
        {
            public bool enabled = true;
            public float aspect = 192f / 256f;     // 가로 ÷ 세로 (모델 입력과 같게)
            public float pad = 1.25f;              // 사람 상자보다 25% 넓게 (RTMPose 학습 때와 같은 여유)
            public float edgePad = 0.2f;           // 칸 가장자리에 붙은 점이 있으면 그쪽으로 20% 더
            public float minHeightFrac = 0.35f;    // 칸 높이 최소 = 화면 긴 변의 35%
            public float conf = 3.0f;              // 모델 점수 이 이상인 점만 상자에 씀 (폰과 같은 값)
            public int minBody = 6;                // 몸 17점 중 이만큼 보여야 "사람 있음"
            public int lostLimit = 3;              // 이만큼 연속 놓치면 전체 화면으로
            public float grow = 0.6f;              // 칸이 커질 때 따라가는 비율 (빨리)
            public float shrink = 0.12f;           // 작아질 때 (천천히)

            Rect? _box;                            // null = 전체 화면
            int _lost;
            Vector2 _size;

            public bool Following => _box.HasValue;
            public int LastBody { get; private set; }
            public float LastBodyScore { get; private set; }

            /// 화면 전체가 들어가는 3:4 칸 (남는 곳은 검게 채움)
            public Rect FullBox(Vector2 up)
            {
                float h = Mathf.Max(up.y, up.x / aspect), w = h * aspect;
                return new Rect((up.x - w) / 2, (up.y - h) / 2, w, h);
            }

            /// 가운데 고정 칸 (세로를 꽉 채움, 자동 프레이밍을 끌 때)
            public Rect CenterBox(Vector2 up)
            {
                float h = up.y, w = h * aspect;
                return new Rect((up.x - w) / 2, 0, w, h);
            }

            public Rect Crop(Vector2 up)
            {
                if (up != _size) { _size = up; _box = null; _lost = 0; }
                return enabled && _box.HasValue ? _box.Value : FullBox(up);
            }

            /// 모델 결과(웹캠 화면 좌표 x, y, 점수)를 보고 다음 칸을 정한다. used = 이번에 쓴 칸
            public void Update(float[] pts, Rect used)
            {
                float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                int body = 0;
                bool nearL = false, nearR = false, nearT = false, nearB = false;
                float mx = used.width * 0.03f, my = used.height * 0.03f;
                var bodyScores = new List<float>(17);
                for (int j = 0; j < pts.Length / 3; j++)
                {
                    if (j < 17) bodyScores.Add(pts[j * 3 + 2]);
                    if (pts[j * 3 + 2] < conf) continue;
                    float x = pts[j * 3], y = pts[j * 3 + 1];
                    minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x); minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
                    if (j < 17) body++;
                    if (x < used.xMin + mx) nearL = true;
                    if (x > used.xMax - mx) nearR = true;
                    if (y < used.yMin + my) nearT = true;
                    if (y > used.yMax - my) nearB = true;
                }
                bodyScores.Sort();
                LastBodyScore = bodyScores.Count > 0 ? bodyScores[bodyScores.Count / 2] : 0;
                LastBody = body;
                if (!enabled) { _box = null; return; }
                if (body < minBody)
                {
                    if (++_lost >= lostLimit) _box = null;
                    return;
                }
                _lost = 0;

                // 목표 칸: 사람 상자 × 1.25, 3:4, 가장자리에 붙은 쪽은 더 넓게
                var t = Rect.MinMaxRect(minX, minY, maxX, maxY);
                float ex = t.width * edgePad, ey = t.height * edgePad;
                if (nearL) t.xMin -= ex;
                if (nearR) t.xMax += ex;
                if (nearT) t.yMin -= ey;
                if (nearB) t.yMax += ey;
                t = Shape(t, pad);

                // 부드럽게: 변마다 바깥으로는 빨리, 안으로는 천천히
                if (_box.HasValue)
                {
                    var b = _box.Value;
                    float Step(float cur, float tgt, bool outward) => cur + (tgt - cur) * (outward ? grow : shrink);
                    float l = Step(b.xMin, t.xMin, t.xMin < b.xMin), r = Step(b.xMax, t.xMax, t.xMax > b.xMax);
                    float top = Step(b.yMin, t.yMin, t.yMin < b.yMin), bot = Step(b.yMax, t.yMax, t.yMax > b.yMax);
                    t = Shape(Rect.MinMaxRect(l, top, r, bot), 1f);
                }
                _box = Fit(t);
            }

            /// 가운데는 그대로, 3:4로 (사람을 덮도록 긴 쪽 기준) + 최소 크기
            Rect Shape(Rect r, float scale)
            {
                float h = Mathf.Max(r.height, r.width / aspect) * scale;
                h = Mathf.Max(h, Mathf.Max(_size.x, _size.y) * minHeightFrac);
                float w = h * aspect;
                return new Rect(r.center.x - w / 2, r.center.y - h / 2, w, h);
            }

            /// 화면 안으로 밀어 넣기. 화면보다 크면 전체 칸으로
            Rect? Fit(Rect r)
            {
                var full = FullBox(_size);
                if (r.height >= full.height) return null;
                float ox = r.width <= _size.x ? Mathf.Clamp(r.x, 0, _size.x - r.width) : (_size.x - r.width) / 2;
                float oy = r.height <= _size.y ? Mathf.Clamp(r.y, 0, _size.y - r.height) : (_size.y - r.height) / 2;
                return new Rect(ox, oy, r.width, r.height);
            }
        }
    }
}
