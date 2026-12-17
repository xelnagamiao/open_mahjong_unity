// Rulebook introductions summarize the source documents linked below.
export const nanchangOptionsRulebook = {
  subRule: 'nanchang/options',
  label: '地方可选玩法',
  title: '南昌麻将地方规则补充',
  desc: '上下翻精取上精原牌墩的下张牌，只计奖励分。埋地雷在和牌或流局时公开下精。同一首歌将上精的正、副精点数扩展到万、筒、条逐门结算。',
  url: '/rulebooks/mil/南昌麻将地方规则补充（上下翻精、埋地雷、同一首歌）.pdf',
  filename: '南昌麻将地方规则补充（上下翻精、埋地雷、同一首歌）.pdf',
}
export const milRulebooks = {
  shenyang: [{"subRule": "shenyang/mil2025", "label": "MIL 2025", "title": "MIL 沈阳麻将（推广）竞赛规则（试行2025版）", "desc": "136张，须先碰或明杠开门才能吃；闭门可报听。喜杠不补牌，旋风杠补牌；补牌可公示过蛋，筒子每家5分、一条每家10分。末四张只和不打，六番封顶，和者坐庄。", "url": "/rulebooks/mil/沈阳麻将（推广）竞赛规则（试行2025版）.pdf", "filename": "沈阳麻将（推广）竞赛规则（试行2025版）.pdf"}],
  nanchang: [
    { subRule: 'nanchang/mil2026', label: 'MIL 2026（单打）', title: 'MIL 南昌麻将（推广）竞赛规则（试行2026版）', desc: 'MIL《南昌麻将（推广）竞赛规则（试行2026版）》四人单打：136张，正副精万能牌，字牌可吃，支持十三烂、七对、精吊、德国及冲关、霸王精。1番起和、6番封顶，精分、杠分、和牌分分别结算。', url: '/rulebooks/mil/南昌麻将（推广）竞赛规则 （试行2026版）.pdf', filename: '南昌麻将（推广）竞赛规则 （试行2026版）.pdf' },
    { subRule: 'nanchang/standard', label: '南昌麻将（标准）', title: '南昌麻将（标准）补充规则', desc: '沿用 MIL 2026 四人单打规则。平和可和，番数不封顶；正精、副精不计番。德国、德中德、精吊的额外付款合计 5 分。只需报“精吊”，自摸时从符合精吊条件的牌型中取和牌分最高的一种。天和精吊要求先满足天和，再去掉手牌中的一张精牌后仍符合精吊牌型。四圈轮庄，庄家和牌或流局连庄。', url: '/rulebooks/南昌麻将补充规则.docx', filename: '南昌麻将补充规则.docx' },
    { subRule: 'nanchang/new', label: '南昌麻将（新建）', title: '南昌麻将新建规则书', desc: '无精，允许碰、杠、点和和自摸。以 2 子为基础，乘牌型底子与倍分，再乘适用的庄家、自摸、抢杠或杠开倍数。平和单家最多付 16 子，天和与地和单家固定付 20 子。暗杠每家付 2 子，明杠每家付 1 子。', url: '/rulebooks/mil/南昌麻将（新建）规则书.docx', filename: '南昌麻将（新建）规则书.docx', base: 'nanchang/mil2026' },
  ],
  wuhan: [{"subRule": "wuhan/mil2025", "label": "MIL 2025", "title": "MIL 武汉麻将（推广）竞赛规则（试行 2025 版）", "desc": "MIL 2025：136张，皮癞单张杠，必须开口、逐家六番起和；轮庄、截和、海底四张、七皮与十杠。", "url": "/rulebooks/mil/武汉麻将（推广）竞赛规则（试行 2025 版）.pdf", "filename": "武汉麻将（推广）竞赛规则（试行 2025 版）.pdf"}],
  nanjing: [{ subRule: 'nanjing/mil2024', label: 'MIL 2024', title: 'MIL 南京麻将（推广）竞赛规则（试行2024版）', desc: '144张，中发白及八花须补花；不吃牌，四花或非偶然番起和，底分10分、120分封顶，轮庄，含花杠、跟牌、承包和包外。', url: '/rulebooks/mil/南京麻将（推广）竞赛规则（试行2024版）.pdf', filename: '南京麻将（推广）竞赛规则（试行2024版）.pdf' }],
  guangdong: [
    {
      subRule: 'guangdong/tuidao_mil2024',
      label: 'MIL 2024（推倒和）',
      title: 'MIL 推倒和麻将（推广）竞赛规则（试行2024版）',
      desc: 'MIL《推倒和麻将（推广）竞赛规则（试行2024版）》：136张、十三张手牌，无花无癞子。可以吃碰杠，报听可选，头跳；番数相加32封顶，另加2底分，自摸三家付，点和一家付双份。杠分即时结算。',
      url: '/rulebooks/mil/推倒和麻将（推广）竞赛规则（试行2024版）.pdf',
      filename: '推倒和麻将（推广）竞赛规则（试行2024版）.pdf',
    },
    {
      subRule: 'guangdong/mil2023',
      label: 'MIL 2023（花鬼）',
      title: 'MIL 广东麻将（推广）竞赛规则（试行2023版）',
      desc: 'MIL《广东麻将（推广）竞赛规则（试行2023版）》：140张，梅兰竹菊为鬼牌，留手不补花；不吃、不报听，头跳。至少2番，默认同时满足4分起和；自摸翻剩余牌墙前4马，不足不补，流局退杠分。',
      url: '/rulebooks/mil/广东麻将（推广）竞赛规则（试行2023版）.pdf',
      filename: '广东麻将（推广）竞赛规则（试行2023版）.pdf',
    },
    {
      subRule: 'guangdong/mil2023-doubles', label: 'MIL 2023（2V2 双打）',
      title: '广东麻将（推广）竞赛规则 2V2 双打补充细则', desc: '四人两队，对家为队友，每盘八副。门清鸡和可点和或自摸，每队每副限一次。允许一炮多响，队友出鬼合计翻倍，无奖马。',
      url: '/rulebooks/mil/广东麻将（推广）竞赛规则2V2双打补充细则.pdf', filename: '广东麻将（推广）竞赛规则2V2双打补充细则.pdf', base: 'guangdong/mil2023',
    },
    { subRule: 'guangdong/standard', label: '广东麻将（标准）', title: '广东麻将（标准）规则书',
      url: '/rulebooks/mil/广东麻将（标准）规则书.docx', filename: '广东麻将（标准）规则书.docx' },
  ],
  changchun: [
    {
      subRule: 'changchun/mil2024',
      label: 'MIL 2024',
      title: 'MIL 长春麻将（推广）竞赛规则（试行2024版）',
      desc: 'MIL《长春麻将（推广）竞赛规则（试行2024版）》：136张、十三张手牌，须有三门与幺九。首个出牌回合可亮幺九杠、旋风杠、喜杠，一条只在这些特殊杠中替牌。报听后下次轮到自己看宝，支持冲宝、摸宝；6番封顶，未听或未合理看宝放铳包三家。末四张只和不打。',
      url: '/rulebooks/mil/长春麻将（推广）竞赛规则（试行2024版）.pdf',
      filename: '长春麻将（推广）竞赛规则（试行2024版）.pdf',
    },
  ],
  hongzhong: [
    {
      subRule: 'hongzhong/mil2024',
      label: 'MIL 2024',
      title: 'MIL 红中麻将（推广）竞赛规则（试行2024版）',
      desc: 'MIL《红中麻将（推广）竞赛规则（试行2024版）》：112张，十三张手牌，红中为万能牌。仅自摸，不吃；红中不可碰杠。最高番替代，4番封顶；和牌后扎2鸟，159及红中中鸟，每中一鸟三家各付1分。杠分即时结算，流局退杠；胜者下局坐庄。',
      url: '/rulebooks/mil/红中麻将（推广）竞赛规则（试行2024版）.pdf',
      filename: '红中麻将（推广）竞赛规则（试行2024版）.pdf',
    },
  ],
  hangzhou: [
    {
      subRule: 'hangzhou/mil2025',
      label: 'MIL 2025',
      title: 'MIL 杭州麻将（推广）竞赛规则（试行2025版）',
      desc: 'MIL《杭州麻将（推广）竞赛规则（试行2025版）》：136张、十三张手牌，白板为财神，仅自摸。爆头、财飘、七对、十风，4番封顶，老庄2/4/8倍，三吃承包，墙尾20张流局。',
      url: '/rulebooks/mil/杭州麻将（推广）竞赛规则（试行2025版）.pdf',
      filename: '杭州麻将（推广）竞赛规则（试行2025版）.pdf',
    },
  ],
  wenzhou: [
    {
      subRule: 'wenzhou/mil2024',
      label: 'MIL 2024',
      title: 'MIL 温州麻将（试点）竞赛规则（试行2024版）',
      desc: 'MIL《温州麻将（试点）竞赛规则（试行2024版）》：136张，庄家17张、闲家16张。每局翻财，财神可作任意牌，非财神白板固定代财神本牌；可吃碰杠及点和，五面子一将、八对加单张或三财和牌。软和、硬和、双番，连庄倍数与财神另行结算。',
      url: '/rulebooks/mil/温州麻将（试点）竞赛规则（试行2024版）.pdf',
      filename: '温州麻将（试点）竞赛规则（试行2024版）.pdf',
    },
  ],
  guizhou: [
    {
      subRule: 'guizhou/standard',
      label: 'MIL 2023',
      title: 'MIL 贵州麻将（推广）竞赛规则（试行2023版）',
      desc: 'MIL《贵州麻将（推广）竞赛规则（试行2023版）》：108张、十三张手牌，无花无癞子，不吃；开局原报或软报，鸡杠局终结算，基本分39分封顶，流局查叫。',
      url: '/rulebooks/mil/贵州麻将（推广）竞赛规则（试行2023版）.pdf',
      filename: '贵州麻将（推广）竞赛规则（试行2023版）.pdf',
    },
  ],
  shanxi: [
    {
      subRule: 'shanxi/mil2023',
      label: 'MIL 2023',
      title: 'MIL 山西麻将（推广）竞赛规则（试行2023版）',
      desc: 'MIL《山西麻将（推广）竞赛规则（试行2023版）》：136张、十三张手牌，不吃牌、无花无癞子；暗扣一张牌报听，三点可自摸、六点可点和。和牌时结算全桌杠账，未报听放铳须包全桌。',
      url: '/rulebooks/mil/山西麻将（推广）竞赛规则（试行2023版）.pdf',
      filename: '山西麻将（推广）竞赛规则（试行2023版）.pdf',
    },
  ],
}

export function milRulebook(ruleKey, subRule) {
  const profiles = milRulebooks[ruleKey] || []
  return profiles.find(profile => profile.subRule === subRule) || profiles[0]
}
