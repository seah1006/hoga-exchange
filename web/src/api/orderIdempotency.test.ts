import { expect, test } from 'vitest'
import { ServerMarketSource } from './serverMarketSource'

test.each(['504', 'network'])('%s 뒤에는 같은 키·본문으로 재시도한다', async (failure) => {
  const keys: (string | null)[] = []
  const bodies: unknown[] = []
  const source = new ServerMarketSource({ fetcher: async (input, init) => {
    if (input === '/api/auth/csrf') return Response.json({ token: 'fixture' })
    keys.push(new Headers(init?.headers).get('Idempotency-Key'))
    bodies.push(init?.body)
    if (keys.length === 1) {
      if (failure === 'network') throw new TypeError('offline')
      return Response.json({ error: 'Timeout' }, { status: 504 })
    }
    return Response.json({ orderId: 'original', accepted: true })
  } })
  await expect(source.placeOrder({ side: 'Buy', price: 9900, quantity: 1 })).resolves.toMatchObject({ orderId: 'original' })
  expect(keys).toHaveLength(2)
  expect(keys[0]).toMatch(/^[\da-f-]{36}$/i)
  expect(new Set(keys).size).toBe(1)
  expect(new Set(bodies).size).toBe(1)
})

test.each([504, 0, 409, 400, 503])('상태 %s의 재시도 상한을 지킨다', async (status) => {
  let calls = 0
  const source = new ServerMarketSource({ fetcher: async (input) => {
    if (input === '/api/auth/csrf') return Response.json({ token: 'fixture' })
    calls++
    if (status === 0) throw new TypeError('offline')
    return Response.json({ error: 'Failure' }, { status })
  } })
  await expect(source.placeOrder({ side: 'Buy', price: 9900, quantity: 1 })).rejects.toMatchObject({ status })
  expect(calls).toBe(status === 504 || status === 0 ? 3 : 1)
})

test('새 주문 호출은 다른 키를 발급하고 CSRF 재발급은 기존 키를 유지한다', async () => {
  const keys: (string | null)[] = []
  const source = new ServerMarketSource({ fetcher: async (input, init) => {
    if (input === '/api/auth/csrf') return Response.json({ token: 'fixture' })
    keys.push(new Headers(init?.headers).get('Idempotency-Key'))
    if (keys.length === 1) return Response.json({ error: 'BadCsrfToken' }, { status: 400 })
    return Response.json({ orderId: 'ok', accepted: true })
  } })
  const order = { side: 'Buy' as const, price: 9900, quantity: 1 }
  await source.placeOrder(order); await source.placeOrder(order)
  expect(keys[0]).toBe(keys[1]); expect(keys[2]).not.toBe(keys[0])
})
