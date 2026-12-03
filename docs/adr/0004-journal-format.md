# ADR 0004: 입력 저널 형식과 스냅샷 복구

- 상태: 채택 (TASK-003A, TASK-003C 갱신)

## 형식
- UTF-8 BOM 없음, JSON Lines, LF 종료. 헤더 형식 버전 1·2(임의 지정).
- 각 줄은 `seq`, `type`, `payload`, `checksum`. 첫 줄은 seq=0, type=header.
- 헤더 payload: `formatVersion`, `basePrice`, `tickSizeRuleId`, 선택 `marketGeneration`(세대 GUID). `JournalHeader.Create`에서 엔진 옵션을 생략하면 기존 서버 호출과 골든 바이트를 유지하는 v1을 쓴다. v1은 `options` 필드를 허용하지 않으며 `ViEnabled=true`, `IsKospi200=false`, `RandomSeed=0`으로 읽는다. 옵션을 명시하면 v2이며 `options` 안의 `viEnabled`, `isKospi200`, `randomSeed` 세 필드는 필수다. 알 수 없는 버전은 헤더를 읽을 때, 호가 규칙 불일치는 엔진을 만들 때 예외다.
- 명령 seq는 1부터 연속 증가하며 payload 내부 Sequence와 같아야 한다.
- type은 place-limit/v1, cancel/v1, advance-time/v1(임의 지정). CLR 타입명 자동 로딩 없이 ICommandConverter를 명시적으로 등록한다. 새 명령은 변환기 하나를 등록한다. 미등록 타입은 UnknownCommandTypeException.
- 체크섬: invariant 10진 seq + LF + type + LF + payload 원본 JSON 텍스트를 UTF-8로 인코딩한 SHA-256 앞 16자리 소문자 hex. 헤더도 보호한다. 보안 인증이 아닌 우발적 손상 탐지용이다.

## 쓰기 / flush
- Append 전에 구조 검증(null 명령/주문 ID/계좌 ID, 정의되지 않은 Side, 미지원 엔진 명령, 마지막+1 아닌 seq)을 수행한다. 잘못된 구조는 기록하지 않으며 세션은 계속 사용 가능하다. 정상 OrderRejected는 기록한다. Append 성공 후 엔진을 적용한다. 쓰기 IO 실패 시 해당 명령은 엔진에 적용되지 않으며 writer와 세션은 중단한다. 실패 후 Dispose는 버퍼를 다시 flush하지 않는다.
- 기본 flushEvery=1(임의 지정): 매 명령 StreamWriter.Flush 후 FileStream.Flush(true). 승인된 입력 손실을 줄이는 쪽을 택했다. 하드웨어/OS의 영속성 보장 한계는 남는다.
- N개마다 flush 옵션은 처리량을 늘리지만 강제 종료 때 아직 flush하지 않은 최대 N-1개 입력을 잃을 수 있다. 이 비내구성 배치 모드는 flush 전에 엔진에 적용되고 호출자에게 반환된 마지막 배치를 잃을 수 있으므로, append-before-engine은 매 명령 디스크 영속성과 같지 않다. Dispose는 잔여 입력을 flush한다. 헤더는 즉시 flush한다.
- FileMode.CreateNew로 기존 파일 덮어쓰기 방지. 단일 소유자, 단일 스레드 API. `OpenExisting`은 기존 헤더와 명령을 검증하고 LF 없는 끝부분만 잘라낸 뒤 다음 순번부터 이어 쓴다.
- 경로는 생성자로 받으며 운영 호출자가 data/journal/ 아래를 선택한다. 디렉터리는 호출자가 준비한다.

## 복구와 검증
- 헤더 설정으로 새 엔진을 만들고 처음부터 입력을 재생한다. expectedHeader 옵션은 호출자가 기대한 설정과의 불일치를 탐지한다.
- LF가 없는 마지막 레코드만 버리고 줄 번호와 경고를 반환한다. 완성된 JSON이어도 LF가 없으면 미완료 레코드로 본다. 헤더 미완성은 복구 불가.
- LF로 종료된 줄의 JSON/UTF-8/체크섬 손상, seq 건너뜀, payload와 seq 불일치는 마지막 줄이어도 예외. 중간 손상을 건너뛰지 않는다.
- Reader는 한 줄씩 바이트를 읽고 완성된 줄만 엄격한 UTF-8로 해석한다. Commands는 지연 열거이며 파일을 복제하거나 명령 목록을 쌓지 않는다. Warnings는 열거 완료 후 확정된다. Recovery.Restore는 이벤트를 보관하지 않는다. ReplayVerifier는 새 엔진 두 개로 같은 파일을 스트리밍 재생하며 각 명령의 이벤트 수열과 seq 및 최종 상태 해시를 비교한다. 메모리는 엔진 상태와 현재 줄/현재 명령 이벤트 크기에 비례한다.
- 복구 중 엔진 예외는 줄 번호와 seq를 포함한 InvalidDataException으로 감싸며 원인은 InnerException으로 보존한다. 미등록 타입도 줄 번호와 seq를 포함하며 원래 UnknownCommandTypeException을 InnerException에 보존한다.
- 장점: 사람이 읽을 수 있고 독립적으로 손상을 확인할 수 있다. 단점: 긴 저널은 처음부터 재생하는 CPU/IO 비용이 크고, 단일 거대 레코드는 그 줄 크기만큼 메모리를 쓴다.

## 스냅샷
- 기본적으로 저장하지 않는다. `JournaledEngine`의 `snapshotDir`와 양의 `snapshotEvery=N`을 지정하면 N의 배수 명령을 적용한 뒤 저널을 디스크에 flush하고 스냅샷을 저장한다. 저널 flush 실패는 세션 실패지만, 스냅샷 IO·권한 실패는 이미 처리된 명령의 이벤트를 그대로 반환하고 `LastSnapshotWarning`으로 보고한다. 다음 성공한 저장이 이 경고를 지운다.
- 스냅샷 v1(임의 지정): BOM 없는 UTF-8 JSON `{payload,checksum}`. `payload`는 `formatVersion`, `seq`, `binding`, `state`. 전체 payload 원본 JSON의 SHA-256 소문자 hex가 `checksum`이다. `state`는 엔진 설정, 마지막 순번, 장부/순번/잔량, ID 이력, 단계, 참조가, VI와 종료 시각, PRNG 상태, 진단 카운터, 엔진 상태 해시를 저장한다. EngineState 레코드 기반이므로 와이어 변경 시 스냅샷 버전을 올린다. 저널은 독립적으로 재생 가능하다.
- `binding`은 `headerHash`(헤더 줄 전체의 SHA-256), `lineChecksum`(스냅샷 seq 레코드 체크섬), `prefixHash`(`H0=headerHash`, `Hi=SHA256(Hi-1의 소문자 hex + LF + 줄 i 원문)`). 해시는 UTF-8, 줄은 LF·CRLF 종결자 제외. 같은 헤더와 anchor 레코드라도 앞 명령이 다르면 사용할 수 없다. `MarketGeneration`이 포함되면 다른 세대도 거부한다. 바이트가 완전히 같은 접두부는 같은 재생 상태를 뜻한다. 해시는 우발적 손상 탐지용이고 공격자 인증이 아니다.
- 같은 디렉터리의 고유 `.tmp` 파일을 flush(true) 후 닫고 `File.Move(overwrite: true)`로 교체한다. 파일명은 20자리 seq, `-`, 누적 해시, `.snapshot.json`이다. 동일 저널 접두부의 같은 seq만 덮어쓴다. 강제 종료로 남은 고아 `.tmp`는 복구에서 무시하며 운영자가 정리한다. 전원 차단 시 디렉터리 메타데이터까지 보존한다는 보증은 아니다.
- `Recovery.Restore(..., snapshotDir: ...)`는 닫힌 저널에 공유 읽기 핸들을 유지하고 최신 후보부터 파일명/버전/전체 체크섬, 엔진 설정·불변식·상태 해시, 헤더와 anchor/접두부를 대조한다. 유효한 후보는 이후 명령만 엔진에 적용한다. 후보 손상·불일치·저널보다 앞선 순번·꼬리 엔진 예외는 `SnapshotWarnings`에 남기고 이전 후보, 마지막으로 전체 재생을 시도한다. 저널 레코드 자체가 손상되면 스냅샷으로 건너뛰지 않는다. LF 없는 끝부분은 기존 `Warnings`로 보고한다.
- `SnapshotSequence`는 채택됐을 때만 값이 있다. 이벤트 관찰 콜백이 있으면 채택 예정 후보의 꼬리를 먼저 검증한 뒤 다시 재생해 폐기된 후보의 이벤트를 전달하지 않는다. 접두부도 스트리밍 검사하므로 스냅샷은 엔진 재생 CPU를 줄이지 저널 전체 읽기를 건너뛰지는 않는다. 복구 시 작성자가 없어야 한다.

## 고정 와이어 DTO와 골든 파일 (리뷰 수정)
- 엔진 record 직접 직렬화를 제거했다. place-limit/v1 payload 필드는 순서대로 orderId, side, price, quantity, accountId, sequence, logicalTimeMs; cancel/v1은 orderId, sequence, logicalTimeMs다. side는 정확히 문자열 Buy/Sell만 허용한다.
- DTO의 모든 생성자 필드가 필수이며 null 식별자, 누락 필드, 알 수 없는 필드/Side를 거부한다. 고정 JsonPropertyName으로 CLR 속성명과 분리한다.
- tests/Hoga.Journal.Tests/Golden/basic.jsonl은 헤더 + a 매수(990,5) + b 매도(1010,3) + a 취소, 총 4줄. 이름과 샘플 값은 임의 지정. BOM 없는 UTF-8/LF 바이트와 재생 상태 해시 c295211d29702b6bd2cb699d72c724dc18f1852492c6937756111cf118656b15를 고정한다. 형식 변경 시 골든 테스트가 실패한다.
- 배포 전 초안 v1을 고정한 것이며 기존 엔진 record/PascalCase/숫자 enum 초안 파일은 지원하지 않는다. 향후 형식 변경은 버전/호환 정책과 새 골든 파일을 함께 설계한다.
- `Golden/options-v2.jsonl`은 위와 같은 명령에 비기본 옵션(false, true, 42)과 세대 UUID(임의 지정)를 넣는다. 바이트와 엔진 직접 처리 교차 검증, 고정 상태 해시 `a2891dc0c774c8b6b733dec9a490e3f919d4972f4ebb1bff33c72c3cfd016401`을 함께 확인한다.
