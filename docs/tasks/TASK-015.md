# TASK-015: 주문 멱등 키 (504 뒤 중복 주문 방지)

- 브랜치: `task/TASK-015` (기준 `dev/service`)
- 담당: 구현 에이전트 (Codex)
- 선행 문서: `AGENTS.md`, `REVIEW_GUIDE.md`, `docs/api/CONTRACT.md`(v0.5), `docs/reviews/REVIEW-5.md`(멱등 키 항목), `docs/adr/0005-accounts-and-rounds.md`
- **수정 허용 경로**: `src/Hoga.Server/Accounts/MarketEndpoints.cs`, 새 파일 `src/Hoga.Server/Accounts/OrderIdempotency.cs`(이름은 자유, Accounts 폴더 안), `src/Hoga.Server/Program.cs`(서비스 등록 줄 추가만), `tests/Hoga.Server.Tests/`(새 파일), `web/src/api/`(serverMarketSource, contract 타입과 테스트), `docs/api/CONTRACT.md`, `docs/tasks/TASK-015-PROGRESS.md`. **`MarketLoop.cs`는 TASK-014 소유라 수정 금지**. 필요하면 멈추고 제안.

## 문제
주문 요청이 서버 처리 대기 중 시간 초과(504)로 끝나도 주문은 이미 접수됐을 수 있다. 클라이언트는 주문 ID를 모르고, 다시 보내면 같은 주문이 두 번 들어간다.

## 할 일
1. 계약 v0.6: `POST /api/orders`에 선택 헤더 `Idempotency-Key`(클라이언트가 만든 UUID). 같은 사용자(소유자)가 같은 키로 다시 보내면 첫 요청의 결과를 그대로 돌려주고 주문을 다시 넣지 않는다. 같은 키에 다른 본문이면 409 `IdempotencyKeyReused`. 첫 요청이 아직 처리 중이면 그 결과를 기다리거나 202/409 중 하나로 일관되게(선택과 이유를 CONTRACT와 PROGRESS에). 키 보관 기간과 개수 상한(임의 지정)과 라운드·시장 세대가 바뀌면 무효화되는 규칙을 적는다. 헤더가 없으면 기존 동작 그대로(하위 호환).
2. 서버: 엔드포인트 계층에서 구현. 첫 요청의 HTTP 연결이 끊겨도(504) 시장 루프가 처리를 끝내면 결과가 저장돼야 재시도가 그 결과를 받는다. 메모리 상한과 동시 요청 경합을 테스트한다. 재시작 시 키 저장소는 비어도 되지만(임의 지정 단순화), 그 한계를 CONTRACT에 적는다.
3. 화면(`web/src/api` 범위만): 주문마다 키를 만들어 붙이고, 네트워크 오류·504면 같은 키로 정해진 횟수(임의 지정)만 재시도한다. 결과를 받으면 기존 주문 목록 갱신 흐름에 넘긴다. 화면 컴포넌트는 건드리지 않는다(TASK-016W 소유).

## 테스트
- 같은 키 재전송 → 주문 1건, 같은 응답 / 다른 본문 → 409 / 키 없음 → 기존 동작
- 첫 요청 처리 중 연결 끊김 → 재시도가 첫 결과를 받음
- 다른 사용자의 같은 키는 서로 독립
- 상한 초과 시 오래된 키부터 제거
- 화면 api: 504 후 같은 키로 재시도, 재시도 횟수 상한

## 완료 조건
1. `dotnet build HogaExchange.slnx -warnaserror`, `dotnet test HogaExchange.slnx` 통과(수 보고)
2. web: `npm run lint`, `npm run test -- --run`, `npm run build` 통과(수 보고). 환경 함정은 `C:\Users\USER\dev\TEAM_HOGA.md`
3. 수정 허용 경로 밖 변경 없음, 의미 단위 커밋, push 안 함
