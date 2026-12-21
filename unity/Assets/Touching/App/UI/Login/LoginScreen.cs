// ⓪ 로그인 · 가입 화면 (#48, 결정 0022). 모양은 Entry/EntryScreens.uxml 의 "screen-login" + Theme/WeivTheme.uss
//
// 흐름: 앱 시작 → 저장된 출입증이 있으면 서버에 "나 누구?"(/api/auth/me)로 확인 → 쓸 수 있으면 바로 ① 폰 연결 화면
//       없거나 만료 → 이 화면에서 아이디 · 비밀번호로 로그인 (가입하기를 누르면 가입 → 바로 로그인)
// 가입할 때 수강생 · 강사를 고른다 (12/4). 레슨 방에서는 수강생 계정이면 항상 수강생, 강사 계정은 내가 만든 방에서 강사
// 전시: 팀원 계정 2개(강사용 · 학생용)로 노트북마다 미리 로그인해 둔다 → 체험객은 레슨 룸에서 이름만 넣는다.
// "로그인 없이 (개발용)"은 예전처럼 개발용 입장권(/api/livekit/token)으로 들어간다. 전시에서는 숨긴다 (showDevLogin 기본 꺼짐)

using Touching.App.Server;
using UnityEngine;
using UnityEngine.UIElements;

namespace Touching.App.UI
{
    [RequireComponent(typeof(UIDocument))]
    public class LoginScreen : MonoBehaviour
    {
        [SerializeField] EntryScreens entry;
        [Tooltip("\"로그인 없이 (개발용)\" 단추를 보인다. 전시에서는 끈다 (체험객이 누르면 로그인 흐름을 벗어난다, 12/4). 개발할 때만 Inspector에서 켠다")]
        [SerializeField] bool showDevLogin;
        [Tooltip("앱 서버 주소 칸을 보인다. 기본은 숨김 = 인터넷 앱 서버(AppServerClient.DefaultServer)로 바로 간다 (12/4). 맥에서 서버를 켜고 시험할 때만 켠다. 주소 파일(Resources/weiv_server.txt)이 없으면 꺼 두어도 보인다")]
        [SerializeField] bool showServerField;

        TextField _user, _pass, _server;
        Label _title, _desc, _message, _switchLead, _userHint, _passHint;
        Button _go, _switch, _roleStudent, _roleTeacher;
        VisualElement _roleBox;
        bool _signup, _busy, _signupTeacher;

        void OnEnable()
        {
            if (entry == null) entry = GetComponent<EntryScreens>();
            var root = GetComponent<UIDocument>().rootVisualElement;
            if (root.Q("screen-login") == null) { enabled = false; return; }

            _user = root.Q<TextField>("login-user");
            _pass = root.Q<TextField>("login-pass");
            _server = root.Q<TextField>("login-server");
            _title = root.Q<Label>("login-title");
            _desc = root.Q<Label>("login-desc");
            _message = root.Q<Label>("login-message");
            _go = root.Q<Button>("login-go");
            _switch = root.Q<Button>("login-switch");
            _roleBox = root.Q("login-role-box");
            _roleStudent = root.Q<Button>("login-role-student");
            _roleTeacher = root.Q<Button>("login-role-teacher");
            if (_roleStudent != null) _roleStudent.clicked += () => SetSignupRole(false);
            if (_roleTeacher != null) _roleTeacher.clicked += () => SetSignupRole(true);
            SetSignupRole(false);

            _server.SetValueWithoutNotify(AppServerClient.ServerUrl);
            var serverBox = root.Q("login-server-box");
            if (serverBox != null) serverBox.style.display = showServerField || AppServerClient.DefaultServer.Length == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _user.SetValueWithoutNotify(AppServerClient.Username);
            _switchLead = root.Q<Label>("login-switch-lead");
            _userHint = root.Q<Label>("login-user-hint");
            _passHint = root.Q<Label>("login-pass-hint");
            // 칸 안내 글자는 placeholder 대신 칸 위에 얹은 글 (placeholder가 켜진 빈 칸에서 한글 조합을 시작하면 오류, 12/4)
            WatchHint(_user, _userHint);
            WatchHint(_pass, _passHint);
            _go.clicked += Submit;
            _switch.clicked += () => SetSignup(!_signup);
            var dev = root.Q<Button>("login-dev");
            dev.style.display = showDevLogin ? DisplayStyle.Flex : DisplayStyle.None;
            dev.clicked += () =>
            {
                SaveServer();
                AppServerClient.Forget();   // 로그인 없이 = 개발용 입장권. 레슨 룸이 이것을 보고 칸을 바꾼다
                entry?.ShowScreen("home");
            };
            // 비밀번호 칸에서 Enter = 로그인
            _pass.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) Submit(); }, TrickleDown.TrickleDown);
            AppServerClient.Changed += OnLoginChanged;
            SetSignup(false);
        }

        void OnDisable() => AppServerClient.Changed -= OnLoginChanged;

        void Start()
        {
            if (ExhibitMode.On) { entry?.ShowScreen("login"); return; }   // 전시 모드: 로그인 화면 대신 정해 둔 처음 화면으로 (EntryScreens가 바꾼다)
            if (!AppServerClient.LoggedIn) return;
            // 저장된 출입증이 아직 되는지 확인 → 되면 로그인 화면을 건너뛴다
            _busy = true;
            _message.text = $"{AppServerClient.Username} 로그인 확인 중…";
            StartCoroutine(AppServerClient.Me(r =>
            {
                _busy = false;
                if (r.Ok) { _message.text = ""; entry?.ShowScreen("home"); }
                else _message.text = r.Status == 401 ? "로그인이 만료됐어요. 다시 로그인해 주세요" : r.Error;
            }));
        }

        // 레슨 룸에서 로그아웃하면 이 화면으로 돌아온다
        void OnLoginChanged()
        {
            if (AppServerClient.LoggedIn || entry == null || entry.Current == "login") return;
            _pass.SetValueWithoutNotify("");
            _message.text = "로그아웃했어요";
        }

        static void WatchHint(TextField field, Label hint)
        {
            if (field == null || hint == null) return;
            void Refresh(bool focused) => hint.style.display = focused || !string.IsNullOrEmpty(field.value) ? DisplayStyle.None : DisplayStyle.Flex;
            field.RegisterValueChangedCallback(_ => Refresh(true));
            field.RegisterCallback<FocusInEvent>(_ => Refresh(true));
            field.RegisterCallback<FocusOutEvent>(_ => Refresh(false));
            Refresh(false);
        }

        void SetSignup(bool signup)
        {
            _signup = signup;
            if (_title != null) _title.text = signup ? "회원가입" : "로그인";
            if (_desc != null) _desc.text = signup ? "회원가입: 아이디는 영문 소문자 · 숫자 · _ 3~20자, 비밀번호는 8자 이상이에요. 수강생 · 강사를 골라 주세요." : "";
            _go.tooltip = signup ? "가입하고 로그인" : "로그인";
            _switch.text = signup ? "로그인" : "회원가입";
            if (_switchLead != null) _switchLead.text = signup ? "이미 계정이 있으신가요?" : "아직 계정이 없으신가요?";
            _message.text = "";
        }

        void SetSignupRole(bool teacher)
        {
            _signupTeacher = teacher;
            _roleStudent?.EnableInClassList("seg__item--on", !teacher);
            _roleTeacher?.EnableInClassList("seg__item--on", teacher);
        }

        void SaveServer()
        {
            var url = _server.value.Trim();
            if (url.Length > 0 && !url.StartsWith("http")) url = "http://" + url;
            AppServerClient.ServerUrl = url;
            _server.SetValueWithoutNotify(AppServerClient.ServerUrl);
        }

        void Submit()
        {
            if (_busy) return;
            string user = _user.value.Trim().ToLowerInvariant();
            string pass = _pass.value;
            if (user.Length == 0 || pass.Length == 0) { _message.text = "아이디와 비밀번호를 넣어 주세요"; return; }
            SaveServer();
            _busy = true;
            _go.SetEnabled(false);
            _message.text = _signup ? "가입하는 중…" : "로그인하는 중…";
            StartCoroutine(_signup ? SignupThenLogin(user, pass) : LoginOnly(user, pass));
        }

        System.Collections.IEnumerator SignupThenLogin(string user, string pass)
        {
            bool ok = false;
            yield return AppServerClient.Signup(user, pass, _signupTeacher ? "instructor" : "student", r => { ok = r.Ok; if (!r.Ok) _message.text = r.Error; });
            if (ok) yield return LoginOnly(user, pass);
            else Done();
        }

        System.Collections.IEnumerator LoginOnly(string user, string pass)
        {
            yield return AppServerClient.Login(user, pass, r =>
            {
                if (r.Ok)
                {
                    _pass.SetValueWithoutNotify("");   // 비밀번호는 화면에도 남기지 않는다
                    _message.text = "";
                    SetSignup(false);
                    // 로그인 화면의 수강생 · 강사는 가입할 때만 정해진다. 고른 것과 계정이 다르면 알려 준다
                    AppServerClient.SetRoleChoice(_signupTeacher);   // 역할 없는 예전 계정은 여기서 고른 대로
                    var acc = AppServerClient.IsInstructor;
                    if (acc.HasValue && acc.Value != _signupTeacher) entry?.Toast(acc.Value ? "이 계정은 강사 계정이에요" : "이 계정은 수강생 계정이에요");
                    entry?.ShowScreen("home");
                }
                else _message.text = r.Error;
            });
            Done();
        }

        void Done()
        {
            _busy = false;
            _go.SetEnabled(true);
        }
    }
}
