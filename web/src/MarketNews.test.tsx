import { act, cleanup, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import { App } from './App'
import type { MarketNews, Messages } from './api/contract'
import fixture from './api/fixtures/contract-v02.json'
import { FakeHub } from './api/fixtures/fakeHub'
import { MockMemberSource } from './api/mockMemberSource'
import { ServerMarketSource } from './api/serverMarketSource'

vi.mock('./CandleChart', () => ({ CandleChart: () => null }))
afterEach(() => { cleanup(); vi.useRealTimers() })

const round = '2026-12-08'
const earlier: MarketNews = { round, kind: 'Headline', atLogicalMs: 1_800_000, headline: '앞선 뉴스' }
const latest: MarketNews = { round, kind: 'PanicSell', atLogicalMs: 5_400_000, headline: '새로운 뉴스' }
const book: Messages['bookSnapshot'] = { ...fixture.bookSnapshot, phase: 'Continuous', symbol: 'HOGA' }
const notice = () => screen.queryByRole('status', { name: '새 장중 뉴스' })
const news = () => screen.getByRole('region', { name: '장중 뉴스' })

async function setup() {
  const hub = new FakeHub()
  const source = new ServerMarketSource({
    createHub: () => hub,
    fetcher: async (input) => String(input) === '/api/auth/csrf'
      ? Response.json({ token: 'fixture' }) : Response.json({}, { status: 401 }),
  })
  await act(async () => { render(<App source={source} />) })
  const emit = <K extends keyof Messages,>(name: K, data: Messages[K]) => act(() => hub.emit(name, JSON.stringify(data)))
  emit('bookSnapshot', book)
  return { emit, hub }
}

test('장세 메시지가 없으면 배지, 알림, 뉴스 목록이 없다', async () => {
  await setup()
  expect(screen.queryByText(/오늘의 장세/)).toBeNull()
  expect(screen.queryByRole('region', { name: '장중 뉴스' })).toBeNull()
  expect(notice()).toBeNull()
})

test('강세 배지와 이력을 보여 주고 새 뉴스 알림만 5초 뒤 사라진다', async () => {
  vi.useFakeTimers()
  const { emit } = await setup()
  emit('marketMood', { round, mood: 'Bullish', news: [earlier] })
  expect(within(screen.getByRole('region', { name: '시세 요약' })).getByText('오늘의 장세: 강세')).toBeDefined()
  expect(notice()).toBeNull()
  emit('marketNews', latest)
  expect(notice()?.textContent).toContain('새로운 뉴스')
  expect(within(news()).getAllByRole('listitem').map((item) => item.textContent?.trim()))
    .toEqual(['10:30:00 새로운 뉴스', '09:30:00 앞선 뉴스'])
  act(() => vi.advanceTimersByTime(4_999))
  expect(notice()).not.toBeNull()
  act(() => vi.advanceTimersByTime(1))
  expect(notice()).toBeNull()
  expect(within(news()).getAllByRole('listitem')).toHaveLength(2)
})

test('라운드 초기화와 재연결 때 기존 뉴스가 남지 않고 다른 라운드의 뉴스는 무시한다', async () => {
  const { emit, hub } = await setup()
  emit('marketMood', { round, mood: 'Volatile', news: [earlier] })
  emit('marketNews', latest)
  emit('marketReset', { symbol: 'HOGA', atUtc: '2026-12-08T20:00:00Z', reason: 'Daily' })
  emit('marketMood', { round: '2026-12-09', mood: 'Bearish', news: [] })
  emit('bookSnapshot', { ...book, seq: 0 })
  emit('marketNews', latest)
  expect(screen.getByText('오늘의 장세: 약세')).toBeDefined()
  expect(within(news()).queryByRole('list')).toBeNull()
  expect(notice()).toBeNull()
  act(() => hub.reconnecting?.())
  emit('bookSnapshot', { ...book, seq: 1 })
  expect(screen.queryByText(/오늘의 장세/)).toBeNull()
  expect(screen.queryByRole('region', { name: '장중 뉴스' })).toBeNull()
})

test('목 소스에도 장세와 뉴스 예시가 한 개 보인다', async () => {
  await act(async () => { render(<App source={new MockMemberSource()} speed={10} />) })
  expect(screen.getByText('오늘의 장세: 강세')).toBeDefined()
  expect(within(news()).getAllByRole('listitem')).toHaveLength(1)
  expect(notice()).toBeNull()
})
