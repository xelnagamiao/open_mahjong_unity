export const HUAHUN_SUB_RULE = 'guobiao/huahun'
export const HUAHUN_JOKERS = [51, 52, 53, 54]
export const HUAHUN_DESCRIPTION = '国标麻将花混规则是部分国标麻将资深玩家研发的娱乐玩法。该娱乐规则将麻将花牌中“春、夏、秋、冬”四朵红花取出用作赖子（花混），并相应提高了有赖子手牌的和番限制以及无赖子和牌时的分数奖励。该玩法进一步加快了牌局行进速度，突出了“抢和”理念，丰富了手牌策略变化，可以作为国标麻将竞技规则以外的一种娱乐补充。'
export const HUAHUN_RULEBOOK = {
  title: '国标麻将花混癞子规则',
  url: '/rulebooks/国标麻将花混癞子规则.pdf',
  filename: '国标麻将花混癞子规则.pdf',
}
export function huahunFanPoints(name) {
  const fixed = { '花杠': 88, '无癞子加番': 8, '黑花1朵': 4, '黑花2朵': 8, '黑花3朵': 16, '黑花4朵': 32 }
  if (Object.hasOwn(fixed, name)) return fixed[name]
  const doubled = /^无癞子翻倍\*(\d+)$/.exec(name)
  return doubled ? Number(doubled[1]) : null
}
