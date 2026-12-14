# REVIEW-10A: TASK-015 주문 멱등 키 (1단계, 규칙 기반)

- 범위: `git merge-base dev/service HEAD`(8c2b057)..HEAD, 브랜치 `task/TASK-015`(c67523f), 커밋 5개, 파일 8개
- 기준: REVIEW_GUIDE.md, AGENTS.md, TASK-015.md, CONTRACT v0.6, REVIEW-5 7번, ADR-0005, TASK-015-PROGRESS.md
- 등급별 개수: **P0 0 / P1 5 / P2 5**
- 검증: `dotnet test --filter Idempot` 4개 통과. 전체 `dotnet build -warnaserror`는 이 환경에서 MSB3026(xunit.abstractions.dll 복사 잠금)으로 실패했다. 코드 오류가 아니라 파일 잠금이고 진행 문서의 "경고 0/오류 0"은 재현하지 못했다. web 쪽은 실행하지 않았다.
- 수정 허용 경로: 변경 8개 파일 모두 허용 경로 안. `MarketLoop.cs` 변경 없음(diff 비어 있음). Program.cs는 1줄 추가만. 비밀값 없음.

## 확인한 점 (문제 없음)
- 경합: `Execute`는 `Invoke` 안, 즉 단일 시장 루프에서만 실행된다. 루프가 첫 작업 완료까지 await하므로 같은 소유자·같은 키의 두 번째 요청은 항상 완료된 항목을 보게 되고 두 번 접수되는 창이 없다. 락 구간에서는 await가 없다.
- HTTP 취소: 엔드포인트는 `PlaceIdempotent`를 `CancellationToken.None`으로 큐에 넣고 `WaitAsync(timeout, abort)`로만 기다린다. 취소·타임아웃 뒤에도 작업은 끝나서 저장된다.
- 키 공간은 `(owner, key)`로 분리된다. 주문 엔드포인트는 로그인(401)과 CSRF가 선행이라 비로그인 경로가 없다. 관리자 세션도 자기 member id로 분리된다. `X-Admin-Key`로는 `/api/orders`에 접근하지 못한다.
- 다른 본문은 409. 본문은 정규화한 `side:price:quantity`라 JSON 공백·필드 순서와 무관하다. 거부(`accepted:false`) 응답도 같은 경로로 저장된다.
- 세대: `Generation`은 루프 안에서 읽고 `Execute`가 세대가 다르면 전체를 비운다. 세대 변경(루프의 `ResetMarket`)과 주문 처리가 같은 루프라 이전 세대 결과가 새 세대에 돌아가는 경로는 없다. crash 재생은 같은 세대를 유지한다.
- 화면: 504와 `status 0 && NetworkError`에만 같은 키·같은 본문으로 재시도하고 총 3회가 상한이다. 400·409·503·429는 즉시 전달한다. CSRF 재발급에도 같은 키를 쓴다.

## P1

[P1] web/src/api/serverMarketSource.ts:211 - `crypto.randomUUID()`는 보안 컨텍스트(HTTPS/localhost)에서만 있다
  근거: HTTP로 IP나 도메인에 배포하면 `crypto.randomUUID`가 undefined라 `placeOrder`가 TypeError를 던진다. 모든 주문이 막히고 멱등 이전보다 나빠진다. 테스트는 jsdom/vitest라 잡지 못한다.
  제안: `crypto.getRandomValues` 기반 UUID v4 폴백을 둔다. 폴백 단위 테스트도 추가한다.

[P1] src/Hoga.Server/Accounts/OrderIdempotency.cs:26,30-34 - 시장 루프 안에서 요청마다 전체 스캔과 정렬을 한다
  근거: 주문 하나마다 `_entries.Where(...).ToArray()`로 만료를 전수 검사하고, 상한(10,000)에 닿으면 매번 `OrderBy(Sequence)`로 전체를 정렬해 한 건을 지운다. 이 코드는 단일 스레드 시장 루프(체결·봇·브로드캐스트와 공유)에서 실행되고 LINQ 할당이 붙는다. 상한 근처에서 주문 지연이 커진다.
  제안: 접수 순서 큐(`Queue<(owner,key,seq)>`)나 `LinkedList`로 만료·제거를 O(1) 분할상환으로 바꾼다. 만료 정리는 N건마다 또는 시간 간격마다 한다.

[P1] src/Hoga.Server/Accounts/OrderIdempotency.cs:60-80 - 키 있는 경로는 큐가 가득 차도 취소 불가로 대기하고 504 뒤에도 큐에서 빠지지 않는다
  근거: `Invoke(..., CancellationToken.None, waitForCompletion: true)`는 `WriteAsync`로 무기한 대기하고, 비멱등 경로의 `SkipIfQueued`와 `TryWrite` 즉시 503도 쓰지 않는다. 504가 난 요청도 큐에 남아 실행된다(계약에 기술됨). 여기에 화면의 즉시 재시도(백오프 없음, 최대 3회)가 같은 키 요청을 더 쌓아 큐(1,024)가 찬 상황을 키울 수 있다. 가득 찬 채널에서 대기 중인 쓰기 태스크가 무한히 쌓일 수 있는지는 레이트리밋(IP당 초당 20)에 의존한다.
  제안: 쓰기 대기에 `RequestTimeoutMs` 한도를 둔다(앱 종료 토큰과 연결). 화면 재시도에 짧은 지연(예: 250ms, 임의 지정)을 넣는다. 최소한 계약에 이 동작을 적는다.

[P1] src/Hoga.Server/Accounts/OrderIdempotency.cs:60-76 - `Place` 본문을 복제한 `PlaceIdempotent`가 원본과 어긋날 수 있다
  근거: `_withdrawn` 확인, `_ledger.Check`, `Process`, 응답 모양을 `MarketLoop.Place`(MarketLoop.cs:80-92)에서 그대로 복사했다. TASK-014가 `Place`에 규칙(예: 새 거부 사유, 새 전처리)을 더하면 키를 붙인 경로만 빠진다. 같은 주문이 헤더 유무에 따라 다르게 처리되면 규정 준수 문제로 번진다. PROGRESS가 공통화를 병합 후 제안으로 남겼지만 추적 항목이 없다.
  제안: 병합 직후 `MarketLoop`에 `PlaceCore`를 만들고 두 경로가 공유하게 한다. 그 전까지 `Place`와 `PlaceIdempotent`의 응답 동일성 테스트(같은 입력 → 같은 JSON, 헤더 유무)를 둔다. 후속 작업에 등록한다.

[P1] tests/Hoga.Server.Tests/OrderIdempotencyTests.cs - 새 분기 테스트 빈 곳
  근거: 아래가 실제 통합 경로로는 검증되지 않았다(PROGRESS도 HTTP 강제 종료 시나리오를 추가 검증 권장으로 남김).
  - 라운드 초기화 후 같은 키가 새 주문으로 취급되는지(세대 무효화는 `Execute("new", ...)` 단위 테스트뿐)
  - 거부 응답(`accepted:false`, 예: InsufficientCash) 재생
  - 첫 요청 타임아웃(504) 또는 연결 취소 뒤 재시도가 첫 결과를 받는지 (현재는 `WaitAsync(cancelled token)` 단위 테스트만)
  - 키 상한 초과의 503 변환, 만료 키 재사용의 엔드포인트 확인
  제안: `MarketFactory`로 위 시나리오를 통합 테스트로 추가한다. 특히 reset 뒤 같은 키로 주문 1건이 새로 들어가는 것을 저널로 확인한다.

## P2

[P2] src/Hoga.Server/Accounts/OrderIdempotency.cs:30-34 - 상한이 전역이라 한 사용자가 다른 사용자의 키를 밀어낼 수 있다
  근거: 소유자 구분 없이 가장 오래된 완료 키부터 제거한다. 한 소유자가 10분 안에 10,000건 넘게 키를 쓰면(IP당 초당 20이면 가능) 다른 사용자의 키가 보관 만료 전에 제거되어 재시도가 중복 주문이 된다. 영향은 중복 방지 약화에 한정된다.
  제안: 소유자당 상한(예: 200, 임의 지정)을 더한다. 아니면 계약에 이 한계를 적는다.

[P2] docs/api/CONTRACT.md:227-232 - "처리 중 키" 문구가 도달할 수 없는 경로를 설명한다
  근거: 루프가 첫 작업 완료까지 await하므로 두 번째 `Execute` 시점에 처리 중 키가 존재하지 않는다. "전부 처리 중이면 503"과 "처리 중 키는 만료·상한 제거하지 않는다"는 안전장치로는 맞지만 실제로는 일어나지 않는다. 사실상 큐 순서로 직렬화된다. "실패한 작업의 예외도 보관"도 실제 작업 예외는 `Request.Run`이 루프를 중단시키는 기존 실패 안전 경로라 재생 가능한 상태가 아니다.
  제안: 문구를 "같은 키의 중복 요청은 시장 루프 큐에서 직렬화되어 첫 결과를 받는다"로 정리한다.

[P2] docs/api/CONTRACT.md:1-5,73 - 변경 이력과 본 표에 v0.6이 없다
  근거: 변경 이력은 v0.5까지다. `POST /api/orders` 표(73행)에는 헤더·409 `IdempotencyKeyReused`가 없고 하단 v0.6 절에만 있다.
  제안: 이력 한 줄과 표의 헤더·오류 코드를 추가한다.

[P2] src/Hoga.Server/Accounts/OrderIdempotency.cs:8 - 보관 10분·상한 10,000이 코드에 박혀 있다
  근거: 계약은 임의 지정 값이라고 하지만 `MarketOptions`에 없어 운영에서 조정하려면 재빌드가 필요하다.
  제안: `MarketOptions`로 옮긴다.

[P2] web/src/api/serverMarketSource.ts:210-221 - 재시도에 지연이 없다
  근거: 네트워크 오류 직후 같은 키로 즉시 두 번 더 보낸다. 서버가 느려서 504인 경우 즉시 재시도는 큐를 더 막는다(위 P1 세 번째 항목과 연결).
  제안: 짧은 지연을 넣는다(임의 지정으로 표시).
