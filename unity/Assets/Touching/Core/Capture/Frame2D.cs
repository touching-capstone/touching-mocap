// 폰 1대가 찍은 한 프레임의 2D 관절 (COCO-WholeBody 133점, RTMW 출력 순서 그대로).
// 폰 앱이 만들어 UDP로 노트북에 보내고, 엔진이 받아 삼각측량한다. 영상은 보내지 않는다.
namespace Touching.Core
{
    public sealed class Frame2D
    {
        public const int Keypoints = 133;

        /// <summary>카메라 번호 (QR로 노트북이 정해 준다. 폰 1대 = 카메라 1대)</summary>
        public byte Cam;

        /// <summary>세션 코드 (QR). 예전 세션·다른 노트북의 패킷을 걸러낸다</summary>
        public ushort Session;

        /// <summary>카메라별 프레임 번호 (1씩 증가)</summary>
        public uint Seq;

        /// <summary>촬영 시각 (초, 노트북 시계 기준). 폰이 ClockSync로 맞춘 뒤 찍는다</summary>
        public double Time;

        /// <summary>시계 맞추기 오차 추정 (ms, 가장 좋은 왕복 시간의 절반). 아직 못 맞췄으면 ClockSynced=false</summary>
        public float ClockErrMs;

        /// <summary>촬영 → 전송 직전까지 걸린 시간 (ms, RTMW 추론 포함). 지연 측정용</summary>
        public float ProcessMs;

        /// <summary>사람을 찾았는가. false면 133점 신뢰도가 모두 0 (카메라가 살아 있다는 표시로 계속 보낸다)</summary>
        public bool PersonFound;

        /// <summary>Time이 노트북 시계로 맞춰진 값인가</summary>
        public bool ClockSynced;

        /// <summary>영상 해상도 (px). 아래 관절 좌표와 렌즈 정보가 기준으로 쓰는 이미지</summary>
        public int Width, Height;

        /// <summary>렌즈 정보 (px): 초점 거리 fx, fy와 중심 cx, cy. 매 프레임 같이 보낸다</summary>
        public float Fx, Fy, Cx, Cy;

        /// <summary>x_px, y_px, score × 133 (score 0~1, 0이면 못 찾음)</summary>
        public readonly float[] Kp = new float[Keypoints * 3];

        public void CopyFrom(Frame2D o)
        {
            Cam = o.Cam; Session = o.Session; Seq = o.Seq; Time = o.Time;
            ClockErrMs = o.ClockErrMs; ProcessMs = o.ProcessMs;
            PersonFound = o.PersonFound; ClockSynced = o.ClockSynced;
            Width = o.Width; Height = o.Height;
            Fx = o.Fx; Fy = o.Fy; Cx = o.Cx; Cy = o.Cy;
            System.Array.Copy(o.Kp, Kp, Kp.Length);
        }
    }
}
