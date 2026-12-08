// 캐릭터 FBX 가져오기 설정 (12/8): Engine/TestAssets/Human_*.fbx 를 처음 가져올 때 Humanoid · 사람 키로 맞춘다.
// Mixamo에서 리깅한 모델(현수가 만든 human.mb → men/women)이 cm 단위 1m 키라서 1.7배로 키운다 (Ybot ≈ 1.8m).
// 처음 한 번만 정한다 (importSettingsMissing) → Inspector에서 고친 값은 그대로 둔다.
using UnityEditor;

namespace Touching.EditorTools
{
    sealed class CharacterImport : AssetPostprocessor
    {
        public const string Dir = "Assets/Touching/Engine/TestAssets/";
        public const string Prefix = "Human_";
        const float Scale = 1.7f;

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Dir + Prefix) || !assetPath.EndsWith(".fbx")) return;
            var mi = (ModelImporter)assetImporter;
            if (!mi.importSettingsMissing) return;
            mi.animationType = ModelImporterAnimationType.Human;
            mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            mi.importAnimation = false;
            mi.globalScale = Scale;
        }
    }
}
