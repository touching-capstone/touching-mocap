// 캐릭터 여러 개에 같은 춤(Humanoid 애니메이션)을 같은 박자로 재생한다 (#128 인터뷰용 비교 영상)
//
// - Play 중: Playables로 재생하고, 화면 왼쪽 위 버튼으로 춤을 고른다 (AnimatorController가 필요 없다)
// - 에디터에서 영상을 뽑을 때: ShowcaseBuilder가 한 장씩 자세를 넣은 뒤 AfterPose()를 부른다
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Touching.Showcase
{
    public class ShowcasePlayer : MonoBehaviour
    {
        public Animator[] animators = new Animator[0];
        public AnimationClip[] clips = new AnimationClip[0];
        [Tooltip("춤 이름 (clips와 같은 순서). 비우면 클립 이름을 쓴다")]
        public string[] names = new string[0];
        public StickFigure[] sticks = new StickFigure[0];
        [Tooltip("Play 중 처음 재생할 춤 번호")]
        public int current;
        [Range(0.1f, 2f)] public float speed = 1f;

        // 캐릭터를 세워 둔 자리. 자세를 넣은 뒤 뿌리가 움직였으면 다시 돌려놓는다
        [SerializeField] Vector3[] basePositions = new Vector3[0];
        [SerializeField] Quaternion[] baseRotations = new Quaternion[0];

        /// <summary>모든 캐릭터를 같이 옮기는 양 (미터). 춤이 한쪽으로 걸어 나갈 때 화면 가운데에 붙잡아 두는 데 쓴다</summary>
        [System.NonSerialized] public Vector3 shift;

        PlayableGraph graph;
        AnimationClipPlayable[] playables;
        int playing = -1;

        /// <summary>지금 캐릭터 자리를 "세워 둔 자리"로 기억한다 (장면을 만든 직후 한 번)</summary>
        public void CaptureBase()
        {
            basePositions = new Vector3[animators.Length];
            baseRotations = new Quaternion[animators.Length];
            for (int i = 0; i < animators.Length; i++)
            {
                basePositions[i] = animators[i].transform.localPosition;
                baseRotations[i] = animators[i].transform.localRotation;
            }
        }

        public string NameOf(int i) => i < names.Length && !string.IsNullOrEmpty(names[i]) ? names[i] : clips[i].name;

        /// <summary>자세를 넣은 뒤 부른다: 캐릭터 자리를 되돌리고 막대 인형을 새 뼈 위치로 옮긴다</summary>
        public void AfterPose()
        {
            if (basePositions.Length != animators.Length) CaptureBase();
            for (int i = 0; i < animators.Length; i++)
            {
                animators[i].transform.localPosition = basePositions[i] + shift;
                animators[i].transform.localRotation = baseRotations[i];
            }
            foreach (var s in sticks) if (s != null) s.Refresh();
        }

        void StartClip(int index)
        {
            if (graph.IsValid()) graph.Destroy();
            graph = PlayableGraph.Create("Showcase");
            graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            playables = new AnimationClipPlayable[animators.Length];
            for (int i = 0; i < animators.Length; i++)
            {
                animators[i].applyRootMotion = false;
                var p = AnimationClipPlayable.Create(graph, clips[index]);
                p.SetApplyFootIK(false);
                p.SetSpeed(speed);
                AnimationPlayableOutput.Create(graph, "out" + i, animators[i]).SetSourcePlayable(p);
                playables[i] = p;
            }
            graph.Play();
            playing = index;
        }

        void OnDisable()
        {
            if (graph.IsValid()) graph.Destroy();
            playing = -1;
        }

        void Update()
        {
            if (!Application.isPlaying || clips.Length == 0 || animators.Length == 0) return;
            current = Mathf.Clamp(current, 0, clips.Length - 1);
            if (playing != current) StartClip(current);
            for (int i = 0; i < playables.Length; i++) playables[i].SetSpeed(speed);
        }

        void LateUpdate()
        {
            if (Application.isPlaying && playing >= 0) AfterPose();
        }

        void OnGUI()
        {
            if (!Application.isPlaying) return;
            GUILayout.BeginArea(new Rect(10, 10, 260, 60 + clips.Length * 34));
            GUILayout.Label("춤 고르기");
            for (int i = 0; i < clips.Length; i++)
                if (GUILayout.Button((i == current ? "▶ " : "") + (i + 1) + ". " + NameOf(i), GUILayout.Height(30)))
                {
                    current = i; playing = -1;
                }
            GUILayout.EndArea();
        }
    }
}
