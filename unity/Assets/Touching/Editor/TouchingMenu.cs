// 상단 메뉴 "Touching" — 처음 설정, 씬 열기, 빌드를 버튼 하나로.
// 에디터 전용 (앱 빌드에는 포함되지 않음)
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class TouchingMenu
    {
        const string SceneDir = "Assets/Touching/Scenes";
        const string PhoneScene = SceneDir + "/Phone.unity";       // 주인: A
        const string DesktopScene = SceneDir + "/Desktop.unity";   // 주인: C
        static readonly string[] Sandboxes = { "Sandbox_A", "Sandbox_B", "Sandbox_C" };
        // 통로 확인용 시험 빌드 (#125): LiveKit 연결 화면(Sandbox_C) + 폰 수신 상태를 한 화면에
        const string PathCheckScene = SceneDir + "/Sandbox_C.unity";
        static readonly string[] PathCheckDefines = { "TOUCHING_PATHCHECK" };   // Engine/Sources/PhoneReceiverPathCheck.cs를 켠다

        // ───────────────────────── 처음 설정 ─────────────────────────

        [MenuItem("Touching/처음 설정 (프로젝트 만든 사람이 한 번만)", priority = 0)]
        static void FirstSetup()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            // 1) git으로 협업하기 위한 필수 설정 (Unity 6 기본값이지만 확실히)
            EditorSettings.serializationMode = SerializationMode.ForceText;
            VersionControlSettings.mode = "Visible Meta Files";

            // 2) 앱 정보 (번들 ID는 팀에서 정하면 바꿔도 됨 — 바꾸면 PR로 공유)
            PlayerSettings.companyName = "Touching";
            PlayerSettings.productName = "WEIV";   // 앱(서비스) 이름. 팀 이름 Touching은 companyName·메뉴·번들 ID에 그대로 둔다 (#108)
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, "com.touching.app");
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.touching.app");
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "com.touching.app");
            PlayerSettings.iOS.cameraUsageDescription = "춤추는 모습을 촬영해 3D 관절을 계산합니다.";

            // 3) 씬 만들기 (이미 있으면 건드리지 않음)
            if (!AssetDatabase.IsValidFolder(SceneDir))
                AssetDatabase.CreateFolder("Assets/Touching", "Scenes");
            int made = 0;
            made += MakeScene(PhoneScene);
            made += MakeScene(DesktopScene);
            foreach (var s in Sandboxes) made += MakeScene(SceneDir + "/" + s + ".unity");

            // 4) Build Settings의 씬 목록 (실제 빌드는 아래 빌드 메뉴가 씬을 골라서 함)
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(DesktopScene, true),
                new EditorBuildSettingsScene(PhoneScene, true),
            };

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorSceneManager.OpenScene(DesktopScene);
            Debug.Log($"[Touching] 처음 설정 완료: 씬 {made}개 생성, Force Text·Visible Meta 확인. 이제 git add → commit → push 하세요.");
            EditorUtility.DisplayDialog("Touching", $"처음 설정 완료\n\n- 씬 {made}개 생성\n- Force Text / Visible Meta Files 설정\n- 번들 ID com.touching.app\n\n이제 터미널(또는 GitHub Desktop)에서 commit → push 하세요.", "확인");
        }

        static int MakeScene(string path)
        {
            if (File.Exists(path)) return 0;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            EditorSceneManager.SaveScene(scene, path);
            return 1;
        }

        // ───────────────────────── 씬 열기 ─────────────────────────

        [MenuItem("Touching/씬 열기/Desktop (노트북 앱, 주인 C)", priority = 20)] static void OpenDesktop() => Open(DesktopScene);
        [MenuItem("Touching/씬 열기/Phone (폰 앱, 주인 A)", priority = 21)] static void OpenPhone() => Open(PhoneScene);
        [MenuItem("Touching/씬 열기/Sandbox_A", priority = 40)] static void OpenSA() => Open(SceneDir + "/Sandbox_A.unity");
        [MenuItem("Touching/씬 열기/Sandbox_B", priority = 41)] static void OpenSB() => Open(SceneDir + "/Sandbox_B.unity");
        [MenuItem("Touching/씬 열기/Sandbox_C", priority = 42)] static void OpenSC() => Open(SceneDir + "/Sandbox_C.unity");

        static void Open(string path)
        {
            if (!File.Exists(path)) { Debug.LogError($"[Touching] {path} 없음 → 메뉴 Touching > 처음 설정을 먼저 실행"); return; }
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(path);
        }

        // ───────────────────────── 빌드 ─────────────────────────
        // 결과물은 unity/Builds/ (git 제외)

        [MenuItem("Touching/빌드/폰 앱 - iOS (Xcode 프로젝트, Mac만)", priority = 60)]
        static void BuildPhoneIOS() => Build(PhoneScene, BuildTarget.iOS, BuildTargetGroup.iOS, "Builds/iOS");

        [MenuItem("Touching/빌드/폰 앱 - Android (.apk)", priority = 61)]
        static void BuildPhoneAndroid() => Build(PhoneScene, BuildTarget.Android, BuildTargetGroup.Android, "Builds/Android/WEIV.apk");

        [MenuItem("Touching/빌드/노트북 앱 - Mac", priority = 80)]
        static void BuildDesktopMac() => Build(DesktopScene, BuildTarget.StandaloneOSX, BuildTargetGroup.Standalone, "Builds/Mac/WEIV.app");

        [MenuItem("Touching/빌드/노트북 앱 - Windows", priority = 81)]
        static void BuildDesktopWin() => Build(DesktopScene, BuildTarget.StandaloneWindows64, BuildTargetGroup.Standalone, "Builds/Windows/WEIV.exe");

        // 12/15 시연 영상 재촬영: 같은 맥에서 수강생(에디터)과 같이 띄우는 "촬영용 강사" 앱 (Engine/View/FilmTeacher).
        // 이름이 같으면 로그인 · 설정(PlayerPrefs)을 두 앱이 같이 써서 같은 사람으로 들어간다 → 이름만 바꿔 빌드하고 되돌린다
        [MenuItem("Touching/빌드/촬영용 강사 앱 - Mac", priority = 90)]
        public static void BuildFilmTeacherMac()
        {
            string name = PlayerSettings.productName;
            string id = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Standalone);
            var arch = UnityEditor.OSXStandalone.UserBuildSettings.architecture;
            try
            {
                // 유니버설로 빌드하면 LiveKit 맥 라이브러리(CPU별로 하나씩)가 빠져서 방에 못 들어간다 (12/14 확인) → Apple 실리콘만
                UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
                PlayerSettings.productName = "WEIV Film Teacher";
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "com.touching.weiv.filmteacher");
                Build(DesktopScene, BuildTarget.StandaloneOSX, BuildTargetGroup.Standalone, "Builds/FilmTeacher/WEIV Film Teacher.app");
            }
            finally
            {
                UnityEditor.OSXStandalone.UserBuildSettings.architecture = arch;
                PlayerSettings.productName = name;
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, id);
                AssetDatabase.SaveAssets();
            }
        }

        // 주간 빌드가 아니다. 시연 PC에서 방화벽·네트워크 통로만 볼 때 쓴다 (결과: Builds/PathCheck-*)
        [MenuItem("Touching/빌드/시험용 (통로 확인) - Windows", priority = 100)]
        static void BuildPathCheckWin() => Build(PathCheckScene, BuildTarget.StandaloneWindows64, BuildTargetGroup.Standalone, "Builds/PathCheck-Windows/WEIV-PathCheck.exe", PathCheckDefines);

        [MenuItem("Touching/빌드/시험용 (통로 확인) - Mac", priority = 101)]
        static void BuildPathCheckMac() => Build(PathCheckScene, BuildTarget.StandaloneOSX, BuildTargetGroup.Standalone, "Builds/PathCheck-Mac/WEIV-PathCheck.app", PathCheckDefines);

        static void Build(string scene, BuildTarget target, BuildTargetGroup group, string output, string[] extraDefines = null)
        {
            if (!File.Exists(scene)) { Debug.LogError($"[Touching] {scene} 없음 → Touching > 처음 설정을 먼저 실행"); return; }
            if (!BuildPipeline.IsBuildTargetSupported(group, target))
            {
                EditorUtility.DisplayDialog("Touching", $"{target} 빌드 모듈이 없습니다.\n\nUnity Hub → Installs → 이 버전의 ⚙ → Add modules 에서 설치하세요.\n(iOS 빌드는 Mac에서만 가능)", "확인");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scene },
                target = target,
                targetGroup = group,
                locationPathName = output,
                options = BuildOptions.None,
                extraScriptingDefines = extraDefines,
            });
            var s = report.summary;
            if (s.result == BuildResult.Succeeded)
            {
                Debug.Log($"[Touching] 빌드 성공: {output} ({s.totalSize / (1024 * 1024)}MB, {s.totalTime.TotalSeconds:F0}초)");
                if (!Application.isBatchMode) EditorUtility.RevealInFinder(output);
            }
            else
            {
                Debug.LogError($"[Touching] 빌드 실패 ({s.result}): 에러 {s.totalErrors}개 — Console 창의 빨간 줄을 확인하세요.");
            }
        }
    }
}
