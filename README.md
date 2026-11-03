# touching-mocap

팀 **터칭** — 폰 여러 대로 춤추는 사람의 3D 관절을 실시간으로 만들고, 원격에 있는 상대가 3D 캐릭터를 돌려 보며 춤을 가르치고 배우는 서비스.

```
[폰 앱 × 3]  카메라 → RTMW 2D 관절 → Wi-Fi(UDP)
     ↓
[노트북 앱]  시간 맞추기 → 카메라 위치 계산 → 3D 복원 → 캐릭터 → LiveKit으로 상대에게
     ↓                                                      ↕
[앱 서버]   로그인 · 레슨 방 · LiveKit 입장권 · 클립 저장     [상대 노트북 앱]
```

- 파이프라인·코어 기술: [`docs/pipeline.md`](docs/pipeline.md) · 용어집: [`docs/glossary.md`](docs/glossary.md) · 데이터 약속: [`shared/schema/README.md`](shared/schema/README.md)
- 처음 프로젝트 세팅(B가 한 번): [`docs/SETUP.md`](docs/SETUP.md)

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

## 처음 한 번: 설치 (개발 A·B·C)

1. **Unity Hub** 설치 → Installs → Install Editor → **Unity 6.3 LTS `6000.3.27f2`** (← 정확히 같은 번호. 6.6 Recommended 아님)
   - 모듈 (내 OS에 맞게):

     | 모듈 | Mac | Windows |
     |---|---|---|
     | Android Build Support + OpenJDK + Android SDK & NDK Tools | ✅ | ✅ |
     | iOS Build Support | ✅ | ❌ (아이폰 빌드는 Mac에서만 가능) |
     | Mac Build Support (IL2CPP) | ✅ | ❌ |
     | Windows Build Support (Mono) | 선택 | 기본 포함 |
     | tvOS·visionOS·Linux·Web·Dedicated Server·언어 팩 | ❌ | ❌ |
2. **Git + Git LFS**
   - Mac: `brew install git git-lfs`
   - Windows: [git-scm.com](https://git-scm.com) 설치 (LFS 포함, 설치 옵션은 기본값 그대로)
   - 그다음 한 번: `git lfs install`
3. (터미널이 낯설면) **GitHub Desktop** 설치 → GitHub 로그인
4. 저장소 받기: GitHub Desktop → File → Clone repository → `touching-mocap`
   또는 터미널:
   ```
   git clone https://github.com/rhslxkd/touching-mocap.git
   ```
   - **Windows는 `C:\dev\touching-mocap` 처럼 짧고 영어로만 된 경로에** 받는다.
     바탕화면·문서 폴더(경로에 한글 사용자 이름이 들어감)나 OneDrive 폴더는 안 됨 → Android 빌드 실패, 경로 길이 초과의 원인
5. Unity Hub → Projects → **Add → Add project from disk** → `touching-mocap/unity` 폴더 선택
6. 처음 열 때 5~10분 걸린다 (Library 폴더를 만드는 중). 다 열리면 상단 메뉴에 **Touching**이 보이면 성공

### Mac · Windows 섞여 있을 때 알아 둘 것
- **아이폰 앱 빌드·실행은 Mac에서만** 된다. Windows 팀원은 안드로이드 폰으로 테스트하고, 아이폰 빌드는 Mac 팀원이 맡는다.
- 노트북 앱은 Mac 빌드는 Mac에서, Windows 빌드는 Windows에서 하는 게 가장 안전하다.
- 줄바꿈(CRLF/LF)은 `.gitattributes`가 자동으로 맞춘다. 따로 설정하지 않는다.
- 파일 이름의 대소문자만 바꾸지 않는다 (Mac·Windows 모두 대소문자를 구분하지 않아 git이 헷갈린다). 바꿔야 하면 Unity에서 다른 이름으로 바꿨다가 다시 바꾼다.

**디자인 D · 리서치 E**: Unity 설치 불필요. GitHub 계정만 있으면 된다 (이슈·보드·`design/`·`research/` 폴더).

---

## 매일 작업 순서

```
main 받기 → 내 브랜치 만들기 → 작업 → 커밋 → 올리기 → PR
```

**GitHub Desktop**
1. Current branch: `main` → **Fetch origin / Pull**
2. Current branch → New branch → `feat/A-rtmw-ios` 같이 이름
3. Unity에서 작업 → 저장
4. 왼쪽 변경 목록 확인 → 요약 쓰고 **Commit**
5. **Push origin** → **Create Pull Request**

**터미널**
```
git checkout main
git pull
git checkout -b feat/A-rtmw-ios
git add .
git commit -m "RTMW 아이폰 실행 테스트"
git push -u origin feat/A-rtmw-ios
```
그다음 GitHub 웹에서 Pull Request 생성 → 리뷰어 지정. **화·금에 B가 main에 합친다.**

브랜치 이름: `feat/역할-내용` (기능), `fix/역할-내용` (버그). 예: `feat/C-livekit-room`, `fix/B-head-outlier`
PR 본문 첫 줄에 `Closes #이슈번호` → 머지되면 이슈가 자동으로 닫힌다.

**main의 최신 내용을 내 브랜치로 가져오기** (합치기 날 이후에 꼭)
```
git checkout main
git pull
git checkout feat/A-rtmw-ios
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

## Claude Code
저장소의 `CLAUDE.md`(규칙·구조)와 `.claude/settings.json`(공용 권한)을 자동으로 읽는다. 팀 규칙을 바꾸려면 이 파일을 고쳐 PR로 올린다. 개인 설정은 `.claude/settings.local.json`, `CLAUDE.local.md` (git 제외).
