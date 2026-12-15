# 개발 문서

## 조회 방법

| 서비스 | 방법 |
|---|---|
| Claude | Claude Code CLI `get_usage` |
| Codex | `codex app-server` `account/rateLimits/read` |
| Gemini | `agy usage --json` (Antigravity CLI 1.5.22 이상) |
| Grok | `grok usage --json` |
| GitHub Copilot | `account.getQuota` |
| GLM | `api.z.ai` (비공식) |
| Kimi | `api.kimi.com` (비공식) |
| MiniMax | `api.minimax.io` |

모델을 호출하지 않는다. Claude와 Codex는 2분마다, 나머지는 5분마다 조회한다.
이 PC에서 Codex를 쓰는 중이면 15초, Claude를 쓰는 중이면 1분 간격으로 당긴다.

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
