import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import { App } from './App'
import { resetOnboardingSessionForTests } from './Onboarding'
import type { AccountTrade, Messages } from './api/contract'
import fixture from './api/fixtures/contract-v02.json'
import members from './api/fixtures/contract-v05.json'
import { FakeHub } from './api/fixtures/fakeHub'
import { MockMemberSource } from './api/mockMemberSource'
import { ServerMarketSource } from './api/serverMarketSource'

vi.mock('./CandleChart', () => ({ CandleChart: () => <div className="chart" /> }))
afterEach(() => { cleanup(); vi.restoreAllMocks(); localStorage.clear(); resetOnboardingSessionForTests() })

const guideName = '처음 하는 사람 안내'
const filledMessage = "체결됐습니다. 아래 '내 체결'에서 확인하세요"
const guide = () => screen.getByRole('region', { name: guideName })
const guideButton = (name: string) => fireEvent.click(within(guide()).getByRole('button', { name }))
const key = (id: string) => `hoga.onboarding.${id}`
const trade: AccountTrade = { orderId: fixture.accepted.orderId, side: 'Buy', price: 10_000, quantity: 100, logicalTimeMs: 0 }
const history = { ...trade, orderId: 'past' }
const account = { ...members.account, cash: 20_000_000 }
const book: Messages['bookSnapshot'] = { ...fixture.bookSnapshot, symbol: 'HOGA', phase: 'Continuous' }

async function mockMember(id: string) {
  const source = new MockMemberSource(42, 0.01)
  const base = await source.register({ nickname: '안내 회원', email: 'guide@example.invalid', password: crypto.randomUUID() })
  vi.spyOn(source, 'getMe').mockResolvedValue({ ...base, id, email: 'guide@example.invalid' })
  return source
}

async function serverMember(instant = false) {
  const hub = new FakeHub()
  let reject = !instant
  let trades = [history]
  const source = new ServerMarketSource({ createHub: () => hub, fetcher: async (url) => {
    switch (String(url)) {
      case '/api/auth/me': return Response.json(members.profile)
      case '/api/auth/csrf': return Response.json({ token: 'fixture' })
      case '/api/account': return Response.json(account)
      case '/api/account/orders': return Response.json([])
      case '/api/account/trades': return Response.json(trades)
      case '/api/orders':
        if (reject) { reject = false; return Response.json({ accepted: false, orderId: null, reason: 'AboveUpperLimit', ruleId: null }) }
        if (instant) trades = [trade, ...trades]
        return Response.json(fixture.accepted)
      default: return new Response(null, { status: 404 })
    }
  } })
  const emit = <K extends keyof Messages,>(name: K, data: Messages[K]) => act(() => hub.emit(name, JSON.stringify(data)))
  const result = render(<App source={source} />)
  emit('bookSnapshot', book)
  await screen.findByRole('table', { name: '내 체결 내역' })
  return { ...result, emit, fill: (item: AccountTrade) => { trades = [item, ...trades]; emit('accountUpdate', account) } }
}

test('첫 시장 방문에서 호가창을 강조하고, 호가 선택과 접수 후 다른 내 주문의 새 체결도 알린다', async () => {
  const scrolled: (string | null)[] = []
  const original = Object.getOwnPropertyDescriptor(Element.prototype, 'scrollIntoView')
  Object.defineProperty(Element.prototype, 'scrollIntoView', { configurable: true, value(this: Element) { scrolled.push(this.getAttribute('data-onboarding-target')) } })
  try {
    const { container, emit, fill } = await serverMember()
    const active = () => Array.from(container.querySelectorAll('[data-onboarding-target]'), (el) => el.getAttribute('data-onboarding-target'))
    expect(guide().textContent).toContain('1/3 · 호가창 읽기')
    expect(active()).toEqual(['book'])
    expect(guide().querySelector('[aria-live]')?.textContent).toBe('1/3 · 호가창 읽기')
    fireEvent.click(within(container.querySelector('.order-book') as HTMLElement).getAllByRole('button')[0])
    expect((screen.getByLabelText('가격(원)') as HTMLInputElement).value).not.toBe('')
    expect(guide().textContent).toContain('2/3 · 지정가 주문')
    expect(active()).toEqual(['order'])
    const submit = () => fireEvent.click(screen.getByRole('button', { name: '매수 주문' }))
    submit()
    await screen.findByText(/주문 거부:/)
    expect(guide().textContent).toContain('2/3 · 지정가 주문')
    submit()
    await screen.findByText('주문이 접수되었습니다.')
    expect(guide().textContent).toContain('3/3 · 체결 확인')
    expect(active()).toEqual(['fill', 'fill', 'fill'])
    expect(scrolled).toEqual(['book', 'order', 'fill'])
    expect(within(guide()).queryByText(filledMessage)).toBeNull()
    emit('trade', fixture.trade as Messages['trade'])
    expect(within(guide()).queryByText(filledMessage)).toBeNull()
    fill({ ...history, logicalTimeMs: 5_000 })
    await within(guide()).findByText(filledMessage)
    expect(active()).toEqual(['fill', 'fill', 'fill'])
    expect(localStorage.getItem(key(members.profile.id))).toBeNull()
  } finally {
    if (original) Object.defineProperty(Element.prototype, 'scrollIntoView', original)
    else Reflect.deleteProperty(Element.prototype, 'scrollIntoView')
  }
})

test('즉시 체결은 3단계에 표시되고 완료를 누른 뒤에만 저장하고 시세 요약으로 이동한다', async () => {
  const { container } = await serverMember(true)
  guideButton('다음')
  expect(guide().textContent).toContain('2/3 · 지정가 주문')
  fireEvent.click(screen.getByRole('button', { name: '매수 주문' }))
  await within(guide()).findByText(filledMessage)
  expect(guide().querySelector('[aria-live]')?.textContent).toBe('3/3 · 체결 확인')
  expect(localStorage.getItem(key(members.profile.id))).toBeNull()
  guideButton('완료')
  expect(screen.queryByRole('region', { name: guideName })).toBeNull()
  expect(container.querySelector('[data-onboarding-target]')).toBeNull()
  expect(localStorage.getItem(key(members.profile.id))).toBe('done')
  expect(document.activeElement).toBe(screen.getByRole('region', { name: '시세 요약' }))
})

test('앞 단계에서 생긴 내 체결도 기억하되 수동으로 3단계에 들어갈 때 표시한다', async () => {
  const { fill } = await serverMember()
  fill({ ...history, logicalTimeMs: 5_000 })
  await screen.findByText('09:00:05')
  expect(guide().textContent).toContain('1/3 · 호가창 읽기')
  expect(within(guide()).queryByText(filledMessage)).toBeNull()
  guideButton('다음')
  guideButton('다음')
  expect(within(guide()).getByText(filledMessage)).toBeDefined()
})

test('건너뛰기는 같은 회원의 재마운트에만 저장된다', async () => {
  const source = await mockMember('skip')
  const first = render(<App source={source} />)
  await screen.findByRole('region', { name: guideName })
  guideButton('건너뛰기')
  expect(localStorage.getItem(key('skip'))).toBe('done')
  expect(document.activeElement).toBe(screen.getByRole('region', { name: '시세 요약' }))
  first.unmount()
  const second = render(<App source={source} />)
  await screen.findByText('안내 회원')
  expect(screen.queryByRole('region', { name: guideName })).toBeNull()
  second.unmount()
  render(<App source={await mockMember('other')} />)
  expect((await screen.findByRole('region', { name: guideName })).textContent).toContain('1/3')
})

test('회원 메뉴의 다시 보기는 다른 탭에서 시장으로 돌아와 수동 3단계 완료를 허용한다', async () => {
  const source = await mockMember('replay')
  localStorage.setItem(key('replay'), 'done')
  render(<App source={source} />)
  const member = await screen.findByText('안내 회원')
  fireEvent.click(screen.getByRole('button', { name: '시즌' }))
  fireEvent.click(member)
  fireEvent.click(screen.getByRole('button', { name: '처음 안내 다시 보기' }))
  expect(screen.getByRole('button', { name: '시장 화면', pressed: true })).toBeDefined()
  expect(document.activeElement).toBe(within(guide()).getByRole('heading', { name: guideName }))
  expect(guide().textContent).toContain('1/3')
  guideButton('다음')
  guideButton('다음')
  expect(guide().textContent).toContain('3/3')
  guideButton('완료')
  expect(screen.queryByRole('region', { name: guideName })).toBeNull()
})

test('저장소 읽기와 쓰기 실패 시에도 같은 세션의 건너뛰기를 기억한다', async () => {
  const denied = () => { throw new DOMException('Storage disabled', 'SecurityError') }
  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(denied)
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(denied)
  const source = await mockMember('denied')
  const first = render(<App source={source} />)
  await screen.findByRole('region', { name: guideName })
  guideButton('건너뛰기')
  first.unmount()
  render(<App source={source} />)
  await screen.findByText('안내 회원')
  expect(screen.queryByRole('region', { name: guideName })).toBeNull()
})

test('비로그인 주문창에는 기존 로그인 문구 아래 가입 안내를 보여 준다', async () => {
  render(<App source={new MockMemberSource(42, 0.01)} />)
  const guest = await screen.findByText('가입하면 3단계 안내로 첫 주문을 도와드립니다')
  expect(guest.previousElementSibling?.textContent).toBe('로그인하면 주문할 수 있습니다')
  expect(guest.closest('.order-entry')).not.toBeNull()
  expect(screen.queryByRole('region', { name: guideName })).toBeNull()
})

test('모바일 재배치에 필요한 단일 패널 구조와 주문 키보드를 제공한다', async () => {
  const { container } = render(<App source={await mockMember('layout')} />)
  const lastRound = await screen.findByRole('region', { name: '지난 라운드 결과' })
  const summary = screen.getByRole('region', { name: '시세 요약' })
  expect(lastRound.compareDocumentPosition(summary) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  const expectClasses = (selector: string, names: string[]) => {
    const children = container.querySelector(selector)?.children
    expect(children?.length).toBe(names.length)
    names.forEach((name, index) => expect(children?.[index].classList.contains(name)).toBe(true))
  }
  expectClasses('.market', ['order-book', 'market-stack', 'member-stack'])
  expectClasses('.market-stack', ['market-chart', 'recent-trades', 'market-news'])
  expectClasses('.member-stack', ['panel', 'order-entry', 'member-orders', 'member-trades', 'member-explanation'])
  expect(screen.getByRole('region', { name: '내 계좌' }).parentElement?.classList.contains('member-stack')).toBe(true)
  for (const label of ['가격(원)', '수량(주)']) expect(screen.getByLabelText(label).getAttribute('inputmode')).toBe('numeric')
  expect(screen.getByRole('button', { name: '매수 주문' }).classList.contains('primary')).toBe(true)
})
