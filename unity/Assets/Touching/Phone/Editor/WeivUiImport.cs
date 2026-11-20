using UnityEditor;
using UnityEngine;

namespace Touching.Phone.Editor
{
    /// <summary>
    /// 폰 앱 화면 그림(Phone/UI/Images)의 가져오기 설정: Figma에서 3배로 내보낸 UI 그림이라
    /// 밉맵 끔(흐려지지 않게) · 투명 가장자리 · 늘이지 않음 · 고화질 압축.
    /// </summary>
    public class WeivUiImport : AssetPostprocessor
    {
        const string Folder = "Assets/Touching/Phone/UI/Images/";

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder)) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.mipmapEnabled = false;
            ti.alphaIsTransparency = true;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.sRGBTexture = true;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            ti.maxTextureSize = 4096;   // 05 홈 세로 배경이 393×1960의 2배(786×3920)라 기본 2048이면 흐려짐
        }
    }
}
