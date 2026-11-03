# 처음 세팅 — Unity 프로젝트 파일 만들기 (B가 한 번만)

저장소 구조·코드·설정 파일은 `chore/B-unity-setup` 브랜치에 이미 들어 있다.
빠진 것은 **Unity 에디터만 만들 수 있는 파일**(`ProjectSettings/`, `Packages/`, `.meta`)뿐이다. 이걸 만들어 같은 브랜치에 올리면 끝.
예상 시간 20분 (Unity 설치 시간 제외).

## 0. 준비 (한 번)

- Unity Hub → Installs → Install Editor → **Unity 6.3 LTS **6000.3.27f2** (팀 고정 버전)**
  - 모듈: iOS Build Support, Android Build Support (OpenJDK·SDK·NDK), Mac Build Support
- Git LFS
  ```
  brew install git-lfs
  git lfs install
  ```

## 1. 브랜치 받기

```
cd ~/study/Class/capstone
git clone https://github.com/rhslxkd/touching-mocap.git
cd touching-mocap
git checkout chore/B-unity-setup
```
(이미 clone 해 둔 게 있으면 `git fetch` 후 `git checkout chore/B-unity-setup`)

## 2. 템플릿으로 빈 Unity 프로젝트 만들기

`unity/` 폴더에는 이미 우리 코드가 있어서 Unity Hub가 그 이름으로는 못 만든다. 그래서 **임시 이름으로 만들고 합친다.**

1. Unity Hub → Projects → **New project**
2. Editor Version: 0번에서 설치한 버전
3. 템플릿: **Universal 3D**
4. Project name: **`unity-tmp`**
5. Location: **`~/study/Class/capstone/touching-mocap`**
6. Create → 열리면 **바로 Unity 종료** (Unity Hub의 프로젝트 목록에서 `unity-tmp`는 Remove)

## 3. 합치기 (터미널)

Finder로 끌어다 놓으면 폴더가 통째로 교체되어 우리 코드가 지워진다. 반드시 터미널로:
```
cd ~/study/Class/capstone/touching-mocap
rm -rf unity-tmp/Library unity-tmp/Logs unity-tmp/UserSettings
ditto unity-tmp unity
rm -rf unity-tmp
ls unity
```
`Assets  Packages  ProjectSettings` 가 보이면 OK

## 4. Unity에서 처음 설정

1. Unity Hub → Projects → **Add → Add project from disk** → `touching-mocap/unity` 선택 → 열기 (첫 실행 3~5분)
2. Console(Window > General > Console)에 **빨간 에러가 없는지** 확인 → 있으면 캡처해서 공유하고 멈춤
3. 상단 메뉴 **Touching → 처음 설정 (프로젝트 만든 사람이 한 번만)**
   - 씬 5개 생성 (Phone, Desktop, Sandbox_A/B/C)
   - Force Text · Visible Meta Files, 번들 ID `com.touching.app`, iOS 카메라 권한 문구
4. Project 창에서 템플릿 예제 삭제: `Assets/TutorialInfo`, `Assets/Readme.asset`, `Assets/Scenes` (SampleScene)
   - ⚠️ `Assets/Settings`는 지우지 않는다 (URP 렌더링 설정)
5. File → Save Project → Unity 종료

## 5. 올리기

```
cd ~/study/Class/capstone/touching-mocap
git add -A
git status
```
- `Library/`, `Temp/`, `Logs/`, `UserSettings/`가 **목록에 없어야** 정상
- `unity/ProjectSettings/`, `unity/Packages/`, 여러 `.meta` 파일이 있어야 정상

```
git commit -m "Unity 6.3 프로젝트 파일 생성 (ProjectSettings, Packages, meta, 씬)"
git push
```
그다음 GitHub의 PR(`chore/B-unity-setup` → `main`)에서 **Merge**.

## 6. 확인 (중요)

팀원이 겪을 상황과 똑같이, 다른 폴더에 새로 받아서 열어 본다.
```
cd ~/Desktop
git clone https://github.com/rhslxkd/touching-mocap.git touching-test
```
Unity Hub → Add → `touching-test/unity` → Console 에러 없음 + `Touching` 메뉴 있음 + `Touching > 씬 열기 > Desktop` 동작 → 확인 끝. Hub 목록에서 Remove 하고 폴더 삭제.

## 7. GitHub 설정

1. Settings → Collaborators → 팀원 4명 초대
2. Settings → Branches → `main` 보호: **Require a pull request before merging**
   - Private 저장소는 GitHub Pro 이상에서만 됨 → [GitHub Education](https://education.github.com/pack) 학생 무료 Pro 신청. 안 되면 규칙으로만 지킨다
3. README의 Unity 버전(`6000.3.27f2`)이 `unity/ProjectSettings/ProjectVersion.txt`와 같은지 확인
4. 팀 단톡에 공지 (아래)

## 팀 공지 문구

```
[터칭 개발 환경] 저장소 준비 완료 — Unity 6로 전환했습니다

개발(A·B·C)
1. Unity Hub → Unity 6.3 LTS 6000.3.27f2 설치 (번호 정확히 같게! 6.6 아님)
   모듈: Android(+OpenJDK, SDK & NDK 하위 2개 꼭) / 맥이면 iOS·Mac(IL2CPP) 추가
   Windows는 C:\dev 처럼 한글 없는 짧은 경로에 clone
2. Git LFS 설치 후 터미널에서 git lfs install 한 번
3. GitHub 초대 수락 → touching-mocap clone
4. Unity Hub → Add → touching-mocap/unity 폴더 열기 (첫 실행 5~10분)
5. 상단에 Touching 메뉴 보이면 성공 → 단톡에 ✅

규칙: 설치 순서: docs/INSTALL.md (Mac/Windows 따로)
규칙: README의 "규칙 5개" 꼭 읽기
- 내 폴더 + 내 Sandbox 씬만 수정
- main 직접 push 금지 → 브랜치 + PR (화·금 합침)

디자인(D)·리서치(E): GitHub 초대 수락만 하면 됩니다
```
