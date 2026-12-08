import { expect, test } from 'vitest'
import { formatRoundRemaining, formatSeasonRemaining, roundRemainingMs, seasonRemainingMs } from './roundClock'

test.each([
  ['2026-12-08T04:59:59+09:00', 1, '00:00:01'],
  ['2026-12-08T05:00:00+09:00', 86_400, '24:00:00'],
  ['2026-12-08T23:59:59+09:00', 18_001, '05:00:01'],
  ['2026-12-09T00:00:00+09:00', 18_000, '05:00:00'],
])('서울 %s 기준 다음 마감까지 계산한다', (date, seconds, label) => {
  const remaining = roundRemainingMs(Date.parse(date))
  expect(remaining).toBe(seconds * 1000)
  expect(formatRoundRemaining(remaining)).toBe(label)
})

test('시즌의 끝 라운드 다음 날 서울 05:00에 종료하고 음수가 되지 않는다', () => {
  const remaining = (date: string) => seasonRemainingMs('2027-01-03', Date.parse(`${date}+09:00`))
  expect(formatSeasonRemaining(remaining('2027-01-02T02:30:00'))).toBe('시즌 종료까지 2일 2시간')
  expect(remaining('2027-01-04T04:59:59')).toBe(1000)
  expect(formatSeasonRemaining(1000)).toBe('시즌 종료까지 1시간 미만')
  expect(remaining('2027-01-04T05:00:00')).toBe(0)
  expect(remaining('2027-01-05T05:00:00')).toBe(0)
  expect(formatSeasonRemaining(0)).toBe('시즌 종료')
})
