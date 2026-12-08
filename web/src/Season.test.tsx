import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import type { Season as SeasonData } from './api/contract'
import { MockMemberSource } from './api/mockMemberSource'
import { MarketApiError } from './api/serverMarketSource'
import { Season } from './Season'

const season: SeasonData = {
  season: '2026-W50', startsRound: '2026-12-07', endsRound: '2026-12-13', updatedAtUtc: '2026-12-07T20:00:00Z',
  entries: [{ rank: 1, nickname: '시즌 참가자', points: 42, rounds: 1, bestRound: 42, tier: 'coin' }],
  me: { rank: 1, points: 42, rounds: 1, bestRound: 42, tier: 'coin', nextTierAt: 50 },
}

afterEach(cleanup)
function setup(data: SeasonData = season) {
  const source = new MockMemberSource(42, 1)
  const load = vi.spyOn(source, 'getSeason').mockResolvedValue(data)
  vi.spyOn(source, 'getSeasons').mockResolvedValue(['2026-W49'])
  render(<Season source={source} />)
  return load
}

test('시즌 기간, 상위 50명과 내 점수·등급·다음 등급까지 점수를 표시한다', async () => {
  const entry = season.entries[0]
  setup({ ...season, entries: Array.from({ length: 51 }, (_, i) => ({ ...entry, rank: i + 1, nickname: `${entry.nickname} ${i + 1}` })) })
  const table = within(await screen.findByRole('table', { name: '상위 50명' }))
  expect(table.getAllByRole('columnheader').map((th) => th.textContent)).toEqual(['순위', '닉네임', '시즌 점수', '참가 라운드', '등급'])
  expect(table.getByText('시즌 참가자 1')).toBeDefined()
  expect(table.getAllByRole('row')).toHaveLength(51)
  expect(screen.getByText(/내 시즌 점수 42점 · 동전주 · 다음 등급까지 8점/)).toBeDefined()
  expect(screen.getByText(/2026-12-07 ~ 2026-12-13/)).toBeDefined()
  expect(screen.getByText('등급 기준표').closest('details')?.open).toBe(false)
})

test('다음 등급이 없으면 최고 등급을 표시한다', async () => {
  setup({ ...season, me: { ...season.me!, tier: 'leader', points: 430, nextTierAt: null } })
  expect(await screen.findByText(/430점 · 대장주 · 최고 등급/)).toBeDefined()
})

test('지난 시즌을 선택하면 확정 순위표를 조회한다', async () => {
  const load = setup()
  await screen.findByRole('option', { name: '2026-W49' })
  load.mockResolvedValueOnce({ ...season, season: '2026-W49', entries: [{ ...season.entries[0], nickname: '지난 시즌 우승자' }] })
  fireEvent.change(screen.getByLabelText('조회할 시즌'), { target: { value: '2026-W49' } })
  expect(await screen.findByText('지난 시즌 우승자')).toBeDefined()
  expect(screen.getByText('최종 점수 42점 · 동전주')).toBeDefined()
  expect(screen.queryByText(/다음 등급까지|최고 등급/)).toBeNull()
  expect(load.mock.calls).toEqual([[undefined], ['2026-W49']])
})

test('빈 시즌에 참가 조건을 안내한다', async () => {
  setup({ ...season, entries: [], me: null })
  expect(await screen.findByText('아직 이번 시즌 기록이 없습니다 · 체결 1건 이상이면 라운드 점수를 받습니다')).toBeDefined()
})

test('서버 오류는 재시도할 수 있고, 404는 없는 시즌으로 안내한다', async () => {
  const source = new MockMemberSource(42, 1)
  const load = vi.spyOn(source, 'getSeason').mockRejectedValueOnce(new MarketApiError(503, 'Unavailable', '잠시 뒤 다시 시도하세요.')).mockResolvedValueOnce(null)
  render(<Season source={source} />)
  expect((await screen.findByRole('alert')).textContent).toContain('잠시 뒤 다시 시도하세요.')
  fireEvent.click(screen.getByRole('button', { name: '다시 시도' }))
  expect(await screen.findByText('해당 시즌이 없습니다.')).toBeDefined()
  expect(load).toHaveBeenCalledTimes(2)
})
