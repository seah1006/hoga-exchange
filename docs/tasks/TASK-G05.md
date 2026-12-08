# TASK-G05: 오늘의 장세와 장중 뉴스

- 브랜치: `task/TASK-G05` (기준 `dev/game` G03 병합 뒤), 작업 폴더 `C:\Users\my\dev\hoga-exchange-g05` (git worktree)
- 담당: 구현 에이전트 (Codex)
- 선행 문서: `AGENTS.md`, `REVIEW_GUIDE.md`, `docs/game/GAME_DESIGN.md`(7장), `docs/adr/0006-hoga-war-game.md`, `docs/HANDOFF.md` 11절(메모리), `docs/api/CONTRACT.md`(SignalR 절)
- 배경: 사용자 지시(2026-12-09)로 진행. **메모리 근본 수정 전이므로 기본값은 꺼짐(`Game:Moods=false`)이고, 꺼져 있으면 지금과 동작이 완전히 같아야 한다.** 켜는 것은 메모리 수정 뒤 메인이 배포 때 정한다. G04가 다른 폴더에서 동시에 진행되므로 `Accounts/`, `Auth/`, `Game/Achievement*`, `web/src/MyRecord.tsx`, `web/src/LastRoundCard.tsx`는 건드리지 않는다.

## 수정 허용 경로
- 서버: 새 파일 `src/Hoga.Server/Game/MarketMood.cs`(등), `LiveBots.cs`, `MarketLoop.cs`(봇 생성·봇 틱·구독 초기 상태·방송 부분만), `Program.cs`·`appsettings*.json`(설정 키), `src/Hoga.Bots`는 **읽기만**
- 테스트: `tests/Hoga.Server.Tests/` 새 파일
- 화면: `web/src/MarketPanels.tsx`, `web/src/App.tsx`(시장 화면 부분), `web/src/api/contract.ts`, `serverMarketSource.ts`, `mockMarketSource.ts`, 새 파일 `web/src/MarketNews.tsx`와 테스트
- `docs/api/CONTRACT.md`(SignalR 절에 새 메시지 추가만, 변경 이력 한 줄), `docs/tasks/TASK-G05-PROGRESS.md`

**수정 금지**: `src/Hoga.Engine`, `src/Hoga.Journal`, 저널 형식, `src/Hoga.Bots`.

## 규칙 (수치는 모두 임의 지정, 상수 한곳)

1. **장세** `Mood { Calm, Bullish, Bearish, Volatile }`: 라운드 날짜와 `Market:BotSeed`로 정한다. `SplitMix64`(Hoga.Bots) 씨앗 = BotSeed와 라운드 날짜 숫자(`yyyyMMdd`)를 섞은 값. 확률 평온 40, 강세 20, 약세 20, 출렁임 20.
2. **봇에 주는 영향**(`LiveBots` 공정가치 걸음만, 주문 빈도는 그대로 → 메모리 영향 최소):
   - 평온: 지금과 같음(`10 × (0~2 − 1)`)
   - 강세/약세: 걸음 후보를 `{-1, 0, +1, +1}` / `{-1, -1, 0, +1}`로 치우침
   - 출렁임: 걸음 크기 20
   - 일일 장세가 켜지면 봇 씨앗도 라운드마다 바뀐다(같은 BotSeed라도 날마다 흐름이 다름). 꺼지면 지금처럼 BotSeed 그대로.
3. **장중 뉴스**: 라운드마다 3개, 논리 시각 30분~20시간 사이 무작위(정렬, 서로 30분 이상 간격), 종류는 `FatFinger`(주문 실수 발생) / `PanicSell`(대량 매도 주문 소문) / `Headline`(시장 영향 없는 일반 뉴스, 장세에 맞는 문구). 문구는 서버 상수 표(종류·장세별 2~3개 중 씨앗으로 선택).
   - 시각이 되면 봇 시나리오를 `LiveBots.Select`로 켠다(Headline은 시나리오 없음). 관리자 시연 시나리오가 진행 중이면 그 뉴스는 시나리오 없이 문구만 낸다.
   - 미리 알리지 않는다. 낸 뉴스만 모두에게 동시에 SignalR `marketNews` `{ round, atLogicalMs, kind, headline }`.
   - **결정성·복구**: 일정은 씨앗으로 계산하므로 재시작 뒤에도 같다. 재시작 때 이미 지난 시각(현재 논리 시각 이하)의 뉴스는 "이미 냄"으로 보고 다시 시나리오를 켜지 않는다. 봇 주문은 이미 저널에 남아 있어 재생 결정성은 그대로.
4. **구독 초기 상태**: 연결 때 `marketMood` `{ round, mood, news: [이미 낸 뉴스] }`를 `demoState` 다음에 보낸다. 라운드가 바뀌면 새 `marketMood` 방송. 꺼져 있으면 보내지 않는다.
5. 설정 `Game:Moods`(bool, 기본 false). 테스트에서는 켠다. 장세 판단·일정 계산은 정수(`intensity` 같은 기존 double 설정은 그대로 둠).

## 화면
- 시장 화면 시세 요약에 "오늘의 장세: 강세" 배지(메시지를 받았을 때만).
- 뉴스가 오면 화면 위에 5초 알림(`role="status"`), 시장 화면 옆에 "장중 뉴스" 목록(오늘 낸 것, 최신 위, 논리 시각 표시).
- 목 소스에도 장세·뉴스 1개.

## 테스트
- 장세: 같은 씨앗·날짜면 같고 날짜가 다르면 분포가 바뀜(여러 날짜에서 4종 모두 나옴), 확률표 합 100
- 일정: 3개, 범위·간격 규칙, 같은 입력 같은 결과
- 봇: 꺼짐이면 기존 봇 테스트 기대값 그대로(기존 테스트 통과로 확인), 강세에서 일정 틱 뒤 공정가치 평균이 기준가 위(약세는 아래), 출렁임 걸음 20
- 서버 통합: 가짜 시계로 뉴스 시각을 지나면 `marketNews` 1번, 시나리오 켜짐, 재시작(크래시 복구) 뒤 같은 뉴스 다시 안 냄, 구독 때 `marketMood`, 꺼짐이면 메시지 없음, 관리자 시나리오 진행 중이면 문구만
- 화면: 배지, 알림 5초 뒤 사라짐(가짜 타이머), 목록 정렬, 메시지 없으면 표시 없음
- 기존 테스트 전부 통과 유지

## 완료 조건
1. `dotnet build HogaExchange.slnx -warnaserror`, `dotnet test HogaExchange.slnx` 통과
2. `web/`: `npm run lint` 경고 0, `npm run build`, `npx vitest run` 통과
3. diff가 허용 경로 안, 엔진·저널·Bots 변경 0, 새 의존성 0
4. 의미 단위 커밋, **push 안 함**
5. `docs/tasks/TASK-G05-PROGRESS.md`: 결정, 실행 명령과 실제 출력 요약, 메모리 영향 메모(주문 빈도 불변 근거), 미검증 항목, 제안
