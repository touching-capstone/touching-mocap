// 체크포인트 미리보기 그림 (12/14, 안무가 피드백 "릴스 미리보기처럼"): 재생 막대를 끌거나 올려 둘 때 그 자리의 녹화 장면을 작은 그림으로 보여 준다.
// 3D 칸이 그린 그림(LessonStage.Texture)을 재생하는 동안 칸마다 작게 복사해 둔다 → 한 번 본 자리부터 그림이 생긴다 (따로 다시 그리지 않아서 가볍다).
// 쓰는 법 (화면): stage.Thumbs.At(0~1, out 있나) → Texture. 체크포인트가 바뀌면 스스로 비운다
using UnityEngine;

namespace Touching.View
{
    public class CheckpointThumbs : MonoBehaviour
    {
        [Tooltip("구간을 몇 칸으로 나눠 그림을 남길까")]
        public int count = 40;
        [Tooltip("그림 한 장의 가로 픽셀")]
        public int width = 256;
        [Tooltip("같은 칸을 다시 찍는 가장 짧은 간격 (초). 시점을 바꾸면 새 그림으로 바뀐다")]
        public float refreshSec = 0.4f;

        LessonStage stage;
        RenderTexture[] slots;
        float[] shotAt;
        int number = -1;

        /// <summary>그 자리(0~1)에 가장 가까운 그림. 아직 하나도 없으면 null</summary>
        public Texture At(float pos01, out bool exact)
        {
            exact = false;
            if (slots == null) return null;
            int k = Mathf.Clamp(Mathf.FloorToInt(pos01 * count), 0, count - 1);
            if (shotAt[k] >= 0f) { exact = true; return slots[k]; }
            for (int d = 1; d < count; d++)   // 가장 가까운 찍힌 칸
            {
                if (k - d >= 0 && shotAt[k - d] >= 0f) return slots[k - d];
                if (k + d < count && shotAt[k + d] >= 0f) return slots[k + d];
            }
            return null;
        }

        /// <summary>그림의 가로 ÷ 세로</summary>
        public float Aspect => stage != null && stage.Texture != null && stage.Texture.height > 0 ? (float)stage.Texture.width / stage.Texture.height : 16f / 9f;

        void Awake() { stage = GetComponent<LessonStage>(); }

        void LateUpdate()
        {
            if (stage == null || !stage.InCheckpoint) return;
            var r = stage.Record;
            var src = stage.Texture;
            if (src == null || r.Viewing == null || r.Viewing.Length <= 0f || r.InPreRoll) return;
            if (r.Viewing.Number != number || slots == null || slots[0].width != width || slots[0].height != Height(src)) Reset(r.Viewing.Number, src);
            int k = Mathf.Clamp(Mathf.FloorToInt(r.Position / r.Viewing.Length * count), 0, count - 1);
            if (shotAt[k] >= 0f && Time.unscaledTime - shotAt[k] < refreshSec) return;
            var was = RenderTexture.active;
            Graphics.Blit(src, slots[k]);
            RenderTexture.active = was;
            shotAt[k] = Time.unscaledTime;
        }

        int Height(RenderTexture src) => Mathf.Max(16, Mathf.RoundToInt(width * (float)src.height / Mathf.Max(1, src.width)));

        void Reset(int no, RenderTexture src)
        {
            Free();
            number = no;
            slots = new RenderTexture[count];
            shotAt = new float[count];
            for (int i = 0; i < count; i++)
            {
                slots[i] = new RenderTexture(width, Height(src), 0, src.format) { name = "체크포인트 미리보기 " + i };
                slots[i].Create();
                shotAt[i] = -1f;
            }
        }

        void Free()
        {
            if (slots == null) return;
            RenderTexture.active = null;   // Blit이 마지막 그림을 쓰는 중으로 남겨 둔다 → 그대로 지우면 경고가 난다
            foreach (var s in slots) if (s != null) { s.Release(); Destroy(s); }
            slots = null; shotAt = null;
        }

        void OnDestroy() => Free();
    }
}
