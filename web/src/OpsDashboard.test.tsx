import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import { App } from './App'
import { MockMemberSource } from './api/mockMemberSource'
import { formatOpsMb, formatOpsMs, OpsDashboard, type OpsSummary } from './OpsDashboard'

vi.mock('./CandleChart', () => ({ CandleChart: () => null }))
afterEach(() => { cleanup(); vi.unstubAllGlobals(); vi.useRealTimers() })

const atUtc = '2026-11-26T03:00:00Z'
const summary: OpsSummary = {
  atUtc, uptimeSeconds: 3662, speed: 10,
  market: { seq: 42, stateHash: 'abcdef0123456789', ledgerHash: '9876543210fedcba', round: '2026-11-26', journalBytes: 1048576, restoredFromJournal: true },
  rates: { ordersPerSec: 3, tradesPerSec: 1, rejectsPerSec: 0.2 }, rejects: { OffTick: 2 },
  latencyMs: { journal: { p50: 0.4, p95: 1.2, p99: 2 }, engine: { p50: 0.02, p95: 0.05, p99: 0.10 } },
  queueLength: 0, connections: 5, members: 12, demoParticipants: 0, memoryBytes: 89128960,
  backup: { lastCompletedAtUtc: atUtc, files: 7, lastBytes: 524288 },
  history: [{ atUtc, ordersPerSec: 3, tradesPerSec: 1, journalP99Ms: 2, memoryBytes: 89128960, connections: 5 }],
}
const csrfSource = { refreshCsrf: async () => 'mock' }
const ok = (body = summary) => new Response(JSON.stringify(body))

function sourceWithProfile(isAdmin: boolean) {
  const source = Object.assign(new MockMemberSource(42, 1), { subscribeConnection: () => () => undefined })
  vi.spyOn(source, 'getMe').mockResolvedValue({ id: 'user', email: 'example@example.invalid', nickname: '테스트', isAdmin })
  return source
}

test('운영 탭은 서버 관리자만 보고 로그아웃하면 다시 숨긴다', async () => {
  const request = vi.fn().mockImplementation(() => Promise.resolve(ok()))
  vi.stubGlobal('fetch', request)
  const ordinary = render(<App source={sourceWithProfile(false)} />)
  await screen.findByText('테스트')
  expect(screen.queryByRole('button', { name: '운영' })).toBeNull()
  expect(request).not.toHaveBeenCalled()
  ordinary.unmount()
  const source = sourceWithProfile(true)
  vi.spyOn(source, 'logout').mockResolvedValue()
  render(<App source={source} />)
  fireEvent.click(await screen.findByRole('button', { name: '운영' }))
  expect(await screen.findByRole('heading', { name: '운영 대시보드' })).toBeDefined()
  expect(await screen.findByRole('img', { name: '초당 주문·체결 최근 10분 그래프' })).toBeDefined()
  fireEvent.click(screen.getByText('테스트'))
  fireEvent.click(screen.getByRole('button', { name: '로그아웃' }))
  await screen.findByRole('button', { name: '로그인/가입' })
  expect(screen.queryByRole('button', { name: '운영' })).toBeNull()
  expect(screen.queryByRole('heading', { name: '운영 대시보드' })).toBeNull()
})

test('5초마다 갱신하고 실패하면 마지막 성공 시각과 직전 지표를 유지한다', async () => {
  vi.useFakeTimers()
  vi.setSystemTime(new Date(atUtc))
  const request = vi.fn().mockResolvedValueOnce(new Response(null, { status: 503 }))
    .mockImplementationOnce(() => Promise.resolve(ok()))
    .mockResolvedValueOnce(new Response(null, { status: 503 }))
    .mockImplementation(() => Promise.resolve(ok({ ...summary, members: 13 })))
  vi.stubGlobal('fetch', request)
  const dashboard = render(<OpsDashboard source={csrfSource} />)
  await act(async () => {})
  expect(screen.getByRole('alert').textContent).toContain('마지막 성공: 없음')
  await act(() => vi.advanceTimersByTimeAsync(4999))
  expect(request).toHaveBeenCalledTimes(1)
  await act(() => vi.advanceTimersByTimeAsync(1))
  expect(screen.queryByRole('alert')).toBeNull()
  expect(screen.getByText('12명')).toBeDefined()
  await act(() => vi.advanceTimersByTimeAsync(5000))
  const alert = screen.getByRole('alert')
  expect(alert.textContent).toContain('운영 정보를 불러오지 못했습니다')
  expect(alert.querySelector('time')?.dateTime).toBe('2026-11-26T03:00:05.000Z')
  expect(screen.getByText('12명')).toBeDefined()
  await act(() => vi.advanceTimersByTimeAsync(5000))
  expect(screen.queryByRole('alert')).toBeNull()
  expect(screen.getByText('13명')).toBeDefined()
  dashboard.unmount()
  await act(() => vi.advanceTimersByTimeAsync(5000))
  expect(request).toHaveBeenCalledTimes(4)
})

test('발표용 지표의 단위와 해시 길이를 표시한다', async () => {
  vi.stubGlobal('fetch', vi.fn().mockImplementation(() => Promise.resolve(ok())))
  render(<OpsDashboard source={csrfSource} />)
  expect(formatOpsMb(1_572_864)).toBe('1.50 MB')
  expect(formatOpsMs(0.024)).toBe('0.02 ms')
  expect(await screen.findByText('abcdef012345')).toBeDefined()
  expect(screen.queryByText(summary.market.stateHash)).toBeNull()
  expect(screen.getByText('7개 · 최신 0.50 MB')).toBeDefined()
  expect(within(screen.getByRole('table', { name: '저널 및 엔진의 처리 지연' })).getByText('1.20 ms')).toBeDefined()
})
