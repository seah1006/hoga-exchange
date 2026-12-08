# TASK-G04: 업적과 내 기록

- 브랜치: `task/TASK-G04` (기준 `dev/game` G03 병합 뒤), 작업 폴더 `C:\Users\my\dev\hoga-exchange`
- 담당: 구현 에이전트 (Codex)
- 선행 문서: `AGENTS.md`, `REVIEW_GUIDE.md`, `docs/game/GAME_DESIGN.md`(6·8·9장), `docs/tasks/TASK-G02.md`, `docs/tasks/TASK-G03.md`와 두 PROGRESS, `docs/api/CONTRACT.md`(게임 API v0.8)
- 배경: 사용자 지시(2026-12-09)로 웨이브 1 병합 전에 진행. G05(장세·뉴스)가 다른 작업 폴더에서 동시에 진행되므로 **`LiveBots.cs`, `MarketLoop.cs`, `MarketHub.cs`, `web/src/MarketPanels.tsx`는 건드리지 않는다.**

## 수정 허용 경로
- 서버: 새 파일 `src/Hoga.Server/Game/Achievement*.cs`, `MeEndpoints.cs` 등 `Game/` 안, `Accounts/AccountLedger.cs`(회원별 업적 신호), `Accounts/AccountMarket.cs`(`SaveRound`에서 업적 저장), `Auth/MarketDb.cs`, 새 마이그레이션 `Auth/Migrations/Achievements.cs`(`20261209000200_Achievements`), `Program.cs`(등록 1~2줄), `Game/` 안 G02 파일(엔드포인트 등록 추가)
- 테스트: `tests/Hoga.Server.Tests/` 새 파일
- 화면: `web/src/` (단 `MarketPanels.tsx` 제외). 새 파일 권장 `web/src/MyRecord.tsx`, `web/src/achievements.ts`
- `docs/api/CONTRACT.md`(게임 API 절에 추가만, 변경 이력 v0.8.1 한 줄), `docs/tasks/TASK-G04-PROGRESS.md`

## 업적 (GAME_DESIGN 6장. 판정 정의는 메인 결정, 임의 지정)

| 코드 | 이름 | 조건 (라운드 마감 때 판정) | 배우는 것 |
|---|---|---|---|
| `firstFill` | 첫 체결 | 그 라운드 체결 1건 이상 | 지정가와 체결 |
| `auctionFill` | 단일가 참가자 | 내 주문이 단일가 체결(`Trade.HasAggressor == false`)에 참여 | 동적 VI와 단일가 매매 |
| `priceLimit` | 가격 제한 | 내 주문이 `AboveUpperLimit` 또는 `BelowLowerLimit`로 거부됨 | 가격 제한폭(±30%) |
| `queueFill` | 줄 서기 | 호가창에 걸어 둔 내 주문이 나중에 들어온 다른 주문과 체결(접속매매 체결에서 내 주문이 명령 주문이 아닌 쪽) | 가격·시간 우선 |
| `contrarian` | 역발상 | 기준가의 90% 이하 가격에 매수 체결이 있고, 그 라운드 마감 수익률(VWAP 기준) > 0 | 시장 충격 |
| `streak7` | 개근 | 시즌 참가 라운드 기준으로 날짜가 이어지는 7라운드 연속 참가(같은 날짜 여러 결과는 하나) | - |

- 시연 계정·탈퇴 회원·체결 0건 회원은 업적을 받지 않는다(G01 참가 자격과 같음). 단 `priceLimit`은 체결이 없어도 받을 수 있다(주문 거부만으로 성립). 이 예외도 시연 계정은 제외.
- 신호는 `AccountLedger.Apply`에서 모은다(재생으로 똑같이 복원). 원장 `Hash()`에 포함. 정수만.
- 저장: 새 테이블 `Achievements(MemberId TEXT, Code TEXT, Round TEXT, AchievedAtUtc TEXT)`, PK `(MemberId, Code)` (처음 달성만 기록). 라운드 저장과 같은 트랜잭션. 탈퇴 때 그 회원 행 삭제.
- `streak7`은 G02의 시즌 참가 규칙(같은 날짜 하나, `SeasonStartRound` 이후)으로 DB에서 판정.

## API (계약 v0.8.1, 추가만, 로그인 필요, 아니면 401)
- `GET /api/me/achievements` → `[{ code, round, achievedAtUtc }]`(달성 순). 이름·설명은 화면이 가진다.
- `GET /api/me/rounds` → 최근 30개 라운드 `[{ round, rank, returnBp, roundPoints, rankBonus, tradeCount }]` 최신순(같은 날짜 여럿이면 점수 높은 하나, 생 세대 제외)
- `GET /api/me/seasons` → 확정 시즌 기록 `[{ season, rank, points, tier }]` 최신순
- 새 업적 알림: 라운드 저장 뒤라 실시간 알림은 하지 않는다. `/api/me/summary`의 `lastRound`에 `newAchievements: [code]`(그 라운드에서 처음 얻은 것) 추가.

## 화면 (`MyRecord.tsx`, 메뉴 "내 기록", 로그인했을 때만 보임)
- 라운드별 점수 막대 그래프(최근 30, SVG 직접 그리기, 새 의존성 금지, 축·값 라벨, 보너스는 다른 색)
- 지난 시즌 배지(시즌·등급·순위)
- 업적 6개 카드: 얻은 것은 날짜와 함께 강조, 못 얻은 것은 조건과 "배우는 것"을 흐리게. 이름·조건·배우는 것은 `achievements.ts` 한곳.
- 어제 결과 카드(G03 `LastRoundCard`)에 `newAchievements`가 있으면 "새 업적" 줄 추가.
- 목 소스(`mockMemberSource.ts`)에도 데이터.

## 테스트
- 서버: 업적 6개 각각 성립/불성립 경계(기준가 90% 정확히, 수익률 0, 시연·탈퇴 제외, priceLimit 체결 0 허용), 재생 뒤 신호 동일·크래시 해시, 처음 달성만 기록, 7연속/6연속/중간 결석, 같은 날짜 2결과, API 401·필드 목록·이메일 미노출, 마이그레이션 기존 DB 기동
- 화면: 내 기록 그래프 막대 수·라벨, 배지, 업적 카드 얻음/못 얻음, 비로그인 메뉴 숨김, 어제 카드 새 업적 줄
- 기존 테스트 전부 통과 유지

## 완료 조건
1. `dotnet build HogaExchange.slnx -warnaserror`, `dotnet test HogaExchange.slnx` 통과
2. `web/`: `npm run lint` 경고 0, `npm run build`, `npx vitest run` 통과
3. diff가 허용 경로 안, 엔진·저널 변경 0, 새 서버 코드에 `double`/`float`/`decimal` 0, 새 의존성 0
4. 의미 단위 커밋, **push 안 함**
5. `docs/tasks/TASK-G04-PROGRESS.md`: 결정, 실행 명령과 실제 출력 요약, 미검증 항목, 제안
