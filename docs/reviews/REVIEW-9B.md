# REVIEW-9B

- 대상 저장소: `C:\Users\USER\dev\hoga-016w` (`task/TASK-016W`)
- 검토 범위: `8c2b057e83e5b8c3c6d7cd407f5ac84c4fbff17d..d8a12b7c12dffa1af3908909aa977b295037b485` (`git merge-base dev/service HEAD`..`HEAD`)
- 이슈 요약: HIGH 3, MEDIUM 2, LOW 1 (총 6건)
- 테스트 실행 결과 (`node .\node_modules\vitest\vitest.mjs --run`, `NODE_OPTIONS='--no-experimental-webstorage'`): 총 85개 중 84개 통과, 1개 실패 (`web/src/ServerApp.test.tsx:80` `localStorage` undefined 오류; `npm run test -- --run`은 pwsh 환경에서 `vitest` CLI 미인식으로 직접 실행함)

---

## Findings

### [HIGH] `web/src/App.tsx:74,78-88,93-105` - `marketReset` 또는 `syncing` 이후 같은 논리 날짜(`day = 0`)의 이전 세션 봉/체결이 새 차트에 유입될 수 있음
- **근거**: `acceptTime`(`web/src/App.tsx:66-72`)은 `day = Math.floor((ms + 9 * 3_600_000) / 86_400_000)`만 비교한다. `marketReset`(`78-82행`)이나 `syncing`(`74행`) 시 `activeDay = undefined`로 초기화되므로, 새 세션의 첫 `bookSnapshot`이 오기 전에 이전 세션의 지연된 `candle`이나 `trade`가 도착하면(예: 장중 `Admin` 초기화 또는 `Daily` 초기화로 양쪽 세션 모두 `09:00~23:59`, 즉 `day === 0` 구간인 경우) `acceptTime`이 이를 정상 수용하고 `activeDay = 0`으로 설정한다. 이후 새 세션의 `bookSnapshot`(`logicalTimeMs = 0`, 동일하게 `day === 0`)이 도착해도 `day < activeDay`가 거짓이므로 이전 세션의 봉과 체결이 새 세션 차트와 체결 목록에 그대로 남는다.
- **제안**: `marketReset` 수신 후 또는 `syncing` 상태에서 다음 `bookSnapshot`을 받기 전까지 이전 세션의 지연 메시지를 걸러낼 기준(예: `marketReset` 이후 첫 `bookSnapshot` 수신 전까지 일반 `trade`/`candle` 무시, 또는 서버 메시지 계약을 통한 세션/라운드 식별)을 도입한다.

### [HIGH] `web/src/App.tsx:59-64,74,84` - 초기화 신호(`marketReset`) 유실 후 재연결 시 새 세션의 복구 이력(`candle`/`trade`)이 `bookSnapshot` 도착 시점에 지워짐
- **근거**: `docs/api/CONTRACT.md`에 따라 서버는 재연결 직후 오늘의 `candle`과 최근 `trade`를 먼저 보내고 마지막에 `bookSnapshot`을 전송한다. `marketReset`을 놓친 상태에서 재연결되면 `status === 'syncing'`(`74행`)에서 `clearHistory()`만 실행되고 `lastBookSeq`는 이전 세션의 값이 유지된다. 이어서 새 세션의 `candle`과 `trade`가 먼저 도착해 상태를 채운 뒤 마지막에 새 세션의 `bookSnapshot`(작아진 `seq`)이 도착하면 `message.data.seq < lastBookSeq`(`84행`)가 참이 되어 `clearMarket()`이 호출되고, 방금 복구한 새 세션의 `candles`와 `trades`까지 `clearHistory()`로 지워진다.
- **제안**: `syncing` 중 `clearHistory()`로 이미 이전 이력을 비웠다면, 재연결 첫 `bookSnapshot`에서 `seq < lastBookSeq`를 감지했을 때 방금 수신한 이력까지 다시 지우지 않도록 구분하거나, `candle`/`trade` 시점에 세대 전환을 판별할 수 있는 식별자를 사용한다.

### [HIGH] `web/src/App.tsx:66-72,99-105` - 논리 시각 자정(`00:00`, `15 * 3_600_000`ms) 경과만으로 `clearMarket`을 호출하는 오탐(False Positive)
- **근거**: `acceptTime`은 `day > activeDay`일 때 무조건 `clearMarket(formatTime(ms) + ' 논리 시각')`을 호출한다. 실제 초기화(`marketReset`)나 시퀀스 역행 없이 거래가 논리 자정을 넘겨 계속되거나, 재연결 이력 재생 중 `23:59` 봉과 `00:00` 봉이 이어서 도착하면 `day`가 `0`에서 `1`로 바뀌면서 `clearMarket`이 오발동한다. 이로 인해 현재 세션의 봉·체결·주문 가격 입력(`price`)이 삭제되고 `MemberOrders`가 강제 재마운트되며 초기화 안내가 잘못 표시된다.
- **제안**: `logicalTimeMs`의 일자 변경만으로 시장 초기화를 판정하지 말고, `marketReset`, `seq` 역행, `accountUpdate.round` 변경 등 실제 세션 전환 신호를 기준으로 초기화한다.

### [MEDIUM] `web/src/App.tsx:59-64,84,89-92` - `clearMarket`이 `accountRound`와 `book`을 초기화하지 않아 중복 초기화 및 구버전 시세 잔존 발생
- **근거**: `clearMarket`(`60-64행`)은 `lastBookSeq`와 `activeDay`만 초기화하고 `accountRound`와 `book`은 초기화하지 않는다(`setBook(undefined)`는 `marketReset`에만 있음). 그 결과 (1) `bookSnapshot`의 `seq < lastBookSeq`로 `clearMarket`이 호출된 뒤 `accountUpdate`가 새 `round`로 도착하면 `accountRound !== message.data.round`(`90행`)가 다시 참이 되어 `clearMarket`이 중복 호출되고, 그사이에 들어온 새 세션의 `candles`/`trades`가 지워진다. (2) `accountUpdate`나 `acceptTime`(`candle`/`trade`)에 의해 `clearMarket`이 먼저 실행되고 새 `bookSnapshot`이 아직 오지 않은 동안 `book`에 이전 세션의 `lastPrice`, 호가창, `logicalTimeMs`, `vi`가 남는다. 이때 `AccountPanel`의 `markToMarket(account, book.lastPrice)`가 새 계좌 잔고와 이전 세션의 `lastPrice`를 섞어 평가액과 손익을 잘못 계산해 표시한다.
- **제안**: `clearMarket`에서 `accountRound = undefined`를 함께 초기화하고, `bookSnapshot` 외 경로에서 `clearMarket`이 호출될 때는 `setBook(undefined)`로 이전 세션 시세를 즉시 내린다.

### [MEDIUM] `web/src/App.tsx:84,93-98` - `marketReset` 유실 시 새 세션의 `seq >= lastBookSeq`인 경우(동일 시퀀스 포함) 초기화 미탐지(False Negative)
- **근거**: `bookSnapshot`은 `message.data.seq < lastBookSeq`만 검사한다(`84행`). `marketReset`이 유실된 채 재연결될 때 새 세션의 `seq`가 이미 이전 `lastBookSeq` 이상으로 진행되었거나(`lastBookSeq === 0`이고 새 `seq === 0`인 경우 포함), 같은 논리 날짜(`day === 0`)의 비로그인 상태 또는 당일 `Admin` 초기화(`round` 동일) 상황이면 모든 초기화 감지 조건이 거짓이 된다. 또한 `trade.seq`는 검사하지 않아 연결 유지 중 `marketReset` 유실 시 `bookSnapshot`보다 먼저 온 낮은 `seq`의 `trade`가 체결 목록에 그대로 추가된다.
- **제안**: `CONTRACT.md` 수준에서 실시간 시세 메시지에 세션/세대 구분자(`round` 또는 `epoch`)를 포함하는 방안을 검토하고, 클라이언트에서는 `seq === lastBookSeq` 등 경계 조건에서도 초기화 여부를 판단할 수 있는 보조 기준을 둔다.

### [LOW] `web/src/ServerApp.test.tsx:10,80,145-166` - 핵심 경계 경로 테스트 공백 및 `--no-experimental-webstorage` 환경 실패
- **근거**: `ServerApp.test.tsx:10`에서 `CandleChart`가 `<output>`으로 목킹되어 실제 차트 포매터/데이터 반영 경로는 실행되지 않는다. `145-166행` 테스트는 재연결 중 수신된 새 세션 `candle`/`trade`가 `bookSnapshot` 시퀀스 역행 감지로 지워지는 동작을 정상으로 단언하고 있으며, 동일/증가 `seq` 미탐지, `marketReset` 후 동일 날짜 지연 메시지 유입, `seq` 역행과 `accountUpdate` 동시 발생 시 중복 초기화 경로는 테스트되지 않았다. 또한 `--no-experimental-webstorage` 옵션 아래에서 `80행`의 `localStorage.getItem`이 `undefined` 접근으로 실패한다.
- **제안**: 재연결 이력 수신 순서(`candle`/`trade` -> `bookSnapshot`), 동일/증가 `seq` 경계, 동일 날짜 지연 메시지 차단, `seq` 역행 + `accountUpdate` 동시 처리 테스트를 추가한다. `80행`은 `localStorage` 미지원 환경에 대한 가드를 검토한다.
