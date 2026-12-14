# REVIEW-11A: TASK-003C 스냅샷과 저널 헤더 엔진 옵션 (1단계, 규칙 기반)

- 대상: `C:\Users\USER\dev\hoga-003c` 브랜치 `task/TASK-003C`, 범위 `git merge-base dev/service HEAD`(8c2b057)..HEAD(899927e), 커밋 5개, 14파일 +784/-28
- 기준: REVIEW_GUIDE.md, AGENTS.md(엔진 규칙), TASK-003C.md, TASK-003.md 3~5장, ADR 0004(브랜치 버전), TASK-003C-PROGRESS.md, 옛 리뷰 REVIEW-003B-stage1-sonnet.md / stage2-astra.md
- 등급별 개수: **P0 0 / P1 1 / P2 10**
- 검증: 저장소 밖 임시 클론(세션 tmp)에서 `dotnet build HogaExchange.slnx -warnaserror` 경고 0·오류 0, `dotnet test HogaExchange.slnx` 엔진 119, 저널 54, 봇 14, 서버 53 = 240 통과(실패·건너뜀 0). PROGRESS 기록과 같다. 임시 클론에 프로브 테스트를 넣어 추가 확인(아래 "프로브"). 원본 worktree는 수정하지 않았고 `git status` 깨끗, 테스트 임시 폴더(`%TEMP%\hoga-*`) 잔존 0.
- 경로: 변경 파일은 모두 수정 허용 경로 안. 엔진 변경은 `MatchingEngine.State.cs`(신규)뿐, `src/Hoga.Server` 변경 없음. 기존 골든 `basic.jsonl` 바이트 변경 없음(ADR의 basic 해시 문구는 이미 테스트 상수였던 `c295…`로 바로잡은 것이라 기대값 변경 아님).
- 금지 API: 엔진 전체에서 시계·`Random`·스레드·락·`double/float/decimal` 0건(매치는 `RandomSeed`/`RandomState` 이름뿐). `State.cs`의 `HashSet<long>`은 중복 검사용이고 순서는 `OrderBy(Sequence)`, ID는 `Order(Ordinal)`로 결정적.

## 중점 항목 요약

| # | 점검 | 결과 |
|---|---|---|
| 1 | Export/Import 필드 대조 | 엔진 private 상태 전부 대응: `_tickSizeRule`(RuleId+인자 대조), `_bids/_asks`(주문 5필드, 순번 정렬로 FIFO 재구성), `_active`(재색인), `_acceptedIds`, `_lastSequence`, `_options`(RandomSeed 포함 전체), `_rng.State`, `_ongoingVi`, `_actualEndMs`, `Phase`, `Dynamic/StaticReferencePrice`, `BasePrice`(Upper/Lower는 재계산), `AuctionGridFallbackCount`. `RestingOrder`가 가진 필드(Id·Side·Price·Sequence·Remaining)와 정확히 같다. 누락 없음. 매칭·단일가·VI 로직 무변경 |
| 1' | ImportState 거부 규칙 | 지시서 요구(접속 교차, 중복 순번·ID, 0·음수 수량, 단계-VI 불일치, 미정의 enum) 모두 구현. 추가로 참조가 범위·틱, VI 시각(예정=발동+120s, 실제∈[예정, 예정+30s], Int128로 넘침 방지), 규칙 ID, 표시가, 정적 VI 참조=정적 참조가, seq≥2, ID 이력 수 ≤ seq, 진단 카운터 범위, 최종 해시 대조. 프로브 12건(아래) 전부 거부. 받아들이면 안 되는 상태를 받는 경로를 찾지 못함 |
| 2 | 스냅샷-저널 묶음 | 헤더 줄 해시, seq 줄 체크섬, 누적 접두부 해시를 기록·대조. 다른 저널(같은 헤더, 다른 명령), 다른 세대, 잘린 저널(ahead), 잘린 뒤 다른 명령으로 다시 쓴 저널(checkpoint mismatch) 모두 거부 확인(뒤 두 개는 프로브로만 확인, P1) |
| 3 | 원자 교체·IO 격리 | 같은 폴더 고유 `.tmp` → `Flush(true)` → `File.Move(overwrite)`. 저장 전 저널 flush(실패 시 세션 fault), 스냅샷 IO·권한 실패는 이벤트 반환 + `LastSnapshotWarning`. IO 외 예외는 P2-4 |
| 4 | 폴백 순서 | 최신 파일명부터: 로드·체크섬·파일명 → 헤더 설정 → ImportState → 헤더 해시 → anchor/접두부 → 꼬리 재생(엔진 예외면 후보 폐기) → 다음 후보 → 전체 재생. 저널 레코드 손상은 스냅샷으로 건너뛰지 않고 예외. observe는 확정 후보에만 2회차 재생으로 전달. 조용히 틀린 상태로 복구하는 경로는 "유효한 묶음+체크섬을 가진 틀린 상태"뿐(P2-10, 설계상 수용) |
| 5 | 헤더 v1/v2·골든 | v1(옵션 금지, 기본 옵션), v2(옵션 3필드 필수), 모르는 버전은 Read 단계에서 예외. 기존 골든 유지, `options-v2.jsonl` 바이트+직접 처리 교차+고정 해시. 단 골든 명령이 옵션 의존 동작을 안 탄다(P2-6) |
| 6 | 옛 P1 5건 | 모두 해소(맨 끝 표) |
| 7 | 결정성·금지 API·경로 | 이상 없음 |

## P1

[P1] tests/Hoga.Journal.Tests/SnapshotRecoveryTests.cs - 잘린 저널("ahead")과 잘린 뒤 다시 쓴 저널의 스냅샷 거부 테스트가 없다
  근거: `Recovery.Snapshots.cs:91-92`의 "Snapshot seq N is ahead of complete journal seq M." 분기와, 같은 헤더·같은 접두부를 잘라낸 뒤 다른 명령으로 같은 seq를 다시 쓴 경우의 `:83` checkpoint 분기를 직접 타는 테스트가 없다(`git grep ahead -- tests` 0건). 기존 테스트는 다른 저널(접두부 1번 명령이 다름)과 다른 세대만 본다. 옛 003B에는 ahead 테스트가 있었으므로 회귀다. 중점 (2) "잘린 저널을 정확히 거부"의 핵심 안전 경로이고 REVIEW_GUIDE P1 "새 거부 사유마다 테스트"에 해당. 동작 자체는 프로브로 확인: 스냅샷 seq 3, 저널을 seq 2까지 자르면 `SnapshotSequence=null`, 경고 "ahead", LastSequence 2; 그 뒤 `OpenExisting`으로 다른 seq 3을 쓰면 "checkpoint mismatch"로 거부하고 전체 재생.
  제안: 위 두 시나리오를 테스트로 추가하고 각각 전체 재생 해시와 같은지, 경고 1건인지 단언한다.

## P2

[P2] tests/Hoga.Engine.Tests/StateImportTests.cs:9-77 - ImportState의 일부 거부 분기에 테스트가 없다
  근거: 지시서가 요구한 대표 사례는 모두 있으나 `MatchingEngine.State.cs:24-29`(규칙 ID 불일치, AcceptedIds 수 > LastSequence), `:48`(공백·null ID), `:55`(순번 <1, > LastSequence), `:57`(가격 상하한 밖), `:85-96`(seq<2, AtMs 넘침 경계, VI 규칙 ID, 표시가, 정적 VI 참조 불일치) 분기는 테스트가 없다. 프로브로 12건 모두 `ArgumentException`(base 0은 `ArgumentOutOfRangeException`)으로 거부됨을 확인했다.
  제안: 기존 Theory/Fact에 사례를 추가한다(코드 수정 불필요).

[P2] src/Hoga.Journal/Recovery.Snapshots.cs:13 - 복구 lease가 열린 작성자와 충돌하고, Linux에서는 강제되지 않는다
  근거: `FileShare.Read` lease라 작성자가 파일을 열고 있으면 IOException(프로브: `OpenExisting` 중 `Restore(snapshotDir)` → IOException). 현재 서버(`MarketLoop.cs:359-361`)는 `OpenExisting` 뒤에 `Restore`를 부르므로 TASK-017에서 snapshotDir만 넘기면 바로 실패한다. 또 .NET의 Unix FileShare는 권고 잠금이라 다른 프로세스 작성자를 막지 못해 여러 번 읽는 사이 저널이 바뀔 수 있다(ADR "복구 시 작성자가 없어야 한다"로 전제만 명시).
  제안: TASK-017 지시서에 "Restore 후 OpenExisting" 순서와 단일 소유 전제를 명시한다.

[P2] src/Hoga.Journal/Journal.cs:62-69 - `OpenExisting`으로 연 작성자는 `Binding`이 null이라 재시작 뒤 스냅샷을 만들 수 없다
  근거: 묶음은 새 저널 생성자에서만 시작한다. 현재 `JournaledEngine` 공개 생성자는 새 저널만 쓰므로 문제 없지만, 서버처럼 이어 쓰기 세션에 스냅샷을 붙이려면 OpenExisting 검증 순회에서 묶음을 계산해야 한다.
  제안: TASK-017 범위로 기록(OpenExisting 순회 시 `observeBinding`으로 마지막 묶음 복원).

[P2] src/Hoga.Journal/Journal.cs:329-337 - 스냅샷 저장의 IO·권한 외 예외는 세션을 fault시키지 않은 채 호출자에게 던져진다
  근거: 저널 기록과 엔진 적용이 끝난 뒤 `NotSupportedException`, `JsonException` 등이 나오면 이벤트를 잃고 세션은 계속 쓸 수 있는 어중간한 상태가 된다. 현실적 발생 가능성은 낮다.
  제안: 치명 예외를 제외한 모든 예외를 경고로 바꾸거나, 아니면 fault로 일관되게 처리한다.

[P2] src/Hoga.Journal/Recovery.Snapshots.cs:37-38 - 후보 단위 catch가 예외 목록 방식이다
  근거: Json/InvalidData/IO/권한/Argument/InvalidOperation/Arithmetic만 잡는다. 목록 밖 예외(예: `NotSupportedException`)가 손상 스냅샷 하나에서 나면 폴백 없이 복구 전체가 실패한다(틀린 상태로 복구하지는 않음).
  제안: 후보 로드·Import 단계는 치명 예외 외 전부 경고로 처리.

[P2] tests/Hoga.Journal.Tests/HeaderOptionsTests.cs:18-19 - v2 골든의 명령이 옵션 의존 동작을 타지 않는다
  근거: 990 매수, 1010 매도, 취소라 체결·VI가 없어 `ViEnabled=false`, `IsKospi200=true`, 시드 42는 해시 플래그와 난수 상태에만 반영된다. 헤더 옵션이 실제로 엔진 동작에 전달되는지는 1만 건 교차 테스트(옵션 true/true/43)가 일부 보완한다.
  제안: 골든 또는 별도 테스트에 기본 옵션이면 VI가 나고 v2 옵션(ViEnabled=false)이면 체결되는 명령 쌍을 추가.

[P2] src/Hoga.Journal/Snapshot.cs:30-31 - 스냅샷이 엔진 record(`EngineState`, `ViTriggered`, `EngineOptions`)를 직접 직렬화하고 스냅샷 골든이 없다
  근거: 옛 P2 그대로. 숫자 enum, camelCase, `UnmappedMemberHandling.Disallow`라 엔진 record가 바뀌면 옛 스냅샷이 전부 폐기된다(전체 재생으로 안전하게 폴백). ADR에 "와이어 변경 시 버전 올림" 명시는 있으나 테스트로 잡히지 않는다. 고아 `.tmp`도 ADR상 운영자 정리로만 남아 있다.
  제안: 스냅샷 골든 1개 추가 또는 TASK-017에서 정리 정책과 함께 처리.

[P2] src/Hoga.Engine/MatchingEngine.State.cs:12 - 엔진에 새 상태 필드가 생길 때 Export 누락을 잡는 장치가 주석뿐이다
  근거: 현재는 누락이 없지만, 필드가 추가되면 해시에도 빠질 경우 스냅샷 복구가 조용히 다른 상태를 만들 수 있다.
  제안: 엔진 인스턴스 필드 목록을 리플렉션으로 고정하는 테스트(목록이 바뀌면 실패)를 엔진 테스트에 둔다.

[P2] src/Hoga.Journal/Recovery.Snapshots.cs:26-57 - 후보마다 저널 전체를 다시 읽고, observe가 있으면 꼬리를 두 번 재생한다
  근거: 후보 K개가 모두 불량이면 O(K×N) 읽기 + 전체 재생. PROGRESS 후속 항목에 이미 기록됨. 정합성 문제 아님.
  제안: 운영 기준 검토(TASK-017) 때 후보 수 상한 또는 한 번 순회로 모든 후보 묶음을 모으는 구조 고려.

[P2] src/Hoga.Journal/Recovery.Snapshots.cs:44-57 - 묶음이 맞으면 스냅샷 상태 내용 자체는 저널과 대조하지 않는다
  근거: 묶음은 "이 저널의 seq N 시점에 만든 파일"임을 보이고, 체크섬·상태 해시는 우발 손상만 잡는다. 작성 쪽 버그나 의도적 변조로 묶음은 맞고 상태가 틀리면, 꼬리 재생이 예외를 내지 않는 한 채택된다(`SnapshotRecoveryTests.cs:67-70`의 fake 상태가 바로 이 형태이며 꼬리 예외 때문에만 걸러진다). ADR에 "공격자 인증 아님"으로 수용되어 있고 1만 건 교차 검증이 Export 정확성을 받친다.
  제안: 기록만. 필요하면 진단 모드로 "스냅샷 채택 후 표본 검증(전체 재생 해시 비교)" 옵션을 나중에 둔다.

## 프로브 (임시 클론, 커밋 안 함)
- ImportState: VI 규칙 ID, 표시가 +1, 정적 참조 불일치, 단일가 seq 1, 공백 ID, 순번 > LastSequence, 상한 초과 가격, 규칙 ID 불일치, 해시 null, ID null 원소, ID 수 > seq, 기준가 0 → 12건 모두 거부.
- 복구: 잘린 저널 → ahead 거부 후 전체 재생, 다시 쓴 seq → checkpoint 거부 후 전체 재생, 작성자 열린 상태의 snapshot 복구 → IOException.

## 옛 003B 리뷰 P1 해소 표

| # | 옛 P1 | 상태 | 근거 |
|---|---|---|---|
| 1 | ImportState가 불변식 위반 상태를 받아들임(교차, 순번 중복, VI 시각/단계, 참조가·enum) | 해소 | `MatchingEngine.State.cs:24-29, 43-45, 51-69, 76-97`. 테스트 `StateImportTests` 15+6 사례, 프로브 12건 추가 거부. 남은 테스트 빈 곳은 P2 |
| 2 | 스냅샷이 저널에 묶이지 않아 다른 저널 스냅샷을 조용히 채택 | 해소 | `Snapshot.cs:11-24`(헤더 해시·줄 체크섬·누적 접두부), 파일명에 접두부 해시, `Recovery.Snapshots.cs:74-92` 대조. 테스트 `DifferentPrefixOrGenerationRejectsSnapshot…`. 잘린 저널 테스트는 P1 |
| 3 | 꼬리 재생 예외 시 폴백 없이 실패 | 해소 | `Recovery.Snapshots.cs:86-88`에서 후보 폐기 후 다음 후보·전체 재생. 테스트 `TailReplayFailureDiscardsCandidateAndFallsBack`(2), 진짜 저널 문제는 전체 재생에서 예외 `CandidateAndFullReplayReportGenuineTailEngineFailure` |
| 4 | 스냅샷 저장 실패가 세션을 fault시키고 이벤트를 못 돌려줌 | 해소 | `Journal.cs:324-338`: 저널 flush 실패만 fault, IO·권한 실패는 `LastSnapshotWarning`. 테스트 `SnapshotIoFailureReportsWarningAndDoesNotFaultSession`. IO 외 예외는 P2 |
| 5 | 핵심 경로 테스트 부재(a~g) | 해소 | a 거부 사례 `StateImportTests`, b 같은 seq 덮어쓰기 `IdenticalSequence…ReplaceExistingSnapshot`, c v1 저널 복구 `LegacyJournalRecovers…`·옵션 불일치 `MalformedSnapshot…("options")`, d 파일명·다른 저널 `MalformedSnapshot…("filename")`·`DifferentPrefix…`, e 꼬리 예외, f IO 실패, g 모르는 버전 Read 예외 `MalformedVersionOrOptionsAreRejectedAtRead`. 새로 빠진 잘린 저널 테스트는 별도 P1 |
