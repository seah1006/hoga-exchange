import type { RefObject } from 'react'
import { useEffect } from 'react'
import './Onboarding.css'

const steps = {
  book: { number: 1, title: '호가창 읽기', text: '위에는 팔려는 주문(매도), 아래에는 사려는 주문(매수)이 있습니다. 가운데 현재가는 마지막 체결 가격입니다. 호가를 누르면 주문 가격에 들어갑니다.' },
  order: { number: 2, title: '지정가 주문', text: '매수 또는 매도를 고르고 원하는 가격과 수량을 입력하세요. 상한가·하한가 밖은 거부됩니다(±30%).' },
  fill: { number: 3, title: '체결 확인', text: '내 주문에서 주문 상태를, 내 체결에서 실제 거래를, 주문 설명에서 대기 순번 등을 확인하세요. 체결 1건 이상이면 오늘 라운드 점수를 받습니다(본전 20점).' },
} as const

export const onboardingCopy = {
  title: '처음 하는 사람 안내', next: '다음', skip: '건너뛰기', done: '완료',
  restart: '처음 안내 다시 보기', guest: '가입하면 3단계 안내로 첫 주문을 도와드립니다',
  filled: "체결됐습니다. 아래 '내 체결'에서 확인하세요",
} as const

export type OnboardingStep = keyof typeof steps
export type OnboardingState = { userId: string; step: OnboardingStep | 'done'; orderId?: string; filled?: boolean }

const doneInSession = new Set<string>()
export const resetOnboardingSessionForTests = () => doneInSession.clear()
const storageKey = (userId: string) => `hoga.onboarding.${userId}`

export function initialOnboarding(userId: string): OnboardingState {
  let seen = doneInSession.has(userId)
  try { seen ||= localStorage.getItem(storageKey(userId)) === 'done' } catch { /* 탭 메모리 사용 */ }
  return { userId, step: seen ? 'done' : 'book' }
}

export function saveOnboarding(userId: string) {
  try { localStorage.setItem(storageKey(userId), 'done'); doneInSession.delete(userId) }
  catch { doneInSession.add(userId) }
}

export function Onboarding({ step, market, ready, filled, heading, next, finish }: {
  step: OnboardingStep; market: RefObject<HTMLDivElement | null>; ready: boolean; filled?: boolean; heading: RefObject<HTMLHeadingElement | null>; next: () => void; finish: () => void
}) {
  useEffect(() => {
    if (ready) market.current?.querySelector(`[data-onboarding-target="${step}"]`)?.scrollIntoView?.({ block: 'nearest' })
  }, [market, ready, step])
  const { number, title, text } = steps[step]
  return <section className="panel onboarding" aria-labelledby="onboarding-heading">
    <h2 id="onboarding-heading" ref={heading} tabIndex={-1}>{onboardingCopy.title}</h2>
    <p aria-live="polite"><strong>{number}/3 · {title}</strong></p>
    <p>{text}</p>
    {step === 'fill' && filled && <p className="success">{onboardingCopy.filled}</p>}
    <div className="row onboarding-actions">
      {step === 'fill' ? <button type="button" onClick={finish}>{onboardingCopy.done}</button> :
        <button type="button" onClick={next}>{onboardingCopy.next}</button>}
      <button type="button" onClick={finish}>{onboardingCopy.skip}</button>
    </div>
  </section>
}
