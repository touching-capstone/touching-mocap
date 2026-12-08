// 점프 자동 확인 (개발 도구, Unity 창 없이): 무대의 캐릭터에 서 있는 자세 → 몸 전체를 띄운 자세를 넣고 골반 높이를 잰다
// 확인: 제자리 반동 · 발 떨림(5cm 아래)은 안 뜬다 / 30cm 뜨면 캐릭터 크기로 환산한 만큼 뜬다 / 멈춤(새 자세 없음) 중에는 그 높이 그대로 / 내려오면 바닥 / 점프를 끄면 안 뜬다
//
// 사용법 (Unity 에디터를 닫은 상태에서, 저장소 맨 위에서)
//   <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.JumpCheck.Run -logFile data/results/jump_check.log
//   로그에서 "[점프 확인]" 줄을 본다. 마지막 줄이 "통과"면 종료 코드 0, 아니면 1
using System.Collections.Generic;
using Touching.Core;
using Touching.Retarget;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class JumpCheck
    {
        const string KeyOn = "Touching.JumpCheck.On";
        const string StagePath = "Assets/Touching/Engine/View/LessonStage.prefab";
        const float DataHip = 0.95f, Up = 0.3f;
        static BodycheckRetargeter ch;
        static Transform hips;
        static double t0;
        static int phase, frame;
        static float baseY, maxStand, minStand = float.MaxValue, airY, pauseY;
        static readonly float[] pose = new float[Joints17.Count * 3];
        static readonly bool[] held = new bool[Joints17.Count];
        static readonly List<string> fails = new List<string>();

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
            if (prefab == null) { Debug.LogError("[점프 확인] 무대 프리팹이 없음"); Finish(); return; }
            var stage = Object.Instantiate(prefab, new Vector3(300f, 0f, 0f), Quaternion.identity).GetComponent<LessonStage>();
            stage.myAvatar.enabled = false;           // 자세는 이 검사가 직접 넣는다
            ch = stage.myAvatar.character;
            var anim = ch != null ? ch.GetComponent<Animator>() : null;
            hips = anim != null ? anim.GetBoneTransform(HumanBodyBones.Hips) : null;
            if (hips == null) { Debug.LogError("[점프 확인] 캐릭터 골반이 없음"); Finish(); return; }
            t0 = EditorApplication.timeSinceStartup;
        }

        static float T => (float)(EditorApplication.timeSinceStartup - t0);

        // FakePoseSource와 같은 서 있는 자세 (돌리지 않음, 카메라 앞 3m). dy = 몸 전체를 올림, ankleDy = 두 발목만 올림
        static void Pose(float dy, float ankleDy)
        {
            void S(int j, float x, float y, float z) { pose[j * 3] = x; pose[j * 3 + 1] = y + dy; pose[j * 3 + 2] = z - 3f; }
            float r = DataHip;
            S(Joints17.Root, 0, r, 0); S(Joints17.Spine, 0, r + 0.2f, 0); S(Joints17.CenterShoulder, 0, r + 0.47f, 0);
            S(Joints17.CenterHead, 0, r + 0.65f, 0.02f); S(Joints17.TopHead, 0, r + 0.77f, 0.02f);
            for (int k = 0; k < 2; k++)
            {
                float side = k == 0 ? 1f : -1f;
                int sh = k == 0 ? Joints17.LShoulder : Joints17.RShoulder, hip = k == 0 ? Joints17.LHip : Joints17.RHip;
                S(sh, side * 0.18f, r + 0.45f, 0); S(sh + 1, side * 0.25f, r + 0.2f, 0.05f); S(sh + 2, side * 0.3f, r - 0.05f, 0.1f);
                S(hip, side * 0.1f, r, 0); S(hip + 1, side * 0.12f, 0.52f, 0.06f); S(hip + 2, side * 0.12f, 0.1f + ankleDy, 0);
            }
            ch.PushLive(pose, held);
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || ch == null) return;
            if (T > 30f) { fails.Add("시간 초과"); Finish(); return; }
            frame++;
            float y = hips.position.y;
            switch (phase)
            {
                case 0:   // 서 있기 1.5초 → 기준 높이
                    Pose(0f, 0f);
                    if (T > 1.5f) { baseY = y; phase = 1; Debug.Log($"[점프 확인] 서 있을 때 골반 {baseY:F3}m"); }
                    break;
                case 1:   // 제자리 반동(발은 바닥, 몸만 ±3cm) + 두 발목 떨림(+2/-1cm, 녹화에서 잰 최대 2.8cm 정도) 2초 → 뜨면 안 된다
                    { float bob = 0.03f * Mathf.Sin(T * 12f); Pose(bob, -bob + (frame % 2 == 0 ? 0.02f : -0.01f)); }
                    maxStand = Mathf.Max(maxStand, y); minStand = Mathf.Min(minStand, y);
                    if (T > 3.5f)
                    {
                        Check(maxStand - baseY < 0.015f, $"반동(3cm) · 발 떨림(2cm)에 안 뜸 (가장 높을 때 +{(maxStand - baseY) * 100:F1}cm)");
                        phase = 2;
                    }
                    break;
                case 2:   // 30cm 점프 (몸 전체) 1.5초
                    Pose(Up, 0f);
                    if (T > 5f)
                    {
                        airY = y;
                        float want = Up * baseY / DataHip;   // 캐릭터 크기 비율 ≈ 캐릭터 골반 높이 / 데이터 골반 높이
                        float got = airY - baseY;
                        Debug.Log($"[점프 확인] 뜬 높이 {got * 100:F1}cm (어림 기대 {want * 100:F1}cm)");
                        Check(got > want * 0.7f && got < want * 1.3f, $"30cm 뜨면 캐릭터도 뜸 ({got * 100:F1}cm)");
                        phase = 3;
                    }
                    break;
                case 3:   // 멈춤: 새 자세를 안 넣는다 1초 → 그 높이 그대로
                    if (T > 6f)
                    {
                        pauseY = y;
                        Check(Mathf.Abs(pauseY - airY) < 0.01f, $"멈춤 중에는 공중 높이 유지 ({(pauseY - airY) * 100:F1}cm 변함)");
                        phase = 4;
                    }
                    break;
                case 4:   // 착지 1.5초 → 바닥
                    Pose(0f, 0f);
                    if (T > 7.5f)
                    {
                        Check(Mathf.Abs(y - baseY) < 0.01f, $"내려오면 바닥 ({(y - baseY) * 100:F1}cm)");
                        ch.jump = false;
                        phase = 5;
                    }
                    break;
                case 5:   // 점프 끔 + 30cm → 바닥에 붙어 있음
                    Pose(Up, 0f);
                    if (T > 9f)
                    {
                        Check(Mathf.Abs(y - baseY) < 0.01f, $"점프를 끄면 안 뜸 ({(y - baseY) * 100:F1}cm)");
                        Finish();
                    }
                    break;
            }
        }

        static void Check(bool ok, string what)
        {
            Debug.Log("[점프 확인] " + (ok ? "OK " : "실패 ") + what);
            if (!ok) fails.Add(what);
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            SessionState.SetBool(KeyOn, false);
            Debug.Log(fails.Count == 0 ? "[점프 확인] 통과" : "[점프 확인] 실패 " + fails.Count + "개: " + string.Join(" / ", fails));
            EditorApplication.Exit(fails.Count == 0 ? 0 : 1);
        }
    }
}
