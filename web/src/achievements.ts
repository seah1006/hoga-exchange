export const achievements = [
  { code: 'firstFill', name: '첫 체결', condition: '한 라운드에서 한 번 이상 체결', lesson: '지정가와 체결' },
  { code: 'auctionFill', name: '단일가 참가자', condition: '내 주문이 단일가에서 체결', lesson: '동적 VI와 단일가 매매' },
  { code: 'priceLimit', name: '가격 제한', condition: '내 주문이 상한가 초과 또는 하한가 미달로 거부', lesson: '가격 제한폭(±30%)' },
  { code: 'queueFill', name: '줄 서기', condition: '호가창에 걸어 둔 주문이 이후 들어온 주문과 접속매매로 체결', lesson: '가격·시간 우선' },
  { code: 'contrarian', name: '역발상', condition: '기준가의 90% 이하에서 매수 체결하고 마감 평가 손익이 플러스', lesson: '시장 충격' },
  { code: 'streak7', name: '개근', condition: '7일 연속 라운드에서 하루 한 번 이상 체결', lesson: '꾸준한 시장 참여' },
] as const

export const achievementName = (code: string) => achievements.find((item) => item.code === code)?.name ?? code
