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
    /// 좌표: 세로 화면 기준 1440×1920 px (왼쪽 위가 0,0). 신뢰도는 0~1이 아니라 모델 점수 그대로(사람이 있으면 5 근처).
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
        [DllImport("__Internal")] static extern int Rtmw_GetLatest(float[] outPoints, double[] times);
#endif

        ARSession _session;
        ARCameraManager _camera;
        bool _loaded;
        readonly double[] _times = new double[5];
        string _status = "준비 중…";
        int _frames, _noSub, _lastSubmit = 999;   // 진단: 카메라 화면 수, 세션 없음, 마지막 Submit 반환값

        // 처리 fps 계산 (1초마다)
        int _resultsThisSecond;
        float _secondStart;
        float _fps;

        void Start()
        {
            _session = FindAnyObjectByType<ARSession>();
            _camera = FindAnyObjectByType<ARCameraManager>();
#if UNITY_IOS && !UNITY_EDITOR
            string path = Path.Combine(Application.streamingAssetsPath, "Models", modelName);
            double ms = Rtmw_Load(path);
            _loaded = ms >= 0;
            _status = _loaded ? $"Core ML 모델 불러옴 · {ms:F0}ms · 카메라 기다리는 중" : $"모델 불러오기 실패: {path}";
            if (_loaded && _camera != null) _camera.frameReceived += OnFrame;
#else
            _status = "Core ML은 아이폰에서만 (에디터·안드로이드는 Sentis 예정)";
#endif
            if (_camera == null) _status = "ARCameraManager가 씬에 없음";
            Debug.Log("[RtmwCoreML] " + _status);
        }

        void OnDestroy()
        {
            if (_camera != null) _camera.frameReceived -= OnFrame;
        }

        // 카메라 새 화면 → Swift에 넘기기 (계산 중이면 Swift가 버림)
        void OnFrame(ARCameraFrameEventArgs e)
        {
#if UNITY_IOS && !UNITY_EDITOR
            _frames++;
            var sub = _session != null ? _session.subsystem : null;
            if (sub == null || sub.nativePtr == IntPtr.Zero) { _noSub++; return; }
            _lastSubmit = Rtmw_Submit(sub.nativePtr);
#endif
        }

        void Update()
        {
            if (!_loaded) return;
#if UNITY_IOS && !UNITY_EDITOR
            int seq = Rtmw_GetLatest(Points, _times);
            if (seq != Seq && seq > 0)
            {
                _resultsThisSecond += Mathf.Max(1, seq - Seq);
                Seq = seq;
                Timestamp = _times[0];
            }
#endif
            if (Time.unscaledTime - _secondStart >= 1f)
            {
                _fps = _resultsThisSecond / (Time.unscaledTime - _secondStart);
                _resultsThisSecond = 0;
                _secondStart = Time.unscaledTime;
            }
            if (Seq > 0) _status = MakeStatus();
            else if (_frames > 0)
                _status = $"결과 없음 · 카메라 화면 {_frames} · 세션 없음 {_noSub} · Submit {_lastSubmit}\n" +
                          "(1 넣음, 0 버림, -2 세션 주소 없음, -3 세션 못 찾음, -4 화면 없음)";
        }

        string MakeStatus()
        {
            float nose = Points[2], best = 0, bodyAvg = 0;
            for (int i = 0; i < Joints; i++) best = Mathf.Max(best, Points[i * 3 + 2]);
            for (int i = 0; i < 17; i++) bodyAvg += Points[i * 3 + 2];
            bodyAvg /= 17;
            return $"처리 {_fps:F0}fps · Submit {_lastSubmit} · 버린 화면 {_times[4]:F0}\n" +
                   $"돌리기·줄이기 {_times[1]:F1}ms · 모델 {_times[2]:F1}ms · 답 읽기 {_times[3]:F1}ms\n" +
                   $"신뢰도  코 {nose:F2} · 몸 평균 {bodyAvg:F2} · 최고 {best:F2}\n" +
                   $"코 위치 ({Points[0]:F0}, {Points[1]:F0}) / 1440×1920";
        }

        void OnGUI()
        {
            var style = new GUIStyle(GUI.skin.label) { fontSize = 36 };
            style.normal.textColor = Color.yellow;
            GUI.Label(new Rect(30, Screen.height - 330, Screen.width - 60, 300), _status, style);
        }
    }
}
