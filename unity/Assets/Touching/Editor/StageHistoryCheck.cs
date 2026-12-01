// 멈춤 · 되감기 · 느리게(#166) + 가리키기 · 레슨 신호(#70) 자동 확인 (개발 도구, Unity 창 없이): 3D 무대에 가짜 동작을 넣고 순서대로 눌러 보며 숫자를 로그에 남긴다
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서)
//   <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.StageHistoryCheck.Run -logFile data/results/history_check.log
//   로그에서 "[기록 확인]" 줄을 본다. 마지막 줄이 "통과"면 종료 코드 0, 아니면 1
using System.Collections.Generic;
using Touching.Core;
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
        static LessonStage stage, other;      // other = 신호를 받는 쪽(상대 노트북 흉내)
        static readonly LessonSignal sig = new LessonSignal(), got = new LessonSignal();
        static readonly byte[] buf = new byte[LessonSignalCodec.Size];
        static int sent;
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
            other = Object.Instantiate(prefab, new Vector3(340f, 0f, 0f), Quaternion.identity).GetComponent<LessonStage>();
            foreach (var a in new[] { stage.myAvatar, stage.peerAvatar, other.myAvatar, other.peerAvatar })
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
            // 레슨 신호: 매 프레임 물어보고, 보낼 것이 있으면 바이트로 바꿨다가 풀어서 받는 쪽에 넣는다 (LiveKit 자리)
            if (stage.PollSignal(sig))
            {
                LessonSignalCodec.Encode(sig, buf);
                if (LessonSignalCodec.TryDecode(buf, buf.Length, got)) { other.ApplySignal(got); sent++; }
            }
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
                    step = 10; return;
                case 10:  // 한 프레임 뒤: 받는 쪽도 같은 자리에 멈춰 있어야 한다
                    Check(other.IsPaused && Mathf.Abs(other.Behind - stage.Behind) < 0.05f, $"신호: 받는 쪽도 멈춤 · 같은 자리 (보낸 쪽 {stage.Behind:0.00} · 받는 쪽 {other.Behind:0.00}초 전)");
                    stage.Point(true, Joints17.LWrist);
                    step = 11; return;
                case 11:
                    Check(other.IsPointing && !other.PointOnPeer && other.PointJoint == Joints17.LWrist, "신호: 강사가 '상대의 왼손목'을 가리키면 받는 쪽은 '내 왼손목'");
                    {
                        bool has = stage.JointPosition(false, Joints17.RKnee, out Vector3 w);
                        Vector3 v = stage.viewCamera.WorldToViewportPoint(w);
                        var vp = stage.Orbit.viewport;
                        var screen = new Vector2((vp.x + v.x * vp.width) * Screen.width, (vp.y + v.y * vp.height) * Screen.height);
                        bool hit = stage.PickJoint(screen, out bool onPeer, out int joint);
                        Check(has && hit && joint == Joints17.RKnee, $"누른 자리에서 관절 고르기: 오른무릎 자리 → {(hit ? Joints17.Names[joint] : "없음")}{(onPeer ? " (상대)" : " (나)")}");
                        Check(!stage.PickJoint(new Vector2(2f, 2f), out _, out _), "빈 곳을 누르면 고르지 않음");
                    }
                    stage.ClearPoint();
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
                    Check(other.IsLive && !other.IsPointing, "신호: 받는 쪽도 실시간 · 가리키기 지워짐");
                    Check(sent >= 8 && sent < 120, $"신호 보낸 횟수 {sent}번 (바뀔 때 + 0.5초마다, 매 프레임 아님)");
                    {
                        var junk = new byte[LessonSignalCodec.Size];
                        Check(!LessonSignalCodec.TryDecode(PoseCodec.Encode(new PoseFrame()), PoseCodec.Size, got) && !LessonSignalCodec.TryDecode(junk, junk.Length, got)
                              && !PoseCodec.TryDecode(buf, buf.Length, new PoseFrame()), "자세 패킷과 레슨 신호는 서로 받지 않음");
                    }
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
