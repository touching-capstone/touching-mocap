# touching-mocap

팀 **터칭** — 폰 여러 대로 춤추는 사람의 3D 관절을 실시간으로 만들고, 원격에 있는 상대가 3D 캐릭터를 돌려 보며 춤을 가르치고 배우는 서비스.

```
[폰 앱 × 3]  카메라 → RTMW 2D 관절 → Wi-Fi(UDP)
     ↓
[노트북 앱]  시간 맞추기 → 카메라 위치 계산 → 3D 복원 → 캐릭터 → LiveKit으로 상대에게
     ↓                                                      ↕
[앱 서버]   로그인 · 레슨 방 · LiveKit 입장권 · 클립 저장     [상대 노트북 앱]
```

> **개발자(범관·현수·민채)가 기억할 것은 두 개뿐**
> 1. 작업 시작: Claude Code에서 **`/start`** → 이번 주 내 이슈 확인 + 그 이슈로 브랜치 만들기
> 2. 작업 끝: **`/handoff`** → 진행 상황 기록 + 커밋·push·PR
>
> 처음 한 번 설정은 아래 [Claude로 작업하기](#claude로-작업하기-abc-공통) · 설치는 [`docs/INSTALL.md`](docs/INSTALL.md)

- 파이프라인·코어 기술: [`docs/pipeline.md`](docs/pipeline.md) · 용어집: [`docs/glossary.md`](docs/glossary.md) · 데이터 약속: [`shared/schema/README.md`](shared/schema/README.md)
- 설치(컴퓨터별): [`docs/INSTALL.md`](docs/INSTALL.md) · 처음 프로젝트 세팅(B가 한 번): [`docs/SETUP.md`](docs/SETUP.md)

---

## 일정 (12/18 전시 · 11/20 수정, 결정 0014)

```
11/3 ─ W1 ─ 11/6 ─ W2 ─ 11/13 ─ W3 ─ 11/20 ─ W4 ─ 11/27 ─ W5 ─ 12/4 ┃ 다듬기 12/5~12/11 ┃ 전시 준비 12/14~12/17 ┃ 12/18 전시
 세팅·첫 실험   길 뚫기     폰 3대→3D    전체 연결     기능 완성    ┃ 버그·최적화·발열    ┃ 리허설·빌드 확정·설치  ┃
                                              원격 시험 마감 11/30 ↑  기능 마감 ↑      개발 끝 12/11 ↑
```

| 기간 | 단계 | 이 기간이 끝나면 되어 있어야 할 것 |
|---|---|---|
| 11/3~11/6 (W1) | 세팅 + 첫 실험 | 모두 같은 Unity 프로젝트 열림 · 폰에서 RTMW 속도 확인 · LiveKit 노트북 2대 연결 |
| 11/7~11/13 (W2) | 길 뚫기 | 폰 1대 → 노트북 전송 · 노트북 → 상대 노트북 3D 전송 · 인터뷰 섭외 완료 |
| 11/14~11/20 (W3) | **핵심: 폰 3대 → 3D** | 폰 3대 앞에서 움직이면 노트북에 실시간 3D · 캐릭터 리깅 초안 |
| 11/21~11/27 (W4) | 처음부터 끝까지 연결 | 폰 3대 → 3D → 캐릭터 → 상대 화면에서 돌려 보기 · **서로 다른 장소 원격 시험(11/30까지, LiveKit 유료 플랜이 12/1에 끝남)** · 시연 PC + 공유기 테스트 · 인터뷰 결과 · 전시 흐름·공간 디자인 확정 |
| 11/28~12/4 (W5) | **기능 완성: 12/4에 모든 기능이 돌아간다** | 교육 기능 P0(시점, 멈춤·되감기, 가리키기) · 양방향 · 방 입장(로그인 범위는 11/27까지 정함) · 최종 캐릭터·화면 디자인 · 모션캡처 슈트 정확도 비교 · 멘토링 2회(예정) |
| 12/5~12/11 | **다듬기** | 버그 수정 · 최적화 · 발열 잡기 · 30분 연속 실행 · 비상 대책 · **인터뷰에서 나온 추가 기능(12/4 회의에서 고른 것만)** · 12/11 전시 빌드 후보 |
| 12/14~12/17 | **전시 준비만** | 리허설 · 전시 빌드 확정 · 발표 숫자 · 전시물 인쇄 · 설치 (코드는 전시를 막는 버그만) |
| 12/18 | **전시** | |

주차별 통과 기준은 [GitHub 마일스톤](https://github.com/rhslxkd/touching-mocap/milestones) 이슈에 있다.

**12/5부터의 규칙**
1. **12/4까지 모든 기능이 돌아가야 한다.** 12/5~12/11은 버그 수정 · 최적화 · 발열 + 12/4 회의에서 고른 "인터뷰 추가 기능"만 합친다. 매일 합친다 (화·금 규칙 해제)
2. **12/11(금) 개발 끝** → 전시 빌드 후보. 12/12부터는 전시를 막는 버그만 고친다
3. 전시 주간(날짜는 제안, 설치 가능한 날을 확인하고 확정): 12/14 1차 리허설 → 12/15 **전시 빌드 확정** (태그 `exhibit-1215`) → 이후 시연 PC 버전을 바꾸지 않는다 (이전 빌드도 옆에 보관) → 12/17 전시장 설치·최종 점검
4. LiveKit: 유료 플랜은 12/1까지. **서로 다른 장소 원격 시험은 11/30까지 끝낸다.** 12월 시험은 같은 와이파이에서 직접 띄운 서버(`livekit-server --dev`)로 하고, 클라우드 무료 사용량은 시연용으로 아낀다. 비상 대책: 녹화 재생 전환, 전시장 공유기 안에서 LiveKit 직접 실행

---

## 폴더와 주인

| 경로 | 내용 | 주인 |
|---|---|---|
| `unity/` | **Unity 프로젝트 하나** (폰 앱 + 노트북 앱) | |
| ├ `Assets/Touching/Core/` | 공통 약속: 17관절 정의, 전송 형식 (Unity 기능 안 씀) | B |
| ├ `Assets/Touching/Phone/` | 폰 앱: 카메라, RTMW, QR, 전송 | A |
| ├ `Assets/Touching/Engine/` | 3D 엔진: 수신, 보정, 삼각측량, 리타게팅, 비교 | B |
| ├ `Assets/Touching/App/` | 노트북 앱 화면, LiveKit, 서버 연결, 교육 기능 UI | C |
| ├ `Assets/Touching/Art/` | 캐릭터, UI 이미지 | D가 만들고 C가 넣음 |
| └ `Assets/Touching/Scenes/` | `Phone`(A) · `Desktop`(C) · `Sandbox_A/B/C`(각자) | 씬별 |
| `server/` | 앱 서버 (Spring Boot) | C |
| `tools/` | Python 도구: 가짜 mocap 서버, 변환기, 보정 도구 | B |
| `ml/` | 캡스톤 2 학습 (카메라 줄이기) | A (학습) → B (붙이기) |
| `shared/schema/` | 폰 ↔ 노트북 ↔ 상대 사이 데이터 약속 문서 | B |
| `design/` | Figma 링크, 화면 목록 | D |
| `research/` | 인터뷰, 사용성 테스트 결과 | E |
| `legacy/` | 예전 웹 뼈대·프로토타입 (참고만, 수정 안 함) | |
| `data/` | 녹화·데이터셋 (**git에 안 올림**, 공유 드라이브) | |

코드 덩어리끼리 참조 방향이 정해져 있다 (어기면 컴파일 에러):

```
Core ← Phone        폰 앱은 Core만 안다
Core ← Engine ← App 화면(App)은 엔진을 쓰고, 엔진은 화면을 모른다
```

---

## 처음 한 번: 설치

**→ 컴퓨터별 자세한 순서: [`docs/INSTALL.md`](docs/INSTALL.md)** (Mac / Windows / 시연 PC)

요약:
1. Unity Hub → **Unity 6.3 LTS `6000.3.27f2`** (← 정확히 같은 번호. Hub 추천 6.6 아님)
2. 모듈

   | 모듈 | Mac | Windows |
   |---|---|---|
   | Android Build Support + OpenJDK + Android SDK & NDK Tools | ✅ | ✅ |
   | iOS Build Support | ✅ | ❌ (아이폰 빌드는 Mac에서만) |
   | Mac Build Support (IL2CPP) | ✅ | ❌ |
   | Windows Build Support | Mono 선택 (B는 ✅) | 기본 포함 · 시연 PC는 IL2CPP 추가 |
   | 그 외 (tvOS·visionOS·Linux·Web·Server·언어 팩) | ❌ | ❌ |
3. Git + Git LFS → `git lfs install` (Windows는 `git config --global core.longpaths true`도)
4. clone → Unity Hub **Add → `touching-mocap/unity`** → 상단 **Touching** 메뉴가 보이면 성공
   - **Windows는 `C:\dev`처럼 짧고 한글 없는 경로에** clone (바탕화면·문서·OneDrive ❌)

**디자인 D · 리서치 E**: Unity 설치 불필요. GitHub 계정만 있으면 된다 (이슈·`design/`·`research/` 폴더).

### Mac · Windows 섞여 있을 때 알아 둘 것
- **아이폰 앱 빌드·실행은 Mac에서만** 된다 → 폰 앱 담당 A는 Mac. Windows 팀원은 안드로이드 폰으로 테스트한다.
- 줄바꿈(CRLF/LF)은 `.gitattributes`가 자동으로 맞춘다. 따로 설정하지 않는다.
- 파일 이름의 대소문자만 바꾸지 않는다 (Mac·Windows 모두 대소문자를 구분하지 않아 git이 헷갈린다). 바꿔야 하면 Unity에서 다른 이름으로 바꿨다가 다시 바꾼다.

---

## 역할

| | 이름 | GitHub | 개발 | 관리·지원 | 컴퓨터 |
|---|---|---|---|---|---|
| **A** | 범관 | `bumkwanson` | 폰 앱(Phone): 카메라, RTMW, QR, 전송 → 끝나면 캡2 학습(`ml/`), 모션캡처 슈트로 성능 비교 | 아이폰 빌드·테스트 | **Mac** (필수) |
| **B** | 현수 | `rhslxkd` | Core, Engine(시간 맞추기·카메라 위치 계산·삼각측량·보정·리타게팅), `tools/` | **코드 관리**: PR 리뷰·머지(화·금), **통합 빌드**(금) | Mac |
| **C** | 민채 | `badminchae` | 노트북 앱(App): 화면, LiveKit, 교육 기능 UI · 앱 서버(`server/`) | Desktop 씬 주인 | Mac / Windows |
| **D** | 민지 | `dddhkk` | 더미 캐릭터 남·여 디자인 + 리깅 (Humanoid, `Art/Characters/`) | 화면 디자인, 전시 흐름·전시 공간 디자인, A의 카메라 성능 테스트 지원 | 아무거나 |
| **E** | 예찬 | `kych0322` | — | 전문가 인터뷰, 사용성 테스트, 회의 관리, 지원금 집행, 디자인 지원, 전시 흐름·전시 공간 디자인, A의 카메라 성능 테스트 지원 | 아무거나 |

**시연 PC**: Windows 1대. 최종 노트북 앱이 여기서 돌아간다.

개발자별 주차 계획과 서로 주고받을 것: [`docs/PLAN.md`](docs/PLAN.md)

---

## 매일 작업 순서

```
이슈 고르기 → 이슈에서 브랜치 만들기 → 작업 → 커밋 → push → PR 열기 → (현수가 확인·합치기)
```

**규칙: 일(이슈) 하나 = 브랜치 하나.** 사람마다 하나가 아니다. 1~3일 쓰고 합친 뒤 지운다.
브랜치 이름: **`<이슈번호>-<역할>-<영어 짧은 이름>`** — 예: `27-A-rtmw-speed`, `29-C-livekit-connect`, `65-B-frame2d-schema` (한글 금지: 터미널·Windows에서 깨짐)

| 누가 | 어디까지 |
|---|---|
| 범관 · 민채 (각자 개발) | 브랜치 만들기 → 개발 → push → **PR 열기** |
| 현수 (코드 관리) | PR 확인 → **화·금에 main에 합치기** |

**방법 1 — Claude (추천):** `/start` → 이번 주 내 이슈로 브랜치 이름을 제안하고 만들어 준다 → 작업 → `/handoff` → 커밋·push·PR까지

**방법 2 — GitHub 이슈 화면**
1. 이슈(예: #27) 열기 → 오른쪽 **Development** → **Create a branch**
2. 이름을 `27-A-rtmw-speed` 형식으로 고치고 → **Create branch**
3. 화면에 나오는 명령을 터미널에 붙여 넣기
   ```
   git fetch origin
   git checkout 27-A-rtmw-speed
   ```
4. 작업 → 커밋 → push
   ```
   git add .
   git commit -m "RTMW-m 아이폰 추론 속도 측정"
   git push
   ```
5. GitHub에서 **Compare & pull request** → PR 열기 (이슈에서 만든 브랜치라 이슈와 자동 연결, 합쳐지면 이슈가 자동으로 닫힘)

**방법 3 — GitHub Desktop:** 방법 2의 1~2로 브랜치를 만든 뒤 Fetch origin → Current branch에서 그 브랜치 선택 → 작업 → Commit → Push origin → **Create Pull Request**

**main의 최신 내용을 내 브랜치로 가져오기** (합치기 날 이후에 꼭)
```
git checkout main
git pull
git checkout 27-A-rtmw-speed
git merge main
```
GitHub Desktop: Branch 메뉴 → **Update from main**

pull 전에: Unity에서 저장 → 내 작업 commit. pull 후 Unity가 "Reload?" 물으면 **Reload**.

---

## 규칙 5개

1. **내 폴더와 내 Sandbox 씬만 수정한다.** 남의 폴더를 고쳐야 하면 그 주인에게 이슈로 요청
2. **본 씬은 주인만 수정한다.** `Phone.unity` = A, `Desktop.unity` = C
   → 씬 파일은 두 명이 동시에 고치면 합칠 수 없다
3. **기능은 프리팹으로 만들어 넘긴다.** Sandbox에서 만들고 → 프리팹 저장 → 씬 주인이 본 씬에 배치
4. **`.meta` 파일은 항상 같이 커밋한다.** 빠지면 다른 사람 컴퓨터에서 "Missing Script"
5. **`main`에 직접 push 하지 않는다.** 항상 브랜치 + PR

데이터 형식(`Core/`, `shared/schema/`)을 바꾸는 PR은 **보내는 쪽과 받는 쪽 코드를 같은 PR에서** 함께 고친다.

---

## Claude로 작업하기 (A·B·C 공통)

각자의 Claude는 **서로의 대화를 볼 수 없고, 세션이 끝나면 기억도 사라진다.** 셋이 공유하는 기억은 이 저장소뿐이다.
그래서 같아야 하는 정보는 전부 파일로 남기고, Claude가 시작·끝에 그걸 읽고 쓰게 한다.

| 무엇 | 어디 | 누가 읽나 |
|---|---|---|
| 프로젝트 구조·규칙 | `CLAUDE.md` | 모든 Claude가 자동으로 |
| 내 폴더의 규칙·현재 결정 | `Phone/` `Engine/` `App/` `Core/` `server/` 안의 `CLAUDE.md` | 그 폴더에서 일할 때 자동으로 |
| 팀 진행 상황 (역할별 상태·막힌 것·요청) | `docs/STATUS.md` | `/start` 때 |
| 결정과 이유 | `docs/decisions/` | `/start` 때 |
| 데이터 약속 | `Core/` 코드 (문서가 아니라 코드가 정답) | 필요할 때 |
| 다른 역할에게 요청 | GitHub 이슈 (`role:A`~`role:E` 라벨) | `/start` 때 |

**처음 한 번: Claude Code 설정 (현수가 직접 해 본 순서 그대로)**

1. **Claude Code 설치** — 개인 Claude **Pro 이상 계정**이 필요하다 (무료 플랜은 Claude Code 불가)
   - Mac (터미널): `curl -fsSL https://claude.ai/install.sh | bash`
   - Windows (**PowerShell**): `irm https://claude.ai/install.ps1 | iex`
   - 새 터미널을 열고 `claude --version` → 버전이 나오면 성공
2. **GitHub CLI 로그인** (Claude가 이슈·PR을 읽고 쓰기 위해): `gh auth login` (설치는 [`docs/INSTALL.md`](docs/INSTALL.md))
3. **내 역할 파일 만들기** — 저장소 폴더에서 자기 줄 **하나만** 실행 (Mac 터미널 / Windows Git Bash 둘 다 됨, git에 안 올라감)
   ```
   echo '{ "env": { "TOUCHING_ROLE": "A" } }' > .claude/settings.local.json
   ```
   범관 `A` · 현수 `B` · 민채 `C` 로 바꿔서. 확인: `cat .claude/settings.local.json`
   - `.claude`는 점으로 시작하는 숨김 폴더라 Finder·탐색기에서 안 보인다 (Mac: Cmd+Shift+. 로 보기)
4. **Claude 켜기**: 저장소 폴더에서 `claude`
   - 처음 켤 때 나오는 질문: 이 폴더 신뢰 → **허용** · 화면 표시 방식 → 아무거나 · 크롬 브라우저 도구 → **끄기**
   - 로그인 만료(`401 ... token has expired`)가 뜨면 입력창에 `/login`
5. **확인**: `내 역할이 뭐야` → "A 범관(폰 앱)"처럼 내 역할을 말하면 성공
   - 역할 파일을 바꿨다면 Claude를 **껐다 켜야** 반영된다 (`/exit` → `claude`)
6. 이제 **`/start`** 로 첫 작업 시작

**매일**
1. Claude를 켜면 자동으로 알려 준다: 내 역할, main에 새 커밋이 있는지, 데이터 약속·패키지가 바뀌었는지
2. **`/start`** — main 받기 → 다른 역할이 바꾼 것 요약 → 나에게 온 요청 → 이번 주 내 이슈 → **그 이슈로 브랜치 만들기**
3. 작업 — 내 폴더만. 남의 폴더를 고치려 하면 **자동으로 막히고** 이슈로 요청하라고 안내된다
4. **`/handoff`** (개발이 끝나면 꼭) — STATUS 내 칸 갱신 → 결정 기록 → 다른 역할 요청 이슈 → 커밋·push·**PR 열기** → 현수가 화·금에 합침

**왜 이렇게 하나:** A가 자기 Claude와 정한 것을 B의 Claude는 절대 모른다. `/handoff`가 "정한 것을 파일로 남기는" 습관을 대신 해 준다.

**한계:** 폴더 주인 확인은 Claude의 파일 편집에만 걸린다 (터미널 명령이나 사람이 직접 고치는 건 못 막는다). 최종 방어선은 PR 리뷰.

---

## 금요일 통합 빌드 (B, 30분 이내)

"main은 항상 실행되는 상태"를 지키는 시간. 빌드가 깨지면 B가 혼자 고치지 않고 **원인 PR 주인에게 돌려보낸다.**

1. 쌓인 PR 전부 머지 → `main` pull
2. Mac 에디터: `Desktop` 씬 Play → 가짜 mocap 서버(아래)로 캐릭터가 움직이는지
3. `Touching > 빌드 > 노트북 앱 - Windows` → 결과물을 **시연 PC**에 복사해 실행 (방화벽 허용 확인)
4. A에게: `Touching > 빌드 > 폰 앱 - iOS` → 실제 아이폰에서 앱이 뜨는지
5. 다 되면 태그 (시연 직전에 문제 생기면 이 버전으로 돌아간다)
   ```
   git tag weekly-1106
   git push origin weekly-1106
   ```
6. 단톡에 결과 한 줄: ✅ / ❌ + 깨진 PR

---

## 시연 준비 (Windows 시연 PC)

| 위험 | 대비 |
|---|---|
| **Windows 방화벽**이 폰 데이터(UDP)를 막음 | 앱 첫 실행 때 **개인 네트워크 허용** + Wi-Fi 네트워크 프로필을 **개인**으로 (공용이면 허용해도 막힘) |
| **학교·전시장 Wi-Fi**가 기기끼리 통신을 막음 (클라이언트 격리) | **우리 공유기를 가져가서** 폰 3대 + 시연 PC를 연결. 인터넷(LiveKit)은 공유기에 유선 랜/핫스팟 |
| 시연 PC 성능 부족 | 1주차에 Windows 빌드로 fps 측정 (목표 60 근처), 외장 GPU면 고성능 GPU 지정 |
| 시연 중 절전·업데이트 | 절전 "안 함", Windows 업데이트 일시 중지 |
| 마지막에 뭔가 깨짐 | 마지막으로 성공한 `weekly-` 태그 빌드를 시연 PC에 항상 보관 |

자세한 설정: [`docs/INSTALL.md` 시연 PC](docs/INSTALL.md#시연-pc-추가-설정-windows)

---

## 큰 파일

- 녹화 데이터 → `data/` (git 제외), 팀 공유 드라이브에 올리고 링크만 공유
- RTMW 모델 → `unity/Assets/StreamingAssets/Models/` (git 제외, 받는 법은 그 폴더 README)
- 캐릭터 FBX·이미지·소리 → git에 올리되 **Git LFS로 자동 처리** (`.gitattributes`). `git lfs install`만 해 두면 된다

---

## 자주 막히는 것

| 증상 | 원인 → 해결 |
|---|---|
| 캐릭터가 분홍색 | 예전 방식 재질 → Window > Rendering > Render Pipeline Converter → Material Upgrade 체크 → Convert |
| Missing Script / Missing Prefab | 누군가 `.meta`를 안 올림 → 올린 사람에게 말하기 |
| "different Unity version" 경고 | Unity 버전이 다름 → 위 버전으로 설치 후 다시 열기 (절대 Upgrade 누르지 말기) |
| 씬 파일 충돌(conflict) | 규칙 2 위반 → 내 변경을 버리고(`Discard`) 주인 버전을 받은 뒤, 프리팹으로 다시 넘기기 |
| push가 거절됨 (LFS 관련) | `git lfs install` 안 함 → 실행 후 다시 커밋 |
| 처음 열기가 계속 오래 걸림 | 정상 (Library 생성). 두 번째부터 빠름 |

---

## 실시간 연결 시험 (폰 없이)

```
pip install websockets numpy
python3 tools/fake_mocap_server.py unity/Assets/Touching/Clips/bodycheck_무릎_1793110711.json
```
Unity: `Sandbox_B` 씬 → Mixamo 캐릭터(Humanoid) 배치 → `Bodycheck Retargeter` + `Mocap Stream Client` 추가 → Play

---

## 터미널 명령 붙여 넣을 때
`#` 주석은 빼고 넣는다 (zsh는 기본적으로 `#`을 주석으로 처리하지 않는다).

## Claude Code 설정 파일
`CLAUDE.md`(규칙·구조), `.claude/settings.json`(공용 권한·훅), `.claude/commands/`(`/start`, `/handoff`), `.claude/hooks/`(폴더 주인 확인, 시작 알림). 팀 규칙을 바꾸려면 이 파일을 고쳐 PR로 올린다. 개인 설정은 `.claude/settings.local.json`, `CLAUDE.local.md` (git 제외).
