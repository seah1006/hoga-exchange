# 코드 리뷰 보고서 (REVIEW-11B)

- 대상 저장소: `C:\Users\USER\dev\hoga-003c` (브랜치 `task/TASK-003C`)
- 리뷰 범위: `8c2b057e83e5b8c3c6d7cd407f5ac84c4fbff17d..899927e4330f5c9ecf6a5de3581c6e8b46f48712` (`git merge-base dev/service HEAD`..HEAD, `src/` 및 `tests/` 12개 파일)
- 요약 건수: HIGH 0, MEDIUM 0, LOW 2
- 테스트 실행 결과: 임시 복사본에서 `dotnet test --nologo` 실행 시 전체 통과 (Engine 119, Journal 54, Bots 14, Server 53, 총 240건 통과)

## 검증 항목별 확인 결과

1. **ExportState 필드 누락 여부**: 누락 없음.
   - `MatchingEngine.cs`: `BasePrice`, `UpperLimit`/`LowerLimit`(생성자에서 `BasePrice`와 `ITickSizeRule`로 파생), `_tickSizeRule.RuleId`, `_options`, `_lastSequence`, `Phase`, `DynamicReferencePrice`, `_acceptedIds`(Ordinal 정렬), `_bids`/`_asks`의 모든 `RestingOrder`(`Id`, `Side`, `Price`, `Sequence`, `Remaining`, `_active`는 복원 시 재구성).
   - `MatchingEngine.Vi.cs`: `StaticReferencePrice`, `_rng.State`, `_ongoingVi`, `_actualEndMs`.
   - `MatchingEngine.Auction.cs`: `AuctionGridFallbackCount`.
   - `ImportState`에서 `Orders.OrderBy(order => order?.Sequence)`로 정렬한 뒤 `queue.AddLast`를 호출하므로 가격 레벨 내 FIFO 순서도 정확히 복원된다.

2. **ImportState 불변식 검증**:
   - 교차 호가(`Phase == Continuous && _bids.First().Key >= _asks.First().Key`), 중복 주문 ID, 중복 시퀀스, `AcceptedIds` 누락/중복/개수 초과, 비정상 enum(`Phase`, `Side`, `ViKind`), VI와 페이즈 불일치(`Continuous`에서 `_ongoingVi != null || _actualEndMs != 0`, `CallAuction`에서 `!ViEnabled`, `_lastSequence < 2`, `ScheduledEndMs != AtMs + 120_000`, `_actualEndMs` 범위 이탈, `RuleId`/`TriggerPriceForDisplay`/`StaticReferencePrice` 불일치), `StateHash` 불일치를 모두 `ArgumentException`으로 거부한다.

3. **타 저널 / 타 세대 / 절단 저널 스냅샷 수용 여부**: 수용 경로 없음.
   - `JournalBinding`이 `HeaderHash`(라인 1 SHA-256), `LineChecksum`, `PrefixHash`(라인 1부터 `seq`까지의 누적 체인 SHA-256)를 추적하고, `SnapshotStore.Load`가 봉투 체크섬과 파일명(`seq-prefixHash.snapshot.json`) 일치를 검증한다.
   - `Recovery.RestoreWithSnapshots`는 `headerBinding.HeaderHash != snapshot.Binding.HeaderHash`, `checkpoint != snapshot.Binding`, `last < snapshot.Seq`인 경우 후보 스냅샷을 폐기하고 이전 스냅샷 또는 전체 재생으로 폴백한다.

4. **Windows 원자적 쓰기 및 IO 실패 시 일관성**:
   - `SnapshotStore.Save`는 동일 디렉터리에 `.tmp` 파일(`FileMode.CreateNew`, `FileShare.None`)로 작성 후 `stream.Flush(flushToDisk: true)`를 호출하고 `File.Move(temporary, path, overwrite: true)`로 교체하며 `finally`에서 임시 파일을 삭제한다.
   - `JournaledEngine.Process`는 저널 `Append` -> 엔진 `Process` -> (스냅샷 주기 시) `_writer.Flush()` 순으로 실행하여 저널 플러시 실패 시 `_faulted = true`로 세션을 중단시키고, `SnapshotStore.Save`의 `IOException`/`UnauthorizedAccessException`만 `LastSnapshotWarning`으로 격리한다.

5. **잘못된 상태로의 조용한 복구 / 꼬리 재생 실패 폴백**:
   - `ReplayCandidate`는 스냅샷 이전/이후 저널 라인의 포맷/체크섬 오류(`JournalReader`)를 삼키지 않고 즉시 예외를 전파한다.
   - 스냅샷 자체의 역직렬화/체크섬/설정/불변식 오류 또는 스냅샷 기준 꼬리 `Apply` 실패(`InvalidDataException`)는 경고를 남기고 이전 스냅샷 또는 전체 재생으로 폴백하며, 전체 재생에서도 같은 꼬리 명령이 실패하면 예외를 발생시킨다.
   - `observe` 콜백이 주어졌을 때는 1차 검증 통과 후 새 엔진으로 2차 재생 시에만 이벤트를 방출하여 폐기될 후보의 이벤트 유출을 막는다.

6. **v1/v2 헤더 호환성**:
   - `JournalHeader.ValidateFormat`은 v1에서 `"options"` 키 존재를 금지하고 기본 `EngineOptions`로 복원하며, v2에서는 필수 `Options` 존재를 강제한다.

7. **단일가 진행 중 스냅샷 및 후속 이벤트 비교 테스트**:
   - `SnapshotReplayCrossCheckTests`가 10,000건 명령 중 `CallAuction` 진행 중 체크포인트를 별도 디렉터리에 복사해 복구한 뒤, 꼬리 전 구간의 `EngineEvent` 목록과 이후 추가 `AdvanceTime` 명령의 이벤트 및 `StateHash`까지 직접 실행 결과와 비교한다.

## 발견 사항

- **[LOW] `src/Hoga.Journal/Journal.cs:59` - `JournalWriter.OpenExisting` 경로에서 `Binding`이 초기화되지 않음**
  - 근거: `JournalWriter(Stream, ...)` 생성자는 라인 1을 쓴 뒤 `Binding = JournalBinding.Start(text, line.Checksum)`을 설정하지만, `OpenExisting`이 호출하는 비공개 생성자 `JournalWriter(FileStream, CommandRegistry?, long)`는 `Binding`을 계산하거나 설정하지 않아 `null`로 남는다. 현재 `JournaledEngine`은 `OpenExisting`을 받는 공개 생성자가 없어 즉시 장애로 이어지지는 않으나, 향후 재개된 저널에서 스냅샷 저장(`SnapshotStore.Save(_snapshotDir!, _writer.Binding!, ...)`)을 연결할 경우 `NullReferenceException`이 발생할 수 있다.
  - 제안: `OpenExisting` 내부에서 기존 저널을 읽을 때 `JournalReader.Read(..., observeBinding: ...)`를 사용해 마지막 완료 레코드의 `JournalBinding`을 복원해 `JournalWriter`에 전달하도록 보완한다.

- **[LOW] `src/Hoga.Journal/Journal.cs:319` - `JournaledEngine.Process`의 저널 쓰기 예외 처리 범위 불일치**
  - 근거: `JournaledEngine.Process`는 `_writer.Append(command)`에서 `IOException`만 잡아 `_faulted = true`를 설정하고, 같은 메서드의 `_writer.Flush()`(327행)에서는 `catch`로 모든 예외에 `_faulted = true`를 설정한다. `Append` 내부의 `Flush()`에서 `UnauthorizedAccessException`이나 `ObjectDisposedException`이 발생하면 `_writer._faulted`는 `true`가 되지만 `JournaledEngine._faulted`는 `false`로 남아 후속 호출 시 예외 메시지가 달라진다(`"Writer faulted..."` vs `"Session faulted..."`).
  - 제안: `Append` 호출부의 `catch`에서도 `IOException` 외에 `UnauthorizedAccessException` 등 writer를 손상시키는 예외(또는 `Engine.Process` 전 단계의 I/O 계층 예외)를 동일하게 처리해 `_faulted` 상태를 일관되게 유지한다.
