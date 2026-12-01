// 멈춤 · 되감기 · 느리게(#166) 자동 확인 (개발 도구, Unity 창 없이): 3D 무대에 가짜 동작을 넣고 순서대로 눌러 보며 숫자를 로그에 남긴다
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서)
//   <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.StageHistoryCheck.Run -logFile data/results/history_check.log
//   로그에서 "[기록 확인]" 줄을 본다. 마지막 줄이 "통과"면 종료 코드 0, 아니면 1
using System.Collections.Generic;
using Touching.Remote;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class StageHistoryCheck
    {
        const string KeyOn = "Touching.StageHistoryCheck.On";
        const string StagePath = "Assets/Touching/Engine/View/LessonStage.prefab";
        static LessonStage stage;
        static double t0;
        static int step;
        static readonly List<string> fails = new List<string>();
        static float[] frozen;
        static ushort seqAtPause;
        static float behindAtSlow;

        public static void Run()
        {
            SessionState.SetBool(KeyOn, true);
            EditorSceneManager.OpenScene("Assets/Touching/Scenes/Sandbox_B.unity");
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!SessionState.GetBool(KeyOn, false)) return;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) Spawn(); };
        }

        static void Spawn()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(StagePath);
            if (prefab == null) { Debug.LogError("[기록 확인] 무대 프리팹이 없음"); Finish(); return; }
            var go = Object.Instantiate(prefab, new Vector3(300f, 0f, 0f), Quaternion.identity);
            stage = go.GetComponent<LessonStage>();
            foreach (var a in new[] { stage.myAvatar, stage.peerAvatar })
            {
                var fake = new GameObject("가짜 동작 (기록 확인)").AddComponent<FakePoseSource>();
                fake.dropRate = 0f; fake.lateRate = 0f; fake.heldRate = 0f;
                fake.target = a;
            }
            t0 = EditorApplication.timeSinceStartup;
        }

        static float T => (float)(EditorApplication.timeSinceStartup - t0);

        static void Check(bool ok, string what)
        {
            Debug.Log("[기록 확인] " + (ok ? "OK   " : "실패 ") + what);
            if (!ok) fails.Add(what);
        }

        static float Diff(float[] a, float[] b)
        {
            float m = 0f;
            for (int i = 0; i < a.Length; i++) m = Mathf.Max(m, Mathf.Abs(a[i] - b[i]));
            return m;
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || stage == null) return;
            if (T > 60f) { Check(false, "시간 초과"); Finish(); return; }
            var me = stage.myAvatar; var peer = stage.peerAvatar;
            switch (step)
            {
                case 0:   // 6초 쌓기
                    if (T < 6f) return;
                    Check(stage.IsLive && stage.HistorySeconds > 4f, $"쌓임: 기록 {stage.HistorySeconds:0.0}초 (6초 동안)");
                    Check(stage.Pause() && stage.IsPaused && !stage.IsLive, "멈춤");
                    frozen = (float[])me.Shown.Xyz.Clone(); seqAtPause = me.Current.Seq;
                    step = 1; t0 = EditorApplication.timeSinceStartup; return;
                case 1:   // 2초 멈춰 둠: 보이는 자세는 그대로, 보낼 자세(Current)는 계속 흐름, 기록 길이는 그대로
                    if (T < 2f) return;
                    Check(Diff(frozen, me.Shown.Xyz) < 1e-6f, "멈춘 동안 보이는 자세가 그대로");
                    Check(me.Current.Seq != seqAtPause, $"멈춘 동안에도 보낼 자세는 흐름 (Seq {seqAtPause} → {me.Current.Seq})");
                    Check(me.IsConnected && peer.IsConnected, "멈춘 동안 연결 상태 유지");
                    Check(stage.Rewind(3f) && Mathf.Abs(stage.Behind - 3f) < 0.05f, $"3초 되감기 → {stage.Behind:0.00}초 전");
                    Check(Mathf.Abs(peer.Behind - me.Behind) < 0.05f, $"상대도 같은 자리 (나 {me.Behind:0.00} · 상대 {peer.Behind:0.00})");
                    Check(Diff(frozen, me.Shown.Xyz) > 0.01f, "되감으니 자세가 달라짐");
                    Check(stage.Play(0.5f) && !stage.IsPaused, "느리게 재생 (0.5배)");
                    behindAtSlow = stage.Behind;
                    step = 2; t0 = EditorApplication.timeSinceStartup; return;
                case 2:   // 느리게 2초: 기록은 2초 늘고 보는 자리는 1초 감 → 1초 더 밀림
                    if (T < 2f) return;
                    Check(Mathf.Abs(stage.Behind - (behindAtSlow + 1f)) < 0.2f, $"느리게 2초 → {behindAtSlow:0.00} → {stage.Behind:0.00}초 전 (1초쯤 더 밀려야 함)");
                    Check(stage.Play(2f), "2배로 따라잡기");
                    step = 3; t0 = EditorApplication.timeSinceStartup; return;
                case 3:   // 2배: 4초 밀린 것을 4초쯤에 따라잡고 스스로 실시간
                    if (!stage.IsLive && T < 8f) return;
                    Check(stage.IsLive, $"따라잡으면 스스로 실시간 ({T:0.0}초 걸림)");
                    stage.SeekBehind(1f);
                    Check(stage.IsPaused && Mathf.Abs(stage.Behind - 1f) < 0.05f, "실시간에서 1초 앞으로 가면 멈춘 채");
                    stage.GoLive();
                    step = 4; t0 = EditorApplication.timeSinceStartup; return;
                case 4:
                    if (T < 0.5f) return;
                    Check(stage.IsLive && Diff(me.Shown.Xyz, me.Current.Xyz) < 1e-6f, "실시간 단추 → 최신 자세");
                    Debug.Log(fails.Count == 0 ? "[기록 확인] 통과" : "[기록 확인] 실패 " + fails.Count + "개: " + string.Join(" / ", fails));
                    Finish(); return;
            }
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            EditorApplication.Exit(fails.Count == 0 && step == 4 ? 0 : 1);
        }
    }
}
