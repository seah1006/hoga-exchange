# 새 세션 시작 안내 (호가전쟁, 2026-12-08 작성)

> 새 에이전트 세션은 이 문서부터 읽는다. 비밀값(관리자 키, 계정 비밀번호)은 여기 없다. 계정 비밀번호는 사용자의 Aside Vault, 관리자 키는 서버 `~/hoga/.env`에만 있다.

## 1. 먼저 읽을 문서 (순서대로)

1. `AGENTS.md`, `REVIEW_GUIDE.md`: 작업 규칙과 리뷰 기준
2. `docs/HANDOFF.md`: 특히 10절(12/07 서비스 버전 배포), 11절(12/08 메모리 응급 조치)
3. `docs/adr/0006-hoga-war-game.md`: 호가전쟁 결정
4. `docs/game/GAME_DESIGN.md`: 게임 기획 v0.1(점수·시즌·등급·API 초안·작업 분할)
5. `docs/adr/0005-accounts-and-rounds.md`: 회원·계좌·라운드 구조(게임이 그 위에 올라감)
6. `docs/api/CONTRACT.md`: 현재 v0.7.2. 게임 API는 v0.8에서 추가만

## 2. 지금 상태 (2026-12-08 밤 기준)

| 항목 | 상태 |
|---|---|
| 브랜치 | `dev/game` = 기획 문서 커밋(origin/main `31d8262` 위). CI 성공 |
| `main`, `dev/service` | `31d8262` (12/08 메모리 조치 기록까지) |
| 발표 버전 | 태그 `presentation-v1`. 12/10 발표 |
| 공개 서버 | 이미지 `hoga-exchange:be6ba2d-20261207050406670`, healthz 200, 메모리 한도 256MiB, 힙 176MiB |
| 게임 구현 | **G01~G06 완료(12/09 새벽, 사용자 지시로 웨이브 1 전에 진행, `dev/game`에만, 배포 안 함)**: 라운드 점수·마감 VWAP, 시즌·등급·API(계약 v0.8), 호가전쟁 화면, 업적·내 기록(v0.8.1), 오늘의 장세·장중 뉴스(v0.8.2, `Game:Moods` 기본 꺼짐), 처음 안내·모바일. 리뷰 `docs/reviews/REVIEW-G01.md`, `REVIEW-G02-G03.md`, `REVIEW-G04-G05.md`, `REVIEW-G06.md`. G07(종목 여러 개)은 별도 ADR 후보라 안 함 |
| 학교 PC 웨이브 1 | TASK-014(시장 루프), TASK-015(주문 멱등 키), TASK-003C(저널), TASK-016W(화면) 브랜치 **미push** |
| 테스트 | main: .NET 218개, 화면 87개 / dev/game: .NET 290개, 화면 137개, 빌드 경고 0 |

## 3. 순서 (지키기)

1. **12/10 발표 전에는 코드를 바꾸지 않는다.** 발표 버전과 공개 서버 안정이 먼저.
2. 발표 뒤 학교 PC에서 웨이브 1 브랜치를 push → **TASK-G00**: 웨이브 1을 `dev/service`에 병합하고 `dev/game`을 그 위로 rebase. 게임 작업이 `MarketLoop.cs`·`Accounts/MarketEndpoints.cs`·`web/src/`를 같이 건드리므로 순서를 바꾸면 충돌이 커진다.
3. 공개 서버 `.env`의 `HOGA_DEMO_TOOLS=false`로 바꿔 재기동(시연 기능 끄기).
4. **메모리 근본 수정**(앱 메모리가 그날 거래량에 비례해 늘고 05:00 초기화로만 줄어듦, 30배속에서 분당 약 9MiB). G05(장세·뉴스)보다 먼저.
5. (12/09 갱신) G01~G06은 이미 `dev/game`에 있다. G00 때 웨이브 1과의 충돌이 `MarketLoop.cs`·`web/src/App.tsx`·`serverMarketSource.ts`·`contract.ts`에서 생길 수 있다. G00 뒤 전체 테스트와 로컬 화면 확인을 다시 한다.
6. 게임 배포 때 `Game:SeasonStartRound`를 배포 다음 라운드 날짜로 설정(첫 시즌 = G03 배포 즉시). `Game:Moods`는 4번 메모리 수정과 같은 조건 한 라운드 비교 뒤에 켠다.

## 4. G01 전 결정 (2026-12-08 밤 사용자 답)

- 마감 평가 가격: 마감 전 10분 VWAP / 시즌: **1주**(ISO 주, 상위 5라운드 합, 등급 기준점 1/3 축소는 임의 지정) / 첫 시즌: **G03 배포 즉시** / 닉네임 변경: 시즌 1 불가 / 점수·등급 수치: 지금 값으로 시작
- 공개 서버: **헬스체크 유예 20초 → 2분을 12/09에 적용** 승인, **시연 직전 시장 초기화** 승인
- 자세한 내용은 `GAME_DESIGN.md` 3.1·4·5·12절. G01 구현 시작은 사용자 승인 뒤.

(이전 질문 목록, 기록용)

1. 마감 평가 가격: **마감 전 10분 VWAP(추천)** / 최근 체결가 유지 / 종가 단일가(엔진 변경이라 3단계 후보)
2. 시즌 길이: 한 달(추천) / 2주 / 1주
3. 첫 시즌 시작일: 예) 2027-01-01 라운드
4. 닉네임 변경 허용 여부
5. (공개 서버) 시연 직전 "시장 초기화" 실행 여부, 헬스체크 유예 20초 → 2분 수정 승인(재시작 1회, 약 50초 중단)

## 5. 일하는 방식 (지난 세션과 동일)

- 메인(Claude): 지시서 작성, 검증, 리뷰 병합, push, 배포. 구현은 Codex 서브에이전트에 `docs/tasks/TASK-Gxx.md` 지시서로 맡긴다(수정 허용 경로 명시).
- 병합 전 두 단계 리뷰: 1단계 Claude Sonnet, 2단계 다른 모델(GPT). 결과는 `docs/reviews/REVIEW-Gxx.md`.
- 서브에이전트 보고는 그대로 믿지 않는다. 테스트와 화면을 메인이 다시 확인한다.
- 엔진(`src/Hoga.Engine`)·저널 형식 변경 금지. 가격·점수 계산은 정수만.
- 사용자가 정하지 않은 수치는 문서와 답변에 "임의 지정" 표시.
- 묻고 할 것: 공개 DB 삭제·초기화, force push, 비용 발생, 팀 공유 계약 변경, 요청 범위 밖 작업.
- 토큰 절약: 서브에이전트는 한 번에 1~2개만, 지시서에 필요한 파일 경로를 적어 넓은 탐색을 줄인다.

## 6. 환경

- 집 PC: .NET SDK 10.0.404(`C:\Program Files\dotnet\dotnet.exe`), Node 26.5.0. npm 실행 전 `$env:npm_config_script_shell=(Get-Command pwsh).Source; $env:NODE_OPTIONS='--no-experimental-webstorage'`.
- **로컬 테스트 환경**: `C:\Users\my\hoga-test`(저장소 밖). `테스트 서버 켜기.cmd` 더블클릭 → http://localhost:5290 (관리자), http://127.0.0.1:5290 (시연 계정, 주소를 달리해 로그인 쿠키 분리). 새 빌드 반영은 `setup.ps1`, 데이터 비우기는 서버 끈 뒤 `reset-data.ps1`. 계정 정보는 그 폴더 `secrets\`.
- 공개 서버 접속·재기동·배포 명령은 `docs/HANDOFF.md` 10~11절. SSH는 PowerShell 인용 문제가 잦아 명령을 bash 스크립트로 넘긴다.
- 공개 URL: https://hoga-158-180-72-47.sslip.io (같은 서버에 골목장부 https://sss-158-180-72-47.sslip.io, Caddy 설정은 골목장부 저장소 `deploy/Caddyfile`이 함께 관리).
