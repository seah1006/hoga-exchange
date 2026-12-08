import { expect, test } from 'vitest'
import { tierName } from './tiers'

test.each([
  ['coin', '동전주'], ['small', '소형주'], ['mid', '중형주'], ['large', '대형주'],
  ['blueChip', '우량주'], ['leader', '대장주'], ['newTier', 'newTier'], ['toString', 'toString'],
])('등급 %s를 %s로 표시한다', (code, label) => {
  expect(tierName(code)).toBe(label)
})
