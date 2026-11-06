using System.Collections;
using System.Diagnostics;
using System.IO;
using Unity.InferenceEngine;
using UnityEngine;

namespace Touching.Phone.Benchmark
{
    /// <summary>
    /// #27 RTMW 폰 속도 측정. Sandbox_A 씬의 빈 오브젝트에 붙이고 폰에서 실행한다.
    /// 모델: modelAsset(에디터에서 넣은 onnx) 또는 StreamingAssets/Models/{fileName}(.sentis).
    /// 결과는 화면 왼쪽 위와 로그에 표시. 추론 시간 = 입력 넣기 ~ 출력 읽기 완료(동기화 포함).
    /// </summary>
    public class RtmwBenchmark : MonoBehaviour
    {
        public ModelAsset modelAsset;
        public string fileName = "rtmw-m-256x192.sentis";
        public BackendType backend = BackendType.GPUCompute;
        public int inputWidth = 192;
        public int inputHeight = 256;
        public int warmup = 10;
        public int runs = 100;

        string _result = "준비 중…";

        IEnumerator Start()
        {
            Application.targetFrameRate = 60;
            yield return null;

            Model model;
            if (modelAsset != null)
                model = ModelLoader.Load(modelAsset);
            else
            {
                string path = Path.Combine(Application.streamingAssetsPath, "Models", fileName);
                if (!File.Exists(path)) { _result = $"모델 파일 없음: {path}"; yield break; }
                model = ModelLoader.Load(path);
            }

            using var worker = new Worker(model, backend);
            using var input = new Tensor<float>(new TensorShape(1, 3, inputHeight, inputWidth));
            var sw = new Stopwatch();
            var times = new double[runs];     // 전체 (넣기 ~ 읽기 완료)
            var schedule = new double[runs];  // Schedule 호출만 (CPU에서 명령 쌓는 시간)

            // 10회씩 묶어 프레임을 쉬지 않고 연속 실행 → 화면 프레임(vsync) 대기가 섞이지 않게.
            // 묶음 사이에만 한 프레임 쉬어 화면 갱신.
            for (int i = 0; i < warmup + runs; i++)
            {
                sw.Restart();
                worker.Schedule(input);
                double tSchedule = sw.Elapsed.TotalMilliseconds;
                for (int o = 0; o < model.outputs.Count; o++)
                {
                    var t = worker.PeekOutput(o) as Tensor<float>;
                    using var cpu = t.ReadbackAndClone(); // GPU 끝날 때까지 기다림
                }
                sw.Stop();
                if (i >= warmup)
                {
                    times[i - warmup] = sw.Elapsed.TotalMilliseconds;
                    schedule[i - warmup] = tSchedule;
                }
                if (i % 10 == 9)
                {
                    _result = $"측정 중 {i + 1}/{warmup + runs}";
                    yield return null;
                }
            }

            System.Array.Sort(times);
            System.Array.Sort(schedule);
            double sum = 0; foreach (var t in times) sum += t;
            double med = times[runs / 2], medS = schedule[runs / 2];
            _result = $"{SystemInfo.deviceModel} / {backend} / {inputWidth}x{inputHeight}\n" +
                      $"평균 {sum / runs:F1}ms · 중앙값 {med:F1}ms · p90 {times[(int)(runs * 0.9)]:F1}ms · 최소 {times[0]:F1}ms\n" +
                      $"(넣기 {medS:F1}ms + 계산·읽기 {med - medS:F1}ms) → 약 {1000.0 / med:F0}fps";
            UnityEngine.Debug.Log("[RtmwBenchmark] " + _result.Replace('\n', ' '));
        }

        void OnGUI()
        {
            GUI.skin.label.fontSize = Screen.height / 40;
            GUI.Label(new Rect(20, 40, Screen.width - 40, Screen.height / 4f), _result);
        }
    }
}
