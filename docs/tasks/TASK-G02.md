# TASK-G02: 시즌 집계·등급·시즌 API (계약 v0.8)

- 브랜치: `task/TASK-G02` (기준 `dev/game`, G01 병합 후)
- 담당: 구현 에이전트 (Codex)
- 선행 문서: `AGENTS.md`, `REVIEW_GUIDE.md`, `docs/game/GAME_DESIGN.md`(3·4·5·9·12장), `docs/adr/0006-hoga-war-game.md`, `docs/reviews/REVIEW-G01.md`, `docs/api/CONTRACT.md`(랭킹 절)
- 배경: 사용자 지시(2026-12-09)로 G02~G06을 웨이브 1 병합 전에 진행한다. 충돌은 G00에서 메인이 정리하므로 **웨이브 1 소유 파일은 아래 허용 범위의 최소 수정만** 한다.

## 수정 허용 경로
- 새 파일 `src/Hoga.Server/Game/*.cs` (예: `Seasons.cs`, `Tiers.cs`, `SeasonBoard.cs`, `SeasonEndpoints.cs`)
- `src/Hoga.Server/Auth/MarketDb.cs`, 새 마이그레이션 `src/Hoga.Server/Auth/Migrations/SeasonResults.cs` (`[Migration("20261209000100_SeasonResults")]`, 기존처럼 SQL 직접 작성)
- `src/Hoga.Server/Accounts/AccountMarket.cs`: `SaveRound` 커밋 성공 직후 시즌 갱신 호출 1~3줄, `Withdraw`의 닉네임 익명화에 `SeasonResult` 추가. `MarketLoop` 생성자는 바꾸지 말고 `scopes`로 싱글턴을 꺼낸다
- `src/Hoga.Server/Ranking/AccountEndpoints.cs`: 랭킹 응답에 필드 **추가만**
- `src/Hoga.Server/Program.cs`: 서비스 등록 1줄, `MapSeasons()` 1줄만
- `src/Hoga.Server/appsettings*.json`: `Game:SeasonStartRound` 키 추가(값 비움)
- `tests/Hoga.Server.Tests/` 새 파일. G01이 만든 `RoundCloseTests.cs`의 응답 필드 목록 단언은 새 필드에 맞게 고쳐도 된다
- `docs/api/CONTRACT.md`: 새 절 "게임 API (v0.8)"과 변경 이력 한 줄, 랭킹 절에 추가 필드 표기. 기존 필드 의미는 바꾸지 않는다
- `docs/tasks/TASK-G02-PROGRESS.md`

**수정 금지**: `MarketLoop.cs`, `MarketProjection.cs`, `LiveBots.cs`, `MarketHub.cs`, `Accounts/MarketEndpoints.cs`, `src/Hoga.Engine`, `src/Hoga.Journal`, `web/`.

## 규칙 (GAME_DESIGN 4·5장, 수치는 임의 지정이라 상수 한곳에 모으고 주석)

1. **시즌 = ISO 주.** 라운드 날짜(`YYYY-MM-DD`, `RoundResult.Round`)를 `System.Globalization.ISOWeek`로 바꿔 시즌 ID `YYYY-Www`(예 `2026-W50`, 두 자리). 시작 라운드는 그 주 월요일, 끝 라운드는 일요일.
2. **시즌 시작 설정** `Game:SeasonStartRound`(`YYYY-MM-DD`). 그보다 이른 라운드는 시즌에 넣지 않는다. 비어 있으면 모든 라운드를 넣는다(로컬 개발용). 형식이 틀리면 시작 실패(ValidateOnStart).
3. **시즌 참가 라운드**: `RoundEntry.TradeCount > 0`이고, 회원이 지금 DB에 있고 `IsDemo == false`이고 `MarketLoop.IsDemoOwner(id) == false`. 지금 생 세대(`MarketLoop.Ranking()`의 Generation)는 제외(아직 안 끝난 라운드).
4. **같은 날짜 여러 결과**(관리자 수동 초기화): 회원별로 그 날짜의 `RoundPoints + RankBonus` 최대값 하나만.
5. **시즌 점수** = 날짜별 점수 중 상위 5개 합. `rounds` = 참가한 날짜 수, `bestRound` = 날짜별 최고 점수.
6. **순위**: 점수 내림차순 → `rounds` 오름차순 → `bestRound` 내림차순 → 그 시즌 첫 참가 라운드의 `EndedAtUtc` 이른 순 → MemberId 서수.
7. **등급**(시즌 점수, 코드/이름): `coin` 동전주 0~49, `small` 소형주 50~129, `mid` 중형주 130~229, `large` 대형주 230~329, `blueChip` 우량주 330~429, `leader` 대장주 430+. `nextTierAt` = 다음 등급 하한, 최고 등급이면 null.
8. **시즌 확정**: 끝 라운드 날짜가 지금 생 라운드 날짜보다 이른 시즌 중 `SeasonResult`가 없는 것을 계산해 저장(닉네임은 그때 값). 라운드 저장 성공 직후와 서버 시작 때 실행. 실패하면 경고 로그만 남기고 다음 기회에 다시 한다(라운드 저장을 실패로 만들지 않는다). 같은 시즌을 두 번 저장하지 않는다(PK `Season, MemberId`).
9. **진행 중 시즌 캐시**: `SeasonBoard` 싱글턴이 현재 시즌 순위를 메모리에 둔다. 라운드 저장 성공 때 무효화, 다음 읽기 때 다시 계산(동시 읽기에 한 번만 계산). 요청마다 전체 재계산 금지. 시장 루프 안에서는 무효화만 하고 DB 계산은 루프 밖에서.
10. 정수만. `double`/`float`/`decimal` 금지.

## 데이터
- 새 테이블 `SeasonResults(Season TEXT, MemberId TEXT, Nickname TEXT, Points INTEGER, Rounds INTEGER, BestRound INTEGER, Rank INTEGER, Tier TEXT, EndedAtUtc TEXT)`, PK `(Season, MemberId)`, 인덱스 `(Season, Rank)`. 회원 삭제 FK는 걸지 않는다(탈퇴 때 닉네임만 `Members.DeletedNickname`로 바꾸고 `MemberId`는 남김. RoundEntry와 같은 방식).
- 응답에서 탈퇴 회원은 진행 중 시즌에선 빠지고(3번), 지난 시즌에선 익명 닉네임으로 남는다.

## API (모두 GET, 이메일·MemberId는 내보내지 않음)
- `GET /api/seasons/current` → `{ season, startsRound, endsRound, updatedAtUtc, entries: [{ rank, nickname, points, rounds, bestRound, tier }], me: { rank, points, rounds, bestRound, tier, nextTierAt } | null }` 상위 50. `me`는 로그인 + 참가했을 때만.
- `GET /api/seasons/{season}` → 지난 시즌(확정본) 같은 형식(`updatedAtUtc` = 확정 시각), 형식 틀림·없음은 404 `{ error: "NotFound" }`(기존 `Members.Error` 사용).
- `GET /api/seasons` → `["2026-W50", …]` 확정된 시즌 최신순 최대 30.
- `GET /api/me/summary` (로그인 필요, 아니면 401) → `{ season, tier, seasonPoints, seasonRank|null, nextTierAt|null, lastRound: { round, rank, returnBp, roundPoints, rankBonus, tierBefore, tierAfter } | null }`. `lastRound`는 가장 최근에 끝난 라운드(생 세대 제외, `EndedAtUtc` 최신)에 내 기록이 있을 때만. `tierBefore/After`는 그 라운드가 속한 시즌에서 그 날짜를 빼고/넣고 계산한 등급(어제 결과 카드의 등급 변화).
- 랭킹 응답 추가 필드: `GET /api/ranking`의 entries·me에 `roundPoints`, `rankBonus` = **예상 점수**(지금 순위로 `RoundScoring.Calculate`, 참가 자격은 G01과 같음). `GET /api/ranking/{round}`에는 저장된 값. 기존 필드는 그대로.

## 테스트 (새 파일)
- 시즌 ID·주 경계: 2026-12-28(월)~2027-01-03(일)이 `2026-W53`, 연말·연초 ISO 주, 일요일→월요일 넘어갈 때 시즌 바뀜
- 집계: 상위 5개 합(7라운드 참가), 같은 날짜 2결과면 최대값, 시연·탈퇴·체결 0 제외, `SeasonStartRound` 이전 제외, 생 세대 제외, 동률 규칙 4단계
- 등급 경계: 49/50, 129/130, 229/230, 329/330, 429/430, `nextTierAt`
- 확정: 주가 바뀐 뒤 라운드 저장 → `SeasonResults` 저장, 두 번 실행해도 한 번, 확정 실패해도 라운드 저장은 성공, 탈퇴 시 지난 시즌 닉네임 익명화
- API: 4개 엔드포인트 응답 필드 목록 단언, 로그인 없이 `me` null, `/api/me/summary` 401, 이메일·MemberId 미노출, 없는 시즌 404, 랭킹 예상 점수
- 캐시: 라운드 저장 전후로 `current`가 갱신되고, 저장 없이 두 번 읽으면 DB 집계가 한 번만 일어남(카운터 등 테스트용 훅 허용)
- 기존 테스트 전부 통과 유지(현재 .NET 239개)

## 완료 조건
1. `dotnet build HogaExchange.slnx -warnaserror` 성공 (`C:\Program Files\dotnet\dotnet.exe`)
2. `dotnet test HogaExchange.slnx` 통과(프로젝트별 수 보고)
3. `git diff --stat dev/game...HEAD`가 허용 경로 안
4. 엔진·저널·웹 변경 0, 새 코드에 `double`/`float`/`decimal` 0
5. 의미 단위 커밋(`feat:`/`test:`/`docs:` + 한국어), **push 안 함**
6. `docs/tasks/TASK-G02-PROGRESS.md`에 결정, 실행한 명령과 실제 출력 요약, 미검증 항목, 제안
