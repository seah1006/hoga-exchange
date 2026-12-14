# REVIEW-10B (TASK-015 주문 멱등 키 코드 리뷰)

- 검토 대상: `C:\Users\USER\dev\hoga-015` (브랜치 `task/TASK-015`)
- 검토 범위: `8c2b057e83e5b8c3c6d7cd407f5ac84c4fbff17d..c67523ff93cb995b5b8faebdf4da11e47ceb70e8` (`git merge-base dev/service HEAD`..`HEAD`)
- 이슈 집계: HIGH 0, MEDIUM 0, LOW 4
- 테스트 실행: `dotnet test HogaExchange.slnx` 전체 통과 (Journal 34, Bots 14, Engine 103, Server 57)

## 검증 요약

- 동시 요청 경쟁(Race window): `MarketLoop.ExecuteAsync`가 단일 리더 채널에서 요청을 순차 `await`하고, `OrderIdempotency.Execute`가 `lock (_gate)` 안에서 `_entries` 등록 후 작업을 시작하므로 동일 키의 동시 요청이 주문을 두 번 실행하지 않는다.
- 첫 요청 취소/504 이후 재시도: `PlaceIdempotent`가 `CancellationToken.None`과 `waitForCompletion: true`로 실행되고 `MarketEndpoints`만 `WaitAsync(timeout, abort)`로 HTTP 대기를 끊으므로, 연결 종료·504 뒤에도 결과/예외가 기록되어 재시도에 반환된다.
- 사용자 격리: `Members.Id`와 `Members.Csrf` 검증 이후에만 `Idempotency-Key`를 처리하며, 저장소 키가 `(string Owner, Guid Key)`이므로 비인증 경로나 타 사용자 간 충돌이 없다.
- 세대 변경 무효화: `MarketLoop` 내부에서 `Generation`을 읽어 `OrderIdempotency.Execute`에 전달하고, `ResetMarket`으로 세대가 바뀌면 `_entries.Clear()`가 수행된다. `Crash` 복구 시에는 세대가 유지되어 키도 유지된다.
- 처리 중 엔트리 보호 및 메모리 상한: 만료(`Finished is { }`)와 상한 제거(`Completion.Task.IsCompleted`) 모두 완료된 엔트리만 대상으로 하며, 전부 처리 중이면 `IdempotencyCapacityException` -> `MarketUnavailableException` -> 503을 반환한다. 상한 10,000건과 완료 후 10분 만료로 메모리가 제한된다.
- 본문 정규화 및 클라이언트 재시도: 서버는 역직렬화된 `(Side, price, quantity)`로 비교해 JSON 공백·필드 순서에 무관하며, `ServerMarketSource.placeOrder`는 호출당 UUID 1개를 발급하고 504 또는 `NetworkError`(status 0)에서만 최대 2회(총 3회) 동일 키·본문으로 재시도한다. 계약(`docs/api/CONTRACT.md` v0.6)과 구현이 일치한다.

## 발견 사항

### [LOW] src/Hoga.Server/Accounts/OrderIdempotency.cs:61 - 채널 포화 시 `WriteAsync`가 HTTP 취소/타임아웃을 무시하고 대기함
- **근거**: `PlaceIdempotent`가 `Invoke(..., CancellationToken.None, waitForCompletion: true)`를 호출한다. `MarketLoop.Invoke`의 `waitForCompletion: true` 분기(`MarketLoop.cs:167-170`)는 `_requests.Writer.WriteAsync(request, ct)`에 `CancellationToken.None`을 넘기므로, `_requests` 채널(용량 1,024)이 가득 찬 상태에서는 클라이언트가 연결을 끊거나 `MarketEndpoints.cs:36`의 `WaitAsync`가 504로 만료된 뒤에도 `WriteAsync`가 취소되지 않고 대기하다가 뒤늦게 큐에 진입해 주문을 실행할 수 있다. 또한 기존 `Place`처럼 503(`MarketUnavailableException`)으로 즉시 실패하지 않고 504가 된다.
- **제안**: 이미 큐에 들어간 작업은 완료까지 추적하되, 큐 진입 자체(`WriteAsync`)에는 HTTP `abort` 또는 `TryWrite` 기반 즉시 503 정책을 적용해 아직 접수되지 않은 요청이 타임아웃/연결 종료 후 뒤늦게 큐에 들어가는 동작을 막는 편이 안전하다.

### [LOW] src/Hoga.Server/Accounts/OrderIdempotency.cs:30-34 - 상한 도달 시 매 요청마다 `O(N log N)` 정렬 수행
- **근거**: `_entries.Count >= capacity`(기본 10,000)일 때 `while` 루프 안에서 `_entries.Where(p => p.Value.Completion.Task.IsCompleted).OrderBy(p => p.Value.Sequence).FirstOrDefault()`를 호출한다. `lock (_gate)`를 잡은 상태이자 단일 `MarketLoop` 스레드에서 최대 10,000개 엔트리를 매번 정렬하므로 포화 상태가 지속되면 불필요한 CPU 비용과 할당이 발생한다(만료 정리의 `.ToArray()` 포함).
- **제안**: `OrderBy(...).FirstOrDefault()` 대신 `MinBy(p => p.Value.Sequence)`로 `O(N)` 탐색으로 줄이거나, 완료 순서 큐(`Queue<(string, Guid)>`)를 함께 유지해 `O(1)`로 가장 오래된 완료 엔트리를 제거하도록 개선한다.

### [LOW] src/Hoga.Server/Accounts/OrderIdempotency.cs:66-76 - `Place`와 주문 실행 로직 중복
- **근거**: `MarketLoop.PlaceIdempotent` 내부 람다가 `MarketLoop.Place`(`MarketLoop.cs:69-80`)의 `_withdrawn` 확인, `_ledger.Check`, `Process`, 응답 객체 생성 코드를 그대로 복제하고 있다. 향후 `Place`의 검증이나 응답 필드가 바뀔 때 한쪽만 수정되어 동작이 어긋날 위험이 있다.
- **제안**: 주문 실행 본문을 `PlaceCore(string owner, Side side, long price, long quantity)` 같은 비공개 헬퍼로 추출해 `Place`와 `PlaceIdempotent`가 공유하도록 정리한다.

### [LOW] tests/Hoga.Server.Tests/OrderIdempotencyTests.cs:11-34 - HTTP 통합 테스트의 일부 경계 케이스 미포함
- **근거**: `OrderIdempotencyTests` 단위 테스트는 취소/504 후 재시도, 용량 초과 예외, 만료, 세대 변경을 검증하지만, HTTP 엔드포인트 통합 테스트(`MarketTests.IdempotentOrdersReplayConflictOwnerIsolationAndLegacy`)에는 1) HTTP 504/연결 종료 뒤 HTTP 재요청의 200 응답 복원, 2) 전체 처리 중 포화 시 HTTP 503 `ServiceUnavailable` 응답 매핑, 3) JSON 필드 순서·공백이 다른 본문의 동일 키 재요청, 4) `POST /api/admin/reset` vs `POST /api/admin/crash`에서의 키 무효화/유지가 포함되어 있지 않다.
- **제안**: `MarketTests`에 위 4가지 HTTP 통합 시나리오를 보강해 엔드포인트-루프-예외 매핑까지 회귀를 방지한다.
