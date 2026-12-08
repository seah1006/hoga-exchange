import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import { App } from './App'
import { RankingPanel } from './Members'
import type { Ranking } from './api/contract'
import { MockMemberSource } from './api/mockMemberSource'
import { FakeHub } from './api/fixtures/fakeHub'
import { ServerMarketSource } from './api/serverMarketSource'

vi.mock('./CandleChart', () => ({ CandleChart: () => null }))
afterEach(() => { cleanup(); vi.useRealTimers() })

test('호가전쟁 브랜딩, 탭 순서와 관리자 메뉴 위치가 맞다', async () => {
  const fetcher: typeof fetch = async (url) => {
    if (url === '/api/auth/me') return Response.json({ id: 'u-test-admin', nickname: '목 관리자', isAdmin: true })
    if (url === '/api/me/summary') return Response.json({ season: '2026-W50', tier: 'blueChip', seasonPoints: 330, seasonRank: 1, nextTierAt: 430, lastRound: null })
    if (url === '/api/auth/csrf') return Response.json({ token: 'fixture' })
    return new Response(null, { status: 404 })
  }
  const source = new ServerMarketSource({ fetcher, createHub: () => new FakeHub() })
  render(<App source={source} />)
  const nav = within(screen.getByRole('navigation', { name: '화면 선택' }))
  expect(screen.getByRole('heading', { level: 1 }).textContent).toBe('호가전쟁')
  expect(screen.getByText('주식 투자 경쟁 게임 · 서버 데이터')).toBeDefined()
  const badge = await screen.findByText('우량주')
  expect(badge.closest('summary')?.textContent).toBe('목 관리자 우량주')
  expect(nav.getAllByRole('button').map((button) => button.textContent)).toEqual(['시장 화면', '라운드 순위', '시즌', '내 기록', '규칙 연구소', '운영', '시연'])
  expect(nav.getByRole('button', { name: '시장 화면', pressed: true })).toBeDefined()
  fireEvent.click(nav.getByRole('button', { name: '시즌' }))
  expect(nav.getByRole('button', { name: '시즌', pressed: true })).toBeDefined()
  await screen.findByText('해당 시즌이 없습니다.')
})

test('회원 요약이 실패해도 목 시장을 표시하고 배지와 결과 카드만 숨긴다', async () => {
  const source = new MockMemberSource(42, 0.01)
  const { nickname } = await source.register({ nickname: '요약 없음', email: 'summary@example.invalid', password: crypto.randomUUID() })
  const load = vi.spyOn(source, 'getMySummary').mockRejectedValueOnce(new Error('summary unavailable'))
  render(<App source={source} />)
  const menu = await screen.findByText(nickname)
  expect(load).toHaveBeenCalledOnce()
  expect(menu.querySelector('.badge')).toBeNull()
  expect(screen.queryByRole('region', { name: '지난 라운드 결과' })).toBeNull()
  const market = within(screen.getByRole('region', { name: '시세 요약' }))
  expect(market.getByText('라운드 종료까지')).toBeDefined()
  expect(market.getByRole('timer', { name: '라운드 종료까지' }).textContent).toMatch(/\d{2}:\d{2}:\d{2}$/)
})

const ranking: Ranking = { round: '2026-12-08', updatedAtUtc: '2026-12-08T20:00:00Z', me: null,
  entries: [{ rank: 1, nickname: '순위 참가자', returnBp: 0, valuation: 20_000_000 }] }

test('라운드 점수는 보너스를 합산하고 현재는 예상, 과거는 확정으로 표시한다', async () => {
  const source = new MockMemberSource(42, 1)
  const past = (await source.getRankingRounds())[0]
  vi.spyOn(source, 'getRanking').mockImplementation(async (round) => ({ ...ranking, entries: [{ ...ranking.entries[0], roundPoints: round ? 0 : 20, rankBonus: round ? 0 : 15 }] }))
  render(<RankingPanel source={source} reset={0} />)
  expect(await screen.findByRole('columnheader', { name: '라운드 점수 (예상)' })).toBeDefined()
  expect(screen.getByRole('cell', { name: '35 (+15)' })).toBeDefined()
  fireEvent.change(screen.getByLabelText('조회할 라운드'), { target: { value: past } })
  expect(await screen.findByRole('columnheader', { name: '라운드 점수 (확정)' })).toBeDefined()
  expect(screen.getByRole('cell', { name: '0' })).toBeDefined()
})

test('구 서버 랭킹은 점수 열 없이 기존 순위를 유지한다', async () => {
  const source = new MockMemberSource(42, 1)
  vi.spyOn(source, 'getRanking').mockResolvedValue(ranking)
  render(<RankingPanel source={source} reset={0} />)
  expect(await screen.findByRole('cell', { name: '순위 참가자' })).toBeDefined()
  expect(screen.queryByRole('columnheader', { name: /라운드 점수/ })).toBeNull()
})

test('라운드 카운트다운은 1초마다 갱신하고 시장 탭을 떠나면 멈춘다', async () => {
  vi.useFakeTimers()
  vi.setSystemTime(new Date('2026-12-08T04:59:59+09:00'))
  const source = new MockMemberSource(42, 0.01)
  render(<App source={source} />)
  await act(async () => {})
  const time = () => screen.getByRole('timer', { name: '라운드 종료까지' }).textContent
  expect(screen.getByRole('timer', { name: '라운드 종료까지' }).title).toBe('서울 05:00 기준')
  expect(time()).toContain('00:00:01')
  act(() => vi.advanceTimersByTime(1000))
  expect(time()).toContain('24:00:00')
  const timers = vi.getTimerCount()
  await act(async () => { fireEvent.click(screen.getByRole('button', { name: '규칙 연구소' })) })
  expect(screen.queryByRole('timer', { name: '라운드 종료까지' })).toBeNull()
  expect(vi.getTimerCount()).toBe(timers - 1)
})

test('로그아웃하면 실제 시장의 결과 카드와 등급 배지가 사라진다', async () => {
  const source = new MockMemberSource(42, 0.01)
  await source.register({ nickname: '결과 확인', email: 'result@example.invalid', password: crypto.randomUUID() })
  render(<App source={source} />)
  expect(await screen.findByRole('region', { name: '지난 라운드 결과' })).toBeDefined()
  fireEvent.click(screen.getByText('결과 확인'))
  fireEvent.click(screen.getByRole('button', { name: '로그아웃' }))
  expect(await screen.findByRole('button', { name: '로그인/가입' })).toBeDefined()
  expect(screen.queryByRole('region', { name: '지난 라운드 결과' })).toBeNull()
  expect(screen.queryByText('동전주')).toBeNull()
})

async function mountMemberAt(isoTime: string) {
  vi.useFakeTimers()
  vi.setSystemTime(new Date(isoTime))
  const source = new MockMemberSource(42, 0.01)
  await source.register({ nickname: '요약 확인', email: 'refresh@example.invalid', password: crypto.randomUUID() })
  return { source, load: vi.spyOn(source, 'getMySummary') }
}
const advance = (ms: number) => act(async () => { await vi.advanceTimersByTimeAsync(ms) })

test('요약 실패로 감춘 배지와 지난 라운드 결과를 30초 재시도 후 복구한다', async () => {
  const { source, load } = await mountMemberAt('2026-12-08T03:00:00+09:00')
  load.mockRejectedValueOnce(new Error('summary unavailable'))
  render(<App source={source} />)
  await act(async () => {})
  expect(load).toHaveBeenCalledTimes(1)
  await advance(29_999)
  expect(load).toHaveBeenCalledTimes(1)
  expect(screen.queryByText('동전주')).toBeNull()
  await advance(1)
  expect(load).toHaveBeenCalledTimes(2)
  expect(screen.getByText('동전주')).toBeDefined()
  expect(screen.getByRole('region', { name: '지난 라운드 결과' })).toBeDefined()
  await advance(30_000)
  expect(load).toHaveBeenCalledTimes(2)
})

test('요약 재시도는 최초 호출 이후 최대 3번이고 언마운트하면 취소된다', async () => {
  const { source, load } = await mountMemberAt('2026-12-08T03:00:00+09:00')
  load.mockRejectedValue(new Error('summary unavailable'))
  const first = render(<App source={source} />)
  await act(async () => {})
  await advance(150_000)
  expect(load).toHaveBeenCalledTimes(4)
  first.unmount()
  load.mockClear()
  const second = render(<App source={source} />)
  await act(async () => {})
  expect(load).toHaveBeenCalledOnce()
  second.unmount()
  await advance(60_000)
  expect(load).toHaveBeenCalledOnce()
})

test('marketReset 없이 서울 05:00을 넘겨도 요약과 지난 라운드 결과를 갱신한다', async () => {
  const { source, load } = await mountMemberAt('2026-12-08T04:59:59+09:00')
  const summary = await source.getMySummary()
  load.mockClear()
  load.mockResolvedValueOnce(summary).mockResolvedValueOnce({ ...summary!, tier: 'small', lastRound: { ...summary!.lastRound!, round: '2026-12-07', tierAfter: 'small' } })
  render(<App source={source} />)
  await act(async () => {})
  expect(load).toHaveBeenCalledTimes(1)
  expect(screen.getByText('동전주')).toBeDefined()
  await advance(1_000)
  expect(load).toHaveBeenCalledTimes(2)
  expect(screen.getByText('소형주')).toBeDefined()
  expect(screen.getByRole('region', { name: '지난 라운드 결과' }).textContent).toContain('2026-12-07')
})

test('시즌 탭에 재진입하면 목록과 현재 시즌을 모두 새로 조회한다', async () => {
  const source = new MockMemberSource(42, 0.01)
  const current = vi.spyOn(source, 'getSeason')
  const list = vi.spyOn(source, 'getSeasons')
  render(<App source={source} />)
  await screen.findByRole('button', { name: '로그인/가입' })
  fireEvent.click(screen.getByRole('button', { name: '시즌' }))
  await screen.findByRole('table', { name: '상위 50명' })
  fireEvent.change(screen.getByLabelText('조회할 시즌'), { target: { value: '2026-W47' } })
  await screen.findByText(/2026-W47 ·/)
  fireEvent.click(screen.getByRole('button', { name: '시장 화면' }))
  fireEvent.click(screen.getByRole('button', { name: '시즌' }))
  await screen.findByText(/2026-W48 ·/)
  expect(list).toHaveBeenCalledTimes(2)
  expect(current.mock.calls).toEqual([[undefined], ['2026-W47'], [undefined]])
})
