# 개발 환경 설치 (컴퓨터별)

**팀 고정 버전: Unity 6.3 LTS `6000.3.27f2`** — 모두 정확히 이 번호. (Hub가 추천하는 6.6이 아님)
번호가 다르면 열 때마다 프로젝트 파일이 바뀌어 PR이 엉망이 된다.

| 누가 | 컴퓨터 | 이 문서에서 볼 곳 |
|---|---|---|
| 개발 A·B·C | Mac | [Mac](#mac) |
| 개발 A·B·C | Windows | [Windows](#windows) |
| 시연 PC | Windows | [Windows](#windows) + [시연 PC 추가 설정](#시연-pc-추가-설정-windows) |
| 디자인 D · 리서치 E | 아무거나 | GitHub 계정만 (Unity 불필요) |

---

## Mac

### 1. Unity Hub
1. [unity.com/download](https://unity.com/download) → Unity Hub 다운로드 → 설치
2. Hub 실행 → 로그인 → 라이선스: **Unity Personal** (무료) 선택

### 2. Unity Editor `6000.3.27f2`
1. Hub → **Installs** → **Install Editor** → Official releases
2. **Unity 6.3 LTS (6000.3.27f2)** → Install
   - 목록에 27f2가 없고 더 높은 번호(28f1 등)만 보이면 → 같은 창의 **Archive** 탭 → 아카이브 웹페이지 → Unity 6 → `6000.3.27f2` 찾기 → **Install** (Hub로 열림)
3. 모듈 체크

| 모듈 | 체크 | 이유 |
|---|---|---|
| Android Build Support | ✅ | 안드로이드 폰 앱 |
| ↳ OpenJDK | ✅ | 없으면 안드로이드 빌드 불가 |
| ↳ Android SDK & NDK Tools | ✅ | 없으면 안드로이드 빌드 불가 |
| iOS Build Support | ✅ | 아이폰 폰 앱 |
| Mac Build Support (IL2CPP) | ✅ | 노트북 앱 Mac 빌드 (빠른 방식) |
| Windows Build Support (Mono) | ✅ | Mac에서 시연용 Windows 빌드를 뽑을 때 (B) |
| tvOS · visionOS · Linux · Web · Dedicated Server · 언어 팩 · Documentation | ❌ | 안 씀 |

4. Continue → Android 라이선스 동의 → Install (다운로드 약 10GB)

### 3. Xcode (아이폰 빌드하는 사람: A, B)
1. App Store → **Xcode** 설치 (용량 큼, 미리 받기)
2. 한 번 실행해서 추가 구성요소 설치 완료까지 기다리기
3. Xcode → Settings → Accounts → Apple ID 로그인 (아이폰에 설치할 때 서명용)

### 4. Git
```
brew install git git-lfs
git lfs install
```
(brew가 없으면 [brew.sh](https://brew.sh) 첫 줄 명령으로 먼저 설치)

### 5. Claude Code + GitHub CLI (개발자)
```
curl -fsSL https://claude.ai/install.sh | bash
brew install gh
gh auth login
```
새 터미널에서 `claude --version`이 나오면 성공. 개인 Claude Pro 이상 계정 필요. 역할 설정과 첫 실행은 README "Claude로 작업하기".

### 6. 코드 편집기 (하나 선택)
- **VS Code** + 확장 `Unity`(Microsoft) — 가볍다
- **JetBrains Rider** — 비상업 무료, Unity 지원이 가장 좋다
- Unity → Settings → External Tools → External Script Editor 에서 선택

### 7. 프로젝트 받기 → 열기
```
mkdir -p ~/dev
cd ~/dev
git clone https://github.com/rhslxkd/touching-mocap.git
```
Unity Hub → Projects → **Add → Add project from disk** → `~/dev/touching-mocap/unity` → 열기 (첫 실행 5~10분) → 상단 **Touching** 메뉴가 보이면 성공

---

## Windows

### 1. Unity Hub
1. [unity.com/download](https://unity.com/download) → Unity Hub 다운로드 → 설치
2. Hub 실행 → 로그인 → 라이선스: **Unity Personal** (무료)

### 2. Unity Editor `6000.3.27f2`
1. Hub → **Installs** → **Install Editor** → **Unity 6.3 LTS (6000.3.27f2)** → Install
   - 목록에 없으면 Mac과 같이 **Archive** 탭에서
2. 모듈 체크

| 모듈 | 체크 | 이유 |
|---|---|---|
| Microsoft Visual Studio Community (Dev tools) | ✅ | 코드 편집기 + C# 디버깅. 이미 있으면 생략 |
| Android Build Support + OpenJDK + Android SDK & NDK Tools | ✅ | 안드로이드 폰 앱 (하위 2개 꼭) |
| Windows Build Support (IL2CPP) | 시연 PC 빌드 담당만 ✅ | 시연용 빠른 빌드. 아래 C++ 설정 필요 |
| iOS Build Support | ❌ | Windows에서는 아이폰 빌드 불가 |
| Mac · Linux · Web · Dedicated Server · 언어 팩 | ❌ | 안 씀 |

※ 노트북 앱 Windows 빌드(Mono 방식)는 모듈 없이 기본 포함

### 3. Git
1. [git-scm.com](https://git-scm.com) → Git for Windows 설치 (Git LFS 포함, 옵션은 기본값)
2. **Git Bash** 실행 후:
```
git lfs install
git config --global core.longpaths true
```
(`core.longpaths`: Windows의 경로 길이 제한 260자 때문에 생기는 오류 방지)

### 4. 프로젝트 받기 — ⚠️ 경로 주의
**`C:\dev`처럼 짧고 영어만 있는 경로**에 받는다.
- ❌ 바탕화면, 문서, 다운로드 (경로에 한글 사용자 이름이 들어가면 안드로이드 빌드 실패)
- ❌ OneDrive 폴더 (동기화가 Unity 파일과 충돌)

Git Bash에서:
```
mkdir -p /c/dev
cd /c/dev
git clone https://github.com/rhslxkd/touching-mocap.git
```
Unity Hub → Projects → **Add → Add project from disk** → `C:\dev\touching-mocap\unity` → 열기 → 상단 **Touching** 메뉴가 보이면 성공

### 5. Claude Code + GitHub CLI (개발자)
**PowerShell**에서 (관리자 권한 필요 없음):
```
irm https://claude.ai/install.ps1 | iex
winget install --id GitHub.cli
```
새 터미널에서 `claude --version`이 나오면 성공 (안 나오면 PC 재시작 후 다시). 그다음 Git Bash에서 `gh auth login`. 개인 Claude Pro 이상 계정 필요.
- Git for Windows(3번)가 깔려 있어야 Claude가 Git Bash로 명령을 실행한다 → 우리 훅도 이걸로 돈다 Claude 훅이 파이썬을 쓰므로 [python.org](https://www.python.org/downloads/)에서 Python 3도 설치 (설치 화면에서 **Add python.exe to PATH** 체크).

### 6. 코드 편집기
- Visual Studio Community (Hub에서 같이 설치했으면 끝) 또는 Rider / VS Code
- Unity → Edit → Preferences → External Tools → External Script Editor 에서 선택

### 7. 아이폰 테스트는?
Windows에서는 안 된다. 안드로이드 폰으로 개발·테스트하고, 아이폰 빌드는 Mac 팀원(A)에게 부탁한다.

---

## 시연 PC 추가 설정 (Windows)

시연 PC = 최종 노트북 앱이 돌아가는 컴퓨터. 매주 금요일 통합 빌드를 여기서 돌려 본다.

1. 위 [Windows](#windows) 설치 + **Windows Build Support (IL2CPP)** 모듈
2. IL2CPP용 C++ 도구: Visual Studio Installer → 수정 → **"C++를 사용한 데스크톱 개발"** 체크 → 설치
3. **방화벽**: 노트북 앱을 처음 실행할 때 뜨는 창에서 **개인 네트워크 허용**
4. **네트워크 프로필**: 설정 → 네트워크 및 인터넷 → 연결한 Wi-Fi → 네트워크 프로필 **개인**
   (공용이면 방화벽 허용을 해도 폰 데이터가 막힘)
5. **절전 끄기**: 설정 → 시스템 → 전원 → 화면·절전 "안 함" (시연 중 꺼짐 방지)
6. 1주차에 노트북 앱 빌드를 돌려 **fps 확인** (목표 60fps 근처). 외장 그래픽이 있으면 NVIDIA 제어판에서 앱을 고성능 GPU로 지정

---

## 다 깔았는지 확인

| 확인 | 정상 |
|---|---|
| Unity Hub → Installs | `6000.3.27f2` 하나에 모듈 아이콘(안드로이드, Mac은 iOS도) |
| 터미널 `git lfs version` | 버전이 출력됨 |
| 프로젝트 열기 | Console(Window > General > Console)에 빨간 에러 없음 + 상단 **Touching** 메뉴 |
| `Touching > 씬 열기 > 내 Sandbox` | 씬이 열림 |

막히면 화면 캡처해서 단톡에. 특히 **"different Unity version" 창이 뜨면 절대 Upgrade/Continue 누르지 말고** 버전부터 확인.
