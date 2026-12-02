import { getLibraryRule } from './libraryRules.js'
import { hongKongRulebooks } from './hongKongRulebooks.js'
import { hongqueRulebooks } from './hongqueRulebooks.js'
import { milRulebooks } from './milRulebooks.js'
import { customRulebooks } from './newChineseRulebooks.js'
import { duocaiRulebooks, DUOCAI_DESCRIPTION } from './duocaiRulebooks.js'
import { HUAHUN_RULE_TEXT } from '../utils/guobiaoHuahun.js'

const [mcr, sixteen] = getLibraryRule('guobiao').resources
const [sbr, exchangeThree] = getLibraryRule('sichuan').resources
const [riichi] = getLibraryRule('riichi').resources
const [duocaiHtml, duocaiWord, duocaiRiichiManual] = duocaiRulebooks

const transparent = {
  title: '透明国标：本站规则与牌例',
  desc: '三透一暗、吃碰选牌、暗杠、八番起和与普通牌墙。',
  url: '/rulebooks/透明国标麻将规则.html',
}
const washizu = {
  title: '鹫巢麻将：本站规则与牌例',
  desc: '含透明牌、70次摸牌、实时手牌、双打主将制和回放说明。',
  url: '/rulebooks/鹫巢麻将规则.html',
}
const washizuReferences = [
  { title: '雀魂2021年明镜之战攻略（日文）', desc: '非官方活动说明，可参考透明牌和选牌方式；与本站的可配置日麻细则并非完全相同。', url: 'https://mahjongsoul.info/2021-10event/' },
  { title: '原作式鹫巢麻将规则（日文）', desc: '用于对照无牌山玩法；其70次弃牌计数与本站70次摸牌不同。', url: 'https://ketto.com/zw/wasirule.shtml' },
]
const xueliu = {
  title: '血流成河：弃三张与换三张',
  desc: '开局选牌、连续和牌、花区展示、当前番表与局终查叫。',
  url: '/rulebooks/血流成河规则.html',
  filename: '血流成河规则.html',
}
const xuezhanDoubles = '队友对家入座，不定缺，和牌须缺一门。同队两人均和牌时结束本副，按两队总分计算盘分。'
const xueliuDoubles = '队友依次换三张，再定缺。和牌只向对手收分，首次和牌后对手点炮必胡，队友点炮可过。'
const duplicate = '八人分坐开、闭两室，使用同一副牌山。'
const duplicateGuide = { title: '川麻双打复式牌墙说明', url: '/duplicate' }

// A full sub_rule key selects its own text and documents. A main key holds material shared by its variants.
const pages = {
  free: {
    description: '自由模式提供一张供 1–4 人使用的空牌桌。玩家自行约定行牌顺序和计分方式，可随时摸牌、弃牌、创建或收回副露，也可通过工具箱改分和转移牌张。全体在座玩家选择同一项操作后，即可结束本局、重开本局或返回房间。',
    docs: [],
  },
  filipino: {
    description: '经典十六张以五组面子和一对将牌和牌，字牌作花。和牌者掷骰决定下一局的庄家，默认自摸双付。',
    docs: [{
      title: 'How to Play Filipino Mahjong',
      desc: 'Ging 于 2010 年发布的英文玩法说明，是平台经典十六张规则的底本。',
      url: 'https://gingsbrain.blogspot.com/2010/10/how-to-play-filipino-mahjong.html',
    }],
  },
  vietnamese: {
    description: 'Classic 160 张采用四人经典规则，包含鬼牌、弹鬼、包付与累进计分。',
    docs: [{
      title: 'How to Play Vietnamese Mahjong',
      desc: 'Bridget Young 编写的英文规则书，平台采用 2026 年修订扩展版中的 Classic 160 玩法。',
      url: 'https://drive.google.com/file/d/1ETjCEPo-fVDKkcQwZ_mK3qCsop5fhagD/view',
    }],
  },
  malaysia: {
    description: '传统84张：筒、字、16花与4飞，东南西三席，5番起和；依据 Cheah / Sloper 定型文及平台补充条款。',
    docs: [
      { title: '马来西亚三人麻将平台规则书', url: '/rulebooks/马来西亚三人麻将规则.html' },
      { title: 'Cheah / Sloper 英文定型文', url: 'https://www.sloperama.com/mahjongg/malaysian.html' },
    ],
  },
  'guobiao/standard': { docs: [mcr] },
  'guobiao/xiaolin': {
    docs: [{ title: '国标麻将（小林改）', desc: '小林改版国标麻将（2026）：取消 8 番起胡和底分，点和×2，自摸番三。', url: '/rulebooks/中国麻将（小林改版）规则书.pdf', filename: '中国麻将（小林改版）规则书.pdf' }],
  },
  'guobiao/kshen': {
    docs: [{ title: 'K神麻将', desc: '国标K神改。', url: '/rulebooks/K神麻雀规则说明书.pdf', filename: 'K神麻雀规则_v2.63版_规范说明书.pdf' }],
  },
  'guobiao/lanshi': {
    description: '采用《蓝十魔改规则第4版》的四人赛制：136张无花，5分起和、100分封顶，半全铳半分付。PDF中的三人赛制仅供阅读，本平台当前只提供四人房。',
    docs: [{ title: '蓝十魔改规则第4版', desc: '四人规则与番种牌例；线下赛事编排、裁判与纪律条款供参考。', url: '/rulebooks/蓝十魔改规则第4版.pdf', filename: '蓝十魔改规则第4版.pdf' }],
  },
  'guobiao/blood_battle': { description: '8番起和。和牌后其余玩家继续对局，三家和牌或牌墙耗尽时结束本局。基础计番见《新编 MCR》。', docs: [mcr] },
  'guobiao/sanma': { description: '三人国标对局，万子只保留一万和九万。基础计番见《新编 MCR》。', docs: [mcr] },
  'guobiao/transparent': { docs: [transparent] },
  'guobiao/transparent_realtime': { description: '在透明国标的基础上，手牌排列实时同步。', docs: [{ ...transparent, url: transparent.url + '#realtime' }] },
  'guobiao/huahun': { inlineText: HUAHUN_RULE_TEXT },
  'guobiao/four_jokers': {
    description: '新增四张红花癞子，按合法替代的最高国标番计分。',
    docs: [{ title: '国标四癞子：本站规则', desc: '红花留手、替代限制、八番起和、计分与牌例。', url: '/rulebooks/国标麻将四癞子规则.html' }],
  },
  'guobiao/sixteen': {
    description: '依据《新编 MCR》推定的本站十六张扩展：十七张和牌、五组一对，八番起和。',
    docs: [sixteen, { ...mcr, title: '底本：新编 MCR' }],
  },
  'riichi/langyong': {
    description: '每吃、碰或杠一次，自己的浪涌点数加一。每点浪涌使结算输赢倍数加一。全场累计四点时进入浪潮模式，结算倍数再加一。允许食替。',
    docs: [riichi],
  },
  'riichi/sanma': {
    description: '三人立直麻将，默认采用雀魂规，也可选择天凤规。',
    docs: [{ ...riichi, title: '基础规则参考：GGHK 四人立直麻将规则书' }],
  },
  'riichi/washizu': { docs: [washizu, ...washizuReferences] },
  'riichi/washizu_realtime': { docs: [{ ...washizu, url: washizu.url + '#realtime' }, ...washizuReferences] },
  'riichi/washizu_doubles': { docs: [{ ...washizu, url: washizu.url + '#captain' }, ...washizuReferences] },
  'sichuan/standard': { docs: [sbr] },
  'sichuan/xuezhan_exchange': {
    description: '使用万、饼、条共108张牌。四家先换三张同花色牌，再定缺。和牌者退出本副，三家和牌或牌墙摸完时结算。平和1分，自摸加一番，五番封顶32分。',
    docs: [exchangeThree, sbr],
  },
  'sichuan/xueliu': { description: '开局弃三张，以十张手牌进行对局。', docs: [xueliu] },
  'sichuan/xueliu_exchange': { description: '开局换三张同花色牌，保留十三张手牌，换牌后定缺。', docs: [xueliu] },
  'sichuan/doubles': { description: xuezhanDoubles },
  'sichuan/xueliu_doubles': { description: xueliuDoubles },
  'sichuan/doubles_duplicate': { description: duplicate + xuezhanDoubles, docs: [duplicateGuide] },
  'sichuan/xueliu_doubles_duplicate': { description: duplicate + xueliuDoubles, docs: [duplicateGuide] },
  'changsha/exchange_six': {
    description: '每轮选六张、最多两种花色，最多换两轮。固定开杠四张、双鸟，小胡2分，大胡8分起，不封顶。',
  },
  'zhongyong/nanque': {
    description: '南雀采用1、3、8、20番计分，最高20番，允许0番和牌。默认血战到底，三家和牌或牌墙耗尽时结束本局。',
    docs: getLibraryRule('zhongyong').resources,
  },
  'shanghai/qiaoma': {
    docs: [{ title: 'MIL 上海麻将（推广）竞赛规则（试行2024版）', desc: '上海敲麻：上海特色麻将规则，使用144张麻将牌，有着中发白当花、可以垃圾和、听牌后要敲牌报听、番种简单等特点，节奏快且易上手。', url: '/rulebooks/mil/上海麻将（推广）竞赛规则（试行2024版）.pdf', filename: '上海麻将（推广）竞赛规则（试行2024版）.pdf' }],
  },
  'shanghai/qinghunpeng': {
    docs: [{ title: '上海清混碰规则', desc: '上海清混碰：上海传统麻将规则，使用144张麻将牌，以必须做出清、混一色或碰碰和才能和牌为特色，与快节奏的上海敲麻有着鲜明对比，独具特色。', url: '/rulebooks/上海清混碰规则.docx', filename: '上海清混碰规则.docx' }],
  },
  'shanghai/lajihe': {
    docs: [{ title: '上海垃圾和规则（2026-10-17 修订）', desc: '上海垃圾和是上海本地的一款特色麻将规则，使用144张麻将牌，允许垃圾和的同时对点和做了花数上的限制，并有七对子、自摸加底等特色内容，节奏适中。', url: '/rulebooks/上海垃圾和规则.docx?v=20261017', filename: '上海垃圾和规则.docx' }],
  },
  'duocai/guobiao': {
    description: DUOCAI_DESCRIPTION,
    docs: [{ ...duocaiHtml, url: duocaiHtml.url + '#source-184' }, duocaiWord],
  },
  'duocai/riichi': {
    description: DUOCAI_DESCRIPTION,
    docs: [{ ...duocaiHtml, url: duocaiHtml.url + '#source-150' }, duocaiWord, duocaiRiichiManual],
  },
}

for (const book of [...hongKongRulebooks, ...hongqueRulebooks]) {
  pages[book.subRule] = { description: book.description, docs: [book] }
}
for (const profile of customRulebooks) pages[profile.subRule] = profile
for (const books of Object.values(milRulebooks)) {
  for (const book of books) {
    const baseKey = book.subRule === 'nanchang/standard' ? 'nanchang/mil2026' : book.base
    const base = books.find(other => other.subRule === baseKey)
    pages[book.subRule] = { description: book.desc, docs: base ? [book, base] : [book] }
  }
}

export function getRulebookContent(rule, subRule) {
  const page = pages[subRule] ?? pages[rule]
  if (page) return page
  const library = getLibraryRule(rule)
  return { description: library?.description, docs: library?.resources }
}
