import { HUAHUN_RULEBOOK } from '../utils/guobiaoHuahun.js'
import { getLibraryRule } from './libraryRules.js'
import { hongKongRulebooks } from './hongKongRulebooks.js'
import { hongqueRulebooks } from './hongqueRulebooks.js'
import { milRulebooks, nanchangOptionsRulebook } from './milRulebooks.js'
import { customRulebooks } from './newChineseRulebooks.js'

function book(filename, url = '/rulebooks/' + filename) {
  return {
    title: filename.replace(/\.(docx?|pdf)$/, ''),
    url,
    filename,
  }
}

const firstBook = rule => getLibraryRule(rule).resources[0]
const [mcr, sixteen] = getLibraryRule('guobiao').resources
const [sbr, exchangeThree] = getLibraryRule('sichuan').resources
const [riichi, kansai] = getLibraryRule('riichi').resources
const transparent = book('透明国标麻将规则.pdf')
const washizu = book('鹫巢麻将规则.pdf')
const xueliu = book('血流成河规则.pdf')
const duocai = firstBook('duocai')

const xuezhanDoubles = '队友对家入座，不定缺，和牌须缺一门。同队两人均和牌时结束本副，按两队总分计算盘分。'
const xueliuDoubles = '队友依次换三张，再定缺。和牌只向对手收分，首次和牌后对手点炮必胡，队友点炮可过。'
const duplicate = '八人分坐开、闭两室，使用同一副牌山。'
const duocaiScope = '两副牌组交替使用，每副 144 张，包含 8 张不同赖子。血战、血河章节保留在原文资料中，暂未开放。'

// Every entry selects one primary file. Only separately documented additions are shown below it.
function page(primary, notes = [], supplements = []) {
  return { docs: [primary], notes, supplements }
}

const pages = {
  'guobiao/standard': page(mcr),
  'guobiao/xiaolin': page(book('中国麻将（小林改版）规则书.pdf')),
  'guobiao/kshen': page(book('K神麻雀规则说明书.pdf')),
  'guobiao/lanshi': page(book('蓝十魔改规则第4版.pdf'), ['平台仅开放规则书中的四人赛制。']),
  'guobiao/blood_battle': page(mcr, ['8番起和。和牌后其余玩家继续对局，三家和牌或牌墙耗尽时结束本局。基础计番见《新编 MCR》。']),
  'guobiao/sanma': page(mcr, ['三人国标对局，万子只保留一万和九万。基础计番见《新编 MCR》。']),
  'guobiao/transparent': page(transparent),
  'guobiao/transparent_realtime': page(transparent),
  'guobiao/huahun': page(HUAHUN_RULEBOOK),
  'guobiao/four_jokers': page(book('国标麻将四癞子规则.pdf')),
  'guobiao/sixteen': page(sixteen),
  'riichi/standard': page(riichi),
  'riichi/langyong': page(riichi, ['每吃、碰或杠一次，自己的浪涌点数加一。每点浪涌使结算输赢倍数加一。全场累计四点时进入浪潮模式，结算倍数再加一。允许食替。']),
  'riichi/aotenjou': page(riichi, ['青天井默认从 120000 点开始。基本点按符数乘以 2 的（番数加 2）次方计算，取消满贯至役满的常规封顶。役满计分方式和国士无双符数可在建房时设置。']),
  'riichi/sanma': page(riichi, ['三人立直麻将，默认采用雀魂规，也可选择天凤规。']),
  'riichi/kansai': page(kansai),
  'riichi/washizu': page(washizu),
  'riichi/washizu_realtime': page(washizu),
  'riichi/washizu_doubles': page(washizu),
  'qingque/standard': page(book('青雀规则书（14.1版）.pdf')),
  'sichuan/standard': page(sbr),
  'sichuan/xuezhan_exchange': page(exchangeThree),
  'sichuan/xueliu': page(xueliu),
  'sichuan/xueliu_exchange': page(xueliu),
  'sichuan/doubles': page(sbr, [xuezhanDoubles]),
  'sichuan/xueliu_doubles': page(xueliu, [xueliuDoubles]),
  'sichuan/doubles_duplicate': page(sbr, [duplicate + xuezhanDoubles]),
  'sichuan/xueliu_doubles_duplicate': page(xueliu, [duplicate + xueliuDoubles]),
  'changsha/classic_double_bird': page(firstBook('changsha')),
  'changsha/exchange_six': page(firstBook('changsha'), ['每轮选六张、最多两种花色，最多换两轮。固定开杠四张、双鸟，小胡2分，大胡8分起，不封顶。']),
  'taiwan/standard': page(firstBook('taiwan')),
  'classical/standard': page(firstBook('classical')),
  'hongkong/qingzhang': page(book('香港麻雀总例.pdf', '/rule-research/hongkong/files/hkma-hk-zh-doc.pdf')),
  'hongkong/new13_gametower': page(book('香港新章十三张计分规则.pdf')),
  'hongkong/new16': page(book('港式十六张新章麻雀总例.pdf', '/rule-research/hongkong/files/hkma-16tile-zh-doc.pdf')),
  'shanghai/qiaoma': page(book('上海麻将（推广）竞赛规则（试行2024版）.pdf', '/rulebooks/mil/上海麻将（推广）竞赛规则（试行2024版）.pdf')),
  'shanghai/qinghunpeng': page(book('上海清混碰规则.docx')),
  'shanghai/lajihe': page(book('上海垃圾和规则.docx')),
  'zhongyong/standard': page(firstBook('zhongyong')),
  'zhongyong/nanque': page(firstBook('zhongyong')),
  'yixing/standard': page(firstBook('yixing')),
  'jiujiang/standard': page(firstBook('jiujiang')),
  'malaysia/traditional84': page(book('马来西亚三人麻将规则.pdf')),
  'shangrao/standard': page(firstBook('shangrao')),
  'duocai/guobiao': page(duocai, [duocaiScope, '夺彩·国标四家从 0 点开始，允许负分，无击飞，按标准国标结算。例如点和 9 番，放铳家付 17 点，另两家各付 8 点，和牌者共得 33 点。']),
  'duocai/riichi': page(duocai, [duocaiScope, '夺彩·立直从 40000 点开始，保留击飞，纯赖子杠奖励按通常役满规则合并结算。立直基础规则参考《全国雀庄公式战手册 v1.0》，夺彩规则书的特别规定优先适用。']),
  'beijing/chipengti': page(firstBook('beijing'), [
    '基础玩法采用上滚混儿，规则变体默认关闭。可在建房时选择混儿方式并开启相应变体；房间详情会显示本桌完整设置。对局起始分为0，庄家和牌连庄，其他和牌或流局轮庄。',
    '混儿减半按本平台补充约定：每张不作为本体使用的混儿减1翻，最低保留1翻；原本0翻的和牌仍按0翻计算。基础玩法仍为0翻可和。',
    '捉五魁的严格独听按候选和牌张的本来牌面判断，手中已有混儿仍可替代；判断时计入已用尽或已开杠的牌。实际和牌张必须是作为五万使用的五万牌。',
    '连庄变体按连庄次数加翻：初次坐庄不加，第一次连庄加1翻，第二次连庄加2翻，以此类推；非庄家和牌也计入本桌的连庄次数。',
  ]),
  'fuzhou/standard': page(firstBook('fuzhou'), [
    '普通多人点和由距放铳者最近者优先。锁手后即使同种牌也不能手切替换；抢杠虽按自摸支付，仍受不能点和的资格限制。未宣言者不额外设置过水限制。强制和牌选择超时默认花和；其他窗口超时采用合法补花、摸切或过；出牌、吃碰杠及抢杠询问沿用房间的局时与步时，默认20秒局时＋5秒步时；每次询问先使用步时，超出部分扣除本人本局剩余局时，不单独限制为3秒。重连不重新开始计时。旧版牌谱按其记载版本保留原来的开金方向、留牌及局数显示，不用新版规则改写历史结果。',
  ]),
  'singapore/spgg2024': page(firstBook('singapore')),
  'vietnamese/classic160': page({
    title: 'How to Play Vietnamese Mahjong · Classic 160',
    url: 'https://drive.google.com/file/d/1ETjCEPo-fVDKkcQwZ_mK3qCsop5fhagD/view',
  }),
  'filipino/classic16': page(book('菲律宾麻将经典十六张规则.pdf')),
  'xiangshan/standard': page(book('象山麻将规则书.docx')),
  'kawuxing/standard': page(firstBook('kawuxing')),
  'kawuxing/three_player': page(firstBook('kawuxing')),
  'free/standard': page(book('自由模式操作说明.pdf')),
}

for (const doc of [...hongKongRulebooks, ...hongqueRulebooks]) {
  pages[doc.subRule] ??= page(doc)
}
for (const profile of customRulebooks) pages[profile.subRule] = page(profile.docs[0])
const mil = new Map(Object.values(milRulebooks).flat().map(doc => [doc.subRule, doc]))
for (const [subRule, doc] of mil) {
  if (subRule === 'nanchang/standard') {
    pages[subRule] = page(mil.get('nanchang/mil2026'), [], [doc, nanchangOptionsRulebook])
  } else if (subRule === 'nanchang/mil2026') {
    pages[subRule] = page(doc, [], [nanchangOptionsRulebook])
  } else if (subRule === 'guangdong/mil2023-doubles') {
    pages[subRule] = page(mil.get(doc.base), [], [doc])
  } else {
    pages[subRule] = page(doc)
  }
}

export function getRulebookContent(rule, subRule) {
  if (subRule?.startsWith(rule + '/')) return pages[subRule]
}
