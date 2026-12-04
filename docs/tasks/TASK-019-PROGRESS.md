# TASK-019 진행 기록

- `task/TASK-019`, 기준 `dev/service` `a8d7858`. 계약 v0.7 변경, 신규 의존성, main 작업, 공개 접속, push 없음.
- `GET /api/admin/ops`는 기존 `Members.AdminFilter`(관리자 세션+CSRF 또는 관리자 키)를 사용하고, 일반 관리자 쓰기 제한과 분리했다. 사용자 행은 SQL `COUNT(*)`로만 읽으며 운영 DTO에는 식별 정보나 경로를 넣지 않는다. `Cache-Control: no-store`.
- **임의 지정:** IP별 고정 60초 창 120요청, 대기열 0. 시작 즉시 및 5초 표본, 120개/최근 10분 링, 최근 실제 경과 시간 기준 델타(첫 표본 0), 처리 단계별 최근 1,024개 nearest-rank 백분위(표본 없으면 0), 거부 사유는 가동 후 누적 횟수. 접수율은 `MarketMetrics`의 접수 주문 기준이다. 기존 계측과 마찬가지로 엔진 도달 전 HTTP 검증·잔고 거부(`InsufficientCash`/`InsufficientShares`)는 포함하지 않는다. 이를 추가하려면 소유 작업 병합 후 고정 사유를 계측하는 연결이 필요하다.
- 집계는 백그라운드에서 한 번 수행하고 요청은 최신 불변 표본을 반환한다. 해시는 시장 루프 읽기 경계에서 저널 세대+순번이 바뀐 경우만 다시 계산한다. 백업은 게시 완료된 표준 이름 ZIP만 세고 파일 수정 시각을 완료 시각으로 사용한다(파일 0이면 null/0/0). 시작 시 생성된 백업과 기존 파일 모두 반영한다.
- **임의 지정(화면):** KST, 바이트 / 2²⁰을 소수 2자리 `MB`, 지연 ms·처리율 소수 2자리, 5초 폴링과 응답 제한, 640/1100px 분기, SVG 색상과 축 스타일. 이전 성공 표본을 남기고 실패 안내에 마지막 성공 시각을 표기한다.

## 변경 파일 및 병합 연결

- `src/Hoga.Server/Program.cs` 최종 줄 **52** `builder.AddOpsDashboard();`, **101** `app.MapOpsDashboard();`만 추가.
- `web/src/App.tsx` 최종 줄 **8** `OpsDashboard` import, **27** `ops` view 타입, **46** 관리자 세션 종료 시 운영 뷰를 시장 뷰로 되돌림, **93** 서버 관리자에게만 운영 탭, **115** 운영 뷰일 때만 `<OpsDashboard source={source} />`를 마운트한다.
- 다른 웨이브 1 소유 파일 변경 **0줄**: `MarketLoop.cs`, `LiveBots.cs`, `MarketProjection.cs`, `MarketHub.cs`, `Accounts/MarketEndpoints.cs`, `web/src/api/**`, 기존 `web/src` 컴포넌트(App 제외), `src/Hoga.Journal/**`, 엔진. `OpsMarketRead.cs`에서 partial `MarketLoop`의 읽기 전용 `ReadOpsMarket`만 추가. 웨이브 1 통합 때 `Generation`, `_seq`, `_engine`, `_ledger`, `_path`, `_round`, `_restored`, `Read` 변경 여부만 확인.
- 기존 비웨이브 파일: `Operations/MarketMetrics.cs`(partial 및 잠금 안 단계별 지연 표본 추가), `Operations/BackupService.cs`(partial 선언만).
- 신규: `Operations/OpsDashboardRegistration.cs`, `OpsSampler.cs`, `OpsMetrics.cs`, `OpsMarketRead.cs`, `OpsBackupRead.cs`; `tests/Hoga.Server.Tests/OpsDashboardTests.cs`; `web/src/OpsDashboard.tsx`, `OpsDashboard.css`, `OpsDashboard.test.tsx`; 이 문서.
- TASK-018 연결: `OpsDashboardRegistration.AddOpsDashboard()`의 `IOpsDemoState` 기본 등록(`ConfiguredOpsDemoState`)을 런타임 배속과 현재 참가자 수를 동시에 반환하는 어댑터로 교체한다. 지금은 `IOptions<MarketOptions>.Value.Speed`, 가상 참가자 0을 읽는다.

## 직접 실행

- `dotnet restore HogaExchange.slnx --ignore-failed-sources -p:NuGetAudit=false`, `dotnet build HogaExchange.slnx -warnaserror --no-restore --disable-build-servers -m:1`: 경고 0/오류 0. `dotnet test HogaExchange.slnx --no-build --no-restore --disable-build-servers -m:1`: **209개**(Engine 103, Journal 34, Bots 14, Server 58; 신규 5개). 계약 키 목록, 비율·백분위, 링 상한/순서, 관리자 세션·CSRF·키, 별도 120 제한, 이메일·닉네임·요청 IP 미포함 확인.
- 매 npm 명령 전 지시된 두 환경 변수 설정. `npm ci --offline --no-audit --no-fund`, `npm run lint`, `npm test -- --run` **84개**(신규 3개), 서버 모드 `VITE_USE_MOCK=false npm run build` 통과. 기존 SignalR의 Rollup PURE 주석 경고 2건 및 npm 설치 도구 안내는 남음.
- 로컬 Development `127.0.0.1:5297`에서 `--urls=http://127.0.0.1:5297`로 설정, 저장소 밖 임시 데이터에만 기록. 관리자 키 200/익명 401/일반 회원 403, 주문 접수 2·체결 1·`OffTick` 거부 1·백업 1개 및 다음 5초 표본 확인. 종료하고 임시 데이터 정리.
- 실제 브라우저 1440/390 시각 검수, 고부하 장기 벤치마크, 웨이브 1·TASK-018 병합 상태는 **미검증**. CSS 반응형 구현과 운영 탭 노출·폴링·오류·표시 형식은 자동 테스트에 포함.

### `/api/admin/ops` 실응답 발췌

```json
{
  "atUtc": "2026-12-04T07:45:20.6340818+00:00", "uptimeSeconds": 20, "speed": 10,
  "market": {"seq": 3, "stateHash": "5b01e2fd33b6e94c71b68aee8d9df68b902a61b6e22afc0deae97c7f394d1393", "ledgerHash": "43d720bfcecd626eaecd4f3c5106302a4082bb6f0c547ae78e6eac7faa3b0e1e", "round": "2026-12-04", "journalBytes": 950, "restoredFromJournal": false},
  "rates": {"ordersPerSec": 0.3997785466718566, "tradesPerSec": 0.1998892733359283, "rejectsPerSec": 0.1998892733359283},
  "rejects": {"OffTick": 1},
  "latencyMs": {"journal": {"p50": 1.2969, "p95": 5.2858, "p99": 5.2858}, "engine": {"p50": 2.1790999999999996, "p95": 2.4135, "p99": 2.4135}},
  "queueLength": 0, "connections": 0, "members": 2, "demoParticipants": 0, "memoryBytes": 126353408,
  "backup": {"lastCompletedAtUtc": "2026-12-04T07:45:00.6330718Z", "files": 1, "lastBytes": 4655},
  "history": [{"atUtc": "2026-12-04T07:45:20.6340818+00:00", "ordersPerSec": 0.3997785466718566, "tradesPerSec": 0.1998892733359283, "journalP99Ms": 5.2858, "memoryBytes": 126353408, "connections": 0}]
}
```
