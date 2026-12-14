import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import { App } from './App'
import type { AccountOrder, BookSnapshot, Candle, Messages } from './api/contract'
import fixture from './api/fixtures/contract-v02.json'
import members from './api/fixtures/contract-v05.json'
import { FakeHub } from './api/fixtures/fakeHub'
import { ServerMarketSource } from './api/serverMarketSource'

vi.mock('./CandleChart', () => ({ CandleChart: ({ candles }: { candles: Candle[] }) => <output aria-label="봉 시작 시각">{candles.map(({ startMs }) => startMs).join(',')}</output> }))
afterEach(() => { cleanup(); sessionStorage.clear(); vi.useRealTimers() })

const resting: AccountOrder = { orderId: 'o-123', side: 'Buy', price: 10_000, quantity: 100, filledQuantity: 0, remainingQuantity: 100, status: 'Resting', createdAtMs: 0 }
function setup(isAdmin = false, stallCsrfRenewal = false) {
  const hub = new FakeHub()
  const fetcher = vi.fn<typeof fetch>()
  let orders: AccountOrder[] = []
  let csrfRequests = 0
  const account = { ...members.account, cash: 20_000_000_000 }
  const accountRequests = vi.fn(() => Response.json(orders))
  const request: typeof fetch = async (input, init) => {
    switch (String(input)) {
      case '/api/auth/me': if (init?.method === 'GET') return Response.json({ ...members.profile, isAdmin }); break
      case '/api/auth/csrf':
        if (stallCsrfRenewal && ++csrfRequests > 1) return new Promise(() => {})
        return Response.json({ token: 'fixture' })
      case '/api/account': return Response.json(account)
      case '/api/account/orders': return accountRequests()
      case '/api/account/trades': return Response.json([])
      case '/api/experiments/summary': return Response.json({}, { status: 404 })
    }
    return fetcher(input, init)
  }
  const source = new ServerMarketSource({ fetcher: request, createHub: () => hub })
  const book: BookSnapshot = { ...fixture.bookSnapshot, symbol: 'HOGA', phase: 'Continuous' }
  const emit = <K extends keyof Messages,>(name: K, data: Messages[K]) => act(() => { hub.emit(name, JSON.stringify(data)) })
  const showBook = (snapshot: BookSnapshot) => emit('bookSnapshot', snapshot)
  render(<App source={source} />)
  return { fetcher, book, emit, showBook, accountRequests, setOrders: (data: AccountOrder[]) => { orders = data }, reconnect: () => act(() => { hub.reconnecting?.() }), reconnected: () => act(() => { hub.reconnected?.() }) }
}

test('서버 모드 VI 값과 논리 시간 표기를 재연결 뒤 최신 스냅샷으로 갱신한다', () => {
  const { book, showBook, reconnect } = setup()
  expect(screen.getByText('시세 서버 연결 중')).toBeDefined()
  showBook(book)
  expect(screen.getByText('시세 서버 연결됨')).toBeDefined()
  reconnect()
  expect(screen.getByText('시세 서버 재연결 중')).toBeDefined()
  expect(screen.getByText(/마지막으로 받은 시세/)).toBeDefined()
  showBook({ ...book, seq: book.seq + 1, logicalTimeMs: 3610000, phase: 'CallAuction',
    vi: { ...fixture.vi, kind: 'Dynamic' }, expectedPrice: 10600, expectedQuantity: 1200 })
  const banner = screen.getByRole('status', { name: '변동성완화장치 진행 중' })
  expect(banner.textContent).toContain('110초 남음 (최대 30초 연장) · 거래소 논리 시간 기준')
  expect(banner.textContent).toContain('10,600원 / 1,200주')
  expect(banner.textContent).not.toContain('목 데이터 예시값')
  expect(screen.getByText('시세 서버 연결됨')).toBeDefined()
  expect(screen.queryByText(/마지막으로 받은 시세/)).toBeNull()
})

test('주문 설명은 서버 문장, 대기 순번, 규칙 ID를 표시한다', async () => {
  const { fetcher, book, showBook } = setup()
  fetcher.mockResolvedValueOnce(Response.json(fixture.accepted)).mockResolvedValueOnce(Response.json({ ...fixture.explanation, ruleId: 'R-VI-01' }))
  showBook(book)
  await screen.findByText('주문 가능 현금')
  fireEvent.click(screen.getByRole('button', { name: '매수 주문' }))
  expect(await screen.findByText(fixture.explanation.message)).toBeDefined()
  expect(screen.getByText('8번째')).toBeDefined()
  expect(screen.getByText('R-VI-01')).toBeDefined()
})

test('관리자 패널은 요청 실패를 표시하고 키 입력을 세션에만 저장한다', async () => {
  const { fetcher } = setup(true)
  const placeholder = '(not a credential)'
  fetcher.mockResolvedValueOnce(Response.json({ error: 'Unauthorized', message: '관리자 키가 필요합니다.' }, { status: 401 }))
  fireEvent.click(await screen.findByText('운영용 관리자 키'))
  const input = screen.getByLabelText('관리자 키') as HTMLInputElement
  expect(input.type).toBe('password')
  fireEvent.change(input, { target: { value: placeholder } })
  expect(sessionStorage.getItem('hoga.adminKey')).toBe(placeholder)
  expect(localStorage.getItem('hoga.adminKey')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: '팻 핑거' }))
  expect((await screen.findByRole('alert')).textContent).toBe('관리자 키가 필요합니다.')
})

test('이력이 연결 완료 알림보다 먼저 와도 동기화는 한 번만 비우고 재구성한다', async () => {
  const { book, emit, showBook, reconnect, reconnected } = setup()
  await act(async () => {})
  showBook(book)
  emit('candle', { ...fixture.candle, symbol: 'HOGA', startMs: 60_000 })
  emit('trade', { ...fixture.trade, symbol: 'HOGA', quantity: 70, aggressorSide: 'Buy' })
  reconnect()
  emit('candle', { ...fixture.candle, symbol: 'HOGA', startMs: 120_000 })
  expect(screen.getByText('시세 동기화 중')).toBeDefined()
  expect(screen.queryByRole('region', { name: '시세 요약' })).toBeNull()
  expect(screen.getByText('시세 불러오는 중')).toBeDefined()
  emit('trade', { ...fixture.trade, symbol: 'HOGA', quantity: 75, aggressorSide: 'Buy' })
  reconnected()
  showBook({ ...book, seq: book.seq + 1 })
  expect(screen.getByLabelText('봉 시작 시각').textContent).toBe('120000')
  const trades = within(screen.getByRole('region', { name: '최근 체결' }))
  expect(trades.getByText('75주')).toBeDefined()
  expect(trades.queryByText('70주')).toBeNull()
  expect(screen.queryByText(/시장이 초기화되었습니다/)).toBeNull()
})
test('시장 초기화는 체결·봉·내 주문을 비우고 안내를 표시한다', async () => {
  const { book, emit, fetcher, showBook, setOrders, accountRequests } = setup()
  showBook(book)
  emit('candle', { ...fixture.candle, symbol: 'HOGA', startMs: 60_000 })
  emit('trade', { ...fixture.trade, symbol: 'HOGA', quantity: 75, aggressorSide: 'Buy' })
  fetcher.mockResolvedValueOnce(Response.json(fixture.accepted)).mockResolvedValueOnce(Response.json(fixture.explanation))
  await screen.findByText('주문 가능 현금')
  fireEvent.click(screen.getByRole('button', { name: '매수 주문' }))
  setOrders([resting])
  expect(await screen.findByRole('button', { name: 'o-123 취소' })).toBeDefined()
  const queriesBeforeReset = accountRequests.mock.calls.length
  setOrders([])
  expect(screen.getByLabelText('봉 시작 시각').textContent).toBe('60000')
  expect(within(screen.getByRole('region', { name: '최근 체결' })).getByText('75주')).toBeDefined()
  act(() => {
    emit('marketReset', { symbol: 'HOGA', atUtc: '2026-11-25T20:00:00Z', reason: 'Daily' })
    showBook({ ...book, seq: 0, logicalTimeMs: 0, asks: [], bids: [] })
  })
  expect(screen.getByText(/시장이 초기화되었습니다/)).toBeDefined()
  expect(await screen.findByText('접수된 주문이 없습니다.')).toBeDefined()
  expect(accountRequests.mock.calls.length).toBeGreaterThan(queriesBeforeReset)
  expect(screen.getByLabelText('봉 시작 시각').textContent).toBe('')
  expect(within(screen.getByRole('region', { name: '최근 체결' })).getByText('첫 체결 대기 중')).toBeDefined()
  expect(screen.queryByRole('button', { name: 'o-123 취소' })).toBeNull()
})

test.each([0, fixture.bookSnapshot.seq, fixture.bookSnapshot.seq + 1])('초기화 신호 유실 후 재연결 seq %s에서도 새 이력과 입력 가격을 보존한다', async (seq) => {
  const { book, emit, showBook, reconnect, reconnected, setOrders } = setup()
  setOrders([resting])
  showBook(book)
  await screen.findByRole('button', { name: 'o-123 취소' })
  fireEvent.change(screen.getByLabelText('가격(원)'), { target: { value: '11000' } })
  emit('candle', { ...fixture.candle, symbol: 'HOGA', startMs: 180_000 })
  emit('trade', { ...fixture.trade, symbol: 'HOGA', quantity: 70, aggressorSide: 'Buy' })
  setOrders([])
  reconnect()
  reconnected()
  expect(screen.queryByRole('region', { name: '시세 요약' })).toBeNull()
  expect(screen.queryByRole('region', { name: '최근 체결' })).toBeNull()
  emit('candle', { ...fixture.candle, symbol: 'HOGA', startMs: 60_000 })
  emit('trade', { ...fixture.trade, symbol: 'HOGA', quantity: 75, aggressorSide: 'Buy' })
  showBook({ ...book, seq })
  expect(await screen.findByText('접수된 주문이 없습니다.')).toBeDefined()
  expect(screen.getByLabelText('봉 시작 시각').textContent).toBe('60000')
  const trades = within(screen.getByRole('region', { name: '최근 체결' }))
  expect(trades.getByText('75주')).toBeDefined()
  expect(trades.queryByText('70주')).toBeNull()
  expect((screen.getByLabelText('가격(원)') as HTMLInputElement).value).toBe('11000')
  expect(screen.queryByText(/시장이 초기화되었습니다/)).toBeNull()
})
test('서버 429는 주문 화면에서 한국어 안내를 표시한다', async () => {
  const { book, fetcher, showBook } = setup()
  fetcher.mockResolvedValueOnce(Response.json({ error: 'TooManyRequests' }, { status: 429 }))
  showBook(book)
  await screen.findByText('주문 가능 현금')
  fireEvent.click(screen.getByRole('button', { name: '매수 주문' }))
  expect((await screen.findByRole('alert')).textContent?.trim()).toBe('요청이 너무 잦습니다')
})

test('서버 이력과 라이브에서 동일 seq의 체결을 개별 행으로 표시한다', () => {
  const { book, emit, showBook } = setup()
  const trade = { ...fixture.trade, symbol: 'HOGA', seq: book.seq - 1, quantity: 75, aggressorSide: 'Buy' } as const
  emit('trade', trade)
  emit('trade', { ...trade, quantity: 80 })
  showBook(book)
  const trades = within(screen.getByRole('region', { name: '최근 체결' }))
  const quantities = () => trades.getAllByRole('row').slice(1).map((row) => within(row).getAllByRole('cell')[2].textContent)
  expect(quantities()).toEqual(['80주', '75주'])
  const liveTrade = { ...trade, seq: book.seq + 1, quantity: 120 }
  emit('trade', liveTrade)
  emit('trade', liveTrade)
  expect(quantities()).toEqual(['120주', '120주', '80주', '75주'])
})

test('서버 실험 화면은 demo 별칭으로 조회한다', async () => {
  const { fetcher } = setup()
  fetcher.mockResolvedValueOnce(Response.json({}, { status: 404 }))
  fireEvent.click(screen.getByRole('button', { name: '실험 화면' }))
  expect(await screen.findByText('실험을 찾을 수 없습니다.')).toBeDefined()
  expect(fetcher.mock.calls.map(([url]) => url)).toContain('/api/experiments/demo')
})

test.each([['Filled', '체결 완료'], ['Cancelled', '취소'], ['Rejected', '거부']] as const)('%s 상태는 취소 버튼을 표시하지 않는다', async (status, label) => {
  const { fetcher, book, showBook, setOrders } = setup()
  setOrders([{ ...resting, status, remainingQuantity: 0 }])
  showBook(book)
  fetcher.mockResolvedValueOnce(Response.json(fixture.accepted))
    .mockResolvedValueOnce(Response.json({ ...fixture.explanation, status, remainingQuantity: 0 }))
  await screen.findByText('주문 가능 현금')
  fireEvent.click(screen.getByRole('button', { name: '매수 주문' }))
  expect(await screen.findByText(label)).toBeDefined()
  expect(screen.queryByRole('button', { name: 'o-123 취소' })).toBeNull()
})

test('accountUpdate가 미선택 주문 상태와 계좌를 갱신한다', async () => {
  const { book, showBook, emit, setOrders } = setup()
  setOrders([resting, { ...resting, orderId: 'o-124', status: 'WaitingAuction' }])
  showBook(book)
  expect(await screen.findByRole('button', { name: 'o-123 취소' })).toBeDefined()
  expect(screen.getByText('단일가 대기')).toBeDefined()
  setOrders([{ ...resting, status: 'Filled', remainingQuantity: 0 }, { ...resting, orderId: 'o-124', status: 'PartiallyFilled', remainingQuantity: 50 }])
  emit('accountUpdate', members.account)
  expect(screen.getByText('9,000,000원')).toBeDefined()
  expect(screen.getByText('+2.77%')).toBeDefined()
  expect(await screen.findByText('체결 완료')).toBeDefined()
  expect(screen.queryByRole('button', { name: 'o-123 취소' })).toBeNull()
  expect(screen.getByText('부분 체결')).toBeDefined()
  expect(screen.getByRole('button', { name: 'o-124 취소' })).toBeDefined()
})

test('단일가 진입과 종료에서 accountUpdate 없이 내 주문 상태를 다시 조회한다', async () => {
  const { book, showBook, setOrders } = setup()
  setOrders([resting])
  showBook(book)
  expect(await screen.findByText('대기 중')).toBeDefined()
  setOrders([{ ...resting, status: 'WaitingAuction' }])
  showBook({ ...book, seq: book.seq + 1, phase: 'CallAuction', vi: { ...fixture.vi, kind: 'Dynamic' } })
  expect(await screen.findByText('단일가 대기')).toBeDefined()
  setOrders([resting])
  showBook({ ...book, seq: book.seq + 2 })
  expect(await screen.findByText('대기 중')).toBeDefined()
})

test.each(['', '0', '-1', '1.5', '1000001', '9007199254740993'])('수량 %j은 서버에 전송하지 않는다', async (quantity) => {
  const { fetcher, book, showBook } = setup()
  showBook(book)
  await screen.findByText('주문 가능 현금')
  fireEvent.change(screen.getByLabelText('수량(주)'), { target: { value: quantity } })
  fireEvent.click(screen.getByRole('button', { name: '매수 주문' }))
  expect(screen.getByRole('alert').textContent).toContain('1~1,000,000')
  expect(fetcher).not.toHaveBeenCalled()
})

test.each([1, 1_000_000])('수량 경계 %s를 서버에 전달한다', async (quantity) => {
  const { fetcher, book, showBook } = setup()
  showBook(book)
  fetcher.mockResolvedValueOnce(Response.json(fixture.accepted)).mockResolvedValueOnce(Response.json(fixture.explanation))
  await screen.findByText('주문 가능 현금')
  fireEvent.change(screen.getByLabelText('수량(주)'), { target: { value: String(quantity) } })
  fireEvent.click(screen.getByRole('button', { name: '매수 주문' }))
  expect(await screen.findByText(fixture.explanation.message)).toBeDefined()
  expect(JSON.parse(String(fetcher.mock.calls[0][1]?.body)).quantity).toBe(quantity)
})

test.each([['InsufficientCash', '매수 가능 현금이 부족합니다.'], ['InsufficientShares', '매도 가능 수량이 부족합니다.']])('서버 잔고 거부 %s를 표시한다', async (reason, message) => {
  const { fetcher, book, showBook } = setup()
  fetcher.mockResolvedValueOnce(Response.json({ accepted: false, orderId: null, ruleId: null, reason }))
  showBook(book)
  await screen.findByText('주문 가능 현금')
  if (reason === 'InsufficientShares') fireEvent.click(screen.getByRole('button', { name: '매도' }))
  fireEvent.click(screen.getByRole('button', { name: reason === 'InsufficientShares' ? '매도 주문' : '매수 주문' }))
  expect((await screen.findByRole('alert')).textContent).toContain(message)
})

test('타인 체결로 시세만 바뀌면 묶인 현금과 주식을 포함해 계좌 평가를 다시 계산한다', async () => {
  const { book, showBook, emit, accountRequests } = setup()
  showBook({ ...book, lastPrice: 9_450 })
  await screen.findByText('주문 가능 현금')
  const account = within(screen.getByRole('region', { name: '내 계좌' }))
  emit('accountUpdate', { ...members.account, sharesOnHold: 10, lastPrice: 9_450, valuation: 19_989_500, pnl: -10_500, returnBp: -5 })
  expect(account.getByText('19,989,500원')).toBeDefined()
  expect(account.getByText('-0.05%')).toBeDefined()
  const before = accountRequests.mock.calls.length

  showBook({ ...book, seq: book.seq + 1, lastPrice: 9_380 })
  expect(account.getByText('19,911,800원')).toBeDefined()
  expect(account.getByText('-88,200원')).toBeDefined()
  expect(account.getByText('-0.44%')).toBeDefined()
  expect(account.queryByText('19,989,500원')).toBeNull()
  expect(accountRequests).toHaveBeenCalledTimes(before)
})

test.each(['로그아웃', '탈퇴'])('%s 성공 시 토큰 재발급을 기다리지 않고 계좌와 내 주문을 비운다', async (action) => {
  const { book, emit, fetcher, showBook, setOrders } = setup(false, true)
  setOrders([resting])
  showBook(book)
  await screen.findByRole('button', { name: 'o-123 취소' })
  expect(screen.getByRole('region', { name: '내 계좌' })).toBeDefined()
  fetcher.mockResolvedValueOnce(new Response(null, { status: 204 }))
  fireEvent.click(screen.getByText(members.profile.nickname))
  fireEvent.click(screen.getByRole('button', { name: action }))
  if (action === '탈퇴') {
    fireEvent.change(screen.getByLabelText('비밀번호'), { target: { value: crypto.randomUUID() } })
    fireEvent.click(screen.getByRole('button', { name: '탈퇴하기' }))
  }
  await screen.findByRole('button', { name: '로그인/가입' })
  expect(screen.queryByRole('region', { name: '내 계좌' })).toBeNull()
  showBook(book)
  expect(screen.getByText('로그인하면 주문할 수 있습니다')).toBeDefined()
  emit('accountUpdate', members.account)
  expect(screen.queryByRole('region', { name: '내 계좌' })).toBeNull()
  expect(screen.queryByRole('heading', { name: '내 주문' })).toBeNull()
  expect(screen.queryByRole('table', { name: '내 체결 내역' })).toBeNull()
})


test('논리 자정을 넘어도 봉·체결·입력 가격을 초기화하지 않는다', async () => {
  const { book, emit, showBook } = setup()
  const midnight = 15 * 3_600_000
  showBook({ ...book, logicalTimeMs: midnight - 60_000 })
  await screen.findByText('주문 가능 현금')
  fireEvent.change(screen.getByLabelText('가격(원)'), { target: { value: '11000' } })
  emit('candle', { ...fixture.candle, symbol: 'HOGA', startMs: midnight - 60_000 })
  emit('trade', { ...fixture.trade, symbol: 'HOGA', logicalTimeMs: midnight - 1, quantity: 75, aggressorSide: 'Buy' })
  emit('candle', { ...fixture.candle, symbol: 'HOGA', startMs: midnight })
  emit('trade', { ...fixture.trade, symbol: 'HOGA', logicalTimeMs: midnight, quantity: 80, aggressorSide: 'Buy' })
  showBook({ ...book, logicalTimeMs: midnight })
  expect(screen.getByLabelText('봉 시작 시각').textContent).toBe(`${midnight - 60_000},${midnight}`)
  const trades = within(screen.getByRole('region', { name: '최근 체결' }))
  expect(trades.getByText('75주')).toBeDefined()
  expect(trades.getByText('80주')).toBeDefined()
  expect((screen.getByLabelText('가격(원)') as HTMLInputElement).value).toBe('11000')
  expect(screen.queryByText(/시장이 초기화되었습니다/)).toBeNull()
})

test('연결 유지 중 호가 순번 역행만으로 봉·주문·입력 가격을 초기화하지 않는다', async () => {
  const { book, emit, showBook, setOrders } = setup()
  setOrders([resting])
  showBook(book)
  await screen.findByRole('button', { name: 'o-123 취소' })
  emit('candle', { ...fixture.candle, symbol: 'HOGA', startMs: 60_000 })
  fireEvent.change(screen.getByLabelText('가격(원)'), { target: { value: '11000' } })
  showBook({ ...book, seq: 0, logicalTimeMs: 0 })
  expect(screen.getByRole('button', { name: 'o-123 취소' })).toBeDefined()
  expect(screen.getByLabelText('봉 시작 시각').textContent).toBe('60000')
  expect((screen.getByLabelText('가격(원)') as HTMLInputElement).value).toBe('11000')
  expect(screen.queryByText(/시장이 초기화되었습니다/)).toBeNull()
})

test('계좌 라운드 변경은 계좌만 갱신하고 시장과 입력 가격을 보존한다', async () => {
  const { book, emit, showBook } = setup()
  showBook(book)
  await screen.findByText('주문 가능 현금')
  emit('accountUpdate', { ...members.account, round: '2026-11-25' })
  emit('candle', { ...fixture.candle, symbol: 'HOGA', startMs: 60_000 })
  emit('trade', { ...fixture.trade, symbol: 'HOGA', quantity: 75, aggressorSide: 'Buy' })
  fireEvent.change(screen.getByLabelText('가격(원)'), { target: { value: '11000' } })
  emit('accountUpdate', { ...members.account, round: '2026-11-26', cash: 8_000_000 })
  expect(within(screen.getByRole('region', { name: '내 계좌' })).getByText('8,000,000원')).toBeDefined()
  expect(screen.getByLabelText('봉 시작 시각').textContent).toBe('60000')
  expect(within(screen.getByRole('region', { name: '최근 체결' })).getByText('75주')).toBeDefined()
  expect((screen.getByLabelText('가격(원)') as HTMLInputElement).value).toBe('11000')
  expect(screen.queryByText(/시장이 초기화되었습니다/)).toBeNull()
})

test.each(['reset-first', 'account-first'])('marketReset과 accountUpdate 순서 %s에서도 한 번만 초기화하고 새 장 데이터를 보존한다', async (order) => {
  const { book, emit, showBook } = setup()
  showBook(book)
  await screen.findByText('주문 가능 현금')
  emit('accountUpdate', { ...members.account, round: '2026-11-25' })
  emit('candle', { ...fixture.candle, symbol: 'HOGA', startMs: 180_000 })
  const nextAccount = { ...members.account, round: '2026-11-26' }
  if (order === 'account-first') emit('accountUpdate', nextAccount)
  emit('marketReset', { symbol: 'HOGA', atUtc: '2026-11-25T20:00:00Z', reason: 'Daily' })
  expect(screen.queryByRole('region', { name: '시세 요약' })).toBeNull()
  const notice = screen.getByText(/시장이 초기화되었습니다/)
  showBook({ ...book, seq: 0 })
  await screen.findByText('주문 가능 현금')
  fireEvent.change(screen.getByLabelText('가격(원)'), { target: { value: '12000' } })
  emit('candle', { ...fixture.candle, symbol: 'HOGA', startMs: 60_000 })
  emit('trade', { ...fixture.trade, symbol: 'HOGA', quantity: 75, aggressorSide: 'Buy' })
  emit('accountUpdate', nextAccount)
  expect(screen.getAllByText(/시장이 초기화되었습니다/)).toHaveLength(1)
  expect(screen.getByText(/시장이 초기화되었습니다/)).toBe(notice)
  expect(screen.getByLabelText('봉 시작 시각').textContent).toBe('60000')
  expect(within(screen.getByRole('region', { name: '최근 체결' })).getByText('75주')).toBeDefined()
  expect((screen.getByLabelText('가격(원)') as HTMLInputElement).value).toBe('12000')
})

test.each([
  ['2026-11-25T20:00:00Z', '26. 11. 26. 오전 5:00:00 한국시간'],
  ['2026-11-25T06:00:00Z', '26. 11. 25. 오후 3:00:00 한국시간'],
])('초기화 시각 %s의 한국 날짜와 오전/오후를 표시한다', (atUtc, expected) => {
  const { book, emit, showBook } = setup()
  emit('marketReset', { symbol: 'HOGA', atUtc, reason: 'Admin' })
  showBook({ ...book, seq: 0, logicalTimeMs: 0 })
  expect(screen.getByText(/시장이 초기화되었습니다/).textContent).toBe(`시장이 초기화되었습니다 (${expected})`)
  expect(screen.getByText('시각축: 거래소 논리 시각 기준 (09:00 + 경과 시간)')).toBeDefined()
})

test.each(['invalid', ''])('잘못된 초기화 시각 %j도 예외 없이 초기화하고 대체 문구를 표시한다', (atUtc) => {
  const { book, emit, showBook } = setup()
  showBook(book)
  emit('candle', { ...fixture.candle, symbol: 'HOGA', startMs: 60_000 })
  expect(() => emit('marketReset', { symbol: 'HOGA', atUtc, reason: 'Admin' })).not.toThrow()
  expect(screen.getByText(/시장이 초기화되었습니다/).textContent).toBe('시장이 초기화되었습니다 (시각 알 수 없음)')
  expect(screen.queryByRole('region', { name: '시세 요약' })).toBeNull()
  showBook(book)
  expect(screen.getByLabelText('봉 시작 시각').textContent).toBe('')
})