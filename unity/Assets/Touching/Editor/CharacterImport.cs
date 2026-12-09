// 캐릭터 FBX 가져오기 설정: Engine/TestAssets/Human_*.fbx 를 처음 가져올 때 Humanoid로 맞춘다.
// 12/9: 디자이너 최종 모델(Male/Female_Final_Humanoid → Human_Men / Human_Women)로 바꿈. 뼈 이름이 예전(mixamorig:)과 달라
//       .meta를 새로 만들어 자동 뼈 연결을 다시 하고, 키는 Fit으로 잰 뒤 사람 키에 맞춘다 (모델마다 단위가 달라 고정 배율을 쓰지 않는다).
// 처음 한 번만 정한다 (importSettingsMissing) → Inspector에서 고친 값은 그대로 둔다.
// 키 맞추기 (Unity를 닫고): Unity -batchmode -projectPath unity -executeMethod Touching.EditorTools.CharacterImport.Fit -logFile -
using UnityEditor;
using UnityEngine;

namespace Touching.EditorTools
{
    sealed class CharacterImport : AssetPostprocessor
    {
        public const string Dir = "Assets/Touching/Engine/TestAssets/";
        public const string Prefix = "Human_";

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Dir + Prefix) || !assetPath.EndsWith(".fbx")) return;
            var mi = (ModelImporter)assetImporter;
            if (!mi.importSettingsMissing) return;
            mi.animationType = ModelImporterAnimationType.Human;
            mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            mi.importAnimation = false;
            mi.globalScale = 1f;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
        }

        // 남자 1.75m · 여자 1.65m (Ybot ≈ 1.8m). 이름에 Women이 있으면 여자
        static float TargetHeight(string path) => path.Contains("Women") ? 1.65f : 1.75f;

        [MenuItem("Touching/엔진/캐릭터 키 맞추기 (Human_*.fbx)", priority = 120)]
        public static void Fit()
        {
            bool ok = true;
            foreach (var guid in AssetDatabase.FindAssets("t:Model " + Prefix, new[] { Dir.TrimEnd('/') }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!System.IO.Path.GetFileName(path).StartsWith(Prefix)) continue;
                var mi = (ModelImporter)AssetImporter.GetAtPath(path);
                if (mi.animationType != ModelImporterAnimationType.Human || mi.materialLocation != ModelImporterMaterialLocation.InPrefab)
                {
                    mi.animationType = ModelImporterAnimationType.Human;
                    mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    mi.importAnimation = false;
                    mi.materialLocation = ModelImporterMaterialLocation.InPrefab;   // 재질을 Materials 폴더로 꺼내지 않는다
                    mi.SaveAndReimport();
                }
                for (int pass = 0; pass < 2; pass++)
                {
                    float h = Measure(path, out string why);
                    if (h <= 0f) { Debug.LogError($"[캐릭터] {path}: {why}"); ok = false; break; }
                    float want = TargetHeight(path);
                    Debug.Log($"[캐릭터] {path}: 키 {h:0.00}m (배율 {mi.globalScale:0.###}) · 목표 {want:0.00}m");
                    if (Mathf.Abs(h - want) < 0.03f) break;
                    mi.globalScale = mi.globalScale * want / h;
                    mi.SaveAndReimport();
                }
            }
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        // 키 ≈ 머리 뼈 높이 × 1.08 (머리 뼈는 목 위 · 머리 꼭대기는 그보다 조금 위)
        static float Measure(string path, out string why)
        {
            why = "";
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var anim = model != null ? model.GetComponent<Animator>() : null;
            if (anim == null || anim.avatar == null || !anim.avatar.isHuman) { why = "Humanoid로 가져오지 못함 (뼈 자동 연결 실패)"; return 0f; }
            var go = Object.Instantiate(model);
            try
            {
                var a = go.GetComponent<Animator>();
                var head = a.GetBoneTransform(HumanBodyBones.Head);
                var lf = a.GetBoneTransform(HumanBodyBones.LeftFoot);
                var hand = a.GetBoneTransform(HumanBodyBones.LeftHand);
                if (head == null || lf == null) { why = "머리 · 발 뼈가 없음"; return 0f; }
                int fingers = 0;
                for (var b = HumanBodyBones.LeftThumbProximal; b <= HumanBodyBones.RightLittleDistal; b++) if (a.GetBoneTransform(b) != null) fingers++;
                Debug.Log($"[캐릭터] {path}: 손 {(hand != null ? "있음" : "없음")} · 손가락 뼈 {fingers}개 연결");
                return head.position.y * 1.08f;   // 모델 원점 = 발바닥
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
