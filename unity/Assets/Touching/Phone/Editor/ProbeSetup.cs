using System.Linq;
using Touching.Phone.Benchmark;
using Touching.Phone.Probe;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace Touching.Phone.Editor
{
    /// <summary>
    /// A 실험용 메뉴: Sandbox_A에 AR 카메라 확인(ArCameraProbe)을 준비하고 iOS로 빌드한다.
    /// Phone.unity(본 씬)는 건드리지 않는다.
    /// </summary>
    public static class ProbeSetup
    {
        const string ScenePath = "Assets/Touching/Scenes/Sandbox_A.unity";
        const string BuildPath = "../Builds/ios_bench";
        /// <summary>IosBuildFix와 같은 키 (EditorPrefs, 이 컴퓨터에만 저장)</summary>
        public const string TeamKey = "Touching.AppleTeamId";

        [MenuItem("Touching/A 실험/1. AR 카메라 확인 씬 준비")]
        public static void Prepare()
        {
            EnableArKit();

            var scene = EditorSceneManager.OpenScene(ScenePath);

            // 측정 스크립트는 쉬게 (GPU 같이 쓰면 숫자가 흔들림)
            foreach (var b in Object.FindObjectsByType<RtmwBenchmark>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                b.gameObject.SetActive(false);

            // AR 카메라가 아닌 기존 카메라 지우기
            foreach (var c in Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (c.GetComponent<ARCameraManager>() == null)
                    Object.DestroyImmediate(c.gameObject);

            if (Object.FindAnyObjectByType<ARSession>() == null)
                EditorApplication.ExecuteMenuItem("GameObject/XR/AR Session");
            if (Object.FindAnyObjectByType<ARCameraManager>() == null)
                EditorApplication.ExecuteMenuItem("GameObject/XR/XR Origin (Mobile AR)");

            var camMgr = Object.FindAnyObjectByType<ARCameraManager>();
            if (camMgr == null)
            {
                EditorUtility.DisplayDialog("AR 카메라 확인", "XR Origin을 만들지 못했어요. GameObject > XR > XR Origin (Mobile AR)를 직접 추가해 주세요.", "확인");
                return;
            }
            if (camMgr.GetComponent<ArCameraProbe>() == null)
                camMgr.gameObject.AddComponent<ArCameraProbe>();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[ProbeSetup] Sandbox_A 준비 완료: AR Session + XR Origin + ArCameraProbe, ARKit 켬");
        }

        [MenuItem("Touching/A 실험/2. iOS 빌드 (Sandbox_A → Builds/ios_bench)")]
        public static void BuildIos()
        {
            // 서명 Team ID: 이 컴퓨터 EditorPrefs → 없으면 Player Settings → 없으면 지난 Xcode 빌드에서 찾기
            if (string.IsNullOrEmpty(EditorPrefs.GetString(TeamKey, "")))
            {
                string team = PlayerSettings.iOS.appleDeveloperTeamID;
                string pbx = System.IO.Path.Combine(BuildPath, "Unity-iPhone.xcodeproj/project.pbxproj");
                if (string.IsNullOrEmpty(team) && System.IO.File.Exists(pbx))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(pbx), @"DEVELOPMENT_TEAM = ([A-Z0-9]{10});");
                    if (m.Success) team = m.Groups[1].Value;
                }
                if (string.IsNullOrEmpty(team))
                {
                    EditorUtility.DisplayDialog("iOS 빌드", "Apple Team ID가 없어요. Xcode Signing에서 Team을 한 번 고르고 빌드한 뒤 다시 실행해 주세요.", "확인");
                    return;
                }
                EditorPrefs.SetString(TeamKey, team);
            }

            var opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = BuildPath,
                target = BuildTarget.iOS,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(opts);
            Debug.Log($"[ProbeSetup] iOS 빌드: {report.summary.result} · 오류 {report.summary.totalErrors}개 · {System.IO.Path.GetFullPath(BuildPath)}");
        }

        static void EnableArKit()
        {
            EditorBuildSettings.TryGetConfigObject(UnityEngine.XR.Management.XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget);
            if (perTarget == null)
            {
                Debug.LogWarning("[ProbeSetup] XR 설정 파일이 없어요. Edit > Project Settings > XR Plug-in Management를 한 번 열고 다시 실행해 주세요.");
                return;
            }
            if (!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.iOS))
                perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.iOS);
            var mgr = perTarget.ManagerSettingsForBuildTarget(BuildTargetGroup.iOS);
            if (mgr.activeLoaders.All(l => l.GetType().Name != "ARKitLoader"))
                XRPackageMetadataStore.AssignLoader(mgr, "UnityEngine.XR.ARKit.ARKitLoader", BuildTargetGroup.iOS);
        }
    }
}
