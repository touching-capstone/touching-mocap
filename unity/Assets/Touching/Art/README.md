# Art — 캐릭터, UI 이미지

- `Characters/` : 더미 캐릭터 남·여 (D가 디자인 + 리깅 → C가 넣음)
- `UI/` : 아이콘, 배경 등

## 캐릭터 조건 (리타게팅이 되려면)
- 뼈대: Unity **Humanoid**에 바로 매핑되는 구조 (Mixamo 뼈대와 같은 계층: Hips → Spine → Chest → Neck → Head, 어깨·팔·손, 다리·발)
- **손가락·발가락 뼈 필수** (결정 0007): 손가락당 3마디(엄지 포함 5개 × 양손, Mixamo `LeftHandIndex1~3`처럼) · 발가락 뼈(`LeftToeBase`). Humanoid Configure의 **Left Hand / Right Hand** 탭에서 손가락 뼈가 모두 채워져야 통과. 엔진이 손가락 펴기·굽히기와 손목·발 방향을 캐릭터에 입힌다
- 자세·크기: T-포즈, 실제 사람 크기(미터, 키 1.6~1.8m), 발바닥이 y=0, 정면이 +Z
- 파일: FBX → Import Settings → Rig → Animation Type **Humanoid** → Apply → Configure에서 빨간 뼈가 없으면 통과
- 일정: 리깅된 초안 11/20(W3, 손가락·발가락 뼈 포함) → B가 리타게팅·손가락 테스트(#93) / 최종 12/4(W5)

FBX·PNG는 Git LFS로 자동 처리된다.
