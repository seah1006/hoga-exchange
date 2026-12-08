# TASK-G01: 라운드 점수(RP)와 마감 평가 가격(VWAP)

- 브랜치: `task/TASK-G01` (기준 `dev/game`)
- 담당: 구현 에이전트 (Codex)
- 선행 문서: `AGENTS.md`, `REVIEW_GUIDE.md`, `docs/game/GAME_DESIGN.md`(3장, 3.1, 9장, 12장), `docs/adr/0006-hoga-war-game.md`, `docs/adr/0005-accounts-and-rounds.md`(6항)
- 배경: 사용자 결정(2026-12-08)으로 웨이브 1(TASK-014·015·003C·016W) 병합 전에 시작한다. 그래서 **웨이브 1 소유 파일은 건드리지 않는다.**

## 수정 허용 경로
- 새 파일 `src/Hoga.Server/Game/RoundScoring.cs`, `src/Hoga.Server/Game/ClosingPriceWindow.cs` (이름은 바꿔도 되지만 `Game/` 폴더 안)
- `src/Hoga.Server/Accounts/AccountLedger.cs`
- `src/Hoga.Server/Accounts/AccountMarket.cs` (`SaveRound`와 그 보조 코드만)
- `src/Hoga.Server/Auth/MarketDb.cs`
- 새 마이그레이션 `src/Hoga.Server/Auth/Migrations/RoundPoints.cs` (`[Migration("20261208000100_RoundPoints")]`, 기존 마이그레이션처럼 SQL 직접 작성)
- `src/Hoga.Server/Ranking/AccountEndpoints.cs` (생성자 인자 맞추기만. **응답 JSON은 바꾸지 않는다**)
- `tests/Hoga.Server.Tests/` 안의 **새 파일**만 (예: `RoundScoringTests.cs`, `RoundCloseTests.cs`). `MarketTests.cs`의 `MarketFactory` 등 기존 도우미는 재사용하되 기존 파일은 고치지 않는다(필요하면 보고에 제안)
- `docs/tasks/TASK-G01-PROGRESS.md`

**수정 금지**: `MarketLoop.cs`, `MarketProjection.cs`, `LiveBots.cs`, `MarketHub.cs`(TASK-014 소유), `Program.cs`, `Accounts/MarketEndpoints.cs`(TASK-015), `src/Hoga.Engine`, `src/Hoga.Journal`(TASK-003C·엔진 불변), `web/`, `docs/api/CONTRACT.md`(메인이 고친다). 꼭 필요하면 멈추고 보고에 "제안"으로.

## 할 일

### 1. 마감 평가 가격 (VWAP)
- `ClosingPriceWindow`: 시장 전체 체결(봇 포함)을 `(logicalTimeMs, price, quantity)`로 받아 최근 `WindowMs = 600_000`(10분, 임의 지정) 안의 것만 보관한다. 지금까지 본 가장 큰 시각보다 `WindowMs` 넘게 오래된 항목은 앞에서 버린다(메모리 상한: 창 안의 체결 수에 비례, 라운드 길이와 무관해야 함).
- `Vwap(long closeLogicalMs, long fallbackPrice)`: `closeLogicalMs - WindowMs <= t <= closeLogicalMs`인 체결로 `Σ(price×qty) ÷ Σqty`. 합은 `Int128`, 나눗셈은 정수(0 쪽 버림), 결과 `long`. 창 안 체결이 없으면 `fallbackPrice`.
- 체결 시각은 지금 `AccountLedger.Apply`/`MarketProjection`과 같은 규칙: `trade.HasAggressor ? command.LogicalTimeMs : auction.AtMs`.
- **공급 경로**: `MarketLoop.cs`를 고치지 않기 위해, 이미 처리·재생 양쪽에서 유일하게 호출되는 `AccountLedger.Apply`가 모든 `Trade` 이벤트를 창에 넣는다. 라운드가 바뀌면 원장이 새로 만들어지므로 창도 함께 초기화된다. 이 결정과 단점(원장이 시장 전체 체결도 안다)을 PROGRESS에 적는다.
- `double`/`float`/`decimal` 금지.

### 2. 회원별 체결 수
- `AccountLedger`의 회원 잔고에 라운드 체결 수(`Settle` 한 번 = 1건)를 센다. 기존 `Trades` 큐는 200개 상한이라 그걸 세면 안 된다.
- `RankCandidate`에 `TradeCount`를 추가(기존 호출부 호환). `Standings(price)` 정렬 규칙은 그대로(수익률 내림차순 → 첫 주문 순번).
- `Hash()`에 체결 수를 포함해 재생·크래시 복구 비교가 이 값까지 덮게 한다. 단, 테스트에 **고정 원장 해시 기대값**이 있어서 바뀌게 되면 기대값을 고치지 말고 멈추고 보고.

### 3. 라운드 점수 (`RoundScoring`, 순수 함수)
- 참가자: `TradeCount > 0`이고 시연 계정이 아님. 시연 계정 = `MarketLoop.IsDemoOwner(id)`(가상 참가자) **또는** DB `Member.IsDemo == true`. 봇은 원장에 없다.
- 기본 점수: 참가자면 `RoundPoints = 20 + clamp(ReturnBp / 20, -20, 80)` (C# 정수 나눗셈, 0~100). 비참가자는 0.
- 순위 보너스: **참가자만 모은 순서**(저장 순위와 같은 정렬)에서 참가자 수가 5명 이상일 때 1·2·3위에 15·10·5, 그 밖 0 (임의 지정). 비참가자는 참가자 수에도 세지 않는다.
- 상수는 한곳에 모으고 `(임의 지정)` 주석.

### 4. 라운드 저장 (`SaveRound`)
- 마감 시각 `closeLogicalMs = LogicalNow()`(partial 클래스라 접근 가능), 평가 가격 `valuationPrice = window.Vwap(closeLogicalMs, _engine.DynamicReferencePrice)`.
- `_ledger.Standings(valuationPrice)`로 순위·수익률·평가액을 확정해 저장(마감 확정 순위는 VWAP 기준). 실시간 랭킹(`RefreshRanking`)은 지금처럼 최근 체결가 그대로.
- `RoundEntry`에 `TradeCount`(int), `RoundPoints`(int), `RankBonus`(int) 추가. `RoundResult`에 `ValuationPrice`(long) 추가(같은 라운드에서 모두 같으므로 기획서 9장의 "RoundEntry에 기록"을 라운드 단위로 옮김. 메인 결정).
- DB `IsDemo` 회원 목록은 이미 닉네임을 읽는 쿼리와 함께 가져온다(쿼리 한 번 더 늘리지 않게).

### 5. 마이그레이션
- `RoundEntry`에 세 칸, `Rounds`에 `ValuationPrice`를 `INTEGER NOT NULL DEFAULT 0`으로 추가. `Down`은 `DROP COLUMN`.
- 기존 DB(이전 마이그레이션까지 적용 + 라운드 행 있음)에서 시작해도 서버가 뜨고 기존 행이 0으로 읽히는지 테스트.

## 테스트 (새 파일)
- `RoundScoring` 경계: ReturnBp −401, −400, −21, −19, 0, 19, 20, 1600, 1601 / 참가자 4명(보너스 없음)·5명(있음) / 체결 0건·시연 계정은 점수 0이고 참가자 수에서 빠짐 / 동률 정렬이 저장 순위와 같음
- `ClosingPriceWindow`: 창 비었을 때 대체 가격, 경계 시각 포함(정확히 `close − 600000`), 창 밖 제외, 단일가(체결 시각이 명령 시각보다 이른 경우) 포함, 상한가·큰 수량에서 오버플로 없음, 정수 버림, 오래된 항목이 버려져 보관 수가 늘지 않음
- 원장: 체결 수가 재생(복원) 뒤에도 같음, 크래시 복구 해시 비교 통과
- 통합: 회원 체결 뒤 일일 초기화(기존 `DailyResetUsesSeoulWallClockAndRunsOnlyOnce` 패턴) → SQLite의 `RoundEntry` 점수·체결 수, `Rounds.ValuationPrice`가 기대값. 마감 직전 큰 매수로 최근 체결가를 올려도 저장 평가액이 VWAP 기준인지 확인
- 기존 테스트 전부 통과 유지(현재 .NET 218개)

## 완료 조건
1. `dotnet build HogaExchange.slnx -warnaserror` 성공 (`C:\Program Files\dotnet\dotnet.exe`)
2. `dotnet test HogaExchange.slnx` 통과(프로젝트별 수 보고)
3. `git diff --stat dev/game...HEAD`가 수정 허용 경로 안
4. 엔진·저널 변경 0, 새 코드에 `double`/`float`/`decimal` 0
5. 의미 단위 커밋(`feat:`/`test:` + 한국어), **push 안 함**
6. `docs/tasks/TASK-G01-PROGRESS.md`에 결정, 실행한 명령과 실제 출력 요약, 미검증 항목, 제안
