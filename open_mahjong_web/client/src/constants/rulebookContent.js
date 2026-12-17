import { HUAHUN_RULEBOOK } from '../utils/guobiaoHuahun.js'
import createRoomDescriptions from './createRoomDescriptions.json' with { type: 'json' }
import { FORMULA_RULEBOOK } from './formulaRulebook.js'
import { getLibraryRule } from './libraryRules.js'
import { hongKongRulebooks } from './hongKongRulebooks.js'
import { hongqueRulebooks } from './hongqueRulebooks.js'
import { milRulebooks, nanchangOptionsRulebook } from './milRulebooks.js'
import { customRulebooks } from './newChineseRulebooks.js'

function book(filename, desc = '', url = '/rulebooks/' + filename) {
  return {
    title: filename.replace(/\.(docx?|pdf)$/, ''),
    ...(desc ? { desc } : {}),
    url,
    filename,
  }
}

const firstBook = rule => getLibraryRule(rule).resources[0]
const [mcr, sixteen] = getLibraryRule('guobiao').resources
const [sbr, exchangeThree] = getLibraryRule('sichuan').resources
const [riichi, kansai] = getLibraryRule('riichi').resources
const qingqueBooks = getLibraryRule('qingque').resources
const classicalBooks = getLibraryRule('classical').resources.filter(doc => !doc.url.endsWith('.html'))
const singaporeBooks = getLibraryRule('singapore').resources
const transparent = book('透明国标麻将规则.pdf', '三透一暗、吃碰选牌、暗杠、八番起和与普通牌墙。')
const washizu = book('鹫巢麻将规则.pdf', '含透明牌、70次摸牌、实时手牌、双打主将制和回放说明。')
const washizuReferences = [
  { title: '雀魂2021年明镜之战攻略（日文）', desc: '非官方活动说明，可参考透明牌和选牌方式；与本站的可配置日麻细则并非完全相同。', url: 'https://mahjongsoul.info/2021-10event/' },
  { title: '原作式鹫巢麻将规则（日文）', desc: '用于对照无牌山玩法；其70次弃牌计数与本站70次摸牌不同。', url: 'https://ketto.com/zw/wasirule.shtml' },
]
const xueliu = book('血流成河规则.pdf', '开局选牌、连续和牌、花区展示、当前番表与局终查叫。')
const duocai = firstBook('duocai')
const filipinoOriginal = {
  title: 'How to Play Filipino Mahjong',
  desc: 'Ging 于 2010 年发布的英文玩法说明，是平台经典十六张规则的底本。',
  url: 'https://gingsbrain.blogspot.com/2010/10/how-to-play-filipino-mahjong.html',
}
const malaysiaOriginal = {
  title: 'Cheah / Sloper 英文定型文',
  desc: '马来西亚传统 84 张三人麻将英文定型文参考。',
  url: 'https://www.sloperama.com/mahjongg/malaysian.html',
}

const duocaiScope = '两副牌组交替使用，每副 144 张，包含 8 张不同赖子。血战、血河章节保留在原文资料中，暂未开放。'

// Supports one or more authoritative files per variant, plus optional supplements/notes.
function page(primary, notes = [], supplements = []) {
  const docs = Array.isArray(primary) ? primary : [primary]
  return { docs, notes, supplements }
}

// 各文件的 desc 全部沿用项目原有人工文案，未新增任何自编描述。
const pages = {
  'guobiao/standard': page(mcr),
  'guobiao/xiaolin': page(book('中国麻将（小林改版）规则书.pdf', '小林改版国标麻将（2026）：取消 8 番起胡和底分，点和×2，自摸番三。')),
  'guobiao/kshen': page(book('K神麻雀规则说明书.pdf', '国标K神改。')),
  'guobiao/lanshi': page(book('蓝十魔改规则第4版.pdf', '四人规则与番种牌例；线下赛事编排、裁判条款及三人赛制仅供参考。')),
  'guobiao/blood_battle': page(mcr),
  'guobiao/sanma': page(mcr),
  'guobiao/transparent': page(transparent),
  'guobiao/transparent_realtime': page(transparent),
  'guobiao/huahun': page(HUAHUN_RULEBOOK),
  'guobiao/four_jokers': page(book('国标麻将四癞子规则.pdf', '红花留手、替代限制、八番起和、计分与牌例。')),
  'guobiao/sixteen': page([sixteen, { ...mcr, title: '底本：新编 MCR' }]),
  'riichi/standard': page([riichi, FORMULA_RULEBOOK]),
  'riichi/langyong': page(riichi),
  'riichi/aotenjou': page(riichi),
  'riichi/sanma': page(riichi),
  'riichi/kansai': page(kansai),
  'riichi/washizu': page([washizu, ...washizuReferences]),
  'riichi/washizu_realtime': page([washizu, ...washizuReferences]),
  'riichi/washizu_doubles': page([washizu, ...washizuReferences]),
  'qingque/standard': page(qingqueBooks),
  'sichuan/standard': page(sbr),
  'sichuan/xuezhan_exchange': page([exchangeThree, sbr]),
  'sichuan/xueliu': page(xueliu),
  'sichuan/xueliu_exchange': page(xueliu),
  'sichuan/doubles': page(sbr),
  'sichuan/xueliu_doubles': page(xueliu),
  'sichuan/doubles_duplicate': page(sbr),
  'sichuan/xueliu_doubles_duplicate': page(xueliu),
  'changsha/classic_double_bird': page(firstBook('changsha')),
  'changsha/exchange_six': page(firstBook('changsha')),
  'taiwan/standard': page(firstBook('taiwan')),
  'classical/standard': page(classicalBooks),
  'hongkong/qingzhang': page(book('香港麻雀总例.pdf', '香港麻雀协会《香港麻雀总例》。', '/rule-research/hongkong/files/hkma-hk-zh-doc.pdf')),
  'hongkong/new13_gametower': page(book('香港新章十三张计分规则.pdf', 'Mahjong Wiki 广东十三张计分页的 IGS 分栏。')),
  'hongkong/new16': page(book('港式十六张新章麻雀总例.pdf', '香港麻雀协会《港式十六张新章麻雀总例》详述版。', '/rule-research/hongkong/files/hkma-16tile-zh-doc.pdf')),
  'shanghai/qiaoma': page(book(
    '上海麻将（推广）竞赛规则（试行2024版）.pdf',
    '上海敲麻：上海特色麻将规则，使用144张麻将牌，有着中发白当花、可以垃圾和、听牌后要敲牌报听、番种简单等特点，节奏快且易上手。',
    '/rulebooks/mil/上海麻将（推广）竞赛规则（试行2024版）.pdf',
  )),
  'shanghai/qinghunpeng': page(book(
    '上海清混碰规则.docx',
    '上海清混碰：上海传统麻将规则，使用144张麻将牌，以必须做出清、混一色或碰碰和才能和牌为特色，与快节奏的上海敲麻有着鲜明对比，独具特色。',
  )),
  'shanghai/lajihe': page(book(
    '上海垃圾和规则.docx',
    '上海垃圾和是上海本地的一款特色麻将规则，使用144张麻将牌，允许垃圾和的同时对点和做了花数上的限制，并有七对子、自摸加底等特色内容，节奏适中。',
  )),
  'zhongyong/standard': page(firstBook('zhongyong')),
  'zhongyong/nanque': page(firstBook('zhongyong')),
  'yixing/standard': page(firstBook('yixing')),
  'jiujiang/standard': page(firstBook('jiujiang')),
  'malaysia/traditional84': page([book('马来西亚三人麻将规则.pdf'), malaysiaOriginal]),
  'shangrao/standard': page(firstBook('shangrao')),
  'duocai/guobiao': page(duocai, [duocaiScope, '夺彩·国标四家从 0 点开始，允许负分，无击飞，按标准国标结算。例如点和 9 番，放铳家付 17 点，另两家各付 8 点，和牌者共得 33 点。']),
  'duocai/riichi': page([duocai, FORMULA_RULEBOOK], [duocaiScope, '夺彩·立直从 40000 点开始，保留击飞，纯赖子杠奖励按通常役满规则合并结算。立直基础规则参考《全国雀庄公式战手册 v1.0》，夺彩规则书的特别规定优先适用。']),
  'beijing/chipengti': page(firstBook('beijing'), [
    '基础玩法采用上滚混儿，规则变体默认关闭。可在建房时选择混儿方式并开启相应变体；房间详情会显示本桌完整设置。对局起始分为0，庄家和牌连庄，其他和牌或流局轮庄。',
    '混儿减半按本平台补充约定：每张不作为本体使用的混儿减1翻，最低保留1翻；原本0翻的和牌仍按0翻计算。基础玩法仍为0翻可和。',
    '捉五魁的严格独听按候选和牌张的本来牌面判断，手中已有混儿仍可替代；判断时计入已用尽或已开杠的牌。实际和牌张必须是作为五万使用的五万牌。',
    '连庄变体按连庄次数加翻：初次坐庄不加，第一次连庄加1翻，第二次连庄加2翻，以此类推；非庄家和牌也计入本桌的连庄次数。',
  ]),
  'fuzhou/standard': page(firstBook('fuzhou'), [
    '普通多人点和由距放铳者最近者优先。锁手后即使同种牌也不能手切替换；抢杠虽按自摸支付，仍受不能点和的资格限制。未宣言者不额外设置过水限制。强制和牌选择超时默认花和；其他窗口超时采用合法补花、摸切或过；出牌、吃碰杠及抢杠询问沿用房间的局时与步时，默认20秒局时＋5秒步时；每次询问先使用步时，超出部分扣除本人本局剩余局时，不单独限制为3秒。重连不重新开始计时。旧版牌谱按其记载版本保留原来的开金方向、留牌及局数显示，不用新版规则改写历史结果。',
  ]),
  'singapore/spgg2024': page(singaporeBooks),
  'vietnamese/classic160': page({
    title: 'How to Play Vietnamese Mahjong · Classic 160',
    desc: 'Bridget Young 编写的英文规则书，平台采用 2026 年修订扩展版中的 Classic 160 玩法。',
    url: 'https://drive.google.com/file/d/1ETjCEPo-fVDKkcQwZ_mK3qCsop5fhagD/view',
  }),
  'filipino/classic16': page([book('菲律宾麻将经典十六张规则.pdf'), filipinoOriginal]),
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
  if (!subRule?.startsWith(rule + '/')) return undefined
  const entry = pages[subRule]
  if (!entry) return undefined
  const description = createRoomDescriptions[subRule] ?? ''
  return { ...entry, description }
}
