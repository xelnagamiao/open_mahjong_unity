import { hongKongRulebooks } from './hongKongRulebooks.js'
import { milRulebooks } from './milRulebooks.js'
import {shangraoRulebooks, SHANGRAO_DESCRIPTION} from './shangraoRulebooks.js'
import { duocaiRulebooks, DUOCAI_DESCRIPTION } from './duocaiRulebooks.js'
import { customRulebooks, newChineseRulebooks, NEW_CHINESE_DESCRIPTION } from './newChineseRulebooks.js'
import { beijingRulebooks, BEIJING_DESCRIPTION } from './beijingRulebooks.js'
import { hongqueRulebooks } from './hongqueRulebooks.js'
import { FORMULA_RULEBOOK } from './formulaRulebook.js'

const sanhua = customRulebooks.find(profile => profile.subRule === 'new_chinese/sanhua')

/**
 * 麻雀图书馆规则目录
 * categories:
 *   mahjong  - 麻将（谱系 + 平台可对局）
 *   mil      - MIL 国际麻将联盟
 *   local    - 地方麻将
 *   custom   - 自制规则
 */
export const LIBRARY_SECTIONS = [
  {
    key: 'mahjong',
    title: '麻将',
    hint: '本站可对局的规则。',
  },
  {
    key: 'mil',
    title: 'MIL 国际麻将联盟',
    hint: 'MIL 竞赛与联盟规则书',
  },
  {
    key: 'categorized',
    title: '归类规则',
    hint: '地方麻将、前史、子规则与尚未实装的玩法。',
  },
  {
    key: 'materials',
    title: '其他资料',
    hint: '规则研究、牌例与来自 other 文件夹的资料索引',
  },
  {
    key: 'submit',
    title: '提交资料',
    hint: '提交新的规则书、牌例或规则研究资料',
  },
  {
    key: 'lineage',
    title: '麻将谱系',
    hint: '年代表与关系表',
  },
]

export const LIBRARY_RULES = [
  { key: 'sanhua', label: '散花天才麻将', short: '散花天才', categories: ['platform', 'custom'], accent: '#7b5340', description: sanhua.description, resources: sanhua.docs },
  { key: 'new_chinese', label: '新中式麻将', short: '新中式', categories: ['platform', 'custom'], accent: '#7b5340', description: NEW_CHINESE_DESCRIPTION, resources: newChineseRulebooks },
  { key: 'kawuxing', label: '卡五星麻将', short: '卡五星', categories: ['platform', 'local'], accent: '#8b5e3c', description: '四人主规则使用120张，三人子规则使用84张。只能碰杠不能吃，番型相乘，包含亮倒、卡五星、七对、清一色和独立杠分。', resources: [{ title: '卡五星麻将平台综合版规则书', url: '/rulebooks/卡五星/卡五星麻将规则书.docx', filename: '卡五星麻将规则书.docx' }] },
  { key: 'beijing', label: '北京麻将（吃碰提）', short: '北京', categories: ['platform', 'local'], accent: '#925a46', description: BEIJING_DESCRIPTION, resources: beijingRulebooks },
  { key: 'duocai', label: '夺彩麻将', short: '夺彩', categories: ['platform', 'custom'], accent: '#8b6b32', description: DUOCAI_DESCRIPTION, resources: duocaiRulebooks },
  {
    key: 'fuzhou', label: '福州麻将', short: '福州', categories: ['platform', 'local'], accent: '#a77831',
    description: '十六张手牌，全部字牌及八花补花，开金、抢金、听金坎、一游及二游；动态留墩，最后四张只摸不打。',
    resources: [
      { title: '福州麻将规则书', url: '/rulebooks/福州麻将规则书.docx', filename: '福州麻将规则书.docx' },
    ],
  },
  { key: 'shenyang', label: '沈阳麻将', short: '沈阳', categories: ['platform', 'mil'], accent: '#587c88', description: milRulebooks.shenyang[0].desc, resources: milRulebooks.shenyang },
  { key: 'nanchang', label: '南昌麻将', short: '南昌', categories: ['platform', 'local', 'mil'], accent: '#297b74', description: milRulebooks.nanchang[0].desc, resources: milRulebooks.nanchang },
  { key: 'shangrao', label: '上饶麻将', short: '上饶', categories: ['platform','local'], accent:'#587a69', description:SHANGRAO_DESCRIPTION, resources:shangraoRulebooks },
  {
    key: 'wenzhou', label: '温州麻将', short: '温州', categories: ['platform', 'local', 'mil'], accent: '#297b74',
    description: milRulebooks.wenzhou[0].desc,
    resources: milRulebooks.wenzhou,
  },
  {
    key: 'changchun', label: '长春麻将', short: '长春', categories: ['platform', 'mil'], accent: '#5c779a',
    description: milRulebooks.changchun[0].desc,
    resources: milRulebooks.changchun,
  },
  {
    key: 'singapore', label: '新加坡四人麻将', short: '新加坡', categories: ['platform', 'local'], accent: '#247b68',
    description: 'SPGG 2024：148张，1台起和、5台封顶，花季与动物婚配即时支付；含平台补充约定。',
    resources: [
      { title: '新加坡 SPGG 平台规则', desc: '完整规则说明、计分及补充口径。', url: '/rulebooks/新加坡四人麻将规则（SPGG 2024）.pdf', filename: '新加坡四人麻将规则（SPGG 2024）.pdf' },
      { title: 'SPGG 2024 英文原文', desc: 'Singapore Polytechnic Graduates Guild 发布。', url: 'https://www.spgg.org.sg/web/content/114907/', filename: 'spgg-2024.pdf' },
    ],
  },
  {
    key: 'jiujiang', label: '九江麻将', short: '九江', categories: ['platform', 'local', 'custom'], accent: '#467b85',
    description: '九江麻将是九江地区一个没落的麻将规则，目前九江地区通行红中麻将，本规则是芋蔗凭借小时候的记忆和一定程度上的改良复现的一种失传规则，如发现任何问题或者能够提供九江麻将的资料的玩家可以联系Q2264033554',
    resources: [{ title: '九江麻将规则书', desc: '芋蔗提供的更新版规则书。', url: '/rulebooks/九江麻将规则书.docx', filename: '九江麻将规则书.docx' }],
  },
  {
    key: 'wuhan', label: '武汉麻将', short: '武汉', categories: ['platform', 'mil'], accent: '#337e9f',
    description: milRulebooks.wuhan[0].desc,
    resources: milRulebooks.wuhan,
  },
  {
    key: 'hongzhong', label: '红中麻将', short: '红中', categories: ['platform', 'mil'], accent: '#b74b46',
    description: milRulebooks.hongzhong[0].desc,
    resources: milRulebooks.hongzhong,
  },
  {
    key: 'hangzhou', label: '杭州麻将', short: '杭州', categories: ['platform', 'mil'], accent: '#1f8a6a',
    description: milRulebooks.hangzhou[0].desc,
    resources: milRulebooks.hangzhou,
  },
  {
    key: 'nanjing', label: '南京麻将', short: '南京', categories: ['platform', 'mil'], accent: '#947344',
    description: milRulebooks.nanjing[0].desc, resources: milRulebooks.nanjing,
  },
  {
    key: 'yixing', label: '宜兴麻将', short: '宜兴', categories: ['platform', 'local'], accent: '#537c69',
    description: "宜兴麻将是江苏宜兴本地的特色玩法，由144张牌组成，其中万条筒各36张，东南西北中发白各4张，花牌8张，2花自摸，3花放冲，一花独吊，最先将手牌全部组成顺子和刻子的玩家赢得一局，起手花牌数能决定你当前牌局打法规划，牌局种类门清，碰碰胡，混一色，清一色等常见大牌，还包括独吊翻倍，杠开翻倍，海底翻倍，抢杠翻3倍等特殊机制，游戏尚在测试阶段，如对本规则感兴趣或有任何建议都可以添加Q541784531一同交流",
    resources: [
      { title: '宜兴麻将规则书', url: '/rulebooks/宜兴麻将规则书.docx', filename: '宜兴麻将规则.docx' },
    ],
  },
  {
    key: 'guizhou', label: '贵州麻将', short: '贵州', categories: ['platform', 'mil'], accent: '#92752f',
    description: milRulebooks.guizhou[0].desc,
    resources: milRulebooks.guizhou,
  },
  {
    key: 'guobiao',
    label: '国标麻将',
    short: '国标',
    categories: ['platform', 'mil'],
    description:
      '国标麻将规则资料，包含 Natsuki 编著的《新编 MCR》及各改编版本规则书。',
    accent: '#3b82f6',
    resources: [
      {
        title: '国标麻将（新编 MCR）',
        desc: 'Natsuki 编著的《新编 MCR》。',
        url: '/rulebooks/新编国标麻将规则.pdf',
        filename: '新编MCR.pdf',
      },
      {
        title: '国标十六张：扩展规则与牌例',
        desc: '以新编 MCR 为底本的本站十六张扩展，含逐番适用表与五面子计分补则。',
        url: '/rulebooks/国标十六张扩展规则与牌例.pdf',
        filename: '国标十六张扩展规则与牌例.pdf',
      },
    ],
  },
  {
    key: 'riichi',
    label: '立直麻将',
    short: '立直',
    categories: ['platform'],
    description: '四人和三人立直麻将，支持多种规则预设及役种、计分和流局设置',
    accent: '#ef4444',
    resources: [
      {
        title: 'GGHK 立直麻将规则书',
        desc: '香港麻将协会发布的立直麻将规则书。',
        url: '/rulebooks/立直麻将规则书（中文版）.pdf',
        filename: '立直麻将规则书（中文版）.pdf',
      },
      {
        title: '关西三人麻将规则书',
        desc: '关西三人麻将以日本大阪一带的雀庄打法为基础，融合了关西各地的三人立直麻将规则。使用 108 张麻将牌，以彩色宝牌和祝仪制为特色。牌局波动较大，更考验玩家对场况的细致判断和对攻守时机的把握。',
        url: '/rulebooks/关西三人麻将规则书.docx',
        filename: '关西三人麻将规则书.docx',
      },
      FORMULA_RULEBOOK,
    ],
  },
  {
    key: 'qingque',
    label: '青雀',
    short: '青雀',
    categories: ['platform', 'custom'],
    description:
      '青雀是由莫莫柴编写的一款麻雀规则，旨在寻求一种在传统麻将行牌规则框架内的做大、抢和、兜牌防守三者平衡的麻雀游戏，同时试图为各类和牌提供基于美感和难度评估的赋分参照；如在测试中发现设计问题或有任何建议，可以联系规则制定人莫莫柴Q1107574，提交bug可在群906497522提交',
    accent: '#10b981',
    resources: [
      {
        title: '青雀一页纸',
        desc: '青雀第十四版一页纸，来自 mmcr.online。',
        url: '/rulebooks/青雀一页纸（14版）.pdf',
        filename: '青雀一页纸 14.pdf',
      },
      {
        title: '青雀牌例',
        desc: '青雀牌例第三版第一次修订，适用于第十四版，来自 mmcr.online。',
        url: '/rulebooks/青雀牌例（3.1版）.pdf',
        filename: '青雀牌例 3.1.pdf',
      },
      {
        title: '青雀规则文档',
        desc: '青雀第十四版第一次修订，来自 mmcr.online。',
        url: '/rulebooks/青雀规则书（14.1版）.pdf',
        filename: '青雀 14.1.pdf',
      },
    ],
  },
  {
    key: 'mil-collection',
    label: 'MIL 竞赛规则资料集',
    short: 'MIL 资料集',
    categories: ['mil'],
    description: 'MIL 竞赛规则与补充细则，涵盖国标、四川、立直及各地方推广规则。',
    accent: '#b7791f',
    resources: [
      { title: '四川麻将（SBR）竞赛规则（试行2025版）', url: '/rulebooks/mil/四川麻将（SBR）竞赛规则（试行2025版）.pdf' },
      { title: '国标麻将（MCR）竞赛规则', url: '/rulebooks/mil/国标麻将竞赛规则.pdf' },
      { title: '国标麻将（MCR）规则补充细则（2025）', url: '/rulebooks/mil/国标麻将规则补充细则（试行2025版）.pdf' },
      { title: '山西麻将（推广）竞赛规则', url: '/rulebooks/mil/山西麻将（推广）竞赛规则（试行2023版）.pdf' },
      { title: '广东麻将（推广）竞赛规则', url: '/rulebooks/mil/广东麻将（推广）竞赛规则（试行2023版）.pdf' },
      { title: '推倒和麻将（推广）竞赛规则', url: '/rulebooks/mil/推倒和麻将（推广）竞赛规则（试行2024版）.pdf' },
      { title: '杭州麻将（推广）竞赛规则', url: '/rulebooks/mil/杭州麻将（推广）竞赛规则（试行2025版）.pdf' },
      { title: '温州麻将（试点）竞赛规则', url: '/rulebooks/mil/温州麻将（试点）竞赛规则（试行2024版）.pdf' },
      { title: '立直麻将竞赛规则（RCR）', url: '/rulebooks/mil/立直麻将竞赛规则（2016版）.pdf' },
      { title: '立直麻将（RCR）竞赛规则补充细则', url: '/rulebooks/mil/立直麻将（RCR）竞赛规则补充细则（2024版）.pdf' },
      { title: '红中麻将（推广）竞赛规则', url: '/rulebooks/mil/红中麻将（推广）竞赛规则（试行2024版）.pdf' },
      { title: '贵州麻将（推广）竞赛规则', url: '/rulebooks/mil/贵州麻将（推广）竞赛规则（试行2023版）.pdf' },
      { title: '长春麻将（推广）竞赛规则', url: '/rulebooks/mil/长春麻将（推广）竞赛规则（试行2024版）.pdf' },
    ],
  },
  {
    key: 'hongque',
    label: '虹雀',
    short: '虹雀',
    categories: ['platform', 'custom'],
    description: '',
    accent: '#f97316',
    resources: hongqueRulebooks,
  },
  {
    key: 'classical',
    label: '古典麻将',
    short: '古典',
    categories: ['platform'],
    description:
      '本规则为根据《绘图麻雀牌谱》《想定宁波规则》等书籍文献资料汇总而成的，试图还原1920年代左右或以前的早期麻将样貌的麻将规则。相比现代规则，古典麻雀有番种体系简单、重刻杠幺九、未和牌家计分等特点，具有独特风味。',
    accent: '#a16207',
    resources: [
      {
        title: '古典麻将规则书',
        desc: '平台现行古典麻将版本。',
        url: '/rulebooks/古典麻将规则.docx',
        filename: '古典麻将规则.docx',
      },
      {
        title: '绘图麻雀牌谱',
        desc: '现存扫描为上海游艺社 1924 年三月初版；与 1914 沈一帆本的版次关系仍待对校。',
        url: '/rulebooks/绘图麻雀牌谱.pdf',
        filename: '绘图麻雀牌谱.pdf',
      },
      {
        title: '想定宁波规则（榛原 1952）',
        desc: '榛原茂树据五种民初麻将书想定的宁波打法。',
        url: '/rulebooks/想定宁波规则.html',
        filename: '想定宁波规则.html',
      },
    ],
  },
  {
    key: 'sichuan',
    label: '四川麻将（SBR）',
    short: '川麻',
    categories: ['platform', 'mil'],
    description: '四川麻将（血战到底）',
    accent: '#f59e0b',
    resources: [
      {
        title: '四川麻将（SBR）竞赛规则',
        desc: '四川麻将（血战到底）',
        url: '/rulebooks/mil/四川麻将（SBR）竞赛规则（试行2025版）.pdf',
        filename: '四川麻将（SBR）竞赛规则（试行2025版）.pdf',
      },
      { title: '血战到底·换三张（MIL 2026）', url: '/rulebooks/mil/血战换三张（推广）竞赛规则（试行2026版）.pdf', filename: '血战换三张（推广）竞赛规则（试行2026版）.pdf' },
    ],
  },
  {
    key: 'changsha',
    label: '长沙麻将',
    short: '长沙',
    categories: ['platform', 'local'],
    description:
      '长沙麻将经典双鸟规则：108张数牌，可吃上家牌，258将小胡，大胡可叠加，和牌后翻两只鸟并按座位中鸟加倍。',
    accent: '#ec4899',
    resources: [
      {
        title: '长沙麻将（双鸟）规则书',
        desc: '本平台长沙麻将规则说明。',
        url: '/rulebooks/长沙麻将经典双鸟规则书.pdf',
        filename: '长沙麻将规则书.pdf',
      },
    ],
  },
  {
    key: 'guangdong', label: '广东麻将', short: '广东', categories: ['platform', 'mil'], accent: '#0f766e',
    description: milRulebooks.guangdong.map(profile => profile.desc).join(' '),
    resources: milRulebooks.guangdong,
  },
  {
    key: 'hongkong',
    label: '香港麻将',
    short: '港麻',
    categories: ['platform', 'local'],
    description: '清章十三、新章十三（Wiki）、新章十三（恋绘色）、新章十三（恋绘色魔改）、新章十六，各有独立规则书及来源说明。',
    accent: '#c0904b',
    resources: hongKongRulebooks,
  },
  {
    key: 'taiwan',
    label: '台湾麻将',
    short: '台麻',
    categories: ['platform', 'local'],
    description:
      '台湾麻将：使用144张牌与16张手牌，按台计分，支持公开报听、食替限制与八仙过海等规则。具体流程与台表可在馆规设置中选择。',
    accent: '#14b8a6',
    resources: [
      {
        title: '台湾麻将台数表',
        desc: '本平台台湾麻将采用的台数参考表。',
        url: '/rulebooks/台湾麻将台数表.pdf',
        filename: '台湾麻将台数表.pdf',
      },
    ],
  },
  {
    key: 'zhongyong',
    label: '中庸麻将',
    short: '中庸',
    categories: ['platform'],
    description: '中庸麻雀是香港学者关兆豪于2006年提出的一种竞技麻将规则体系，其得分授受制度称为“中庸竞技制”，旨在平衡竞技性与娱乐性。',
    accent: '#64748b',
    resources: [{
        title: '中庸麻将与南雀规则说明',
        desc: '标准中庸的计分与支付方法，以及南雀血战到底的差异。',
        url: '/rulebooks/中庸麻将与南雀规则说明.pdf',
        filename: '中庸麻将与南雀规则说明.pdf',
      }],
  },

  {
    key: 'shanxi', label: '山西麻将', short: '山西', categories: ['platform', 'local', 'mil'], accent: '#b7791f',
    description: milRulebooks.shanxi[0].desc,
    resources: milRulebooks.shanxi,
  },
  {
    key: 'shiyangjin',
    label: '十样锦麻将',
    short: '十样锦',
    categories: ['local', 'custom'],
    description: '地方特色玩法规则书（平台尚未实装对局，仅提供查阅）。',
    accent: '#8b5cf6',
    resources: [
      {
        title: '十样锦麻将规则书',
        desc: '十样锦麻将规则说明。',
        url: '/rulebooks/十样锦麻将规则.pdf',
        filename: '十样锦麻将规则书.pdf',
      },
    ],
  },
  {
    key: 'guobiao-kobayashi',
    label: '国标小林改',
    short: '小林改',
    categories: ['platform', 'custom'],
    description:
      '小林改版国标麻将，对国标麻将进行了番数平衡，还处于测试版，取消了8番起胡和底分，改为点和得分x2，自摸番三。非竞技规则，只为娱乐。',
    accent: '#0ea5e9',
    resources: [
      {
        title: '中国麻将（小林改版）规则书',
        desc: '小林改版修订条款说明。',
        url: '/rulebooks/中国麻将（小林改版）规则书.pdf',
        filename: '中国麻将（小林改版）规则书.pdf',
      },
    ],
  },
  {
    key: 'guobiao-kshen',
    label: 'K神麻将',
    short: 'K神',
    categories: ['platform', 'custom'],
    description:
      'K神改版国标麻将，新增镜同、四连刻等番种，复合番100封顶，默认8番起和。小牌点炮无责：点和12分以下三家各付n；12分以上两家各付12，放铳者付3n-24。自摸三家各付n。可开启错和、可自定义起和番。出现计分bug可在群里向q975653345反馈',
    accent: '#6366f1',
    resources: [
      {
        title: 'K神麻雀规则说明书',
        desc: 'K 神改版规范说明书。',
        url: '/rulebooks/K神麻雀规则说明书.pdf',
        filename: 'K神麻雀规则说明书.pdf',
      },
    ],
  },
  {
    key: 'guobiao-lanshi',
    label: '国标蓝十改',
    short: '蓝十改',
    categories: ['platform', 'custom'],
    description:
      '蓝十改版的国标麻将规则，对国标麻将的番种表进行了全面的修改，并根据番种的难度调整了评分，5分起和，授受制为半全铳半分付。如在测试中发现设计问题或有任何建议，可以联系规则制定人蓝十QQ1002094810。',
    accent: '#0d9488',
    resources: [
      {
        title: '蓝十魔改规则第4版',
        desc: '第4版。平台采用四人赛制，136张无花，5分起和、100分封顶。',
        url: '/rulebooks/蓝十魔改规则第4版.pdf',
        filename: '蓝十魔改规则第4版.pdf',
      },
    ],
  },
]

const MIL_RULES = [
  ['mil-sichuan', '四川麻将（SBR）', '四川麻将（SBR）竞赛规则（试行2025版） (1).pdf'],
  ['mil-mcr', '国标麻将（MCR）', '国标麻将（MCR）竞赛规则Chinese_mahjong_rules_try (1).pdf'],
  ['mil-mcr-supplement', '国标 MCR 补充细则', '国标麻将（MCR）规则补充细则（试行，2025） (1).pdf'],
  ['mil-shanxi', '山西麻将（推广）', '山西麻将（推广）竞赛规则（试行2023版）.pdf'],
  ['mil-guangdong', '广东麻将（推广）', '广东麻将（推广）竞赛规则（试行2023版）.pdf'],
  ['mil-tuidao', '推倒和麻将（推广）', '推倒和麻将（推广）竞赛规则（试行2024版）.pdf'],
  ['mil-hangzhou', '杭州麻将（推广）', '杭州麻将（推广）竞赛规则（试行2025版）.pdf'],
  ['mil-wenzhou', '温州麻将（试点）', '温州麻将（试点）竞赛规则（试行2024版）.pdf'],
  ['mil-riichi', '立直麻将（RCR）', '立直麻将竞赛规则riichirules2016.pdf'],
  ['mil-riichi-supplement', '立直 RCR 补充细则', '立直麻将（RCR）竞赛规则补充细则（2024版）.pdf'],
  ['mil-red-center', '红中麻将（推广）', '红中麻将（推广）竞赛规则（试行2024版）.pdf'],
  ['mil-guizhou', '贵州麻将（推广）', '贵州麻将（推广）竞赛规则（试行2023版）.pdf'],
  ['mil-changchun', '长春麻将（推广）', '长春麻将（推广）竞赛规则（试行2024版）.pdf'],
].map(([key, label, filename]) => ({
  key,
  label,
  short: label.replace('麻将', ''),
  categories: ['mil'],
  description: `MIL 规则资料：${label}。`,
  accent: '#b7791f',
  resources: [{ title: label, url: `/rulebooks/mil/${filename}`, filename }],
}))

export function getLibraryRule(key) {
  return [...LIBRARY_RULES, ...MIL_RULES].find((r) => r.key === key) || null
}

export function rulesForSection(sectionKey) {
  if (sectionKey === 'mahjong') {
    return LIBRARY_RULES.filter((r) => r.categories.includes('platform'))
  }
  if (sectionKey === 'categorized') {
    return LIBRARY_RULES.filter(
      (r) => !r.categories.includes('platform') && !r.categories.includes('mil'),
    )
  }
  if (sectionKey === 'mil') {
    const platformRules = LIBRARY_RULES.filter(
      (r) => r.categories.includes('mil') && !r.categories.includes('platform') && r.key !== 'mil-collection',
    )
    const platformMilFiles = new Set(['mil-sichuan', 'mil-mcr', 'mil-riichi', 'mil-tuidao', 'mil-shanxi', 'mil-red-center', 'mil-changchun', 'mil-shenyang'])
    return platformRules.concat(MIL_RULES.filter((r) => !platformMilFiles.has(r.key)))
  }
  if (sectionKey === 'materials' || sectionKey === 'submit' || sectionKey === 'lineage') return []
  return LIBRARY_RULES.filter((r) => r.categories.includes(sectionKey))
}

export const LIBRARY_MATERIALS = [
  {
    key: 'materials',
    title: '其他资料',
    short: '资料索引',
    description: '规则资料搜集归档、牌谱与历史资料索引：规则研究、绘图麻雀牌谱与 MIL 资料整理。',
    to: '/library/materials',
    accent: '#2f6f5e',
    links: [
      {
        title: '规则资料搜集',
        desc: '原文档案：谱系史料簿、麻将通论与书志、香港资料。',
        to: '/rule-research',
      },
      {
        title: '古典麻将文献',
        desc: '绘图麻雀牌谱、想定宁波规则，以及平台古典麻将规则书。',
        to: '/library/classical',
      },
      {
        title: 'MIL 资料整理',
        desc: 'other/rule 中的 MIL 规则书索引。',
        to: '/library#sec-mil',
      },
    ],
  },
]

export const LIBRARY_SUBMISSION = [
  {
    key: 'submit',
    title: '提交规则资料',
    short: '规则研究',
    description: '提交规则书、牌例、来源链接或校订建议，进入规则资料搜集归档。',
    to: '/library/submit',
    accent: '#9f1239',
    links: [
      {
        title: '前往提交入口',
        desc: '在规则资料搜集页提交新的规则书、牌例或规则研究资料。',
        to: '/rule-research',
      },
    ],
  },
]

export const LIBRARY_LINEAGE = {
  key: 'lineage',
  title: '麻将谱系',
  short: '年代表 · 关系表',
  description: '从宁波早期见证核查规则变化，区分已证改法、结构比较与待证传承。',
  to: '/library/lineage',
  accent: '#1f6b52',
}

// 图书馆讨论区主题（非规则条目的板块）：key -> 显示名
export const LIBRARY_TOPIC_LABELS = {
  materials: '其他资料',
  submit: '提交资料',
  lineage: '麻将谱系',
  public: '主讨论区',
}

export function libraryTopicLabel(key) {
  const rule = getLibraryRule(key)
  if (rule) return rule.label
  return LIBRARY_TOPIC_LABELS[key] || String(key || '')
}

export function libraryTopicPath(key, postId) {
  if (key === 'public') {
    return `/library?topic=public${postId ? `&post=${postId}` : ''}`
  }
  return `/library/${key}${postId ? `?post=${postId}` : ''}`
}
