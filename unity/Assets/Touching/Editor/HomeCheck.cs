// 제자리 · 추천 보정 자동 확인 (12/16, 개발 도구, Unity 창 없이)
//   1) 노트북 앞(가운데에서 2.4m 앞)에서 처음 잡힌 뒤 가운데로 걸어가면 캐릭터가 제자리에 서는가 (예전 방식은 그만큼 멀어진다)
//   2) data/recordings의 보정 중 어떤 것을 추천하는가
// <Unity> -batchmode -projectPath unity -executeMethod Touching.EditorTools.HomeCheck.Run -logFile <로그>  → "[제자리 확인]" 줄
using System.IO;
using Touching.Core;
using Touching.Retarget;
using Touching.Triangulate;
using Touching.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class HomeCheck
    {
        const string KeyOn = "Touching.HomeCheck.On";
        const string Tag = "[제자리 확인] ";
        static BodycheckRetargeter ch;
        static Transform hips;
        static double t0;
        static int phase;
        static bool ok = true;
        static readonly float[] pose = new float[Joints17.Count * 3];
        static readonly bool[] held = new bool[Joints17.Count];

        public static void Run()
        {
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../data/recordings"));
            if (Directory.Exists(dir))
                foreach (var p in Directory.GetFiles(dir, "rec_2026121*.cameras.json"))
                {
                    string r = CalibrationView.Recommend(p);
                    CalibrationView.ReadCameras(p, null, out _, out float a); CalibrationView.ReadCameras(r, null, out _, out float b);
                    Debug.Log($"{Tag}최근 {Path.GetFileName(p).Substring(4, 15)} {a:0.0}px → 추천 {Path.GetFileName(r).Substring(4, 15)} {b:0.0}px");
                    if (b > a) ok = false;
                    // 12/14 17:10 앞뒤로 정면 카메라가 10도쯤 돌아갔다 → 앞 · 뒤 보정이 섞이면 안 된다
                    string sp = Path.GetFileName(p).Substring(4, 15), sr = Path.GetFileName(r).Substring(4, 15);
                    if (sp.StartsWith("20261214") && (string.CompareOrdinal(sp, "20261214_170000") < 0) != (string.CompareOrdinal(sr, "20261214_170000") < 0)) { ok = false; Debug.Log(Tag + "✕ 옮기기 전 보정을 추천함"); }
                }
            SessionState.SetBool(KeyOn, true); SessionState.SetBool(KeyOn + ".ok", ok);
            EditorSceneManager.OpenScene("Assets/Touching/Scenes/Sandbox_B.unity");
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void Hook()
        {
            if (!SessionState.GetBool(KeyOn, false)) return;
            ok = SessionState.GetBool(KeyOn + ".ok", true);
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredPlayMode) Spawn(); };
        }

        static void Spawn()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Touching/Engine/View/LessonStage.prefab");
            var stage = Object.Instantiate(prefab, new Vector3(300f, 0f, 0f), Quaternion.identity).GetComponent<LessonStage>();
            stage.myAvatar.enabled = false;
            ch = stage.myAvatar.character;
            hips = ch.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips);
            t0 = EditorApplication.timeSinceStartup;
        }

        static void Pose(float z)
        {
            void S(int j, float x, float y, float dz) { pose[j * 3] = x; pose[j * 3 + 1] = y; pose[j * 3 + 2] = z + dz; }
            const float r = 0.95f;
            S(Joints17.Root, 0, r, 0); S(Joints17.Spine, 0, r + 0.2f, 0); S(Joints17.CenterShoulder, 0, r + 0.47f, 0);
            S(Joints17.CenterHead, 0, r + 0.65f, 0.02f); S(Joints17.TopHead, 0, r + 0.77f, 0.02f);
            for (int k = 0; k < 2; k++)
            {
                float s = k == 0 ? 1f : -1f;
                int sh = k == 0 ? Joints17.LShoulder : Joints17.RShoulder, hip = k == 0 ? Joints17.LHip : Joints17.RHip;
                S(sh, s * 0.18f, r + 0.45f, 0); S(sh + 1, s * 0.25f, r + 0.2f, 0.05f); S(sh + 2, s * 0.3f, r - 0.05f, 0.1f);
                S(hip, s * 0.1f, r, 0); S(hip + 1, s * 0.12f, 0.52f, 0.06f); S(hip + 2, s * 0.12f, 0.1f, 0);
            }
            ch.PushLive(pose, held);
        }

        // 0 = 예전 방식, 1 = 고친 방식. 각각 1초 노트북 앞 → 2초 걸어서 가운데 → 1초 서 있기
        static void Tick()
        {
            if (!EditorApplication.isPlaying || ch == null) return;
            float t = (float)(EditorApplication.timeSinceStartup - t0);
            if (t < 0.1f) { ch.homeAtOrigin = phase == 1; ch.Recenter(); }
            Pose(Mathf.Lerp(2.4f, 0f, Mathf.Clamp01((t - 1f) / 2f)));
            if (t < 4f) return;
            float off = hips.position.z - ch.Home.z;
            Debug.Log($"{Tag}{(phase == 0 ? "예전 방식" : "고친 방식")}: 가운데로 돌아온 뒤 제자리에서 {off:0.00}m {(off > 0 ? "멀어짐" : "")}");
            if (phase == 1 && Mathf.Abs(off) > 0.1f) ok = false;
            t0 = EditorApplication.timeSinceStartup;
            if (++phase < 2) return;
            ch = null;
            SessionState.SetBool(KeyOn, false);
            Debug.Log(Tag + (ok ? "통과" : "실패"));
            EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
