using System;
using System.Collections.Generic;

/// <summary>
/// 规则清单：一种玩法在客户端的全部"声明式"差异。
///
/// 目标是让"新增一种规则"只需要新增一份清单（加上可能的少量族代码），
/// 核心代码不再出现 <c>roomRule == "xxx"</c>。
/// 清单里的字段只从现有规则的实际差异中提炼，不为想象中的规则预留。
/// </summary>
public sealed class RuleManifest {
    /// <summary>普通和牌沿用原动作。特殊和牌可用指示牌验和，或完全没有独立和牌张。</summary>
    public enum WinTileSource { Ordinary, Indicator, NoTile }
    public Func<IList<string>, WinTileSource> SpecialWinTileSource;

    /// <summary>服务端 room_rule，例如 "hongque"。</summary>
    public string RuleId;

    /// <summary>缺省子规则，例如 "hongque/v1.6"；牌谱/计分板缺 sub_rule 时回退用。</summary>
    public string DefaultSubRule;

    /// <summary>显示名（日志/调试用，UI 文案仍走 RuleNameDictionary）。</summary>
    public string DisplayName;

    /// <summary>
    /// 族 GameState 工厂。每局创建一个新实例（见 RuleRegistry.SetCurrent）。
    /// 为 null 表示使用回合制默认族（RuleRegistry.DefaultGameStateFactory）。
    /// </summary>
    public Func<IGameState> GameStateFactory;

    /// <summary>同一大厅规则下具有独立状态机的子规则工厂；优先于族工厂。</summary>
    public Func<string, IGameState> SubRuleGameStateFactory;

    /// <summary>规则专属牌桌 HUD 扩展工厂（替代 partial class GameCanvas）。</summary>
    public Func<ITableHudHost, IRuleCanvasExtension> CreateCanvasExtension;

    /// <summary>规则专属 3D 牌桌扩展工厂（替代 partial class Game3DManager）。</summary>
    public Func<ITable3DHost, IRule3DExtension> Create3DExtension;

    /// <summary>独立规则回放处理器工厂（替代 partial class GameRecordManager）。</summary>
    public Func<IRecordReplayContext, IRuleReplayHandler> CreateReplayHandler;

    /// <summary>建房面板规则专属选项声明式 Schema（替代 CreatePanel.* 规则分部类）。</summary>
    public IReadOnlyList<RoomOptionField> RoomOptionSchema;

    /// <summary>
    /// 回合制出站通道段：<c>gamestate/{OutboundChannel}/cut_tile</c>、<c>send_action</c>。
    /// 大多数回合制族共用服务端的 "GB" 通道；南雀旧兼容族保留 "nanque"。虹雀等自带协议的族不使用。
    /// </summary>
    public string OutboundChannel = "GB";

    /// <summary>副露统一竖排（认走张不横置）。</summary>
    public bool VerticalMelds;

    /// <summary>副露组间保留额外间距；仅由规则内部启用，不提供玩家设置。</summary>
    public bool MeldSpacingEnabled;

    /// <summary>按子规则指定牌河从第几排起每排十张（首排为 1）。未指定或返回 0 时每排六张。</summary>
    public Func<string, int> FirstTenTileDiscardRow;

    // ---- 提示（TipsBlock / TileCard / TipsContainer / 牌谱危险张）----

    /// <summary>听牌计算。TipsProvidedByGameState 为 true 的族可不提供。</summary>
    public Func<TingpaiQuery, HashSet<int>> Tingpai;

    /// <summary>单张和牌张的提示行（番/台/分/仅自摸/未起和……）。</summary>
    public Func<WaitHintQuery, WaitTileHint> DescribeWaitingTile;

    /// <summary>牌谱听牌所用的未摸牌手牌；变长组合规则不能按张数取模推断摸牌。</summary>
    public Func<GameRecordManager.RecordPlayer, List<int>> RecordTipsHand;
    /// <summary>从完整副露掩码枚举可见牌，供变长或非标准组合计数。</summary>
    public Func<List<int[]>, IEnumerable<int>> RecordVisibleMeldTiles;
    /// <summary>一种牌的实体总数；未声明时沿用普通麻将的四张规则。</summary>
    public Func<int, int> TileCopies;

    /// <summary>按子规则返回一种牌的实体总数；优先于 TileCopies。</summary>
    public Func<string, int, int> TileCopiesForSubRule;

    /// <summary>单张提示格宽度（像素）；为 null 或返回 <= 0 时沿用默认 84f。</summary>
    public Func<string, float> HintCellWidth;

    /// <summary>完整起手/摸牌张数（含副露按每组3张折算）；为 null 时默认 14。</summary>
    public Func<string, int> FullHandTileCount;

    /// <summary>是否在切牌/听牌提示面板里按帧延迟计番（大计算量规则置 true）。</summary>
    public bool DeferWaitingTileHints = true;

    /// <summary>延迟计番时是否只解析当前可见页的提示格（多页百搭规则置 true）。</summary>
    public Func<string, bool> DeferInvisibleHintCells;

    /// <summary>同步命中缓存直接返回；未命中返回 null。</summary>
    public Func<WaitHintQuery, WaitTileHint> TryDescribeWaitingTileCached;

    /// <summary>异步/协程解析单张听牌提示（返回 null 时回退同步 DescribeWaitingTile）。</summary>
    public Func<WaitHintQuery, Action<WaitTileHint>, System.Collections.IEnumerator> DescribeWaitingTileAsync;

    /// <summary>延迟解析返回 null 时是否重新入队等待下一帧重试（如服务端异步推送提示快照的规则）。</summary>
    public bool RetryNullDeferredHint;

    /// <summary>将物理听牌张集合按当前摸牌张归并为提示面板展示张；null 时默认按牌面匹配并升序展示。</summary>
    public Func<IReadOnlyList<int>, int, int[]> SelectDisplayWaitingTiles;

    /// <summary>单个展示张对应的物理听牌变体数组（用于汇总余张）；null 表示仅自身。</summary>
    public Func<IReadOnlyList<int>, int, int[]> ResolveWaitingVariants;

    /// <summary>
    /// 实时对局统计单家额外可见牌（如三麻拔北、透明副露掩码、自定义副露掩码）。
    /// 返回 true 表示已接管该家副露可见牌统计，跳过默认的 combination_tiles 解析。
    /// </summary>
    public Func<PlayerInfoClass, bool, Action<int>, bool> CollectLivePlayerVisibleTiles;

    /// <summary>
    /// 计数/排序前把牌 id 归一：同一张牌有多个 id 的规则（日麻赤宝牌 15/25/35）在此声明；null 表示 id 即牌。
    /// </summary>
    public Func<int, int> NormalizeTileId;

    /// <summary>规则提供的实体牌角标；不改变牌面或牌值。</summary>
    public Func<int, string> TileBadgeText;
    /// <summary>手牌中优先排到最左侧的实体癞子；参数为子规则，不影响副露与牌河排序。</summary>
    public Func<string, IEnumerable<int>> HandJokerTiles;
    /// <summary>历史结算使用该局保存的癞子，不能读取当前对局的翻牌。</summary>
    public Func<Round, IEnumerable<int>> RecordHandJokerTiles;
    /// <summary>在首次创建手牌前装载翻精/翻财快照，避免起手与重连按上一局的癞子排序。</summary>
    public Action<GameInfo> PrepareHandDisplay;
    /// <summary>可见副露的实际牌；第二参数为是否本家。null 沿用普通副露编码，空数组表示牌值不可见。</summary>
    public Func<string, bool, int[]> VisibleMeldTiles;

    /// <summary>当前本家有权看见、并从牌墙移出的指示牌。</summary>
    public Func<IEnumerable<int>> LiveVisibleIndicators;

    /// <summary>荒牌前可申报"不听"的规则（日麻流局听牌申报面板）。</summary>
    public bool HasNotenDeclaration;

    // ---- 文案 / 报声 ----

    /// <summary>
    /// 标准动作词的显示文字覆盖（按钮与飘字共用）：返回 null 用核心通用文案。
    /// 例：长沙 angang/jiagang/gang→"开杠"、buhua→""；日麻 hu→"荣"；国标 hu_self→"和"。
    /// </summary>
    public Func<string, string> ActionCaption;

    /// <summary>标准动作词的报声键覆盖：返回 null 用核心通用映射。例：国标 hu_self→"hu"；日麻 hu→"rong"。</summary>
    public Func<string, string> ActionVoice;

    // ---- 流程特征（表现层按此开关，不再问规则名）----

    /// <summary>有补花流程；false 时隐藏"自动补花"设置。</summary>
    public bool HasFlowerReplacement = true;

    /// <summary>自动补花的响应延迟；null 沿用通用0.3秒，规则可按当前阶段覆盖。</summary>
    public Func<float> AutoBuhuaDelay;

    /// <summary>起手/重连快照的末张须保留在独立摸牌区。null 时全部属于主列。</summary>
    public Func<GameInfo, bool> OpeningHandHasDrawSlot;

    /// <summary>荣和时和牌张从河里飘到手（国标演出）；错和不飘。</summary>
    public bool RonWinTileTravelsFromRiver;
    /// <summary>同族仅指定子规则在普通点和时领取河牌。抢杠继续按该族的加杠牌源处理。</summary>
    public string RonDiscardTravelSubRule;

    /// <summary>局中错和后本局继续（国标/台湾）：结算后恢复和牌者手牌区。</summary>
    public bool MidGameCuoheContinues;

    /// <summary>抢杠和的结果里带被抢加杠的牌源信息：公共 3D 演出可回收加杠展示中的第四张并保留原碰牌。</summary>
    public bool SupportsRobbedAddedKongSource;

    /// <summary>
    /// Final per-rule adjustment of the live/replay reveal request. The bool is the
    /// authoritative rob-kong fact, before any presentation-only source adjustment.
    /// Null preserves the normal river/committed-added-kong presentation.
    /// </summary>
    public Action<HepaiPresentationRequest, bool> AdjustHepaiPresentation;

    /// <summary>
    /// 和牌飘字/报声用的展示动作：(hu_class, 番名列表, detailed_config) → 展示词。
    /// null 表示直接用 hu_class。台湾用它把满足馆规的和牌显示为"花胡"，不改结算协议。
    /// </summary>
    public Func<string, IList<string>, IDictionary<string, object>, string> HuPresentationAction;

    // ---------- 番文本（结算面板 / 计分板 / 个人信息页共用）----------

    /// <summary>(rule, 番名) → 展示名。null 表示原名直出。英文模式、去后缀、鸟牌格式化都在族内做。</summary>
    public Func<string, string, string> FanNameText;

    /// <summary>(rule, 番名) → 番值文本（"88番" / "满贯" / "3台" / "精算"）。null 表示 "0番"。</summary>
    public Func<string, string, string> FanValueText;

    /// <summary>副种展示名（古典）。null 表示原名。</summary>
    public Func<string, string> FuNameText;

    /// <summary>副种副值文本（古典 "10副"）。null 表示 "0副"。</summary>
    public Func<string, string> FuValueText;

    /// <summary>(rule, 番名列表, 和牌分) → 是否播放 Gong_hu 大和音效。null 表示不播。</summary>
    public Func<string, string[], double, bool> PlaysGongHuSound;

    /// <summary>结算面板"总计"栏文案（副/番/点/满贯）。null 表示 <see cref="SettlementTotalQuery.DefaultDisplay"/>。</summary>
    public Func<SettlementTotalQuery, SettlementTotalDisplay> SettlementTotal;

    /// <summary>计分板每行摘要里的番一段（"3番" / "满贯" / "8台" / "12分"）。null 表示 "{HuScore}番"。</summary>
    public Func<SettlementTotalQuery, string> ScoreboardFanText;

    /// <summary>计分板番种详情是否显示各番种的番值；联合计分规则可只展示番名。</summary>
    public bool ScoreboardShowsFanValues = true;

    /// <summary>仅供计分板选择主番的权重；null 按番值文本比较，不改变和牌番表及其顺序。</summary>
    public Func<string, string, double> ScoreboardMainFanRank;

    /// <summary>计分板主番列不取最大番而由局标签决定（川麻血战：查叫 / 三家和 / 流局）。</summary>
    public bool ScoreboardMainFanFromRoundLabel;

    /// <summary>计分板自摸放铳的失分用独立颜色标出；血战类多次结算的族关掉。</summary>
    public bool ScoreboardHighlightsTsumoLoss = true;

    // ---------- 局名 / 局数 ----------

    /// <summary>第 n 局的局名（"东风东" / "东一局" / "第三副"）。null 表示 "第n局"。通用表见 RoundTextDictionary。</summary>
    public Func<int, string> RoundName;

    /// <summary>本局状态提示（含子规则动态状态）；为空时使用普通局名。</summary>
    public Func<GameInfo, string> RoundStatusText;

    /// <summary>房间辅助规则状态；为空使用默认错和开关文案。</summary>
    public Func<GameInfo, string> RoundSupplementText;

    /// <summary>从当前局况取得公开牌列和局况文字；没有翻牌机制的玩法可仅返回文字。</summary>
    public Func<GameInfo, RoundIndicatorDisplay> RoundIndicators;

    /// <summary>房间 game_round → 总局数文案（"东风战" / "4局" / "八局"）。null 表示通用风圈文案。</summary>
    public Func<int, string> MaxRoundText;

    /// <summary>需要按已保存规则版本显示局制时使用；为空沿用 MaxRoundText。</summary>
    public Func<GameInfo, string> MaxRoundInfoText;

    /// <summary>服务端 max_round 已是实际局数而非风圈数（虹雀 4/8/16）。</summary>
    public bool MaxRoundIsHandCount;

    /// <summary>web 端规则书页签键（/rulebook/:rule）。null 用 RuleId。</summary>
    public string RulebookKey;

    /// <summary>按子规则和馆规选择站内规则书路径；null 时使用 /rulebook/{RulebookKey}。</summary>
    public Func<string, IDictionary<string, object>, string> RulebookPath;

    public Func<string, IDictionary<string, object>, string> RulebookText;

    // ---------- 大厅 / 建房 ----------

    /// <summary>大厅规则下拉排序，数值越小越靠前。</summary>
    public int LobbyOrder;

    /// <summary>Retain protocol/record compatibility without a duplicate create-room entry.</summary>
    public bool HideFromLobby;

    /// <summary>大厅显示名；null 用 DisplayName。</summary>
    public string LobbyName;

    /// <summary>建房子规则列表（下拉 + 介绍）。至少一条。</summary>
    public RuleLobbySubRule[] LobbySubRules;

    /// <summary>
    /// 建房面板默认值：键见 <see cref="CreateRoomKeys"/>。出现即显示对应控件。
    /// </summary>
    public Dictionary<string, object> CreateRoomDefaults;

    /// <summary>Build and validate this family's room request without accessing scene controls.</summary>
    public Func<RoomCreationInput, RoomCreationRequest> BuildRoom;

    /// <summary>和牌方式下拉文案；null 表示默认三项（多家和 / 三家和了流局 / 头跳）。</summary>
    public string[] HepaiWayOptions;

    /// <summary>个人信息页该规则有天梯/自定义场次切换（国标）。</summary>
    public bool HasRankedStats;

    /// <summary>建房时有馆规细则按钮（台湾）。</summary>
    public bool LobbyHasDetailedConfig;

    /// <summary>房间等待厅是否显示加机器人。默认允许；自由模式等关闭。</summary>
    public bool AllowsRoomBots = true;

    /// <summary>
    /// 开局最少人数。默认 4（必须满座）。自由模式允许 1 人开桌。
    /// 服务端房间字段 min_players_to_start 与此对齐，核心不写规则名。
    /// </summary>
    public int MinPlayersToStart = 4;

    /// <summary>
    /// 动作按钮放到场景里单独的布局容器（常驻按钮多，需用布局组排两行）。
    /// false 仍用默认 ActionButtonContainer。
    /// </summary>
    public bool UsesDedicatedActionButtonContainer;

    /// <summary>操作按钮点击后直接发送单一动作，不展开吃碰杠候选子按钮（自由模式喊话）。</summary>
    public bool SkipActionCandidateExpansion;

    /// <summary>个人信息页番种统计用的 key→中文名表。null 表示该规则不展示番种达成。</summary>
    public IReadOnlyDictionary<string, string> StatsFanNames;

    /// <summary>房间列表显示起和番（建房默认含 hepai_limit）。</summary>
    public bool ShowsHepaiLimitInRoomList;

    // ---------- 牌谱回放差异 ----------

    /// <summary>Creates the rule's replay interpreter and presentation hooks for one record manager.</summary>
    public Func<GameRecordManager, RuleReplayModule> ReplayFactory;

    /// <summary>创建该规则的牌谱计分板结算提取编解码器；null 使用默认通用提取逻辑。</summary>
    public Func<RuleRecordSettlementCodec> CreateSettlementCodec;

    /// <summary>牌谱杠动作的 gs 字段即时结算，和牌 tick 不重复包含该杠分。</summary>
    public bool RecordUsesInlineKongScores;

    /// <summary>杠后补牌与普通摸牌同向从头取（四川），不用倒序岭上。</summary>
    public bool KongReplacementFromFront;

    /// <summary>Whether replay may mark other players' waits as discard-win danger.</summary>
    public bool ShowsRonDangerHints = true;

    /// <summary>牌谱放铳标记只包含普通提示中可点和的听张，排除仅自摸与未满足。</summary>
    public bool RecordDangerUsesWaitHint;

    /// <summary>额外的牌谱点和资格；不影响结构听牌与条件性估分，null 沿用普通提示筛选。</summary>
    public Func<WaitHintQuery, bool> RecordDangerQualification;

    /// <summary>补牌始终取牌墙末张（台湾、上海），不用国标的双单张交替。</summary>
    public bool ReplacementFromTailEnd;

    /// <summary>回放 state/ready 与承包标签，供公开报听规则使用。</summary>
    public bool PublicReadyStateReplay;

    /// <summary>牌谱加杠显式记录被扩展的副露索引（虹雀），扩展后重排整个牌组。</summary>
    public bool RecordKongHasMeldIndex;

    /// <summary>牌谱追踪宝牌指示牌 / 立直棒 / 起手分（日麻）。</summary>
    public bool RecordTracksRiichiField;

    /// <summary>和牌 tick 带副列表（古典 shuhewei 之后的 hu 不再单独占计分板行）。</summary>
    public bool HuTickFollowsShuhewei;

    /// <summary>暗杠 mask 四张全暗（长沙）。</summary>
    public bool FaceDownAnkan;

    /// <summary>暗杠 mask 两侧暗、中间两张明（日麻/川麻）。</summary>
    public bool PeekAnkan;

    /// <summary>牌谱未写 hepai_limit 时的起和番回退。</summary>
    public int DefaultHepaiLimit = 8;

    /// <summary>hu_* tick 里和牌张字段下标（古典 7，其余 5）。</summary>
    public int RecordHuTileTickIndex = 5;
    public Func<IReadOnlyList<string>, bool> RecordFlowerWin;
    /// <summary>独立花胡等没有普通和牌张的结算，完整保留暗手，不把末张误画为和牌张。</summary>
    public Func<IList<string>, bool> SettlementHasNoWinTile;
    /// <summary>同族子规则的暗杠展示不同，按完整子规则键生成牌谱掩码。</summary>
    public Func<string, IReadOnlyList<int>, int[]> ReplayConcealedKongMask;

    /// <summary>牌谱从弃牌推断定缺（四川）。</summary>
    public bool InfersDingqueFromDiscards;

    /// <summary>轮到自己摸牌时允许保留正在进行的手牌拖拽（摸牌只新增独立一张）。</summary>
    public bool PreserveDragOnDraw;

    /// <summary>手牌排序的三元牌顺序走"日麻三元牌"设置项（TileIdOrder.RiichiDragonOrderOptions）。</summary>
    public bool UsesRiichiDragonOrder;

    /// <summary>听牌提示由族自行计算并推送，通用 TingpaiCheck 链不得覆盖。</summary>
    public bool TipsProvidedByGameState;

    public bool MatchesSubRule(string subRule) {
        if (string.IsNullOrEmpty(subRule) || string.IsNullOrEmpty(RuleId)) return false;
        return subRule.StartsWith(RuleId + "/", StringComparison.Ordinal) || subRule == RuleId;
    }
}

/// <summary>一张公开牌及其角标。编号 0 表示尚未翻开的牌背。</summary>
public readonly struct RoundIndicatorTile {
    public int TileId { get; }
    public string Role { get; }

    public RoundIndicatorTile(int? tileId, string role = null) {
        TileId = Math.Max(0, tileId ?? 0);
        Role = TileId > 0 ? role : null;
    }
}

/// <summary>按公开顺序从左到右排列的牌槽，以及这一局的公开状态。</summary>
public sealed class RoundIndicatorDisplay {
    public static readonly RoundIndicatorDisplay Pending = new RoundIndicatorDisplay(new RoundIndicatorTile[1]);
    public IReadOnlyList<RoundIndicatorTile> Tiles { get; }
    public string Status { get; }
    public int? Honba { get; }
    public int? RiichiSticks { get; }
    public (int First, int Second)? Dice { get; }

    public RoundIndicatorDisplay(IReadOnlyList<RoundIndicatorTile> tiles, string status = null, int? honba = null,
        int? riichiSticks = null, IReadOnlyList<int> dice = null) {
        Tiles = tiles ?? Array.Empty<RoundIndicatorTile>();
        Status = status;
        Honba = honba;
        RiichiSticks = riichiSticks;
        if (dice?.Count == 2 && dice[0] >= 1 && dice[0] <= 6 && dice[1] >= 1 && dice[1] <= 6)
            Dice = (dice[0], dice[1]);
    }

    public static RoundIndicatorDisplay Riichi(int honba, int riichiSticks, IReadOnlyList<int> dora, IReadOnlyList<int> kanDora = null, string status = null) {
        var slots = new RoundIndicatorTile[5];
        int count = 0;
        Append(dora);
        Append(kanDora);
        return new RoundIndicatorDisplay(slots, status, honba, riichiSticks);

        void Append(IReadOnlyList<int> indicators) {
            if (indicators == null) return;
            for (int i = 0; i < indicators.Count && count < slots.Length; i++)
                slots[count++] = new RoundIndicatorTile(indicators[i]);
        }
    }
}
