import type { Tier } from './api/contract'

// TASK-G02의 등급 명칭과 시즌 점수 범위(임의 지정).
export const tiers = [
  { code: 'coin', name: '동전주', range: '0~49' },
  { code: 'small', name: '소형주', range: '50~129' },
  { code: 'mid', name: '중형주', range: '130~229' },
  { code: 'large', name: '대형주', range: '230~329' },
  { code: 'blueChip', name: '우량주', range: '330~429' },
  { code: 'leader', name: '대장주', range: '430+' },
] as const

export function tierName(code: Tier) {
  return tiers.find((tier) => tier.code === code)?.name ?? code
}
