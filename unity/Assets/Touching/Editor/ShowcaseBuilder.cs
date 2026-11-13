// 메뉴 Touching > 인터뷰 영상: 캐릭터 4종(막대·Ybot·SMPL·옷 입은 캐릭터)에 같은 춤을 넣어 비교 영상을 뽑는다 (#128)
//
// 캐릭터·춤 파일은 라이선스 때문에 커밋하지 않는다 → Assets/_Local/Showcase/ (git 제외)에 각자 넣는다.
//   Characters/SMPL/*.fbx      SMPL 몸 (Humanoid 매핑은 이 코드가 넣는다)
//   Characters/Clothed/*.fbx   옷 입은 캐릭터 (Humanoid로 설정된 것)
//   Dances/*.fbx               Mixamo 춤 (Y Bot · FBX for Unity · Without Skin · 30fps)
// 결과: 장면은 Assets/_Local/Showcase/Showcase.unity, 그림은 저장소 맨 위 Builds/showcase/<춤 이름>/ (git 제외)
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Touching.Showcase;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Touching.EditorTools
{
    public static class ShowcaseBuilder
    {
        const string Root = "Assets/_Local/Showcase";
        const string DanceDir = Root + "/Dances";
        const string SmplDir = Root + "/Characters/SMPL";
        const string ClothedDir = Root + "/Characters/Clothed";
        const string MatDir = Root + "/Materials";
        const string ScenePath = Root + "/Showcase.unity";
        const string YbotPath = "Assets/Touching/Engine/TestAssets/Test_Ybot.fbx";
        const string OutDir = "../Builds/showcase";   // unity/ 기준 → 저장소 맨 위 Builds/ (git 제외)

        const int Fps = 30, Width = 1920, Height = 1080;
        const float CharacterHeight = 1.7f;   // 네 캐릭터의 키를 맞춘다 (미터)
        const float Spacing = 1.3f;           // 캐릭터 사이 거리

        static readonly string[] Labels = { "A  막대 인형", "B  마네킹", "C  사람 몸", "D  옷 입은 사람" };

        // ───────────────────────── 메뉴 ─────────────────────────

        [MenuItem("Touching/인터뷰 영상/1. 장면 만들기 (캐릭터 4종 + 춤)", priority = 200)]
        public static void BuildSceneMenu() => BuildScene();

        [MenuItem("Touching/인터뷰 영상/2. 그림 뽑기 (춤마다 한 장씩 → Builds∕showcase)", priority = 201)]
        public static void RenderAllMenu() => RenderAll(-1);

        /// <summary>batchmode용: 장면을 만들고 모든 춤을 뽑는다</summary>
        public static void RenderAllBatch()
        {
            if (BuildScene() == null) { if (Application.isBatchMode) EditorApplication.Exit(1); return; }
            RenderAll(-1);
        }

        /// <summary>batchmode용: 장면을 만들고 춤마다 몇 장만 뽑는다 (구도 확인)</summary>
        public static void RenderPreviewBatch()
        {
            if (BuildScene() == null) { if (Application.isBatchMode) EditorApplication.Exit(1); return; }
            RenderAll(4);
        }

        // ───────────────────────── 장면 ─────────────────────────

        public static ShowcasePlayer BuildScene()
        {
            if (!AssetDatabase.IsValidFolder(Root))
            {
                Debug.LogError($"[인터뷰 영상] {Root} 폴더가 없습니다. 캐릭터·춤 파일을 넣어 주세요 (파일 맨 위 설명 참고).");
                return null;
            }
            var ybot = AssetDatabase.LoadAssetAtPath<GameObject>(YbotPath);
            if (ybot == null) { Debug.LogError($"[인터뷰 영상] {YbotPath} 없음"); return null; }

            var danceNames = new List<string>();
            var clips = SetupDances(danceNames);
            if (clips.Count == 0) Debug.LogWarning($"[인터뷰 영상] {DanceDir}에 춤 파일(.fbx)이 없습니다. 캐릭터만 세웁니다.");
            var smpl = SetupSmpl();
            var clothed = FirstModel(ClothedDir);
            if (smpl == null) Debug.LogWarning($"[인터뷰 영상] {SmplDir}에 SMPL 캐릭터가 없습니다 → 그 자리는 비웁니다.");
            if (clothed == null) Debug.LogWarning($"[인터뷰 영상] {ClothedDir}에 옷 입은 캐릭터가 없습니다 → 그 자리는 비웁니다.");

            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return null;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 배경: 단색 + 바닥 + 조명 (캐릭터만 눈에 들어오게)
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.62f, 0.62f, 0.64f);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.93f, 0.93f, 0.94f);
            cam.fieldOfView = 30f;
            cam.transform.position = new Vector3(0f, 1.05f, 5.7f);      // 캐릭터는 +Z를 보고 선다 → 카메라는 앞(+Z)에서 본다
            cam.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.55f;
            lightGo.transform.rotation = Quaternion.Euler(48f, 200f, 0f);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "바닥";
            ground.transform.localScale = new Vector3(4f, 1f, 4f);
            ground.GetComponent<MeshRenderer>().sharedMaterial = Mat("Ground", new Color(0.80f, 0.80f, 0.82f), 0.05f);

            // 캐릭터 4종: 화면 왼쪽부터 막대 → Ybot → SMPL → 옷
            var sources = new[] { ybot, ybot, smpl, clothed };
            var animators = new List<Animator>();
            var sticks = new List<StickFigure>();
            for (int i = 0; i < sources.Length; i++)
            {
                float x = ((sources.Length - 1) * 0.5f - i) * Spacing;   // 카메라가 -Z를 보므로 화면 왼쪽이 +X
                var slot = new GameObject(Labels[i]).transform;
                slot.position = new Vector3(x, 0f, 0f);
                AddLabel(slot, Labels[i], new Vector3(0f, 2.28f, 0f), 0.011f);
                if (sources[i] == null) continue;

                var go = (GameObject)PrefabUtility.InstantiatePrefab(sources[i]);
                go.transform.SetParent(slot, false);
                FitHeight(go);
                var animator = go.GetComponent<Animator>();
                if (animator == null || !animator.isHuman)
                {
                    Debug.LogError($"[인터뷰 영상] {sources[i].name}이 Humanoid가 아닙니다 (Import Settings → Rig → Humanoid).");
                    continue;
                }
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.applyRootMotion = false;
                foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    smr.forceMatrixRecalculationPerRender = true;   // 한 장씩 직접 그릴 때 뼈 위치를 매번 다시 읽게 한다
                    smr.updateWhenOffscreen = true;
                }
                animators.Add(animator);

                if (i == 0)
                {
                    // 막대 인형: Ybot을 보이지 않게 두고 뼈 위치만 읽는다
                    foreach (var r in go.GetComponentsInChildren<Renderer>()) r.enabled = false;
                    var stick = slot.gameObject.AddComponent<StickFigure>();
                    stick.source = animator;
                    stick.boneMaterial = Mat("StickBone", new Color(0.13f, 0.14f, 0.17f), 0.25f);
                    stick.jointMaterial = Mat("StickJoint", new Color(0.10f, 0.45f, 0.92f), 0.35f);
                    stick.Build();
                    sticks.Add(stick);
                }
                else if (i == 2) Paint(go, Mat("SmplBody", new Color(0.70f, 0.73f, 0.78f), 0.2f));   // 살색이면 맨몸처럼 보여서 중립적인 회색으로
                else FixMaterials(go);
            }

            AddLabel(null, "같은 춤 · 캐릭터 4종   (동작은 시연용 데이터)", new Vector3(0f, 2.47f, 0f), 0.007f);

            var player = new GameObject("ShowcasePlayer").AddComponent<ShowcasePlayer>();
            player.animators = animators.ToArray();
            player.clips = clips.ToArray();
            player.names = danceNames.ToArray();
            player.sticks = sticks.ToArray();
            player.CaptureBase();

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[인터뷰 영상] 장면 준비: 캐릭터 {animators.Count}개 · 춤 {clips.Count}개 ({string.Join(", ", danceNames)}) → {ScenePath}");
            return player;
        }

        // ───────────────────────── 그림 뽑기 ─────────────────────────

        /// <param name="previewFrames">0보다 크면 춤마다 그 수만큼만 고르게 뽑는다 (구도 확인용)</param>
        static void RenderAll(int previewFrames)
        {
            var player = Object.FindFirstObjectByType<ShowcasePlayer>();
            if (player == null) player = BuildScene();
            if (player == null) return;
            var cam = Camera.main;
            if (cam == null) { Debug.LogError("[인터뷰 영상] 카메라가 없습니다."); return; }
            if (player.clips.Length == 0) { RenderStill(cam); return; }

            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            string outRoot = Path.GetFullPath(OutDir);
            bool cancelled = false;
            AnimationMode.StartAnimationMode();   // 끝나면 StopAnimationMode가 캐릭터를 원래 자세로 되돌린다
            try
            {
                for (int ci = 0; ci < player.clips.Length && !cancelled; ci++)
                {
                    var clip = player.clips[ci];
                    string name = player.NameOf(ci);
                    string dir = Path.Combine(outRoot, $"{ci + 1:00}_{SafeName(name)}");
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    Directory.CreateDirectory(dir);
                    int total = Mathf.Max(1, Mathf.CeilToInt(clip.length * Fps));
                    int count = previewFrames > 0 ? Mathf.Min(previewFrames, total) : total;
                    var drift = Drift(player, clip, total);
                    for (int k = 0; k < count; k++)
                    {
                        int f = previewFrames > 0 ? Mathf.RoundToInt((k + 0.5f) * total / count) : k;
                        player.shift = -drift[Mathf.Clamp(f, 0, total - 1)];
                        Pose(player, clip, f / (float)Fps);
                        Render(cam, rt);
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                        RenderTexture.active = null;
                        File.WriteAllBytes(Path.Combine(dir, $"f_{k:00000}.jpg"), tex.EncodeToJPG(93));
                        if (!Application.isBatchMode && k % 10 == 0 &&
                            EditorUtility.DisplayCancelableProgressBar("인터뷰 영상", $"{name}  {k}/{count}", (ci + k / (float)count) / player.clips.Length))
                        { cancelled = true; break; }
                    }
                    File.WriteAllText(Path.Combine(dir, "info.txt"), $"fps={Fps}\nframes={count}\nclip={name}\nseconds={clip.length:F2}\n");
                    Debug.Log($"[인터뷰 영상] {name}: {count}장 ({clip.length:F1}초) → {dir}");
                }
            }
            finally
            {
                player.shift = Vector3.zero;
                AnimationMode.StopAnimationMode();
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
            }
            Debug.Log(cancelled ? "[인터뷰 영상] 중간에 멈췄습니다." : $"[인터뷰 영상] 끝 → {outRoot}");
            if (!Application.isBatchMode && !cancelled) EditorUtility.RevealInFinder(outRoot);
        }

        /// <summary>춤이 없을 때: 서 있는 모습 한 장만 뽑는다 (캐릭터·구도 확인)</summary>
        static void RenderStill(Camera cam)
        {
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            Render(cam, rt);
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            RenderTexture.active = null;
            string dir = Path.Combine(Path.GetFullPath(OutDir), "00_still");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "f_00000.jpg"), tex.EncodeToJPG(93));
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
            Debug.Log($"[인터뷰 영상] 춤 파일이 없어 서 있는 모습 한 장만 뽑았습니다 → {dir}");
        }

        /// <summary>
        /// 춤이 한쪽으로 걸어 나가는 양을 장면마다 구한다 (엉덩이의 바닥 위 위치를 약 2초 평균).
        /// 이만큼 모든 캐릭터를 반대로 옮기면 무리가 화면 가운데에 머문다. 좌우로 흔드는 짧은 움직임은 평균에 묻혀 그대로 보인다.
        /// </summary>
        static Vector3[] Drift(ShowcasePlayer player, AnimationClip clip, int total)
        {
            var a = player.animators[Mathf.Min(1, player.animators.Length - 1)];
            var hips = a.GetBoneTransform(HumanBodyBones.Hips);
            var raw = new Vector3[total];
            player.shift = Vector3.zero;
            for (int f = 0; f < total; f++)
            {
                Pose(player, clip, f / (float)Fps);
                var p = hips.position - a.transform.parent.position;
                raw[f] = new Vector3(p.x, 0f, p.z);
            }
            int half = Fps;   // 앞뒤 1초씩
            var smooth = new Vector3[total];
            for (int f = 0; f < total; f++)
            {
                Vector3 sum = Vector3.zero; int n = 0;
                for (int j = Mathf.Max(0, f - half); j <= Mathf.Min(total - 1, f + half); j++) { sum += raw[j]; n++; }
                smooth[f] = sum / n;
            }
            return smooth;
        }

        /// <summary>모든 캐릭터에 clip의 t초 자세를 넣는다 (Animation 창 미리보기와 같은 방식 → 캐릭터마다 정확히 같은 시각)</summary>
        static void Pose(ShowcasePlayer player, AnimationClip clip, float t)
        {
            AnimationMode.BeginSampling();
            foreach (var a in player.animators) AnimationMode.SampleAnimationClip(a.gameObject, clip, t);
            AnimationMode.EndSampling();
            player.AfterPose();
        }

        static void Render(Camera cam, RenderTexture rt)
        {
            var request = new RenderPipeline.StandardRequest { destination = rt };
            if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
            else { cam.targetTexture = rt; cam.Render(); cam.targetTexture = null; }
        }

        // ───────────────────────── 가져오기 설정 ─────────────────────────

        /// <summary>Mixamo 춤 파일을 Humanoid 애니메이션으로 맞추고 클립을 모은다</summary>
        static List<AnimationClip> SetupDances(List<string> names)
        {
            var result = new List<AnimationClip>();
            if (!AssetDatabase.IsValidFolder(DanceDir)) return result;
            var ybotAvatar = AssetDatabase.LoadAllAssetsAtPath(YbotPath).OfType<Avatar>().FirstOrDefault();

            foreach (var path in ModelPaths(DanceDir))
            {
                var mi = (ModelImporter)AssetImporter.GetAtPath(path);
                string clipName = Path.GetFileNameWithoutExtension(path);
                // 결과(클립)를 보고 판단한다: Humanoid 춤으로 읽혔고 이름이 맞으면 그대로 쓴다
                var clip = LoadClip(path);
                if (clip == null || !clip.isHumanMotion)
                {
                    // "Without Skin" 파일은 뼈만 있어서 T자 자세를 모른다 → Y Bot의 아바타를 빌려 쓴다 (뼈 이름이 같다)
                    if (ybotAvatar != null && ybotAvatar.isValid && ybotAvatar.isHuman)
                    {
                        ImportDance(mi, clipName, ybotAvatar);
                        clip = LoadClip(path);
                    }
                    if (clip == null || !clip.isHumanMotion)
                    {
                        Debug.LogWarning($"[인터뷰 영상] {clipName}: Y Bot 아바타를 못 써서 이 파일의 뼈로 가져옵니다 (자세가 조금 틀어질 수 있음).");
                        ImportDance(mi, clipName, null);
                        clip = LoadClip(path);
                    }
                }
                if (clip == null || !clip.isHumanMotion) { Debug.LogError($"[인터뷰 영상] {path}: Humanoid 춤으로 못 읽었습니다."); continue; }
                result.Add(clip);
                names.Add(clipName);
            }
            return result;
        }

        static void ImportDance(ModelImporter mi, string clipName, Avatar copyFrom)
        {
            mi.animationType = ModelImporterAnimationType.Human;
            if (copyFrom != null) { mi.avatarSetup = ModelImporterAvatarSetup.CopyFromOther; mi.sourceAvatar = copyFrom; }
            else mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            mi.importAnimation = true;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            var clips = mi.defaultClipAnimations;
            foreach (var c in clips)
            {
                c.name = clipName;
                c.loopTime = true;
                // 몸의 회전·높이·이동을 자세 안에 넣는다 → 캐릭터 자리는 그대로, 돌거나 뛰는 동작은 그대로 보인다
                c.lockRootRotation = true; c.keepOriginalOrientation = true;
                c.lockRootHeightY = true; c.keepOriginalPositionY = true;
                c.lockRootPositionXZ = true; c.keepOriginalPositionXZ = true;
            }
            mi.clipAnimations = clips;
            mi.SaveAndReimport();
        }

        static AnimationClip LoadClip(string path) =>
            AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));

        // SMPL 뼈 이름 → Unity Humanoid 뼈 (SMPL은 손가락 뼈가 없다)
        static readonly (string human, string smpl)[] SmplMap =
        {
            ("Hips", "Pelvis"), ("Spine", "Spine1"), ("Chest", "Spine2"), ("UpperChest", "Spine3"), ("Neck", "Neck"), ("Head", "Head"),
            ("LeftShoulder", "L_Collar"), ("LeftUpperArm", "L_Shoulder"), ("LeftLowerArm", "L_Elbow"), ("LeftHand", "L_Wrist"),
            ("RightShoulder", "R_Collar"), ("RightUpperArm", "R_Shoulder"), ("RightLowerArm", "R_Elbow"), ("RightHand", "R_Wrist"),
            ("LeftUpperLeg", "L_Hip"), ("LeftLowerLeg", "L_Knee"), ("LeftFoot", "L_Ankle"), ("LeftToes", "L_Foot"),
            ("RightUpperLeg", "R_Hip"), ("RightLowerLeg", "R_Knee"), ("RightFoot", "R_Ankle"), ("RightToes", "R_Foot"),
        };

        /// <summary>SMPL fbx를 Humanoid로 맞춘다 (뼈 이름이 표준이 아니라 자동 매핑이 안 되므로 직접 짝을 넣는다)</summary>
        static GameObject SetupSmpl()
        {
            string path = ModelPaths(SmplDir).FirstOrDefault();
            if (path == null) return null;
            var mi = (ModelImporter)AssetImporter.GetAtPath(path);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
            if (mi.animationType == ModelImporterAnimationType.Human && avatar != null && avatar.isValid && avatar.isHuman)
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);

            if (mi.animationType != ModelImporterAnimationType.Generic)
            {
                mi.animationType = ModelImporterAnimationType.Generic;
                mi.SaveAndReimport();
            }
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var all = model.GetComponentsInChildren<Transform>(true);
            var human = new List<HumanBone>();
            foreach (var (h, s) in SmplMap)
            {
                var t = all.FirstOrDefault(x => x.name.EndsWith("_" + s) || x.name == s);
                if (t == null) { Debug.LogWarning($"[인터뷰 영상] SMPL 뼈 {s} 없음"); continue; }
                human.Add(new HumanBone { humanName = h, boneName = t.name, limit = new HumanLimit { useDefaultValues = true } });
            }
            var skeleton = all.Select(t => new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray();

            mi.humanDescription = new HumanDescription
            {
                human = human.ToArray(), skeleton = skeleton,
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                armStretch = 0.05f, legStretch = 0.05f, feetSpacing = 0f, hasTranslationDoF = false,
            };
            mi.animationType = ModelImporterAnimationType.Human;
            mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            mi.importAnimation = false;
            mi.SaveAndReimport();

            avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
            {
                Debug.LogError($"[인터뷰 영상] SMPL Humanoid 매핑 실패: {path} (Inspector → Rig → Configure에서 빨간 뼈 확인)");
                return null;
            }
            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        // ───────────────────────── 도우미 ─────────────────────────

        static IEnumerable<string> ModelPaths(string dir)
        {
            if (!AssetDatabase.IsValidFolder(dir)) return Enumerable.Empty<string>();
            return AssetDatabase.FindAssets("t:Model", new[] { dir }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p);
        }

        static GameObject FirstModel(string dir)
        {
            string path = ModelPaths(dir).FirstOrDefault();
            return path == null ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        /// <summary>키를 CharacterHeight로 맞추고 발바닥을 y=0에 둔다</summary>
        static void FitHeight(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return;
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            if (b.size.y < 1e-4f) return;
            float k = CharacterHeight / b.size.y;
            go.transform.localScale *= k;
            float bottom = go.transform.position.y + (b.min.y - go.transform.position.y) * k;
            go.transform.position += Vector3.up * -bottom;
        }

        static Shader Lit => Shader.Find("Universal Render Pipeline/Lit");

        /// <summary>단색 재질을 만들거나 고쳐서 돌려준다 (Assets/_Local/Showcase/Materials)</summary>
        static Material Mat(string name, Color color, float smoothness)
        {
            if (!AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.CreateFolder(Root, "Materials");
            string path = $"{MatDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Lit); AssetDatabase.CreateAsset(m, path); }
            m.shader = Lit;
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(m);
            return m;
        }

        static void Paint(GameObject go, Material m)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>())
                r.sharedMaterials = r.sharedMaterials.Select(_ => m).ToArray();
        }

        /// <summary>예전 셰이더(Standard) 재질은 URP에서 분홍색으로 나온다 → 같은 그림을 쓰는 URP 재질로 바꿔 끼운다</summary>
        static void FixMaterials(GameObject go)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var src = mats[i];
                    if (src == null || (src.shader != null && src.shader.name.StartsWith("Universal Render Pipeline"))) continue;
                    var m = Mat("Conv_" + SafeName(src.name), src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white, 0.15f);
                    if (src.HasProperty("_MainTex") && src.GetTexture("_MainTex") != null) m.SetTexture("_BaseMap", src.GetTexture("_MainTex"));
                    if (src.HasProperty("_BumpMap") && src.GetTexture("_BumpMap") != null)
                    {
                        m.SetTexture("_BumpMap", src.GetTexture("_BumpMap"));
                        m.EnableKeyword("_NORMALMAP");
                    }
                    mats[i] = m; changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        static void AddLabel(Transform parent, string text, Vector3 localPos, float size)
        {
            var go = new GameObject("글씨: " + text);
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);   // 카메라(+Z 쪽)에서 바로 읽히게
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var tm = go.AddComponent<TextMesh>();
            tm.font = font;
            tm.text = text;
            tm.fontSize = 96;
            tm.characterSize = size;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(0.12f, 0.12f, 0.14f);
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            font.RequestCharactersInTexture(text, tm.fontSize);
        }

        static string SafeName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Replace(' ', '_');
        }
    }
}
