const hourMs = 60 * 60 * 1000
const dayMs = 24 * hourMs
const seoulOffsetMs = 9 * hourMs
// 서버 기본 DailyResetLocalTime(임의 지정): 서울 05:00.
const resetMs = 5 * hourMs

export function roundRemainingMs(now: number) {
  const elapsed = ((now + seoulOffsetMs - resetMs) % dayMs + dayMs) % dayMs
  return dayMs - elapsed
}

export function seasonRemainingMs(endsRound: string, now: number) {
  const close = Date.parse(`${endsRound}T00:00:00Z`) + dayMs + resetMs - seoulOffsetMs
  return Math.max(0, close - now)
}

export function formatRoundRemaining(ms: number) {
  const seconds = Math.ceil(ms / 1000)
  return [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, seconds % 60]
    .map((part) => String(part).padStart(2, '0')).join(':')
}

export function formatSeasonRemaining(ms: number) {
  if (ms === 0) return '시즌 종료'
  if (ms < hourMs) return '시즌 종료까지 1시간 미만'
  return `시즌 종료까지 ${Math.floor(ms / dayMs)}일 ${Math.floor(ms / hourMs) % 24}시간`
}
