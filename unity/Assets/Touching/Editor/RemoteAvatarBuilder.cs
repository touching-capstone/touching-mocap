// 메뉴 Touching > 엔진: 리모트 캐릭터 프리팹(#66)과 Sandbox_B 시험 장면을 코드로 만든다.
// 손으로 만들지 않는 이유: 캐릭터를 바꿀 때(11/20 D 캐릭터) 같은 순서로 다시 만들 수 있게.
using Touching.Remote;
using Touching.Retarget;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Touching.EditorTools
{
    public static class RemoteAvatarBuilder
    {
        const string PrefabPath = "Assets/Touching/Engine/Remote/RemoteAvatar.prefab";
        const string CharacterPath = "Assets/Touching/Engine/TestAssets/Human_Men.fbx";   // 12/9: 디자이너 최종 남자 모델 (예전 시험용 Test_Ybot은 목록에서 뺐다 — 전시 빌드에 넣지 않는다)
        const string SandboxB = "Assets/Touching/Scenes/Sandbox_B.unity";

        [MenuItem("Touching/엔진/리모트 캐릭터 프리팹 다시 만들기", priority = 100)]
        public static void BuildPrefab()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterPath);
            var root = new GameObject("RemoteAvatar");
            try
            {
                var avatar = root.AddComponent<RemoteAvatar>();
                if (model == null)
                {
                    Debug.LogWarning($"[Touching] {CharacterPath} 없음 → 막대 인형만 있는 프리팹을 만듭니다.");
                }
                else
                {
                    var ch = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
                    ch.name = model.name;
                    var anim = ch.GetComponent<Animator>();
                    if (anim == null || anim.avatar == null || !anim.avatar.isHuman)
                        Debug.LogError($"[Touching] {CharacterPath}이 Humanoid가 아닙니다. Import Settings → Rig → Humanoid.");
                    else
                        anim.runtimeAnimatorController = null;
                    var rt = ch.AddComponent<BodycheckRetargeter>();
                    rt.clipJson = null;
                    avatar.character = rt;
                }
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool ok);
                if (ok) Debug.Log($"[Touching] 프리팹 저장: {PrefabPath}");
                else Debug.LogError($"[Touching] 프리팹 저장 실패: {PrefabPath}");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [MenuItem("Touching/엔진/Sandbox_B에 리모트 캐릭터 시험 장면 만들기", priority = 101)]
        public static void SetupSandboxB()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildPrefab();
            var scene = EditorSceneManager.OpenScene(SandboxB);

            foreach (var old in Object.FindObjectsByType<RemoteAvatar>(FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);
            foreach (var old in Object.FindObjectsByType<FakePoseSource>(FindObjectsSortMode.None)) Object.DestroyImmediate(old.gameObject);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var avatar = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            avatar.transform.position = Vector3.zero;

            var src = new GameObject("FakePoseSource (가짜 상대)").AddComponent<FakePoseSource>();
            src.target = avatar.GetComponent<RemoteAvatar>();

            var cam = Camera.main;
            if (cam != null)
            {
                // 캐릭터는 -Z를 바라본다 → 카메라는 -Z 쪽에서 +Z를 본다
                cam.transform.SetPositionAndRotation(new Vector3(0f, 1.2f, -3.5f), Quaternion.Euler(5f, 0f, 0f));
            }
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[Touching] Sandbox_B 준비 완료 → Play 하면 가짜 상대가 움직입니다.");
        }

        // 영상에서 뽑은 춤(#162)을 지금 열린 장면의 캐릭터로 튼다.
        // Play를 시작한 뒤에 오브젝트를 만든다 → 장면 파일에 남지 않고, Play를 멈추면 사라진다
        const string DancePref = "Touching.PlayDanceClip";

        [MenuItem("Touching/엔진/영상 춤 틀기 (Play 시작)", priority = 102)]
        public static void PlayDanceClip()
        {
            if (EditorApplication.isPlaying) { SpawnDanceClipPlayer(); return; }
            SessionState.SetBool(DancePref, true);
            EditorApplication.isPlaying = true;
        }

        [InitializeOnLoadMethod]
        static void HookDanceClip()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(DancePref, false)) return;
                SessionState.SetBool(DancePref, false);
                SpawnDanceClipPlayer();
            };
        }

        // 캐릭터 잡고 돌려 보기(#69)를 지금 Play 중인 장면의 카메라에 붙인다. Play를 멈추면 사라진다
        [MenuItem("Touching/엔진/캐릭터 돌려 보기 켜기 (Play 중)", priority = 103)]
        public static void AddOrbitView()
        {
            if (!EditorApplication.isPlaying) { Debug.LogWarning("[Touching] Play 중에 눌러 주세요 (장면 파일을 바꾸지 않으려고 Play 중에만 붙입니다)."); return; }
            var cam = Camera.main;
            if (cam == null) { Debug.LogWarning("[Touching] Main Camera가 없습니다."); return; }
            if (cam.GetComponent<Touching.View.OrbitView>() == null) cam.gameObject.AddComponent<Touching.View.OrbitView>();
            Debug.Log("[Touching] 돌려 보기: Game 화면에서 드래그 = 회전 · 휠/두 손가락 스크롤/오른쪽 드래그/↑↓ = 확대 · 더블 클릭 또는 R = 처음 각도");
        }

        // 끝까지 연결 시험(#41): 지금 Play 중인 장면(Sandbox_C의 LiveKit 화면 등)에 단추 3개를 띄운다. Play를 멈추면 사라진다
        [MenuItem("Touching/엔진/끝까지 연결 시험 켜기 (Play 중)", priority = 104)]
        public static void AddEndToEndTest()
        {
            if (!EditorApplication.isPlaying) { Debug.LogWarning("[Touching] Play 중에 눌러 주세요 (장면 파일을 바꾸지 않으려고 Play 중에만 붙입니다)."); return; }
            if (Object.FindFirstObjectByType<Touching.View.EndToEndTest>() != null) return;
            new GameObject("끝까지 연결 시험 (EndToEndTest)").AddComponent<Touching.View.EndToEndTest>();
            Debug.Log("[Touching] 끝까지 연결 시험: Game 화면 오른쪽 위 단추 — 진짜 3D(폰 3대) · 영상 춤 · 돌려 보기 2칸");
        }

        // ───────── 3D 무대 (LessonStage, #41 · #166): 3D 칸 하나에 내 캐릭터 + 상대 캐릭터(회색 반투명) ─────────
        const string StagePath = "Assets/Touching/Engine/View/LessonStage.prefab";
        const string GhostPath = "Assets/Touching/Engine/View/LessonGhost.mat";
        const string StagePref = "Touching.PlayLessonStage";

        [MenuItem("Touching/엔진/3D 무대 프리팹 다시 만들기", priority = 105)]
        public static void BuildLessonStage()
        {
            var avatarPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (avatarPrefab == null) { Debug.LogError($"[Touching] 캐릭터 프리팹이 없습니다: {PrefabPath} → 먼저 엔진 메뉴로 RemoteAvatar 프리팹을 만드세요."); return; }
            var root = new GameObject("LessonStage");
            try
            {
                var stage = root.AddComponent<Touching.View.LessonStage>();
                stage.myAvatar = StageAvatar(avatarPrefab, root, "내 캐릭터");
                stage.peerAvatar = StageAvatar(avatarPrefab, root, "상대 캐릭터");
                stage.ghostMaterial = GhostMaterial();
                stage.characters = StageCharacters();

                var focus = new GameObject("보는 점");
                focus.transform.SetParent(root.transform, false);
                focus.transform.localPosition = new Vector3(0f, 1f, 0f);
                stage.focus = focus.transform;

                var camGo = new GameObject("3D 칸 카메라");
                camGo.transform.SetParent(root.transform, false);
                // 캐릭터는 -Z를 바라본다 → 카메라는 -Z 쪽에서 +Z를 본다 (Play가 시작되면 LessonStage가 골반 기준으로 다시 놓는다)
                camGo.transform.SetLocalPositionAndRotation(new Vector3(0f, 1.2f, -stage.startDistance), Quaternion.Euler(5f, 0f, 0f));
                var cam = camGo.AddComponent<Camera>();
                cam.fieldOfView = 40f;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 30f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = stage.background;
                camGo.AddComponent<Touching.View.OrbitView>().target = focus.transform;
                stage.viewCamera = cam;

                PrefabUtility.SaveAsPrefabAsset(root, StagePath, out bool ok);
                if (ok) Debug.Log($"[Touching] 프리팹 저장: {StagePath}");
                else Debug.LogError($"[Touching] 프리팹 저장 실패: {StagePath}");
            }
            finally { Object.DestroyImmediate(root); }
        }

        // 고를 수 있는 캐릭터: 0번 = 프리팹 기본(Human_Men), 그 뒤 = 나머지 TestAssets/Human_*.fbx (CharacterImport가 Humanoid로 가져온 것)
        static GameObject[] StageCharacters()
        {
            var list = new System.Collections.Generic.List<GameObject>();
            var first = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterPath);
            if (first != null) list.Add(first);
            foreach (var guid in AssetDatabase.FindAssets("t:Model " + CharacterImport.Prefix, new[] { CharacterImport.Dir.TrimEnd('/') }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!System.IO.Path.GetFileName(path).StartsWith(CharacterImport.Prefix) || path == CharacterPath) continue;
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var anim = go != null ? go.GetComponent<Animator>() : null;
                if (anim == null || anim.avatar == null || !anim.avatar.isHuman) { Debug.LogWarning($"[Touching] {path}이 Humanoid가 아니라 캐릭터 목록에서 뺍니다"); continue; }
                list.Add(go);
            }
            Debug.Log($"[Touching] 고를 수 있는 캐릭터 {list.Count}개: {string.Join(", ", list.ConvertAll(g => g.name))}");
            return list.ToArray();
        }

        static RemoteAvatar StageAvatar(GameObject prefab, GameObject root, string name)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform);
            go.name = name;
            go.transform.localPosition = Vector3.zero;   // 둘 다 같은 자리 (겹쳐 보기). 나란히 보기는 LessonStage가 벌린다
            return go.GetComponent<RemoteAvatar>();
        }

        // 상대 캐릭터용 반투명 재질 (URP Lit). 에셋으로 둬야 빌드에 반투명 셰이더가 들어간다.
        // 깊이는 쓴다(ZWrite) → 팔·다리가 겹치는 곳에서 안쪽 면이 비쳐 지저분해지지 않는다
        static Material GhostMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(GhostPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "LessonGhost" };
                AssetDatabase.CreateAsset(mat, GhostPath);
            }
            // 12/10: URP Lit 투명은 Unity가 재질을 다시 읽을 때 깊이 쓰기를 꺼 버려서 몸 안쪽이 비쳤다 → 깊이 먼저 그리는 전용 셰이더
            var ghostShader = Shader.Find("Touching/Ghost");
            if (ghostShader != null)
            {
                mat.shader = ghostShader;
                mat.renderQueue = 3000;
                mat.SetColor("_BaseColor", new Color(0.62f, 0.62f, 0.62f, 0.5f));
                EditorUtility.SetDirty(mat);
                return mat;
            }
            mat.SetFloat("_Surface", 1f);            // Transparent
            mat.SetFloat("_Blend", 0f);              // Alpha
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            mat.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWriteControl", 1f);      // ForceEnabled
            mat.SetFloat("_ZWrite", 1f);
            mat.SetFloat("_Smoothness", 0.2f);
            mat.SetColor("_BaseColor", new Color(0.62f, 0.62f, 0.62f, 0.5f));
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssetIfDirty(mat);
            return mat;
        }

        // 3D 무대를 지금 열린 장면에서 시험한다. Play를 시작한 뒤에 만든다 → 장면 파일에 남지 않는다
        [MenuItem("Touching/엔진/3D 무대 시험 (Play 시작)", priority = 106)]
        public static void PlayLessonStage()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(StagePath) == null) BuildLessonStage();
            if (EditorApplication.isPlaying) { SpawnLessonStage(); return; }
            SessionState.SetBool(StagePref, true);
            EditorApplication.isPlaying = true;
        }

        [InitializeOnLoadMethod]
        static void HookLessonStage()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(StagePref, false)) return;
                SessionState.SetBool(StagePref, false);
                SpawnLessonStage();
            };
        }

        static void SpawnLessonStage()
        {
            if (Object.FindFirstObjectByType<Touching.View.LessonStage>() != null) return;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(StagePath);
            if (prefab == null) { Debug.LogError($"[Touching] 프리팹이 없습니다: {StagePath}"); return; }
            // 장면에 원래 있던 것과 겹치지 않게 먼 곳에 놓는다
            var go = Object.Instantiate(prefab, new Vector3(100f, 0f, 0f), Quaternion.identity);
            go.name = "LessonStage (시험)";
            go.AddComponent<Touching.View.LessonStagePreview>().stage = go.GetComponent<Touching.View.LessonStage>();
            Debug.Log("[Touching] 3D 무대 시험: 색 = 나, 회색 = 상대(가짜 동작). 드래그 = 회전 · 휠/두 손가락 스크롤 = 확대. 위 단추로 진짜 3D · 영상 춤 · 겹쳐/나란히/내 동작만");
        }

        // 실험 녹화 화면 (11/26 카메라 수 실험 · 데모 영상): 3D 무대 + 폰 3대 영상(없으면 2D 관절) + 회차 · 녹화 단추 + 숫자 줄
        // Play를 시작한 뒤에 만든다 → 장면 파일에 남지 않는다. Sandbox_B에서 쓰는 것을 권한다 (Desktop 장면이면 앱 화면을 가린다)
        const string ExperimentPref = "Touching.PlayExperimentScreen";

        [MenuItem("Touching/엔진/실험 녹화 화면 (Play 시작)", priority = 107)]
        public static void PlayExperimentScreen()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(StagePath) == null) BuildLessonStage();
            if (EditorApplication.isPlaying) { SpawnExperimentScreen(); return; }
            SessionState.SetBool(ExperimentPref, true);
            EditorApplication.isPlaying = true;
        }

        [InitializeOnLoadMethod]
        static void HookExperimentScreen()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(ExperimentPref, false)) return;
                SessionState.SetBool(ExperimentPref, false);
                SpawnExperimentScreen();
            };
        }

        static void SpawnExperimentScreen()
        {
            if (Object.FindFirstObjectByType<Touching.View.ExperimentScreen>() != null) return;
            var stage = Object.FindFirstObjectByType<Touching.View.LessonStage>();
            if (stage == null)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(StagePath);
                if (prefab == null) { Debug.LogError($"[Touching] 프리팹이 없습니다: {StagePath}"); return; }
                var go = Object.Instantiate(prefab, new Vector3(100f, 0f, 0f), Quaternion.identity);
                go.name = "LessonStage (실험 화면)";
                stage = go.GetComponent<Touching.View.LessonStage>();
            }
            var screen = new GameObject("실험 녹화 화면 (ExperimentScreen)").AddComponent<Touching.View.ExperimentScreen>();
            screen.stage = stage;
            Debug.Log("[Touching] 실험 녹화 화면: 위 줄 = 회차 · 동작 · 녹화, 오른쪽 = 폰 3대 영상(없으면 2D 관절), Tab = 단추 숨기기. 녹화 이름 = <회차>_<동작>");
        }

        // 카메라 수 비교 재생: 무대 3개(1대 · 2대 · 3대 캐릭터) + 정면 영상. 데이터 = tools/compare_video.py <회차> <동작> --export
        const string ComparePref = "Touching.PlayCompareScreen";

        [MenuItem("Touching/엔진/비교 재생 화면 (Play 시작)", priority = 108)]
        public static void PlayCompareScreen()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(StagePath) == null) BuildLessonStage();
            if (EditorApplication.isPlaying) { SpawnCompareScreen(); return; }
            SessionState.SetBool(ComparePref, true);
            EditorApplication.isPlaying = true;
        }

        [InitializeOnLoadMethod]
        static void HookCompareScreen()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(ComparePref, false)) return;
                SessionState.SetBool(ComparePref, false);
                SpawnCompareScreen();
            };
        }

        static void SpawnCompareScreen()
        {
            if (Object.FindFirstObjectByType<Touching.View.CompareScreen>() != null) return;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(StagePath);
            if (prefab == null) { Debug.LogError($"[Touching] 프리팹이 없습니다: {StagePath}"); return; }
            var screen = new GameObject("비교 재생 화면 (CompareScreen)").AddComponent<Touching.View.CompareScreen>();
            for (int k = 1; k <= Touching.View.CompareScreen.MaxTracks; k++)
            {
                // 무대끼리 멀리 떨어뜨린다 (서로 카메라에 안 보이게). 캐릭터 위치는 Play 전에 정해져야 해서 만들 때 놓는다
                var go = Object.Instantiate(prefab, new Vector3(200f + k * 40f, 0f, 0f), Quaternion.identity);
                go.name = $"LessonStage (비교 {k}대)";
                screen.stages[k] = go.GetComponent<Touching.View.LessonStage>();
            }
            Debug.Log("[Touching] 비교 재생: 가장 최근 data/results/compare/<회차>_<동작>. Space 멈춤 · R 처음부터 · S mp4용 저장");
        }

        static void SpawnDanceClipPlayer()
        {
            foreach (var old in Object.FindObjectsByType<Touching.Sources.DanceClipPlayer>(FindObjectsSortMode.None))
                Object.Destroy(old.gameObject);
            var go = new GameObject("영상 춤 (DanceClipPlayer)");
            go.AddComponent<Touching.Sources.DanceClipPlayer>();
            Selection.activeGameObject = go;
            AddOrbitView();
            Debug.Log("[Touching] 영상 춤: data/video3d/ 의 가장 최근 춤을 틉니다. 다른 파일은 Inspector의 Clip File에 넣고 "
                + "컴포넌트 ⋮ > '춤 파일 다시 읽기'. 만들기: .venv/bin/python tools/video_to_3d.py <영상>");
        }
    }
}
