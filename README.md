# 사용량 위젯

Claude, Codex 등 LLM의 사용 한도가 얼마나 남았는지 바탕화면에 보여주는 윈도우 위젯.

## 설치

[최신 릴리스](https://github.com/hsnho1986/usage-widget/releases/latest)에서 `UsageWidget-Setup.exe`를 받아 실행한다. 현재 사용자에게만 설치하며 관리자 권한이 필요 없다.
제거는 윈도우 설정의 **앱 > 설치된 앱 > 사용량 위젯**에서 한다.

서명 인증서가 없는 프로그램이라, 인터넷에서 받으면 윈도우가 "PC를 보호했습니다" 창을 띄울 수 있다.

## 사용법

- 바탕화면에만 있고 다른 프로그램 위로 나오지 않는다. `Win+D`를 누르면 보인다.
- 오른쪽 위 톱니바퀴: 새로고침, 표시할 LLM, 배경 투명도, 바탕화면에 표시, 작업 표시줄에 표시, 윈도우 시작 시 실행, 업데이트 확인, 종료. 트레이 아이콘이나 작업 표시줄 표시를 오른쪽 클릭해도 같은 메뉴가 나온다.
- 바탕화면과 작업 표시줄 중 하나에는 항상 표시된다. 하나만 켜져 있으면 그것은 끌 수 없다.
- `표시할 LLM` 목록 오른쪽에 로그인 상태(`Logged in`, `Logged out`, `Not installed`)가 나온다. API 키를 쓰는 서비스는 키가 맞으면 `Logged in`이다.
- 더블클릭한 뒤 끌어서 옮긴다. 위치는 저장된다.
- 작업 표시줄에는 알림 영역 바로 왼쪽에 서비스별 마크와 막대가 나온다. 위 막대가 5시간, 아래 막대가 주간 한도다. 선택한 순서대로 한 구역에 세 개까지 쌓이고, 넘치면 오른쪽에 새 구역이 생긴다. 마우스를 올리면 자세한 수치가 나온다.
- 막대와 숫자는 **남은** 비율이다. 20% 이하는 주황, 10% 이하는 빨강으로 바뀐다.
- 예정보다 먼저 사용량이 줄면 "깜짝 초기화되었어요!"와 시각을 하루 동안 보여준다. 업체가 알려 주는 정보가 아니라 직전 조회와 비교한 추정이다.
- 초기화권 개수는 Codex만 나온다. Claude에도 초기화권이 있지만 Claude Code의 조회 기능이 개수를 알려 주지 않아, 공식 사용량 페이지로 가는 링크를 대신 보여준다.

## 지원하는 LLM

| 서비스 | 한도 | 필요한 것 | 조회 방법 |
|---|---|---|---|
| Claude / Claude Code | 5시간, 주간 | 위젯에서 한 번 로그인 | Claude Code CLI `get_usage` |
| ChatGPT / Codex | 5시간, 주간, 초기화권 개수 | Codex 로그인 | `codex app-server` `account/rateLimits/read` |
| Gemini / Antigravity | 5시간, 주간 | Antigravity CLI 1.5.22 이상 | `agy usage --json` |
| Grok / Grok Build | 주간 | Grok Build CLI | `grok usage --json` |
| GitHub Copilot | 월간 | Copilot CLI | `account.getQuota` |
| GLM / Z.ai | 5시간, 주간 | Coding Plan API 키 | `api.z.ai` (비공식) |
| Kimi / Kimi Code | 5시간, 주간, 월간 | Kimi Code API 키 | `api.kimi.com` (비공식) |
| MiniMax | 5시간, 주간 | M Plan API 키 | `api.minimax.io` |

모델을 호출하지 않으므로 조회해도 한도가 줄지 않는다. Claude와 Codex는 2분마다, 나머지는 5분마다 조회한다.
이 PC에서 Codex를 쓰는 중이면 15초, Claude를 쓰는 중이면 1분 간격으로 당긴다.

## 개인정보

- 이 프로그램에는 서버가 없다. 로그인 정보, API 키, 사용량을 개발자나 제3자에게 보내지 않는다.
- 로그인은 각 회사의 공식 화면에서 하고, 로그인 정보는 그 회사의 CLI가 이 PC에 저장한다. 위젯은 읽지 않는다.
- API 키는 윈도우 계정으로 암호화해 이 PC에만 저장하고, 한도를 물을 때 그 회사 서버로만 보낸다.
- Claude와 Codex를 쓰는 중인지는 대화 기록 파일의 크기로만 판단하고 내용은 읽지 않는다.
- 위젯이 그 밖에 접속하는 곳은 업데이트를 확인하는 깃허브뿐이다.

설정은 `%USERPROFILE%\.usage-widget`에 있다.
CLI를 자동으로 찾지 못하면 `settings.json`의 `Paths`에 `"codex": "C:\\...\\codex.exe"`처럼 적는다.

## 빌드

윈도우에 내장된 C# 컴파일러를 쓰므로 설치할 것이 없다.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
powershell -ExecutionPolicy Bypass -File tests\run.ps1
```

## 새 버전 배포

설치된 위젯은 켤 때와 6시간마다 `release.json`의 `repo`에 적힌 깃허브 저장소의 최신 릴리스를 확인하고,
새 버전이면 스스로 교체한 뒤 다시 켜진다.

1. 코드를 고치고 `release.json`의 `version`을 올린다.
2. `main` 브랜치에 올린다.

나머지는 깃허브 Actions가 한다. 빌드와 시험을 거쳐 서명하고 릴리스를 만든다. 버전을 올리지 않으면 시험만 하고 배포하지 않는다.
어느 컴퓨터에서 작업해도 되고, 그 컴퓨터에 서명 키가 없어도 된다.

서명 키는 저장소의 **Settings > Secrets and variables > Actions**에 `SIGNING_KEY`로 넣어 둔다. 깃허브에서는 다시 꺼내 볼 수 없으므로
원본 `%USERPROFILE%\.usage-widget-release\signing-key.xml`을 따로 백업한다. 잃어버리면 이미 설치된 위젯에 업데이트를 보낼 수 없다.

## 출처

서비스 마크는 [Lobe Icons](https://github.com/lobehub/lobe-icons)(MIT)에서 가져왔으며 각 상표의 권리는 해당 회사에 있다.
일부 응답 형식은 [CodexBar](https://github.com/steipete/CodexBar)(MIT)의 문서를 참고했다.
