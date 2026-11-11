using System.Diagnostics;
using System.Text;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Touching.Phone.Probe
{
    /// <summary>
    /// #65 (PR #80 확인용): AR Foundation이 프레임마다 주는 값을 화면에 띄운다.
    /// XR Origin 안의 카메라(ARCameraManager가 있는 오브젝트)에 붙인다.
    ///
    /// 확인하는 것
    /// 1. 렌즈 정보(fx, fy, cx, cy)와 그 기준 해상도 vs CPU 이미지(RTMW 입력) 해상도
    /// 2. CPU 이미지 방향 (센서 원래 방향 = 가로인지) vs 화면 방향
    /// 3. 촬영 시각(timestampNs)이 어느 폰 시계 기준인지:
    ///    "지금 시각 − 촬영 시각"이 작고(수십 ms) 일정한 시계가 같은 기준이다.
    /// </summary>
    [RequireComponent(typeof(ARCameraManager))]
    public class ArCameraProbe : MonoBehaviour
    {
        ARCameraManager _cam;
        readonly StringBuilder _sb = new StringBuilder();
        string _text = "카메라 기다리는 중…";
        int _frames;
        double _firstTs = -1, _lastTs = -1, _intervalSum;

        void Awake() => _cam = GetComponent<ARCameraManager>();
        void OnEnable() => _cam.frameReceived += OnFrame;
        void OnDisable() => _cam.frameReceived -= OnFrame;

        void OnFrame(ARCameraFrameEventArgs e)
        {
            // 받자마자 각 시계의 지금 값을 잰다 (초)
            double nowRealtime = Time.realtimeSinceStartupAsDouble;
            double nowStopwatch = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            double nowUnix = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

            _frames++;
            _sb.Clear();
            _sb.AppendLine($"[ArCameraProbe] 프레임 {_frames} · 화면 {Screen.width}x{Screen.height} {Screen.orientation}");

            // 1. 렌즈 정보
            if (_cam.TryGetIntrinsics(out XRCameraIntrinsics k))
                _sb.AppendLine($"렌즈: fx {k.focalLength.x:F1} fy {k.focalLength.y:F1} cx {k.principalPoint.x:F1} cy {k.principalPoint.y:F1} · 기준 {k.resolution.x}x{k.resolution.y}");
            else
                _sb.AppendLine("렌즈: 없음 (TryGetIntrinsics 실패)");

            var cfg = _cam.currentConfiguration;
            if (cfg.HasValue)
                _sb.AppendLine($"카메라 설정: {cfg.Value.width}x{cfg.Value.height} @{cfg.Value.framerate}fps");

            // 2. CPU 이미지 (RTMW 입력이 될 이미지)
            double cpuTs = -1;
            if (_cam.TryAcquireLatestCpuImage(out XRCpuImage img))
            {
                using (img)
                {
                    cpuTs = img.timestamp;
                    _sb.AppendLine($"CPU 이미지: {img.width}x{img.height} {img.format} · {(img.width > img.height ? "가로" : "세로")}");
                }
            }
            else _sb.AppendLine("CPU 이미지: 없음");

            // 3. 촬영 시각
            if (e.timestampNs.HasValue)
            {
                double ts = e.timestampNs.Value / 1e9;
                if (_lastTs > 0) _intervalSum += ts - _lastTs;
                if (_firstTs < 0) _firstTs = ts;
                _lastTs = ts;
                double avgInterval = _frames > 1 ? _intervalSum / (_frames - 1) * 1000 : 0;

                _sb.AppendLine($"촬영 시각: {ts:F3}s · 프레임 간격 평균 {avgInterval:F1}ms");
                if (cpuTs > 0) _sb.AppendLine($"CPU 이미지 시각 − 촬영 시각: {(cpuTs - ts) * 1000:F1}ms");
                _sb.AppendLine("지금 − 촬영 시각 (작고 일정하면 같은 시계):");
                _sb.AppendLine($"  Time.realtimeSinceStartup: {(nowRealtime - ts) * 1000:F1}ms");
                _sb.AppendLine($"  Stopwatch: {(nowStopwatch - ts) * 1000:F1}ms");
                _sb.AppendLine($"  Unix 시각: {(nowUnix - ts) * 1000:F0}ms");
            }
            else _sb.AppendLine("촬영 시각: 없음 (timestampNs 비어 있음)");

            _text = _sb.ToString();
            if (showText && _frames % 30 == 1) UnityEngine.Debug.Log(_text.Replace("\n", " | "));
        }

        /// <summary>예전 확인용 흰 글씨 (#65). 다른 화면과 겹쳐서 기본은 숨김. Inspector에서 켤 수 있음</summary>
        public bool showText = false;

        void OnGUI()
        {
            if (!showText) return;
            GUI.skin.label.fontSize = Mathf.Max(14, Screen.height / 55);
            GUI.Label(new Rect(20, 60, Screen.width - 40, Screen.height - 80), _text);
        }
    }
}
