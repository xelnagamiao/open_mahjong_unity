using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using System;
using TMPro;
using Newtonsoft.Json.Linq;

/// <summary>
/// 极简牌谱管理器：
/// - 所有 JSON 解析与巡目分割逻辑在 GameRecordJsonDecoder 中完成；
/// - 本类只保存解析结果数据，供其它系统读取与驱动回放。
/// </summary>
public partial class GameRecordManager : MonoBehaviour, IRecordReplayContext {
    public enum RecordManagerMode {
        Record = 0,
        Spectator = 1,
        RecordOnSpectator = 2
    }

    [SerializeField] private Button nextXunmuButton;
    [SerializeField] private Button backXunmuButton;
    [SerializeField] private Button nextStepButton;
    [SerializeField] private Button backStepButton;
    [SerializeField] private Button showGameRoundContentButton;
    [SerializeField] private TMP_Text currentRoundText;
    [SerializeField] private Button showXunmuContentButton;
    [SerializeField] private TMP_Text currentXunmuText;
    [SerializeField] private Button showTileListButton;
    [SerializeField] private Button showGameInfoButton;
    [SerializeField] private TMP_Text showGameInfoButtonLabel;
    [SerializeField] private Button showRoundInfoButton;
    // 退出按钮统一由 ExitButtonManager 引用并控制可见性，此处保留 SerializeField 仅用于绑定 onClick
    [SerializeField] private GameObject recordNodeItemPrefab;
    [SerializeField] private GameObject recordRoundItemPrefab;
    [SerializeField] private ScrollRect xunmuScrollView;
    [SerializeField] private Transform recordXunmuItemContainer;
    [SerializeField] private ScrollRect roundScrollView;
    [SerializeField] private Transform recordRoundItemContainer;
    [SerializeField] private GameObject tileListView;
    [SerializeField] private GameObject staticCardPrefab;
    [SerializeField] private GameObject infoView;
    [SerializeField] private TMP_Text infoText;
    [SerializeField] private GameObject spectatingPanel;

    public static GameRecordManager Instance { get; private set; }
    public RecordManagerMode CurrentMode { get; private set; } = RecordManagerMode.Record;
    /// <summary>牌谱手摸切灰显（game_title.show_moqie_hint，必填）。</summary>
    public bool ShowMoqieHint { get; private set; }
    public bool IsSpectatorSession => CurrentMode == RecordManagerMode.Spectator || CurrentMode == RecordManagerMode.RecordOnSpectator;
    // 1.自身玩家id 用来确定默认的选中玩家
    public int selfPlayerId { get; private set; }
    // 2.选中玩家的索引
    public int selectedPlayerIndex { get; private set; }
    public int selectedPlayerUserid { get; private set; }
    // 视角按开局座位保存，机器人可共用 UID 0，换局后当前座位也可能改变。
    public int selectedPlayerOriginalIndex { get; private set; } = -1;
    // 3.从索引获得玩家位置
    public Dictionary<int, string> indexToPosition { get; private set; } = new Dictionary<int, string>();
    // 4.从玩家位置获得玩家信息
    public Dictionary<string, RecordPlayer> recordPlayer_to_info { get; private set; } = new Dictionary<string, RecordPlayer>();
    // 5.当前操作节点
    public int currentNode;
    public int currentPlayerIndex;
    private int lastDiscardPlayerIndex = -1;
    private int lastDiscardTileId = -1;
    // 荣和时供和牌张追加用：普通荣和=最后一张弃牌，抢杠和=被抢的加杠牌。
    // 与 lastDiscardTileId 分开维护，避免抢杠时误用早前过期的弃牌（如全数牌和牌里冒出一张西）。
    private int lastWinnableTileId = -1;
    // 最近一次加杠的玩家索引；抢杠荣和时和牌张来自其副露而非河牌。
    private int lastJiagangPlayerIndex = -1;
    public int currentRoundIndex;
    // 立直麻将当前局已翻开的宝牌指示牌（含杠宝牌），用于回放 hu_riichi 结算展示
    private List<int> recordRiichiDoraIndicators = new List<int>();

    [SerializeField] private List<RecordPlayer> recordPlayerList = new List<RecordPlayer>();
    // 6.用户ID到用户名的映射
    private Dictionary<int, string> userIdToUsername = new Dictionary<int, string>();
    // 7.用户ID到分数的映射（牌谱初始化中心盘使用，立直从起手分累加）
    private Dictionary<int, int> userIdToScore = new Dictionary<int, int>();
    private Dictionary<int, int> xunmuToNode = new Dictionary<int, int>();
    private List<int> xunmuNodeList = new List<int>();

    // 牌山管理：当前牌山列表（动态变化）和原始牌山列表（不变）
    private List<int> currentTilesList = new List<int>();
    private List<int> originalTilesList = new List<int>();
    private int consumedFromFront = 0;  // 已从牌山头部摸走的张数
    private HashSet<int> consumedBackIndices = new HashSet<int>(); // 已从牌山尾部摸走的原始索引集合
    private List<int> currentOriginalIndices = new List<int>(); // currentTilesList 中每个位置对应的原始索引
    private string backwardTilesType = "double"; // 倒序摸牌状态：double=摸倒数第二张 single=摸倒数第一张
    /// <summary>上一动作为切牌且下一家尚未摸牌；此间不显示切牌者手牌铳牌提示。</summary>
    private bool waitingForDrawAfterCut;

    private Coroutine _recordHuPresentationCoroutine;
    private bool _recordHuPresentationActive;

    /// <summary>和牌 3D 演出或结算面板等待确认时，禁止牌谱步进/滚轮切局。</summary>
    public bool BlocksRecordNavigation => _recordHuPresentationActive || IsAwaitingRecordResult;

    private bool IsAwaitingRecordResult =>
        (EndResultPanel.Instance != null && EndResultPanel.Instance.IsAwaitingRecordResultConfirm)
        || (EndShuheWeiPanel.Instance != null && EndShuheWeiPanel.Instance.IsAwaitingRecordResultConfirm);

    private void CancelRecordHuPresentation() {
        if (_recordHuPresentationCoroutine != null) {
            StopCoroutine(_recordHuPresentationCoroutine);
            _recordHuPresentationCoroutine = null;
        }
        _recordHuPresentationActive = false;
    }

    private void BeginRecordHuPresentation() {
        CancelRecordHuPresentation();
        _recordHuPresentationActive = true;
    }

    private void EndRecordHuPresentation() {
        _recordHuPresentationActive = false;
        _recordHuPresentationCoroutine = null;
    }

    /// <summary>
    /// 清除局终结算 UI（和牌/流局/数和尾/演出协程）。
    /// InitGameRound 入口必调，保证切到下一局时上一局结算面板不会残留。
    /// </summary>
    private void ClearRecordRoundEndPanels() {
        HideRecordMatchResult();
        CancelRecordHuPresentation();
        ClearPendingRecordCuoheContinue();
        if (EndResultPanel.Instance != null) {
            EndResultPanel.Instance.ClearEndResultPanel();
        }
        if (EndLiujuPanel.Instance != null) {
            EndLiujuPanel.Instance.ClearEndLiujuPanel();
        }
        if (EndShuheWeiPanel.Instance != null) {
            EndShuheWeiPanel.Instance.ClearEndShuheWeiPanel();
        }
        RoundEndPresentation.Instance.HidePresentationVisual();
        RoundEndPresentation.Instance.ResetSichuanEndgameQueue();
        RestoreRecordSelfHandContainer();
    }

    /// <summary>
    /// 荣和 tick 推演：正确和牌写入和牌张；局中错和续局不写入手牌（展示由 BuildDisplayHand 拼）。
    /// </summary>
    private void ApplyRecordRonHuToHandState(List<string> tick, string action) {
        if (tick.Count > 16 && tick[0] == "hu_riichi" && tick[16] == "1") return;
        int winnerIndex = ParseTickInt(tick, 1);
        if (RecordReplay?.TryApplyRecordRonHuHand != null
            && indexToPosition.TryGetValue(winnerIndex, out string winnerSeat)
            && recordPlayer_to_info.TryGetValue(winnerSeat, out RecordPlayer winnerPlayer)
            && RecordReplay.TryApplyRecordRonHuHand(tick, winnerPlayer)) {
            return;
        }
        if (IsXueliuRecord()) {
            ApplyXueliuRecordWin(tick, action);
            return;
        }
        if (action != "hu_first" && action != "hu_second" && action != "hu_third") {
            return;
        }
        if (HuFanContainsCuohe(ParseHuFanList(tick, tick[0] == "hu_riichi" ? 5 : 3))) {
            return;
        }
        int hepaiPlayerIndex = ParseTickInt(tick, 1);
        if (!indexToPosition.TryGetValue(hepaiPlayerIndex, out string huPosition)) {
            return;
        }
        if (!recordPlayer_to_info.TryGetValue(huPosition, out RecordPlayer huPlayer)) {
            return;
        }
        string recordRule = ReadGameTitleString(gameRecord.gameTitle, "rule", "");
        if (RecordHuHandBuilder.IsFlowerWin(tick, recordRule)) return;
        RecordHuHandBuilder.TryParseHepaiTile(tick, recordRule, out int parsedHepaiTile);
        int winTile = parsedHepaiTile >= 10 ? parsedHepaiTile
            : (lastWinnableTileId >= 10 ? lastWinnableTileId : 0);
        if (winTile < 10) {
            return;
        }
        if (huPlayer.showHandDrawSlotActive && huPlayer.tileList.Count > 0) {
            huPlayer.tileList.RemoveAt(huPlayer.tileList.Count - 1);
            huPlayer.showHandDrawSlotActive = false;
        }
        if (RecordReplay?.TryBuildRecordWinningHand?.Invoke(huPlayer, winTile) != true && !huPlayer.hasRonWinningTile) {
            huPlayer.tileList.Add(winTile);
            huPlayer.hasRonWinningTile = true;
        }
    }

    private static readonly Dictionary<string, string> RecordToDisplay = new Dictionary<string, string> {
        {"bh", "buhua"}, {"nuki", "nuki"}, {"c", "cut"}, {"ag", "angang"}, {"jg", "jiagang"},
        {"cl", "chi_left"}, {"cm", "chi_mid"}, {"cr", "chi_right"},
        {"p", "peng"}, {"g", "gang"},
    };
    private static string ToDisplayAction(string recordAction) {
        return RecordToDisplay.TryGetValue(recordAction, out string display) ? display : recordAction;
    }
    private List<StaticCard> tileListCards = new List<StaticCard>(); // 牌山视图中的卡牌组件引用

    [Serializable]
    public class RecordPlayer {
        public int userId;
        public int originalPlayerIndex;
        public int playerIndex;
        public int score;
        public List<int> tileList = new List<int>();
        public List<int> discardTiles = new List<int>();
        public List<int> knownConcealedDiscards = new List<int>();
        public List<bool> discardIsMoqie = new List<bool>();
        /// <summary>立直规则：与 discardTiles 同序的横置标记，回放或跳到指定动作时复原立直横置弃牌。</summary>
        public List<bool> discardRiichiFlags = new List<bool>();
        /// <summary>立直规则：当本家上一张立直横置弃牌被吃/碰/明杠走后，下一张切牌仍需横置；执行 c 后归 false。</summary>
        public bool pendingRiichiHorizontal;
        /// <summary>立直规则：本局是否已宣告立直（含 daburu）。用于跳转回放时复原立直棒，不需要 4 段表达。</summary>
        public bool isRiichi;
        public bool isDaburuRiichi;
        /// <summary>四川血战：本局是否已和牌退场，不再参与铳牌提示计算。</summary>
        public bool isHu;
        public int bloodWinTile;
        public bool bloodWinZimo;
        public bool bloodWinMulti;
        public int? bloodWinSource;
        /// <summary>四川：定缺花色（1万/2饼/3条，0=未定缺）。</summary>
        public int dingqueSuit;
        private bool drawSourceActive;
        /// <summary>末张是否保留摸牌来源；收拢后仍可摸切，独立显示由 HasSeparateDrawSlot 决定。</summary>
        public bool showHandDrawSlotActive {
            get => drawSourceActive;
            set { drawSourceActive = value; DrawSlotIsMerged = false; }
        }
        public bool DrawSlotIsMerged { get; private set; }
        public bool HasSeparateDrawSlot => drawSourceActive && !DrawSlotIsMerged;
        public void MergeDrawSlot(bool preserveDrawSource) {
            drawSourceActive &= preserveDrawSource;
            DrawSlotIsMerged = true;
        }
        /// <summary>本局荣和张已由回放状态写入 tileList 末尾；显示层只读，不再补牌。</summary>
        public bool hasRonWinningTile;
        public List<int> huapaiList = new List<int>();
        public int buriedTile;
        public List<string> combinationTiles = new List<string>();
        public List<int[]> combinationMasks = new List<int[]>();
        public int title_used;
        public int profile_used;
        public int avatar_frame_used;
        public int character_used;
        public int voice_used;
        /// <summary>台湾麻将：应计入哪种听牌资格。</summary>
        public string readyQualification;
        /// <summary>由牌谱状态事件重建的玩家标签。</summary>
        public List<string> tagList = new List<string>();
        public bool IsPeida => tagList.Contains("peida");
    }

    public class PlayerSetting{
        public int userId;
        public int originalPlayerIndex;
        public int title_used;
        public int profile_used;
        public int avatar_frame_used;
        public int character_used;
        public int voice_used;
    }

    // 存储四位玩家的设置信息
    public List<PlayerSetting> playersSettings { get; private set; } = new List<PlayerSetting>();

    private void Awake() {
        if (Instance == null) {
            Instance = this;
        } else {
            Destroy(gameObject);
        }

        // 初始化不同位置的玩家信息
        recordPlayer_to_info["self"] = new RecordPlayer();
        recordPlayer_to_info["left"] = new RecordPlayer();
        recordPlayer_to_info["top"] = new RecordPlayer();
        recordPlayer_to_info["right"] = new RecordPlayer();

        nextXunmuButton.onClick.AddListener(NextXunmu);
        backXunmuButton.onClick.AddListener(BackXunmu);
        showGameRoundContentButton.onClick.AddListener(ShowGameRoundContent);
        showXunmuContentButton.onClick.AddListener(ShowXunmuContent);

        showTileListButton.onClick.AddListener(ShowTileList);
        showGameInfoButton.onClick.AddListener(ShowGameInfo);
        showRoundInfoButton.onClick.AddListener(ShowRoundInfo);

        InitializeRecordRoundButtons();
        InitializeRecordAutoPlayButton();
        InitializeRecordShareButtons();
        InitializeRecordStepButtons();
    }

    private void Start() {
        if (ExitButtonManager.Instance.QuitRecordButton != null)
            ExitButtonManager.Instance.QuitRecordButton.onClick.AddListener(QuitRecord);
        if (ExitButtonManager.Instance.QuitSpectatorButton != null)
            ExitButtonManager.Instance.QuitSpectatorButton.onClick.AddListener(OnClickExitSpectator);
    }

    /// <summary>
    /// 结构化的牌谱数据
    /// </summary>
    public GameRecord gameRecord { get; private set; }
    private RiichiReviewOverlay riichiReview;
    internal bool IsReviewHandPress(Vector2 position) => riichiReview && riichiReview.CapturesHandPress(position);
    public bool IsExternalRecord => GameRecordJsonDecoder.IsExternalRecord(gameRecord?.gameTitle);

    /// <summary>
    /// 用于在 Inspector 中显示牌谱数据（运行时可见）
    /// </summary>
    [SerializeField] private GameRecord _gameRecordInspector;

    /// <summary>
    /// 用于在 Inspector 中显示所有局（Dictionary 在 Inspector 中不可见，所以用 List）
    /// </summary>
    [SerializeField] private List<Round> _roundsListForInspector;

    public void HideGameRecord() {
        if (!loadingMatchTable) ClearMatchRecord();
        HideRecordMatchResult();
        ReleaseRecordMemory();
        recordShareGameId = null;
        UpdateRecordShareButtonVisibility();
        gameObject.SetActive(false);
        CurrentMode = RecordManagerMode.Record;
        GameSceneMouseInputController.Instance?.SetState(GameSceneMouseInputController.StateIdle);
        ExitButtonManager.Instance?.HideAll();
    }

    // 加载牌谱
    public void LoadRecord(string recordJson, PlayerRecordInfo[] players_info = null, string shareGameId = null) {
        if (!IsSpectating && GameSessionGuard.BlockIfExclusiveSession("阅览牌谱")) return;
        ReplayFrameLoader.Finish(LoadRecordAt(GameRecordJsonDecoder.ParseGameRecord(recordJson), players_info, shareGameId, 1, -1, null));
    }

    private IEnumerable LoadRecordAt(GameRecord decodedRecord, PlayerRecordInfo[] players_info, string shareGameId,
        int roundIndex, int originalSeat, int? targetNode) {
        // 已在延时观战内的刷新（如对局结束重载完整牌谱）仍允许；其它互斥会话下禁止覆盖 UI
        if (!IsSpectating && GameSessionGuard.BlockIfExclusiveSession("阅览牌谱")) yield break;
        if (!loadingMatchTable) {
            ClearMatchRecord();
            InfoPopup?.ResetDocument();
            gameInfoDocument = null;
            comparisonArrival = null;
        }

        StopRecordAutoPlay();
        InvalidateRecordDelayedAdvances();
        recordShareGameId = null;
        UpdateRecordShareButtonVisibility();
        CurrentMode = RecordManagerMode.Record;
        if (GameSceneUIManager.Instance == null) {
            throw new InvalidOperationException("对局 UI 未就绪，无法加载牌谱");
        }
        GameSceneUIManager.Instance.InitGameRecord();
        yield return null;
        GameSceneMouseInputController.Instance?.SetState(GameSceneMouseInputController.StateRecord);

        // Clear physical faces before replacing their rule context or refreshing the preset.
        // A previous Duocai hand is not a valid set of faces under the next record's rule.
        GameCanvas.Instance?.ClearHandCardQueue();
        ClearTransformChildren(GameCanvas.Instance?.HandCardsContainer);
        ClearAllTileListSectionContainers();

        // 新牌谱重新选择视角，默认本机玩家；本机不在牌谱中时使用原始东位。
        selfPlayerId = 0;
        if (PlayerSession.Current.UserId != 0){
            selfPlayerId = PlayerSession.Current.UserId;
        }
        selectedPlayerUserid = 0;
        selectedPlayerOriginalIndex = originalSeat;
        selectedPlayerIndex = 0;
        currentNode = 0;
        currentRoundIndex = roundIndex;
        // 解析记录

        // 显示记录管理器
        gameObject.SetActive(true);
        if (xunmuScrollView != null) xunmuScrollView.gameObject.SetActive(false);
        if (roundScrollView != null) roundScrollView.gameObject.SetActive(false);
        if (tileListView != null) tileListView.SetActive(false);
        if (infoView != null) infoView.SetActive(false);
        // 观战模式
        if (CurrentMode == RecordManagerMode.Spectator || CurrentMode == RecordManagerMode.RecordOnSpectator) {
            if (spectatingPanel != null) spectatingPanel.SetActive(true);
            if (showGameInfoButton != null) showGameInfoButton.gameObject.SetActive(true);
            if (showGameInfoButtonLabel != null) TableText.Set(showGameInfoButtonLabel, "观战信息");
            ExitButtonManager.Instance?.ShowForSpectator();
        }
        // 牌谱模式
        else if (CurrentMode == RecordManagerMode.Record) {
            if (spectatingPanel != null) spectatingPanel.SetActive(false);
            if (showGameInfoButton != null) showGameInfoButton.gameObject.SetActive(true);
            if (showGameInfoButtonLabel != null) TableText.Set(showGameInfoButtonLabel, "对局信息");
            ExitButtonManager.Instance?.ShowForRecord();
        }
        UpdateRecordAutoPlayButtonVisibility();

        // 解析记录头
        gameRecord = decodedRecord;
        _gameRecordInspector = gameRecord;
        if (gameRecord?.gameTitle == null || gameRecord.gameRound == null) {
            throw new InvalidOperationException("牌谱缺少 game_title 或 game_round");
        }
        string recordRule = ReadGameTitleString(gameRecord.gameTitle, "rule", "").ToLowerInvariant();
        string recordSubRule = ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "").ToLowerInvariant();
        RuleRegistry.SetCurrent(recordRule, recordSubRule);
        IEnumerator prepareAssets = RecordReplay.PrepareRecordAssets?.Invoke();
        if (prepareAssets != null) {
            while (prepareAssets.MoveNext()) yield return prepareAssets.Current;
        }
        ShowMoqieHint = gameRecord.gameTitle.ContainsKey("show_moqie_hint")
            ? RequireGameTitleBool(gameRecord.gameTitle, "show_moqie_hint")
            : false;
        // 解析记录局
        _roundsListForInspector = gameRecord.gameRound.GetRoundsList();
#if UNITY_EDITOR
        foreach (var round in _roundsListForInspector) round.UpdateActionTicksDisplay();
#endif
        yield return null;

        // 解析玩家信息
        playersSettings.Clear();
        userIdToUsername.Clear();
        userIdToScore.Clear();
        if (players_info != null && players_info.Length > 0) {
            // 解析玩家信息
            foreach (var player in players_info) {
                if (player == null) continue;
                PlayerSetting setting = new PlayerSetting {
                    userId = player.user_id,
                    originalPlayerIndex = player.original_player_index ?? -1,
                    title_used = player.title_used ?? 1,
                    profile_used = player.profile_used ?? 1,
                    avatar_frame_used = player.avatar_frame_used ?? 0,
                    character_used = player.character_used ?? 1,
                    voice_used = player.voice_used ?? 1
                };
                playersSettings.Add(setting);
                // 保存用户ID到用户名的映射
                userIdToUsername[player.user_id] = player.username;
                userIdToScore[player.user_id] = 0;
            }
            // 根据玩家信息确定玩家原始位置
            foreach (var PlayerSetting in playersSettings){
                if (PlayerSetting.originalPlayerIndex >= 0 && PlayerSetting.originalPlayerIndex < RecordPlayerCount) continue;
                if (PlayerSetting.userId == Convert.ToInt32(gameRecord.gameTitle["p0_uid"])){
                    PlayerSetting.originalPlayerIndex = 0;
                }
                else if (PlayerSetting.userId == Convert.ToInt32(gameRecord.gameTitle["p1_uid"])){
                    PlayerSetting.originalPlayerIndex = 1;
                }
                else if (PlayerSetting.userId == Convert.ToInt32(gameRecord.gameTitle["p2_uid"])){
                    PlayerSetting.originalPlayerIndex = 2;
                }
                else if (RecordPlayerCount == 4 && PlayerSetting.userId == ReadGameTitleInt(gameRecord.gameTitle, "p3_uid")){
                    PlayerSetting.originalPlayerIndex = 3;
                }
            }
        }

        if (IsExternalRecord) {
            for (int i = 0; i < RecordPlayerCount; i++) {
                int uid = ReadGameTitleInt(gameRecord.gameTitle, $"p{i}_uid");
                userIdToUsername[uid] = ReadGameTitleString(gameRecord.gameTitle, $"p{i}_name", $"玩家 {i + 1}");
            }
        }

        // 生成局数node列表
        InvalidateRoundButtons();
        // 初始化默认数据
        foreach (var step in PrepareRound(currentRoundIndex, targetNode)) yield return step;
        recordShareGameId = shareGameId;
        UpdateRecordShareButtonVisibility();
        bool showReview = recordRule == "riichi" && recordSubRule == "riichi/standard" && RecordPlayerCount == 4
            && !IsSpectating && !IsSpectatorSession && (MatchSession == null || MatchSession.ActiveTable == "main");
        if (showReview) {
            if (!riichiReview) riichiReview = RiichiReviewOverlay.Create(this);
            string tableId = (string)MatchSession?.Table("main")?["table_record_id"] ?? recordShareGameId;
            riichiReview.OpenRecord(CanShareRecord ? tableId : null);
        } else if (riichiReview) {
            riichiReview.gameObject.SetActive(false);
        }
    }

    // 初始化局数
    private void InitGameRound(int roundIndex) => ReplayFrameLoader.Finish(PrepareRound(roundIndex, null));

    private IEnumerable PrepareRound(int roundIndex, int? targetNode) {
        InvalidateRecordDelayedAdvances();
        // 进局硬清：上一局和牌/流局/数和尾/四川终局队列不得残留到新局
        ClearRecordRoundEndPanels();
        Game3DManager.Instance?.StopAllRunningAnimations();
        Game3DManager.Instance?.Clear3DTile();
        // Use the hand's ordinal, so replay seeks/rewinds do not advance live rotation state.
        if (gameRecord?.gameRound?.rounds != null && gameRecord.gameRound.rounds.ContainsKey(roundIndex)) {
            int ordinal = gameRecord.gameRound.rounds.Keys.Count(key => key < roundIndex);
            Card3DPresetLibrary.Ensure(ConfigManager.Instance)?.BeginReplayRound(gameRecord, ordinal);
        }
        GameCanvas.Instance?.ClearHandCardQueue();

        // 重置局内行动节点
        currentNode = 0;

        // 计算截至当前局之前的累计分数（起手分 + 前面各局 scoreChanges）
        int[] cumulativeByOrig = BuildCumulativeScoresBeforeRound(roundIndex);

        // 按牌谱人数初始化局对象（含累计分数）。
        recordPlayerList.Clear();
        for (int p = 0; p < RecordPlayerCount; p++) {
            recordPlayerList.Add(new RecordPlayer {
                userId = ReadGameTitleInt(gameRecord.gameTitle, $"p{p}_uid"),
                originalPlayerIndex = p,
                score = cumulativeByOrig[p]
            });
        }
        // 同步 userIdToScore
        foreach (var rp in recordPlayerList) {
            userIdToScore[rp.userId] = rp.score;
        }

        Round roundDataForSeats = null;
        Dictionary<int, Round> roundsMap = gameRecord.gameRound.rounds;
        if (roundsMap != null) {
            roundsMap.TryGetValue(roundIndex, out roundDataForSeats);
        }
        if (roundDataForSeats?.seats != null) {
            foreach (var recordPlayer in recordPlayerList) {
                if (recordPlayer.originalPlayerIndex >= 0 && recordPlayer.originalPlayerIndex < roundDataForSeats.seats.Count) {
                    recordPlayer.playerIndex = roundDataForSeats.seats[recordPlayer.originalPlayerIndex];
                }
            }
        }

        // 初始化牌山列表（当前牌山和原始牌山）
        ResetDuplicateReplayDraws();
        if (IsExchangeSixRecord()) ResetExchangeSixRecord();
        if (roundDataForSeats != null) {
            originalTilesList = roundDataForSeats.tilesList != null ? new List<int>(roundDataForSeats.tilesList) : new List<int>();
            currentTilesList = new List<int>(originalTilesList);
            consumedFromFront = 0;
            consumedBackIndices = new HashSet<int>();
            currentOriginalIndices = new List<int>();
            for (int i = 0; i < originalTilesList.Count; i++) currentOriginalIndices.Add(i);
            backwardTilesType = "double";
            ResetRecordRuleState();
        } else {
            originalTilesList = new List<int>();
            currentTilesList = new List<int>();
            consumedFromFront = 0;
            consumedBackIndices = new HashSet<int>();
            currentOriginalIndices = new List<int>();
            backwardTilesType = "double";
            ResetRecordRuleState();
        }
        PrepareSichuanOpening(roundDataForSeats);

        tileListNeedsBuild = true;
        if (IsTileListViewVisible()) {
            EnsureTileListBuilt();
            FocusTileListScrollOnWallSection();
        }
        yield return null;
        GotoSelectPlayer(renderInitialHands: !targetNode.HasValue && FirstSichuanOpeningNode == 0);
        yield return null;
        BuildTurnIndex(); // 构建巡目到节点并创建巡目项
        RefreshCurrentRecordTexts(); // 刷新当前局数和巡目文本
        if (targetNode.HasValue || FirstSichuanOpeningNode < 0) {
            foreach (var step in SeekRecord(targetNode ?? FirstSichuanOpeningNode)) yield return step;
            yield break;
        }
        ClearPendingRecordCuoheContinue();
        RestoreRecordSelfHandContainer();
        SyncRecordBoardScores();
    }

    /// <summary>牌谱：恢复自家 2D 手牌操作区，并清除局终 3D 明牌残留。</summary>
    private static void RestoreRecordSelfHandContainer() {
        RoundEndPresentation.Instance?.ShowSelfGameplayControlAndResyncHand3D();
    }

    private RecordPlayer ResolveSelectedRecordPlayer() {
        if (recordPlayerList == null || recordPlayerList.Count == 0) return null;
        RecordPlayer selected = recordPlayerList.Find(player => player.originalPlayerIndex == selectedPlayerOriginalIndex);
        if (selected == null && selfPlayerId != 0) {
            selected = recordPlayerList.Find(player => player.userId == selfPlayerId);
        }
        return selected ?? recordPlayerList.Find(player => player.originalPlayerIndex == 0) ?? recordPlayerList[0];
    }

    // 原始座位来自牌谱头的 p0..p3，不依赖可缺省的 players_info.original_player_index。
    private void GotoSelectPlayer(bool refreshView = true, bool renderInitialHands = true){
        RecordPlayer selected = ResolveSelectedRecordPlayer();
        if (selected == null) return;
        selectedPlayerOriginalIndex = selected.originalPlayerIndex;
        selectedPlayerUserid = selected.userId;
        selectedPlayerIndex = selected.playerIndex;

        // 根据选中玩家的playerindex设置每个玩家的相对位置
        indexToPosition.Clear();
        foreach (string position in new[] { "self", "right", "top", "left" })
            recordPlayer_to_info[position] = new RecordPlayer { userId = -1, playerIndex = -1, originalPlayerIndex = -1 };
        if (RecordPlayerCount == 3) {
            for (int index = 0; index < 3; index++)
                indexToPosition[index] = TableMirror.RelativeSeat(selectedPlayerIndex, index, RecordPlayerCount);
        } else if (selectedPlayerIndex == 0) {
            indexToPosition[0] = "self";
            indexToPosition[1] = "right";
            indexToPosition[2] = "top";
            indexToPosition[3] = "left";
        } else if (selectedPlayerIndex == 1) {
            indexToPosition[1] = "self";
            indexToPosition[2] = "right";
            indexToPosition[3] = "top";
            indexToPosition[0] = "left";
        } else if (selectedPlayerIndex == 2) {
            indexToPosition[2] = "self";
            indexToPosition[3] = "right";
            indexToPosition[0] = "top";
            indexToPosition[1] = "left";
        } else if (selectedPlayerIndex == 3) {
            indexToPosition[3] = "self";
            indexToPosition[0] = "right";
            indexToPosition[1] = "top";
            indexToPosition[2] = "left";
        }

        // 将牌谱玩家信息存储到字典中
        foreach (var recordPlayer in recordPlayerList) {
            recordPlayer.discardTiles.Clear();
            recordPlayer.knownConcealedDiscards.Clear();
            recordPlayer.discardIsMoqie.Clear();
            recordPlayer.discardRiichiFlags.Clear();
            recordPlayer.pendingRiichiHorizontal = false;
            recordPlayer.isRiichi = false;
            recordPlayer.isDaburuRiichi = false;
            recordPlayer.readyQualification = null;
            recordPlayer.tagList.Clear();
            recordPlayer.isHu = false;
            recordPlayer.bloodWinTile = 0;
            recordPlayer.bloodWinZimo = false;
            recordPlayer.bloodWinSource = null;
            recordPlayer.bloodWinMulti = false;
            bloodRecordRevealedHands = null;
            recordPlayer.dingqueSuit = gameRecord.gameRound.rounds[currentRoundIndex].dingqueSuits != null
                && gameRecord.gameRound.rounds[currentRoundIndex].dingqueSuits.TryGetValue(recordPlayer.playerIndex, out int recordedSuit) ? recordedSuit : 0;
            recordPlayer.showHandDrawSlotActive = false;
            recordPlayer.hasRonWinningTile = false;
            recordPlayer.huapaiList.Clear();
            recordPlayer.buriedTile = 0;
            recordPlayer.combinationTiles.Clear();
            recordPlayer.combinationMasks.Clear();
            if (indexToPosition[recordPlayer.playerIndex] == "self") {
                recordPlayer_to_info["self"] = recordPlayer;
            } else if (indexToPosition[recordPlayer.playerIndex] == "right") {
                recordPlayer_to_info["right"] = recordPlayer;
            } else if (indexToPosition[recordPlayer.playerIndex] == "top") {
                recordPlayer_to_info["top"] = recordPlayer;
            } else if (indexToPosition[recordPlayer.playerIndex] == "left") {
                recordPlayer_to_info["left"] = recordPlayer;
            }
            // 给牌谱玩家的设置赋值
            foreach (var PlayerSetting in playersSettings){
                if (PlayerSetting.userId == recordPlayer.userId){
                    recordPlayer.title_used = PlayerSetting.title_used;
                    recordPlayer.voice_used = PlayerSetting.voice_used;
                    recordPlayer.profile_used = PlayerSetting.profile_used;
                    recordPlayer.avatar_frame_used = PlayerSetting.avatar_frame_used;
                    recordPlayer.character_used = PlayerSetting.character_used;
                }
            }
        }

        // 给玩家设置初始手牌
        foreach (var recordPlayer in recordPlayerList){
            if (recordPlayer.playerIndex == 0){
                recordPlayer.tileList = new List<int>(gameRecord.gameRound.rounds[currentRoundIndex].p0Tiles);
            }
            else if (recordPlayer.playerIndex == 1){
                recordPlayer.tileList = new List<int>(gameRecord.gameRound.rounds[currentRoundIndex].p1Tiles);
            }
            else if (recordPlayer.playerIndex == 2){
                recordPlayer.tileList = new List<int>(gameRecord.gameRound.rounds[currentRoundIndex].p2Tiles);
            }
            else if (recordPlayer.playerIndex == 3){
                recordPlayer.tileList = new List<int>(gameRecord.gameRound.rounds[currentRoundIndex].p3Tiles);
            }
        }

        RecordReplay.InitializePlayers?.Invoke();
        if (refreshView) {
            // 初始化玩家UI
            GameCanvas.Instance.InitializeUIInfoFromRecord(recordPlayerList, indexToPosition, userIdToUsername);
            RefreshRecordRulePlayerTags();
            if (!RecordUsesSichuanDingque())
                GameCanvas.Instance.UpdatePlayerDingque(recordPlayerList.ToDictionary(p => p.playerIndex, p => p.dingqueSuit), indexToPosition);
            RefreshSichuanRecordOpening();
            RefreshDoublesRecordTeams();

            // 初始化中心操作盘Controlpanel
            int startRemainTiles = 0;
            int displayRound = currentRoundIndex;
            if (gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round currentRoundData)) {
                startRemainTiles = GetRecordRemainTiles();
                if (currentRoundData.currentRound > 0) {
                    displayRound = currentRoundData.currentRound;
                }
            }
            string roomRule = ReadGameTitleString(gameRecord.gameTitle, "rule", "").ToLowerInvariant();
            string subRule = ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "");
            BoardCanvas.Instance.InitializeBoardInfoFromRecord(recordPlayerList, indexToPosition, userIdToScore,
                roomRule, displayRound, startRemainTiles, subRule, currentRoundData?.dealerIndex);

            // 初始化左上局数面板RoundPanel
            GameCanvas.Instance.UpdateRoomInfoFromRecord(gameRecord, currentRoundIndex);

            // 切视角随后由 GotoAction 清全桌并重建，避免局首手牌与旧副露/牌河同时借用实体牌。
            if (renderInitialHands) {
                GameCanvas.Instance.ChangeHandCards("InitHandCardsFromRecord",0,recordPlayer_to_info["self"].tileList.ToArray(),null);
                Game3DManager.Instance.Change3DTile("InitHandCardsFromRecord",0,0,null,false,null);
            }
        }

        // 初始化当前行动玩家
        currentPlayerIndex = 0;
        if (gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundForStart)) {
            currentPlayerIndex = roundForStart.startPlayerIndex;
        }
        lastDiscardPlayerIndex = -1;
        lastDiscardTileId = -1;
        lastWinnableTileId = -1;
        lastJiagangPlayerIndex = -1;
        waitingForDrawAfterCut = false;
        if (gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundForRiichiField)) {
            ResetRecordRiichiFieldState(roundForRiichiField);
        } else {
            recordRiichiDoraIndicators.Clear();
        }
        BoardCanvas.Instance.ShowCurrentPlayer(indexToPosition[currentPlayerIndex], GetRecordRemainTiles());
        RefreshRecordRiichiIndicators();
        RefreshRecordChongHint();
        RefreshRecordTips();
    }

    // 选择选中巡目
    public void GotoSelectNode(int nodeIndex, bool updateSpectatorMode = true) {
        StopRecordAutoPlay();
        if (BlocksRecordNavigation) return;
        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData)) {
            return;
        }
        if (roundData.actionTicks == null) {
            return;
        }
        int safeTargetNode = Mathf.Clamp(nodeIndex, 0, roundData.actionTicks.Count);
        GotoAction(safeTargetNode);
        if (IsSpectatorSession && updateSpectatorMode) {
            RefreshSpectatorModeByNodePosition();
        }
    }

    /// <summary>
    /// 分享链接 round 从 1 计、node 从 0 计；切局后走一次 GotoAction。
    /// </summary>
    public void JumpToSharePosition(int round, int node) {
        if (gameRecord?.gameRound?.rounds == null || gameRecord.gameRound.rounds.Count == 0) return;

        int targetRound = currentRoundIndex;
        if (round >= 1) {
            if (gameRecord.gameRound.rounds.ContainsKey(round)) {
                targetRound = round;
            } else {
                var ordered = gameRecord.gameRound.GetRoundsList();
                int ordinal = round - 1;
                if (ordinal >= 0 && ordinal < ordered.Count) {
                    targetRound = ordered[ordinal].roundIndex;
                }
            }
        }
        if (targetRound != currentRoundIndex) {
            GotoSelectRound(targetRound, fromUserAction: false);
        }
        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData)
            || roundData.actionTicks == null) {
            return;
        }
        GotoAction(Mathf.Clamp(node, FirstSichuanOpeningNode, roundData.actionTicks.Count));
    }

    public bool CanGotoScoreHistoryRound(int roundIndex) {
        return isActiveAndEnabled
            && (CurrentMode == RecordManagerMode.Record || CurrentMode == RecordManagerMode.RecordOnSpectator)
            && !BlocksRecordNavigation
            && gameRecord?.gameRound?.rounds != null
            && gameRecord.gameRound.rounds.TryGetValue(roundIndex, out Round round)
            && round != null;
    }

    /// <summary>计分板按实际牌谱局索引跳到局首；手动跳转停止自动播放及旧的延迟步进。</summary>
    public bool TryGotoScoreHistoryRound(int roundIndex) {
        if (!CanGotoScoreHistoryRound(roundIndex)) return false;
        StopRecordAutoPlay();
        InvalidateRecordDelayedAdvances();
        GotoSelectRound(roundIndex);
        return true;
    }

    // 选择选中局
    public void GotoSelectRound(int roundIndex, bool fromUserAction = true) {
        if (fromUserAction && BlocksRecordNavigation) return;
        if (!gameRecord.gameRound.rounds.ContainsKey(roundIndex)) {
            return;
        }
        // 观战中手动切局：进入牌谱阅览模式（不再显示直播模式）
        if (fromUserAction && IsSpectatorSession) {
            SwitchToRecordMode();
        }
        currentRoundIndex = roundIndex;
        // 结算面板硬清改由 InitGameRound 统一负责（同局重入也会清干净）
        InitGameRound(roundIndex);
        if (IsSpectatorSession) {
            if (!fromUserAction && IsLiveSpectatorMode) {
                // 直播观战自动进入下一局：从该局 node 0 由 AutoPlay 按序逐步播放已有 tick，动画照播，不跳转。
                SetSpectatorModeFlags(true);
                int tickCount = 0;
                if (gameRecord.gameRound.rounds.TryGetValue(roundIndex, out Round rd) && rd.actionTicks != null) {
                    tickCount = rd.actionTicks.Count;
                }
                waitingForMoreTicks = tickCount == 0;
            } else if (!fromUserAction) {
                RefreshSpectatorModeByNodePosition();
            }
        }
    }

    /// <summary>分享视角优先校验开局席位与 UID；过期或不属于此牌谱的玩家保留默认视角。</summary>
    public void SwitchRecordPerspectiveFromShare(int? userId, int? originalPlayerIndex) {
        if (gameRecord == null) return;
        RecordPlayer player = originalPlayerIndex.HasValue
            ? recordPlayerList.Find(candidate => candidate.originalPlayerIndex == originalPlayerIndex.Value)
            : null;
        if (player != null && userId.HasValue && player.userId != userId.Value) player = null;
        if (player == null && userId.HasValue && userId.Value > 0) {
            var matches = recordPlayerList.FindAll(candidate => candidate.userId == userId.Value);
            if (matches.Count == 1) player = matches[0];
        }
        if (player != null) SwitchRecordPerspectiveToOriginalPlayerIndex(player.originalPlayerIndex);
    }

    /// <summary>兼容已有用户 ID 入口；UID 0 的机器人应按原始座位选择。</summary>
    public void SwitchRecordPerspectiveToUser(int userId) {
        if (userId == 0 || gameRecord == null) return;
        RecordPlayer player = recordPlayerList.FindLast(candidate => candidate.userId == userId);
        if (player != null) SwitchRecordPerspectiveToOriginalPlayerIndex(player.originalPlayerIndex);
    }

    /// <summary>按开局原始座位切换牌谱视角，跨局跟随同一玩家，并保持当前节点。</summary>
    public void SwitchRecordPerspectiveToOriginalPlayerIndex(int originalPlayerIndex) {
        if (gameRecord == null || originalPlayerIndex < 0 || originalPlayerIndex >= RecordPlayerCount) return;
        if (!recordPlayerList.Exists(player => player.originalPlayerIndex == originalPlayerIndex)) return;
        selectedPlayerOriginalIndex = originalPlayerIndex;
        int targetNode = currentNode;
        GotoSelectPlayer(true, renderInitialHands: false);
        BuildTurnIndex(); // 按新视角玩家重建巡目节点表
        GotoAction(targetNode);
    }

    /// <summary>
    /// 仅刷新四角玩家面板的玩家名（牌谱匿名玩家等纯昵称切换用，不重绘牌面 / 操作区）。
    /// </summary>
    public void RefreshRecordPlayerPanelNames() {
        if (GameCanvas.Instance == null || recordPlayerList == null) return;
        if (indexToPosition == null) return;

        foreach (var recordPlayer in recordPlayerList) {
            if (!indexToPosition.TryGetValue(recordPlayer.playerIndex, out string position)) continue;
            GamePlayerPanel targetPanel = null;
            switch (position) {
                case "self":  targetPanel = GameCanvas.Instance.PlayerSelfPanel; break;
                case "right": targetPanel = GameCanvas.Instance.PlayerRightPanel; break;
                case "top":   targetPanel = GameCanvas.Instance.PlayerTopPanel; break;
                case "left":  targetPanel = GameCanvas.Instance.PlayerLeftPanel; break;
            }
            if (targetPanel == null) continue;

            targetPanel.RefreshPlayerName();
        }
    }

    // 执行下一步行动
    private void NextAction() {
        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData)) {
            return;
        }
        if (roundData.actionTicks == null) {
            return;
        }
        if (currentNode < 0) {
            GotoAction(currentNode + 1);
            return;
        }
        ConsumeRecordSilentTicks(roundData);
        if (currentNode >= roundData.actionTicks.Count) {
            return;
        }

        List<string> tick = NormalizeRecordRuleTick(roundData.actionTicks[currentNode]);
        if (ApplySichuanSpectatorDingque(tick)) {
            currentNode++;
            RefreshSichuanRecordOpening();
            UpdateCurrentXunmuText();
            RefreshRecordTips();
            return;
        }
        if (AdvanceExchangeSixRecord(tick)) return;
        tick = NormalizeExchangeSixTerminalTick(tick);
        string action = tick[0];
        int previousPlayerIndex = currentPlayerIndex;
        int actingPlayerIndex = ResolveRecordActingPlayerIndex(tick, action, currentPlayerIndex, lastDiscardPlayerIndex);

        string currentPlayerPosition = indexToPosition[actingPlayerIndex];
        RecordPlayer currentRecordPlayer = recordPlayer_to_info[currentPlayerPosition];
        string displayAction = (action == "ca" && tick.Count >= 3)
            ? ToDisplayAction(tick[2])
            : ToDisplayAction(action);
        bool isRecordState = action == "state" || RecordReplay.StateActions.Contains(action);
        RecordReplay.AnnounceBeforeAction?.Invoke(tick, currentPlayerPosition, currentRecordPlayer.voice_used);
        if (action != "riichi" && action != "rk" && !(action == "jg" && RecordReplay.SuppressJiagangVoiceAndDisplay)
                && !isRecordState && !ShouldSkipRecordTickVoice(action)) {
            SoundManager.Instance.PlayActionSound(currentPlayerPosition, displayAction, currentRecordPlayer.voice_used);
            if (displayAction == "cut") {
                // 保持原来 NextAction 的即时播放时机；定位不等待移牌、飞牌或落桌。
                Game3DManager.Instance.PlayDiscardSound(currentPlayerPosition, tick.Count > 3 && tick[3] == "H");
            } else {
                SoundManager.Instance.PlayPhysicsSound(displayAction);
            }
        }
        if (action == "ca") {
            // 未最终执行的战术鸣牌申请也要独立报声、飘字，但不能改变轮次、手牌或弃牌。
            TryGetActiveRecordRuleContext(out string roomRule, out _);
            GameCanvas.Instance.ShowActionDisplay(currentPlayerPosition, displayAction, roomRule);
            currentNode++;
            UpdateCurrentXunmuText();
            return;
        }
        int nextPlayerIndex = currentPlayerIndex;
        bool isRuleStateAction = ApplyRecordRuleActionBeforeMutation(tick);
        nextPlayerIndex = ResolveRecordRuleNextPlayer(tick,nextPlayerIndex);
        RecordReplay.AfterVisibleMutation?.Invoke(tick);

        if (!isRuleStateAction && (action == "d" || action == "gd" || action == "bd" || action == "nd")) {
            int dealTile = ParseTickInt(tick, 1);
            currentRecordPlayer.tileList.Add(dealTile);
            // 上海起手补花仍是 13 张，不能作为额外摸牌槽在随后的铳和中删掉。
            currentRecordPlayer.showHandDrawSlotActive = !RecordReplay.SuppressDrawSlotOnRegularDraw
                || currentRecordPlayer.tileList.Count % 3 == 2;
            waitingForDrawAfterCut = false;

            if (RecordReplay.TryHandleCustomDraw?.Invoke(tick, currentRecordPlayer, currentPlayerPosition) != true) {
                if (!TryConsumeDuplicateWallTile(actingPlayerIndex, action, tick) && !TryConsumeRecordRuleWallTile(action) && currentTilesList.Count > 0) {
                    ConsumeStandardRecordWallTile(action);
                }
                if (currentPlayerPosition == "self") {
                    GameCanvas.Instance.ChangeHandCards("GetCard", dealTile, null, null);
                } else {
                    Game3DManager.Instance.Change3DTile("GetCard", dealTile, 0, currentPlayerPosition, false, null);
                }
            }
            nextPlayerIndex = actingPlayerIndex;
        }
        else if (action == "c") {
            int cutTile = ParseTickInt(tick, 1);
            bool isMoqie = ParseTickBool(tick, 2);
            // 牌谱第 4 段为可选 "H" 标识立直横置弃牌（含立直宣告与续横情况），缺省视为非横置
            bool isRiichiHorizontal = tick.Count > 3 && tick[3] == "H";
            bool concealedDiscard = tick.Count > 3 && tick[3] == "C";
            int cutIndex = RemoveTileForCut(currentRecordPlayer.tileList, cutTile, isMoqie);
            currentRecordPlayer.showHandDrawSlotActive = false;
            currentRecordPlayer.discardTiles.Add(concealedDiscard ? 0 : cutTile);
            RecordReplay.OnAfterCutMutation?.Invoke(tick, cutTile, currentRecordPlayer, currentPlayerPosition);
            currentRecordPlayer.discardIsMoqie.Add(isMoqie);
            currentRecordPlayer.discardRiichiFlags.Add(isRiichiHorizontal);
            OnRecordPlayerCut(currentRecordPlayer);

            if (currentPlayerPosition == "self") {
                if (isMoqie) {
                    GameCanvas.Instance.ChangeHandCards("RemoveGetCard", cutTile, null, null);
                } else {
                    GameCanvas.Instance.ChangeHandCards("RemoveHandCardRecord", cutTile, null,
                        IsWashizuRealtimeRecord() && washizuRecordCutIndex >= 0 ? washizuRecordCutIndex : (int?)null);
                }
            }
            Game3DManager.Instance.Change3DTile("RecordDiscard", cutTile, 0, currentPlayerPosition, isMoqie, null, isRiichiHorizontal, concealedDiscard: concealedDiscard);
            lastDiscardPlayerIndex = actingPlayerIndex;
            lastDiscardTileId = concealedDiscard ? 0 : cutTile;
            lastWinnableTileId = concealedDiscard ? 0 : cutTile;
            lastJiagangPlayerIndex = -1;
            waitingForDrawAfterCut = true;
            nextPlayerIndex = NextRecordPlayerAfterCut(actingPlayerIndex, currentNode);
        }
        else if (action == "bh" || action == "nuki") {
            int buhuaTile = ParseTickInt(tick, action == "nuki" ? 2 : 1);
            bool isMoBuhua = GameRecordJsonDecoder.ParseBuhuaMoFlag(tick);
            RemoveTileForBuhua(currentRecordPlayer.tileList, buhuaTile, isMoBuhua);
            if (isMoBuhua || action == "nuki") {
                currentRecordPlayer.showHandDrawSlotActive = false;
            }
            bool hasFlowerTransfer = ApplyRecordBuhuaOwnership(
                tick,
                actingPlayerIndex,
                buhuaTile,
                out string transferFromPosition,
                out string recipientPosition,
                out int transferTile
            );
            if (currentPlayerPosition == "self") {
                GameCanvas.Instance.ChangeHandCards("RemoveBuhuaCard", buhuaTile, null, null);
            }
            Game3DManager.Instance.Change3DTile("Buhua", buhuaTile, 0, currentPlayerPosition, isMoBuhua, null);
            if (hasFlowerTransfer) {
                Game3DManager.Instance.TransferFlowerWinTile(transferTile, transferFromPosition, recipientPosition);
            }
            string rule = RecordRuleManifest?.RuleId;
            string word = TableActionCatalog.ReplacementWord(action == "nuki" ? "nuki" : "buhua", rule, buhuaTile);
            GameCanvas.Instance.ShowActionDisplay(currentPlayerPosition, word, rule);
            nextPlayerIndex = actingPlayerIndex;
        }
        else if (action == "ag") {
            int angangTile = ParseTickInt(tick, 1);
            bool isMoGang = GameRecordJsonDecoder.ParseKanMoGangFlag(tick);
            List<int> removedTiles = GameRecordMeldCodec.ResolveAngangRemovedTiles(
                tick, currentRecordPlayer.tileList, angangTile, isMoGang);
            int[] combinationMask = GameRecordMeldCodec.BuildAngangMaskFromRemoved(removedTiles, ResolveRecordHepaiRuleKey(), tick);
            currentRecordPlayer.combinationTiles.Add($"G{angangTile}");
            currentRecordPlayer.combinationMasks.Add(combinationMask);
            if (currentPlayerPosition == "self") {
                ApplyRecordAngangHandCardRemoval(removedTiles, isMoGang);
            }
            Game3DManager.Instance.Change3DTile("angang", angangTile, removedTiles.Count, currentPlayerPosition, false, combinationMask, isMoGang: isMoGang);
            if (isMoGang || RecordReplay.ClearDrawSlotOnAnyKong) {
                currentRecordPlayer.showHandDrawSlotActive = false;
            }
            GameCanvas.Instance.ShowActionDisplay(currentPlayerPosition,
                TableActionCatalog.MeldAnnouncement("angang", RecordRuleManifest?.RuleId, combinationMask));
            PlayRecordGangScoreChanges(tick);
            nextPlayerIndex = actingPlayerIndex;
        }
        else if (action == "rk") {
            int tile = ParseTickInt(tick, 2);
            bool fromDraw = ParseTickInt(tick, 3) != 0;
            int normalized = RecordRuleManifest?.NormalizeTileId != null ? RecordRuleManifest.NormalizeTileId(tile) : tile;
            GameRecordMeldCodec.RemoveOneJiagangTile(currentRecordPlayer.tileList, tile, normalized, fromDraw);
            lastWinnableTileId = tile; lastJiagangPlayerIndex = actingPlayerIndex;
            if (currentPlayerPosition == "self") GameCanvas.Instance.ChangeHandCards(fromDraw ? "RemoveGetCard" : "RemoveJiagangCard", tile, null, null);
            Game3DManager.Instance.RemoveRobbedKanTile(currentPlayerPosition, tile, fromDraw);
            if (fromDraw) currentRecordPlayer.showHandDrawSlotActive = false;
            nextPlayerIndex = actingPlayerIndex;
        }
        else if (action == "jg") {
            if (RecordReplay.TryHandleCustomAddedKong?.Invoke(tick, currentRecordPlayer, currentPlayerPosition) != true) {
                int jiagangTile = ParseTickInt(tick, 1);
                bool isMoGang = GameRecordJsonDecoder.ParseKanMoGangFlag(tick);
                List<int> removedTiles = GameRecordMeldCodec.RemoveNTilesByNormalized(
                    currentRecordPlayer.tileList, jiagangTile, 1, preferDrawSlotFirst: isMoGang);
                int actualJia = removedTiles.Count > 0 ? removedTiles[0] : jiagangTile;
                // 抢杠和：被抢的加杠牌即和牌张，登记为可和牌张供随后 hu_* 追加
                lastWinnableTileId = actualJia;
                lastJiagangPlayerIndex = actingPlayerIndex;
                int[] combinationMask = BuildJiagangMask(currentRecordPlayer, jiagangTile, actualJia, tick);
                if (currentPlayerPosition == "self") {
                    if (isMoGang) {
                        GameCanvas.Instance.ChangeHandCards("RemoveGetCard", actualJia, null, null);
                    } else {
                        GameCanvas.Instance.ChangeHandCards("RemoveJiagangCard", actualJia, null, null);
                    }
                }
                Game3DManager.Instance.Change3DTile("jiagang", actualJia, 1, currentPlayerPosition, isMoGang, combinationMask);
                if (isMoGang || RecordReplay.ClearDrawSlotOnAnyKong) {
                    currentRecordPlayer.showHandDrawSlotActive = false;
                }
                if (!RecordReplay.SuppressJiagangVoiceAndDisplay) GameCanvas.Instance.ShowActionDisplay(currentPlayerPosition, "jiagang");
            }
            PlayRecordGangScoreChanges(tick);
            nextPlayerIndex = actingPlayerIndex;
        }
        else if (action == "cl" || action == "cm" || action == "cr" || action == "p" || action == "g") {
            int mingpaiTile = ParseTickInt(tick, 1);
            List<int> removedTiles = GameRecordMeldCodec.ResolveHandTiles(tick, action, mingpaiTile);
            foreach (int tileId in removedTiles) {
                RemoveOneTile(currentRecordPlayer.tileList, tileId);
            }
            if (lastDiscardPlayerIndex >= 0 && indexToPosition.ContainsKey(lastDiscardPlayerIndex)) {
                string discardPlayerPosition = indexToPosition[lastDiscardPlayerIndex];
                var dpRecord = recordPlayer_to_info[discardPlayerPosition];
                // 认走河末张（同牌面多张时勿 IndexOf 误删首张）；同步摸切/立直横置标记
                RemoveClaimedDiscardFromRecordRiver(dpRecord, mingpaiTile, capturePendingRiichiHorizontal: true);
            }
            int discardPlayerIndex = lastDiscardPlayerIndex >= 0 ? lastDiscardPlayerIndex : previousPlayerIndex;
            string relative = GetRelativePosition(actingPlayerIndex, discardPlayerIndex);
            int[] combinationMask = GameRecordMeldCodec.BuildMingpaiMask(action, mingpaiTile, removedTiles, relative);
            // 透传被认走的打牌者座位 + 牌 id：回放路径不写 currentMeldDiscarderPos/lastDiscardPlayerPosition，
            // 3D 鸣牌认走弃牌需显式传入才能命中「该家最新弃牌」并停掉飞牌协程，避免被鸣牌仍落到河里。
            string meldDiscarderPos = indexToPosition.ContainsKey(discardPlayerIndex) ? indexToPosition[discardPlayerIndex] : null;
            currentRecordPlayer.combinationTiles.Add(GameRecordMeldCodec.BuildCombinationTarget(action, mingpaiTile));
            currentRecordPlayer.combinationMasks.Add(combinationMask);
            currentRecordPlayer.showHandDrawSlotActive = false;
            // 弃牌已被吃/碰/明杠取走，不再是可荣和牌张，清除避免后续误追加
            lastWinnableTileId = -1;
            lastJiagangPlayerIndex = -1;
            if (currentPlayerPosition == "self") {
                GameCanvas.Instance.ChangeHandCards("RemoveCombinationCard", 0, removedTiles.ToArray(), null);
            }
            Game3DManager.Instance.Change3DTile(displayAction, 0, removedTiles.Count, currentPlayerPosition, false, combinationMask,
                meldDiscarderPos: meldDiscarderPos, meldClaimedTile: mingpaiTile);
            GameCanvas.Instance.ShowActionDisplay(currentPlayerPosition, displayAction);
            if (action == "g") {
                PlayRecordGangScoreChanges(tick);
            }
            nextPlayerIndex = actingPlayerIndex;
        }
        else if (action == "hu_self" || action == "hu_first" || action == "hu_second" || action == "hu_third") {
            // tick 格式: [hu_class, hepai_player_index, hu_score, hu_fan_json, score_changes_json, hepai_tile?, bird_tiles[]?]
            int hepaiPlayerIndex = ParseTickInt(tick, 1);
            MarkRecordPlayerHu(hepaiPlayerIndex);
            ApplyRecordRonHuToHandState(tick, action);
            if (RecordHuTickFollowsShuhewei()) {
                // 古典：分数和演出都在 shuhewei；此处只同步和牌手牌，避免再报自摸/加分/弹出和牌面板。
                TryRefreshRecordScoreTable();
            } else {
                double huScore = ParseTickDouble(tick, 2);
                string[] huFan = ParseHuFanList(tick, 3);
                string huPosition = indexToPosition.ContainsKey(hepaiPlayerIndex) ? indexToPosition[hepaiPlayerIndex] : "self";
                RecordPlayer huPlayer = recordPlayer_to_info[huPosition];
                string recordRule = ReadGameTitleString(gameRecord.gameTitle, "rule", "").ToLowerInvariant();
                int? baseFu = null;
                string[] fuFanList = null;
                RecordHuHandBuilder.TryParseHepaiTile(tick, recordRule, out int parsedHepaiTile);
                int[] hepaiPlayerHand = RecordHuHandBuilder.BuildDisplayHandFromTick(
                    tick, recordRule, huPlayer.tileList, IsXueliuRecord() ? "hu_first" : action,
                    lastWinnableTileId, huPlayer.hasRonWinningTile, huFan);
                int[] hepaiPlayerHuapai = huPlayer.huapaiList.ToArray();
                int[][] hepaiPlayerCombinationMask = huPlayer.combinationMasks.ToArray();
                int[] changshaBirdTiles = RecordReplay.GetHuBirdTiles?.Invoke(tick);
                ChangshaRonRecord batchRon = RecordReplay.GetHuBatchRon?.Invoke(tick);
                RiichiEndResultExtras extras = null;

                var deltas = new Dictionary<int, int>();
                int[] tickScoreChanges = ParseTickScoreChanges(tick, 4);
                if (tickScoreChanges != null && tickScoreChanges.Length >= RecordPlayerCount) {
                    MapTickScoreChangesToDeltas(tickScoreChanges, deltas);
                } else {
                    Round huRoundData = null;
                    gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out huRoundData);
                    int fangchong = lastDiscardPlayerIndex >= 0 ? lastDiscardPlayerIndex : currentPlayerIndex;
                    deltas = ResolveScoreDeltas(huRoundData, recordRule, action, ParseTickDouble(tick, 2), hepaiPlayerIndex, fangchong);
                }
                ApplyScoreDeltas(deltas, out Dictionary<int, int> playerToScoreBefore, out Dictionary<int, int> playerToScoreAfter);

                bool multiRonFlag = false;
                int? ronDiscarderIndex = null;
                bool recycleDiscardFlag = false;
                if (UsesSichuanSettlementRecord()) {
                    RecordHuHandBuilder.ParseSichuanHuExtras(tick, out _, out multiRonFlag, out ronDiscarderIndex, out recycleDiscardFlag);
                }
                int resolvedHepaiTile = ResolveRecordHepaiTile(action, hepaiPlayerIndex, parsedHepaiTile, huPlayer);
                bool isDeferredMidGameHu = IsBloodBattleRecord()
                    && IsDeferredSichuanHuScore(huScore, tickScoreChanges);
                bool isQianggangHu = ContainsSichuanQianggangFan(huFan);

                if (IsXueliuRecord()) {
                    PlayXueliuWinRecord(action, hepaiPlayerIndex, resolvedHepaiTile, multiRonFlag, ronDiscarderIndex,
                        recycleDiscardFlag || !multiRonFlag, isQianggangHu, playerToScoreAfter, deltas);
                } else if (isDeferredMidGameHu) {
                    CaptureBloodBattleRecordWin(tick, action, removeRiver: false);
                    bool recycleDiscard = recycleDiscardFlag
                        || (!multiRonFlag && action != "hu_self");
                    PlaySichuanMidGameHuRecord(
                        action, hepaiPlayerIndex, resolvedHepaiTile, multiRonFlag, ronDiscarderIndex,
                        recycleDiscard, isQianggangHu);
                } else {
                    ShowRecordResult(action, huScore, huFan, hepaiPlayerIndex, hepaiPlayerHand, hepaiPlayerHuapai, hepaiPlayerCombinationMask, playerToScoreBefore, playerToScoreAfter, baseFu, fuFanList, extras, changshaBirdTiles, batchRon,
                        RecordRuleManifest?.RecordKongHasMeldIndex == true && tick.Count > 5 ? (int?)(parsedHepaiTile > 0 ? parsedHepaiTile : -1) : null);
                }
                TryRefreshRecordScoreTable();
            }
            nextPlayerIndex = RecordTurnAfterWin(hepaiPlayerIndex, nextPlayerIndex);
        }
        else if (action == "shuhewei") {
            if (RecordHuTickFollowsShuhewei()) {
                PlayClassicalRecordShuhewei(tick);
            }
        }
        else if (RecordReplay.TryHandleCustomActionTick?.Invoke(tick) == true) {
            // handled by rule replay module
        }
        else if (action == "gr") {
            PlayRecordGangRefundTick(tick);
            StartCoroutine(AutoNextActionAfterDelay(1.8f));
        }
        else if (action == "liuju") {
            if (tick.Count >= 2 && UsesSichuanSettlementRecord()) {
                HandleSichuanLiujuStepReplay(tick);
            } else if (RecordHuTickFollowsShuhewei()) {
                // 古典流局演出已在 shuhewei 里播过，这里不再弹流局面板。
            } else {
                string caption = IsExchangeSixRecord() ? exchangeSixFailureCaption : null;
                if (caption != null) GameCanvas.Instance?.HideExchangeSixState(keepDeclarations: true);
                RoundEndPresentation.Instance.PresentLiuju(caption ?? "流局", false, publicBaoTile: NewChineseRecordSettlementBao);
                HideRecordRiichiSticksOnLiuju();
                StartCoroutine(AutoNextActionAfterDelay(2f));
            }
        }
        else if (action == "jiuzhongjiupai") {
            TryGetActiveRecordRuleContext(out string roomRule, out _);
            RoundEndPresentation.Instance.PresentLiuju(SpecialLiujuCaptions.JiuzhongjiupaiCaption(roomRule), false);
            HideRecordRiichiSticksOnLiuju();
            StartCoroutine(AutoNextActionAfterDelay(2f));
        }
        else if (action == "riichi") {
            int riichiPlayer = ParseTickInt(tick, 1);
            if (indexToPosition.ContainsKey(riichiPlayer)) {
                string riichiPos = indexToPosition[riichiPlayer];
                GameCanvas.Instance.ShowActionDisplay(riichiPos, "riichi");
                SoundManager.Instance.PlayRiichiVoice(riichiPos, recordPlayer_to_info[riichiPos].voice_used);
                Game3DManager.Instance.PlayRiichiTenbouFlight(riichiPos);
            }
            // 标记该玩家本局已立直，跳转回放时用于一次性复原立直棒
            foreach (var rp in recordPlayerList){
                if (rp.playerIndex == riichiPlayer){ rp.isRiichi = true; rp.isDaburuRiichi = ParseTickInt(tick, 2) != 0; break; }
            }
            ApplyRecordRiichiDeclare(riichiPlayer);
            RefreshRecordRiichiIndicators();
            // 立直 tick 在立直宣言切牌(c+H)之后：此时 currentPlayerIndex 已是下家，
            // 不可 nextPlayerIndex=actingPlayerIndex（立直者），否则下一步 d 会变成立直者再摸牌。
        }
        else if (action == "dora") {
            int doraTile = ParseTickInt(tick, 1);
            ApplyRecordRiichiDoraTick(doraTile);
            RefreshRecordRiichiIndicators();
            nextPlayerIndex = actingPlayerIndex;
        }
        else if (action == "ryuukyoku") {
            string reason = tick.Count > 3 ? tick[3] : "exhaustive";
            string text = reason switch {
                "exhaustive" => "流局",
                "sifuuu" => "四风连打",
                "suukaikan" => "四杠散了",
                "suurichi" => "四家立直",
                "sanchahou" => "三家和流局",
                "nagashi_mangan" => "流局满贯",
                "nagashi_yakuman" => "流局役满",
                _ => "流局",
            };
            int[] changes = ParseTickScoreChanges(tick, 2);
            if (changes != null) {
                var deltas = new Dictionary<int, int>();
                MapTickScoreChangesToDeltas(changes, deltas);
                ApplyScoreDeltas(deltas, out _, out Dictionary<int, int> after);
                BoardCanvas.Instance.UpdatePlayerScores(after, indexToPosition);
            }
            var tenpaiTiles = reason == "exhaustive" || reason == "nagashi_mangan"
                ? RiichiDrawRecord.BuildTenpaiTiles(ParseTickScoreChanges(tick, 1), recordPlayerList,
                    GetDetailedConfigSnapshot(), ReadGameTitleString(gameRecord?.gameTitle, "sub_rule", "riichi/standard"))
                : null;
            RoundEndPresentation.Instance.PresentLiuju(text, IsTimedSpectatorLive, tenpaiTiles, indexToPosition);
            HideRecordRiichiSticksOnLiuju();
            StartCoroutine(AutoNextActionAfterDelay(2f));
        }
        else if (action == "hu_riichi") {
            HandleHuRiichiReplay(tick);
        }
        else if (action == "end") {
            ApplyRecordRiichiFinalScores();
            SyncRecordBoardScores();
            RefreshRecordRiichiIndicators();
            StartCoroutine(GotoNextRoundAfterDelay(0.1f));
        }

        currentPlayerIndex = nextPlayerIndex;
        currentNode++;
        ConsumeDuocaiTrailingSnapshots(roundData);
        // Rule presentation hooks can update dynamic reserves (e.g. Fuzhou).
        // Resolve them before the wall, remaining count and draw forecast.
        if (isRuleStateAction) RefreshRecordRulePlayerTags();
        else RecordReplay.RefreshAfterAction?.Invoke();
        Game3DManager.Instance.RefreshWashizuRecordHands();
        // 与对局侧一致：仅在回合流转（下一家行动）时整理手牌，摸牌后同一家继续行动不排序
        if (!isRecordState && nextPlayerIndex != actingPlayerIndex) {
            GameCanvas.Instance.ChangeHandCards("ReSetHandCards", 0, null, null);
        }
        BoardCanvas.Instance.ShowCurrentPlayer(indexToPosition[currentPlayerIndex], GetRecordRemainTiles());
        RefreshTileListViewIfVisible();
        UpdateCurrentXunmuText();
        RefreshRecordChongHint();
        RefreshRecordTips();
    }

    /// <summary>
    /// 根据已摸走的头部/尾部张数，对牌山视图中的卡牌设置明度（已摸走的变灰）。
    /// </summary>
    private void UpdateTileListOpacity() {
        if (!IsTileListViewVisible()) return;
        RefreshWallSections();
        bool showChong = ShouldApplyRecordChongHint();
        bool showZimo = showChong && IsTileListViewVisible();
        var remaining = new HashSet<int>(currentOriginalIndices);

        for (int i = 0; i < tileListCards.Count; i++) {
            bool isConsumed = !remaining.Contains(i);
            float brightness = isConsumed ? DimmedTileBrightness : 1f;
            bool isDanger = showChong
                && i < originalTilesList.Count
                && currentDangerTileIds.Contains(TileIdOrder.Normalize(originalTilesList[i]));
            bool isZimo = showZimo
                && currentZimoDrawOriginalIndices.Contains(i)
                && !isConsumed
                && IsOriginalWallIndexNormalDrawable(i);
            tileListCards[i]?.ApplyWallVisual(brightness, isDanger, isZimo);
        }
        UpdateHandSectionDimming();
    }

    /// <summary>
    /// 若牌山视图当前显示，则刷新灰显（步进/回退后调用）。
    /// </summary>
    private void RefreshTileListViewIfVisible() {
        if (tileListView != null && tileListView.activeSelf) {
            if (ShouldApplyRecordChongHint()) {
                RefreshRecordChongHint();
            } else {
                UpdateTileListOpacity();
            }
        }
    }

    /// <summary>
    /// 刷新当前局文本与当前巡文本
    /// </summary>
    private void RefreshCurrentRecordTexts() {
        UpdateCurrentRoundText();
        UpdateCurrentXunmuText();
    }

    /// <summary>
    /// 更新当前局显示文本（东风东、东风南……北风北）
    /// </summary>
    private void UpdateCurrentRoundText() {
        if (currentRoundText == null) return;
        int roundNo = currentRoundIndex;
        int honba = 0;
        if (gameRecord != null &&
            gameRecord.gameRound != null &&
            gameRecord.gameRound.rounds != null &&
            gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData)) {
            if (roundData.currentRound > 0) {
                roundNo = roundData.currentRound;
            }
            if (roundData.riichi != null) {
                honba = roundData.riichi.honba;
            }
        }
        string rule = ReadGameTitleString(gameRecord != null ? gameRecord.gameTitle : null, "rule", "").ToLowerInvariant();
        string roundText = FormatRoundText(rule, roundNo);
        TableText.Set(currentRoundText, RuleRegistry.Resolve(rule, rule)?.RecordTracksRiichiField == true ? $"{roundText} {honba}本场" : roundText);
    }

    /// <summary>
    /// 更新当前巡显示文本（x巡）
    /// </summary>
    private void UpdateCurrentXunmuText() {
        if (currentXunmuText == null) return;
        if (CurrentSichuanOpening is SichuanOpeningFrame frame) {
            TableText.Set(currentXunmuText, frame.Label);
            RefreshReplayPresentation();
            return;
        }
        int xunmu = 0;
        for (int i = 0; i < xunmuNodeList.Count; i++) {
            if (xunmuNodeList[i] <= currentNode) {
                xunmu = i;
            } else {
                break;
            }
        }
        bool dingqueRevealed = currentNode == 0 && FirstSichuanOpeningNode < 0
            && recordPlayerList.Exists(player => player.dingqueSuit > 0);
        TableText.Set(currentXunmuText, dingqueRevealed ? "定缺完成" : $"{xunmu}巡");
        RefreshReplayPresentation();
    }

    private string FormatRoundText(string rule, int roundNo) {
        if (RecordReplay.CustomRoundName != null) return RecordReplay.CustomRoundName(roundNo);
        string subRule = ReadGameTitleString(gameRecord?.gameTitle, "sub_rule", "");
        if (subRule == NanchangGameState.StandardSubRule) return RoundTextDictionary.WindSeatRoundName(roundNo);
        return RoundTextDictionary.GetRoundName(rule == "guobiao" ? (subRule == "guobiao/sanma" ? subRule : "guobiao/standard") : rule, roundNo);
    }

    /// <summary>
    /// 牌谱/观战激活时，从 gameTitle 读取 rule/sub_rule，供报声与操作文案与对局逻辑对齐。
    /// </summary>
    public bool TryGetActiveRecordRuleContext(out string roomRule, out string subRule) {
        return TryGetActiveRecordRuleContext(out roomRule, out subRule, out _);
    }

    public bool TryGetActiveRecordRuleContext(out string roomRule, out string subRule, out string matchQueueType) {
        roomRule = null;
        subRule = null;
        matchQueueType = null;
        if (!gameObject.activeSelf || gameRecord?.gameTitle == null) return false;
        roomRule = ReadGameTitleString(gameRecord.gameTitle, "rule", "").ToLowerInvariant();
        subRule = ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "").ToLowerInvariant();
        matchQueueType = ReadGameTitleString(gameRecord.gameTitle, "match_queue_type", "").ToLowerInvariant();
        return !string.IsNullOrEmpty(roomRule) || !string.IsNullOrEmpty(subRule);
    }

    /// <summary>
    /// 解析操作报声/文案用的规则上下文：优先显式传入，其次牌谱/观战 gameTitle，最后对局 NormalGameStateManager。
    /// </summary>
    public static void ResolveActionRuleContext(string roomRuleOverride, string subRuleOverride, out string roomRule, out string subRule) {
        roomRule = roomRuleOverride;
        subRule = subRuleOverride;
        GameRecordManager grm = Instance;
        if (grm != null && grm.gameObject.activeSelf && grm.TryGetActiveRecordRuleContext(out string recordRule, out string recordSubRule)) {
            if (string.IsNullOrEmpty(roomRule)) roomRule = recordRule;
            if (string.IsNullOrEmpty(subRule)) subRule = recordSubRule;
            return;
        }
        NormalGameStateManager gsm = NormalGameStateManager.Instance;
        if (gsm == null) return;
        if (string.IsNullOrEmpty(roomRule)) roomRule = gsm.roomRule;
        if (string.IsNullOrEmpty(subRule)) subRule = gsm.subRule;
    }

    /// <summary>
    /// 当前上下文的规则清单：牌谱/观战回放优先 gameTitle，其次对局。报声/飘字/排序这类对局与回放共用的
    /// 表现代码用它读清单开关，代替手写的 rule 字串比较。未注册时回退 RuleRegistry.Current（可能为 null）。
    /// </summary>
    public static RuleManifest ResolveActionRuleManifest(string roomRuleOverride = null, string subRuleOverride = null) {
        ResolveActionRuleContext(roomRuleOverride, subRuleOverride, out string roomRule, out string subRule);
        return RuleRegistry.Resolve(roomRule, subRule) ?? RuleRegistry.Current;
    }

    /// <summary>
    /// 从 gameTitle 字典读取字符串
    /// </summary>
    private static string ReadGameTitleString(Dictionary<string, object> gameTitle, string key, string defaultValue = "") {
        if (gameTitle == null || !gameTitle.TryGetValue(key, out object value) || value == null)
            return defaultValue;
        return value.ToString().Trim().Trim('"');
    }

    /// <summary>
    /// 从 gameTitle 字典读取整数
    /// </summary>
    private static int ReadGameTitleInt(Dictionary<string, object> gameTitle, string key, int defaultValue = 0) {
        if (gameTitle == null || !gameTitle.TryGetValue(key, out object value) || value == null)
            return defaultValue;
        return int.TryParse(value.ToString(), out int v) ? v : defaultValue;
    }

    /// <summary>
    /// 从 gameTitle 字典读取布尔
    /// </summary>
    private static bool ReadGameTitleBool(Dictionary<string, object> gameTitle, string key, bool defaultValue = false) {
        if (gameTitle == null || !gameTitle.TryGetValue(key, out object value) || value == null)
            return defaultValue;
        string s = value.ToString().Trim().Trim('"').ToLowerInvariant();
        return s == "true" || s == "1";
    }

    /// <summary>读取必填布尔字段；缺失则抛错（不再兜底默认值）。</summary>
    private static bool RequireGameTitleBool(Dictionary<string, object> gameTitle, string key) {
        if (gameTitle == null || !gameTitle.TryGetValue(key, out object value) || value == null) {
            throw new System.Exception($"game_title 缺少必填字段: {key}");
        }
        string s = value.ToString().Trim().Trim('"').ToLowerInvariant();
        if (s == "true" || s == "1") return true;
        if (s == "false" || s == "0") return false;
        throw new System.Exception($"game_title.{key} 不是合法布尔值: {value}");
    }

    /// <summary>对局信息追加一行 shuffle 前的玩家入场顺序（user_id[4]）。</summary>
    private static void AppendPlayerEntryOrderLine(System.Text.StringBuilder sb, Dictionary<string, object> gt) {
        if (gt == null || !gt.TryGetValue("player_entry_order", out object value)) return;
        if (!(value is JArray arr) || arr.Count != 4) return;
        sb.AppendLine($"对局玩家次序: {arr[0]}, {arr[1]}, {arr[2]}, {arr[3]}");
    }

    /// <summary>
    /// 生成对局信息文案，有什么信息就展示什么，因为不同规则可能有不同牌谱头配置（规则、局数、玩家ID、选项等）
    /// </summary>
    private string BuildGameInfoString() {
        if (gameRecord?.gameTitle == null) return "暂无对局信息";
        var gt = gameRecord.gameTitle;
        string ruleKey = ReadGameTitleString(gt, "rule", "").ToLowerInvariant();
        string subRule = ReadGameTitleString(gt, "sub_rule", "");
        string rule = RuleNameDictionary.GetWholeName(!string.IsNullOrEmpty(subRule) ? subRule : ruleKey);

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("【对局信息】");
        sb.AppendLine($"规则: {rule}");
        if (!string.IsNullOrEmpty(subRule)) sb.AppendLine($"子规则: {subRule}");
        AppendGameTitleOptionLines(sb, gt, ruleKey, gameRecord);
        AppendPlayerEntryOrderLine(sb, gt);
        int p0 = ReadGameTitleInt(gt, "p0_uid", 0), p1 = ReadGameTitleInt(gt, "p1_uid", 0), p2 = ReadGameTitleInt(gt, "p2_uid", 0), p3 = ReadGameTitleInt(gt, "p3_uid", 0);
        if (MatchSession?.Table("open") != null || MatchSession?.Table("closed") != null) {
            AppendMatchPlayers(sb);
        } else if (p0 != 0 || p1 != 0 || p2 != 0 || p3 != 0) {
            string p0Name = userIdToUsername.TryGetValue(p0, out string n0) ? n0 : ReadGameTitleString(gt, "p0_name", p0.ToString());
            string p1Name = userIdToUsername.TryGetValue(p1, out string n1) ? n1 : ReadGameTitleString(gt, "p1_name", p1.ToString());
            string p2Name = userIdToUsername.TryGetValue(p2, out string n2) ? n2 : ReadGameTitleString(gt, "p2_name", p2.ToString());
            string p3Name = userIdToUsername.TryGetValue(p3, out string n3) ? n3 : ReadGameTitleString(gt, "p3_name", p3.ToString());
            sb.AppendLine(IsDuplicateReplay ? "固定座位 (东、南、西、北):" : "随机座位分配 (original 0～3):");
            if (IsExternalRecord) {
                for (int i = 0; i < 4; i++) {
                    string name = ReadGameTitleString(gt, $"p{i}_name", PlatformText.Get($"玩家 {i + 1}"));
                    string id = ReadGameTitleString(gt, $"p{i}_external_id", ReadGameTitleString(gt, $"p{i}_tziakcha_id", ""));
                    sb.AppendLine($"玩家{i}: {name}" + (string.IsNullOrEmpty(id) ? "" : $" (原始 ID:{id})"));
                }
            } else {
                sb.AppendLine($"玩家0: {p0Name} (ID:{p0})");
                sb.AppendLine($"玩家1: {p1Name} (ID:{p1})");
                sb.AppendLine($"玩家2: {p2Name} (ID:{p2})");
                sb.AppendLine($"玩家3: {p3Name} (ID:{p3})");
            }
        }
        AppendCommitmentSaltLines(sb, gt);
        if (gt.ContainsKey("start_time") && gt["start_time"] != null) sb.AppendLine($"开始时间: {gt["start_time"]}");
        if (gt.ContainsKey("end_time") && gt["end_time"] != null) sb.AppendLine($"结束时间: {gt["end_time"]}");
        return sb.ToString();
    }

    /// <summary>牌谱 game_title 中的房间/规则选项行（与 build_game_title_data 字段对应）。</summary>
    private static void AppendGameTitleOptionLines(System.Text.StringBuilder sb, Dictionary<string, object> gt, string ruleKey, GameRecord record) {
        string roomType = ReadGameTitleString(gt, "room_type", "");
        if (!string.IsNullOrEmpty(roomType)) {
            string roomTypeLabel = roomType switch {
                "custom" => "自定义房",
                "match" => "匹配房",
                "events" => "赛事场",
                _ => roomType,
            };
            sb.AppendLine($"房间类型: {roomTypeLabel}");
        }
        int maxRound = ReadGameTitleInt(gt, "max_round", 0);
        if (maxRound <= 0 && record?.gameRound != null) {
            maxRound = Mathf.Max(1, record.gameRound.rounds?.Count ?? 0);
        }
        if (ReadGameTitleBool(gt, "unlimited_rounds", false)) sb.AppendLine("局数: 无固定时限");
        else if (ReadGameTitleString(gt, "sub_rule", "") == ChangshaGameState.ExchangeSixSubRule
            && ReadGameTitleInt(gt, "exchange_round_count", 0) > 0)
            sb.AppendLine($"局制: {ReadGameTitleInt(gt, "exchange_round_count", 0)}局");
        else if (maxRound > 0) sb.AppendLine(ruleKey == "sichuan"
            ? $"局制: {ReadGameTitleInt(gt, "duplicate_round_count", maxRound * 4)} 副"
            : "局制: " + RoundTextDictionary.GetMaxRoundText(
                ReadGameTitleString(gt, "sub_rule", "") is string profile
                    && (profile == NanchangGameState.StandardSubRule || profile == RegionalTurnGameState.KawuxingThree)
                    ? profile : ruleKey, maxRound));
        if (gt.ContainsKey("hepai_limit")) {
            sb.AppendLine($"起和番: {ReadGameTitleInt(gt, "hepai_limit", 0)}{(ruleKey == "riichi" ? "（不含宝牌）" : "")}");
        }
        if (ruleKey == "riichi" && DetailedConfigRegistry.TryGet("riichi", out var definition)
            && definition.TryGetOption("minimum_win_score", out var winLine)) {
            object value = winLine.DefaultValue;
            if (gt.TryGetValue("detailed_config", out object rawConfig)) {
                if (rawConfig is JObject configObject && configObject.TryGetValue(winLine.Key, out var token))
                    value = token;
                else if (rawConfig is IDictionary<string, object> config && config.TryGetValue(winLine.Key, out object stored))
                    value = stored;
            }
            sb.AppendLine($"起和线: {winLine.FormatValue(value)}");
        }
        if (gt.ContainsKey("open_cuohe")) sb.AppendLine($"错和: {(ReadGameTitleBool(gt, "open_cuohe", false) ? "开" : "关")}");
        if (gt.ContainsKey("tips")) sb.AppendLine($"提示: {(ReadGameTitleBool(gt, "tips", false) ? "开" : "关")}");
        if (gt.ContainsKey("show_moqie_hint")) sb.AppendLine($"手摸切显示: {(ReadGameTitleBool(gt, "show_moqie_hint", false) ? "开" : "关")}");
        bool trainingWall = ReadGameTitleString(gt, "wall_source", "") == "training";
        bool paired = SichuanLobby.IsDuplicate(ReadGameTitleString(gt, "sub_rule", ""));
        if (gt.ContainsKey("is_player_set_random_seed") && !trainingWall && !paired) {
            bool isSetSeed = ReadGameTitleBool(gt, "is_player_set_random_seed", false);
            sb.AppendLine($"场景复现: {(isSetSeed ? "开" : "关")}");
        }
        string duplicateKey = ReadGameTitleString(gt, "duplicate_key", "");
        if (!string.IsNullOrEmpty(duplicateKey) || trainingWall) {
            sb.AppendLine("复式: " + DuplicateWallDisplay.TypeName(ReadGameTitleString(gt, "duplicate_wall_type", "")));
            if (!trainingWall) sb.AppendLine("复式密钥: " + duplicateKey);
            sb.AppendLine("复式局数: " + ReadGameTitleString(gt, "duplicate_round_count", "1") + " 局");
            string duplicateSeed = ReadGameTitleString(gt, "duplicate_seed", "");
            if (ReadGameTitleString(gt, "duplicate_wall_type", "") != "manual" && !string.IsNullOrEmpty(duplicateSeed))
                sb.AppendLine((trainingWall ? "训练随机种子: " : "复式随机种子: ") + duplicateSeed);
        }
        if (ruleKey == "guobiao") {
            bool flowers = ReadGameTitleString(gt, "sub_rule", "") != "guobiao/lanshi" && ReadGameTitleBool(gt, "use_flowers", true);
            sb.AppendLine("花牌: " + (flowers ? "有花" : "无花") + (string.IsNullOrEmpty(duplicateKey) ? "" : "（跟随复式设置）"));
        }
        if (RuleRegistry.Resolve(ruleKey, ruleKey)?.RecordTracksRiichiField == true) {
            if (gt.ContainsKey("red_dora")) {
                sb.AppendLine($"赤宝牌: {(ReadGameTitleBool(gt, "red_dora", false) ? "开" : "关")}");
            }
            string recordSubRule = ReadGameTitleString(gt, "sub_rule", "");
            if (recordSubRule != "riichi/langyong" && gt.ContainsKey("allow_kuikae")) {
                sb.AppendLine($"食替: {(ReadGameTitleBool(gt, "allow_kuikae", false) ? "开" : "关")}");
            }
            string hepaiWay = ReadGameTitleString(gt, "hepai_way", "");
            if (!string.IsNullOrEmpty(hepaiWay)) {
                sb.AppendLine($"和牌方式: {FormatRecordHepaiWay(hepaiWay)}");
            }
            if (gt.ContainsKey("open_xiru")) {
                sb.AppendLine($"西入: {(ReadGameTitleBool(gt, "open_xiru", false) ? "开" : "关")}");
            }
            if (gt.ContainsKey("open_tobi")) {
                sb.AppendLine($"击飞: {(ReadGameTitleBool(gt, "open_tobi", false) ? "开" : "关")}");
            }
            int recordPlayerCount = MahjongPlayerCount.ForSubRule(recordSubRule);
            if (gt.TryGetValue("starting_scores", out object scoresObj) && scoresObj is JArray scoresArr && scoresArr.Count >= recordPlayerCount) {
                sb.AppendLine("起手分: " + string.Join(", ", scoresArr.Take(recordPlayerCount)));
            } else {
                sb.AppendLine($"起手分: {ReadRecordStartingScoreUniform(gt)}");
            }
        }
    }

    private static string FormatRecordHepaiWay(string way) {
        return way switch {
            "head_bump" => "头跳",
            "multi_ron" => "允许多家和",
            "three_ron_abort" => "三家和了流局",
            _ => way,
        };
    }

    private static void AppendCommitmentSaltLines(System.Text.StringBuilder sb, Dictionary<string, object> gt) {
        if (gt == null) return;
        // 复式显示保存牌墙实际使用的种子；手动牌山没有随机种子。
        if (!string.IsNullOrEmpty(ReadGameTitleString(gt, "duplicate_key", "")) || ReadGameTitleString(gt, "wall_source", "") == "training") return;
        string commitment = CommitmentSaltDisplay.ReadCommitmentFromGameTitle(gt);
        string salt = CommitmentSaltDisplay.ReadSaltFromGameTitle(gt);
        string masterSeed = CommitmentSaltDisplay.ReadMasterSeedFromGameTitle(gt);
        if (!string.IsNullOrEmpty(commitment)) {
            sb.AppendLine($"承诺值: {CommitmentSaltDisplay.NormalizeCommitment(commitment)}");
        }
        if (!string.IsNullOrEmpty(salt)) {
            sb.AppendLine($"盐值: {salt}");
        }
        if (!string.IsNullOrEmpty(masterSeed)) {
            sb.AppendLine($"主种子: {CommitmentSaltDisplay.NormalizeMasterSeed(masterSeed)}");
        }
    }

    private string BuildRoundInfoString() => BuildReplayStatus();

    private int ParseTickInt(List<string> tick, int index) {
        if (index >= tick.Count) return 0;
        if (double.TryParse(tick[index], System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out double dv))
            return (int)dv;
        return 0;
    }

    private double ParseTickDouble(List<string> tick, int index) {
        if (index >= tick.Count) return 0;
        if (double.TryParse(tick[index], System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out double dv))
            return dv;
        return 0;
    }

    private bool ParseTickBool(List<string> tick, int index) {
        if (index >= tick.Count) return false;
        string val = tick[index].ToLowerInvariant();
        return val == "true" || val == "t";
    }

    /// <summary>
    /// 从牌谱 round.scoreChanges 读取本局分数变化（由服务端 tick 累加）。
    /// </summary>
    private Dictionary<int, int> ResolveScoreDeltas(Round roundData, string rule,
        string huClass, double huScore, int hepaiPlayerIndex, int fangchongPlayerIndex) {

        if (roundData?.scoreChanges != null && roundData.scoreChanges.Count >= RecordPlayerCount) {
            var deltas = new Dictionary<int, int>();
            foreach (var rp in recordPlayerList) {
                deltas[rp.playerIndex] = roundData.scoreChanges[rp.originalPlayerIndex];
            }
            return deltas;
        }

        return new Dictionary<int, int> { {0,0}, {1,0}, {2,0}, {3,0} };
    }

    /// <summary>
    /// 将 tick 中的 score_changes 数组（player_index 顺序）映射为 playerIndex → delta。
    /// </summary>
    private void MapTickScoreChangesToDeltas(int[] tickScoreChanges, Dictionary<int, int> deltas) {
        if (tickScoreChanges == null || tickScoreChanges.Length < RecordPlayerCount) return;
        foreach (var rp in recordPlayerList) {
            deltas[rp.playerIndex] = tickScoreChanges[rp.playerIndex];
        }
    }

    /// <summary>
    /// 将 playerIndex → delta 应用到 RecordPlayer.score 上，
    /// 并返回 before/after 字典和同步 userIdToScore。
    /// </summary>
    private void ApplyScoreDeltas(Dictionary<int, int> deltas,
        out Dictionary<int, int> before, out Dictionary<int, int> after) {
        before = new Dictionary<int, int>();
        after = new Dictionary<int, int>();
        foreach (var rp in recordPlayerList) {
            before[rp.playerIndex] = rp.score;
            rp.score += deltas.ContainsKey(rp.playerIndex) ? deltas[rp.playerIndex] : 0;
            after[rp.playerIndex] = rp.score;
            userIdToScore[rp.userId] = rp.score;
        }
    }

    private int[] ParseTickScoreChanges(List<string> tick, int index) {
        if (index >= tick.Count || string.IsNullOrEmpty(tick[index])) return null;
        try {
            string raw = tick[index].Trim();
            if (!raw.StartsWith("[")) return null;
            raw = raw.Substring(1, raw.Length - 2);
            string[] parts = raw.Split(',');
            int[] result = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) {
                int.TryParse(parts[i].Trim(), out result[i]);
            }
            return result;
        } catch {
            return null;
        }
    }

    private int[] ParseTickIntArray(List<string> tick, int index) {
        if (index >= tick.Count || string.IsNullOrEmpty(tick[index])) return null;
        try {
            JArray arr = JArray.Parse(tick[index]);
            var result = new List<int>(arr.Count);
            for (int i = 0; i < arr.Count; i++) {
                if (int.TryParse(arr[i]?.ToString(), out int value)) result.Add(value);
            }
            return result.Count == 0 ? null : result.ToArray();
        } catch {
            return ParseTickScoreChanges(tick, index);
        }
    }

    private string[][] ParseTickFanLists(List<string> tick, int index) {
        if (index >= tick.Count || string.IsNullOrEmpty(tick[index])) return null;
        try {
            JArray arr = JArray.Parse(tick[index]);
            string[][] result = new string[arr.Count][];
            for (int i = 0; i < arr.Count; i++) {
                if (arr[i] is JArray subArr) {
                    List<string> fans = new List<string>();
                    for (int j = 0; j < subArr.Count; j++) {
                        string fan = subArr[j]?.ToString() ?? "";
                        if (!string.IsNullOrEmpty(fan)) {
                            fans.Add(fan);
                        }
                    }
                    result[i] = fans.ToArray();
                } else {
                    result[i] = Array.Empty<string>();
                }
            }
            return result;
        } catch {
            return null;
        }
    }

    private static string[] ParseHuFanList(IReadOnlyList<string> tick, int index) {
        if (index >= tick.Count || string.IsNullOrEmpty(tick[index])) return new string[0];
        string raw = tick[index].Trim();
        if (raw.StartsWith("[")) {
            try {
                JArray arr = JArray.Parse(raw);
                var fans = new List<string>();
                for (int i = 0; i < arr.Count; i++) {
                    string fan = arr[i]?.ToString() ?? "";
                    if (!string.IsNullOrEmpty(fan)) fans.Add(fan);
                }
                return fans.ToArray();
            } catch {
            }
        }
        string[] split = raw.Split(',');
        List<string> fansFallback = new List<string>();
        for (int i = 0; i < split.Length; i++) {
            string fan = split[i].Trim().Trim('"').Trim('\'');
            if (!string.IsNullOrEmpty(fan)) {
                fansFallback.Add(fan);
            }
        }
        return fansFallback.ToArray();
    }

    private string ResolveRecordHepaiRuleKey() {
        string rule = ReadGameTitleString(gameRecord.gameTitle, "rule", "").ToLowerInvariant();
        string subRule = ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "").ToLowerInvariant();
        // 荣和飘牌等演出按 sub_rule 解析清单时优先给 sub_rule（同族子规则可能各自声明），否则给 rule
        if (RuleRegistry.Resolve(null, subRule) != null) return subRule;
        if (!string.IsNullOrEmpty(rule)) return rule;
        return subRule;
    }

    /// <summary>荣和（非错和）和牌演出前对齐河牌 3D 对象，跳转重建与步进共用。</summary>
    private void SyncRecordRonDiscardObjectForPresentation(string huClass, string[] huFan, string discardPos, int hepaiTile) {
        if (huClass == "hu_self") return;
        if (huFan != null) {
            for (int i = 0; i < huFan.Length; i++) {
                if (huFan[i] == "错和") return;
            }
        }
        if (string.IsNullOrEmpty(discardPos)) return;
        int riverTileId = hepaiTile >= 10 ? hepaiTile : lastWinnableTileId;
        Game3DManager.Instance.SyncRecordLastDiscardForRon(discardPos, riverTileId);
    }

    private void ShowRecordResult(string huClass, double huScore, string[] huFan, int hepaiPlayerIndex,
        int[] hepaiPlayerHand, int[] hepaiPlayerHuapai, int[][] hepaiPlayerCombinationMask,
        Dictionary<int, int> playerToScoreBefore, Dictionary<int, int> playerToScoreAfter,
        int? baseFu = null, string[] fuFanList = null, RiichiEndResultExtras riichiExtras = null,
        int[] changshaBirdTiles = null, ChangshaRonRecord changshaRon = null, int? actualWinningTile = null) {
        if (huClass == "jiuzhongjiupai" || SpecialLiujuCaptions.IsRiichiAbort(huClass)) {
            if (playerToScoreAfter != null && playerToScoreAfter.Count > 0) {
                BoardCanvas.Instance.UpdatePlayerScores(playerToScoreAfter, indexToPosition);
            }
            TryGetActiveRecordRuleContext(out string roomRule, out _);
            RoundEndPresentation.Instance.PresentLiuju(SpecialLiujuCaptions.Resolve(huClass, roomRule), IsTimedSpectatorLive);
            return;
        }

        if (riichiExtras == null) riichiExtras = RecordReplay.GetHuResultExtras?.Invoke();
        _recordHuPresentationCoroutine = StartCoroutine(CoShowRecordResultWithPresentation(
            huClass, huScore, huFan, hepaiPlayerIndex, hepaiPlayerHand, hepaiPlayerHuapai,
            hepaiPlayerCombinationMask, playerToScoreBefore, playerToScoreAfter, baseFu, fuFanList, riichiExtras,
            changshaBirdTiles, changshaRon, actualWinningTile));
    }

    private IEnumerator CoShowRecordResultWithPresentation(
        string huClass, double huScore, string[] huFan, int hepaiPlayerIndex,
        int[] hepaiPlayerHand, int[] hepaiPlayerHuapai, int[][] hepaiPlayerCombinationMask,
        Dictionary<int, int> playerToScoreBefore, Dictionary<int, int> playerToScoreAfter,
        int? baseFu, string[] fuFanList, RiichiEndResultExtras riichiExtras, int[] changshaBirdTiles, ChangshaRonRecord changshaRon,
        int? actualWinningTile) {
        BeginRecordHuPresentation();
        try {
        IEnumerator waitBeforeHu = RecordReplay.WaitBeforeHuPresentation?.Invoke();
        if (waitBeforeHu != null) yield return waitBeforeHu;
        Dictionary<string, string> positionToUsername = new Dictionary<string, string>();
        foreach (var kv in recordPlayer_to_info) {
            int uid = kv.Value.userId;
            if (userIdToUsername.TryGetValue(uid, out string username)) {
                positionToUsername[kv.Key] = username;
            } else {
                positionToUsername[kv.Key] = uid.ToString();
            }
        }

        string roomType = ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "").ToLowerInvariant();
        if (string.IsNullOrEmpty(roomType)) {
            roomType = ReadGameTitleString(gameRecord.gameTitle, "rule", "").ToLowerInvariant();
        }
        string huPosition = indexToPosition.ContainsKey(hepaiPlayerIndex) ? indexToPosition[hepaiPlayerIndex] : "self";
        if (playerToScoreAfter != null && playerToScoreAfter.Count > 0) {
            BoardCanvas.Instance.UpdatePlayerScores(playerToScoreAfter, indexToPosition);
        }
        if (IsExchangeSixRecord() && exchangeSixRecordWins != null && exchangeSixRecordWins.Length > 1)
            yield return AnnounceExchangeSixRecordWinners(huClass);
        else
            yield return CoAnnounceRecordHuAndReveal(huClass, huFan, huPosition, hepaiPlayerHand, changshaRon, actualWinningTile);

        MarkPendingRecordCuoheContinue(huPosition, huFan);

        GameSceneUIManager.Instance?.ShowRecordResult(hepaiPlayerIndex, huScore, huFan, huClass, roomType,
            indexToPosition, positionToUsername, hepaiPlayerHand, hepaiPlayerHuapai, hepaiPlayerCombinationMask,
            playerToScoreBefore, playerToScoreAfter, IsSpectating && IsLiveSpectatorMode, baseFu, fuFanList, riichiExtras,
            changshaBirdTiles, actualWinningTile ?? 0, NewChineseRecordSettlementBao);
        } finally {
            EndRecordHuPresentation();
        }
    }

    /// <summary>
    /// 牌谱和牌与国标同一条：先飘字报声，再倒牌/展开明牌等待，然后才出结算面板。
    /// 「和牌动画」只控制面板里番种是否逐条出现，不跳过这一步。
    /// </summary>
    private IEnumerator CoAnnounceRecordHuAndReveal(
        string huClass, string[] huFan, string huPosition, int[] hepaiPlayerHand, ChangshaRonRecord changshaRon = null,
        int? actualWinningTile = null) {
        string roomType = ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "").ToLowerInvariant();
        if (string.IsNullOrEmpty(roomType)) {
            roomType = ReadGameTitleString(gameRecord.gameTitle, "rule", "").ToLowerInvariant();
        }
        string presentationAction = HepaiRevealDirector.ResolveHuPresentationAction(
            roomType, huClass, huFan, GetDetailedConfigSnapshot());
        GameCanvas.Instance.ShowActionDisplay(huPosition, presentationAction);
        SoundManager.Instance.PlayActionSound(huPosition, presentationAction);

        string recordRule = ResolveRecordHepaiRuleKey();
        IEnumerator prepareReveal = RecordReplay.PrepareHuReveal?.Invoke();
        if (prepareReveal != null) {
            yield return prepareReveal;
        }
        bool showCardsExpanded = HepaiRevealDirector.IsRecordShowCardsExpanded(huPosition);
        string discardPos = ResolveRecordRonDiscarderPosition(changshaRon != null ? (int?)changshaRon.Discarder : null);
        int hepaiTile = actualWinningTile ?? (hepaiPlayerHand != null && hepaiPlayerHand.Length > 0
            ? hepaiPlayerHand[hepaiPlayerHand.Length - 1]
            : -1);
        if (RecordReplay.TryHandleCustomHuReveal?.Invoke(huPosition, hepaiPlayerHand) == true) {
            yield return new WaitForSeconds(HepaiRevealTiming.RecordShowCardsPanelDelaySeconds);
            yield break;
        }
        if (RecordReplay.IsForcedOrFlowerWin?.Invoke() == true) {
            yield return new WaitForSeconds(HepaiRevealTiming.RecordShowCardsPanelDelaySeconds);
            yield break;
        }
        bool isRobKongWin = RecordReplay.IsRobKongWin?.Invoke(huClass) == true;
        if (!isRobKongWin && RecordReplay.SkipDefaultRonDiscardSync?.Invoke() != true) {
            if (RecordReplay.OnSyncCustomRonDiscard != null) {
                RecordReplay.OnSyncCustomRonDiscard(discardPos, hepaiTile);
            } else {
                SyncRecordRonDiscardObjectForPresentation(huClass, huFan, discardPos, hepaiTile);
            }
        }
        if (huPosition == "self") {
            RoundEndPresentation.Instance.HideSelfGameplayControl(revealSelfHand: false);
        }
        if (hepaiPlayerHand != null && hepaiPlayerHand.Length > 0) {
            HepaiPresentationRequest request = HepaiRevealDirector.BuildRecordRequest(
                huPosition, huClass, hepaiPlayerHand, huFan, recordRule, showCardsExpanded, hepaiTile, discardPos);
            if (isRobKongWin) request.IsQianggang = true;
            RecordReplay.AdjustRecordHuRequest?.Invoke(request, huClass, hepaiTile);
            if (changshaRon != null) {
                request.HepaiTile = changshaRon.HepaiTile;
                request.RecycleDiscardAfterPresent = changshaRon.RecycleDiscard;
            }
            yield return HepaiRevealDirector.PlayRecord(request);
        } else {
            yield return new WaitForSeconds(RecordReplay.EmptyHandRevealDelaySeconds
                ?? HepaiRevealTiming.RecordShowCardsPanelDelaySeconds);
        }
    }

    /// <summary>
    /// 处理立直麻将回放和牌节点：
    /// tick 格式 ["hu_riichi", hepai_player_index, hu_class, han, fu, yaku[],
    ///            score_changes[], dora_indicators[], ura_dora_indicators[], aka_count, honba, riichi_sticks_collected]
    /// </summary>
    private void HandleHuRiichiReplay(List<string> tick) {
        int hepaiPlayerIndex = ParseTickInt(tick, 1);
        string huClass = tick.Count > 2 ? tick[2] : "hu_self";
        int[] scoreChanges = tick.Count > 6 ? ParseTickScoreChanges(tick, 6) : null;
        if (huClass == "jiuzhongjiupai" || SpecialLiujuCaptions.IsRiichiAbort(huClass)) {
            if (scoreChanges != null) {
                var liujuDeltas = new Dictionary<int, int>();
                MapTickScoreChangesToDeltas(scoreChanges, liujuDeltas);
                ApplyScoreDeltas(liujuDeltas, out _, out Dictionary<int, int> after);
                BoardCanvas.Instance.UpdatePlayerScores(after, indexToPosition);
            }
            TryGetActiveRecordRuleContext(out string roomRule, out _);
            RoundEndPresentation.Instance.PresentLiuju(SpecialLiujuCaptions.Resolve(huClass, roomRule), IsTimedSpectatorLive);
            HideRecordRiichiSticksOnLiuju();
            StartCoroutine(AutoNextActionAfterDelay(2f));
            return;
        }
        int han = tick.Count > 3 ? ParseTickInt(tick, 3) : 0;
        int fu = tick.Count > 4 ? ParseTickInt(tick, 4) : 0;
        string[] yaku = tick.Count > 5 ? ParseHuFanList(tick, 5) : new string[0];
        int[] doraIndicators = tick.Count > 7 ? ParseTickScoreChanges(tick, 7) : null;
        int[] uraDoraIndicators = tick.Count > 8 ? ParseTickScoreChanges(tick, 8) : null;
        int akaCount = tick.Count > 9 ? ParseTickInt(tick, 9) : 0;
        int honba = tick.Count > 10 ? ParseTickInt(tick, 10) : 0;
        int riichiSticksCollected = tick.Count > 11 ? ParseTickInt(tick, 11) : 0;
        ApplyRecordRiichiSettlement(tick);
        string huPosition = indexToPosition.ContainsKey(hepaiPlayerIndex) ? indexToPosition[hepaiPlayerIndex] : "self";
        RecordPlayer huPlayer = recordPlayer_to_info[huPosition];
        string recordRule = ReadGameTitleString(gameRecord.gameTitle, "rule", "riichi").ToLowerInvariant();
        ApplyRecordRonHuToHandState(tick, huClass);
        int[] hepaiPlayerHand = RecordHuHandBuilder.BuildDisplayHandFromTick(
            tick, recordRule, huPlayer.tileList, huClass, lastWinnableTileId, huPlayer.hasRonWinningTile);
        int[] hepaiPlayerHuapai = huPlayer.huapaiList.ToArray();
        int[][] hepaiPlayerCombinationMask = huPlayer.combinationMasks.ToArray();

        var deltas = new Dictionary<int, int>();
        int winnerDelta = 0;
        if (scoreChanges != null && scoreChanges.Length >= RecordPlayerCount) {
            MapTickScoreChangesToDeltas(scoreChanges, deltas);
            if (hepaiPlayerIndex >= 0 && hepaiPlayerIndex < scoreChanges.Length) {
                winnerDelta = scoreChanges[hepaiPlayerIndex];
            }
        }
        // 「xx点」只显示番型收分；本场/场供仍留在下方玩家增减（score_changes）里
        bool isTsumo = huClass == "hu_self";
        bool isDealer = hepaiPlayerIndex == 0;
        string recordSubRule = ReadGameTitleString(gameRecord?.gameTitle, "sub_rule", "").ToLowerInvariant();
        var scoreContext = new Riichi.RiichiHandContext { IsAotenjou = recordSubRule == "riichi/aotenjou" };
        scoreContext.ApplyRuleOptions(GetDetailedConfigSnapshot());
        int huScore = tick.Count > 12 && !string.IsNullOrEmpty(tick[12]) && tick[12] != "null" ? ParseTickInt(tick, 12)
            : scoreContext.IsAotenjou
                ? Riichi.RiichiScoreCalc.CalculateAotenjouTotalScore(han, fu, isDealer, isTsumo,
                    yaku != null && Array.Exists(yaku, y => RiichiFanText.FanValue(recordSubRule, y).Contains("役满")),
                    scoreContext.AotenjouYakumanMode)
                : Riichi.RiichiScoreCalc.ResolveDisplayPoints(han, fu, isDealer, isTsumo, winnerDelta, honba, riichiSticksCollected, yaku, scoreContext.KiriageMangan, scoreContext.KazoeLimit, RecordPlayerCount, scoreContext.SanmaTsumo);
        ApplyScoreDeltas(deltas, out Dictionary<int, int> playerToScoreBefore, out Dictionary<int, int> playerToScoreAfter);

        var extras = new RiichiEndResultExtras {
            KansaiChips = tick.Count > 15 ? ParseTickScoreChanges(tick, 15) : null,
            Han = han,
            Fu = fu,
            AkaCount = akaCount,
            DoraCount = doraIndicators != null ? doraIndicators.Length : 0,
            UraDoraCount = uraDoraIndicators != null ? uraDoraIndicators.Length : 0,
            DoraIndicators = doraIndicators != null ? new List<int>(doraIndicators) : new List<int>(recordRiichiDoraIndicators),
            UraDoraIndicators = uraDoraIndicators != null ? new List<int>(uraDoraIndicators) : new List<int>(),
            Honba = honba,
            RiichiSticksCollected = riichiSticksCollected,
            ScoreChanges = deltas,
        };

        EndResultPanel.Instance?.SetChangshaBirdTiles(null);
        ShowRecordResult(huClass, huScore, yaku, hepaiPlayerIndex, hepaiPlayerHand, hepaiPlayerHuapai,
            hepaiPlayerCombinationMask, playerToScoreBefore, playerToScoreAfter, null, null, extras, null);
        if (recordRiichiTenbousClearedAfterHu) {
            Game3DManager.Instance.ClearAllRiichiTenbous();
        }
    }

    /// <summary>流局时清除 3D 立直棒；本场/供托由牌谱 round.riichi 元数据在切局时刷新 UI。</summary>
    private static void HideRecordRiichiSticksOnLiuju() {
        Game3DManager.Instance.ClearAllRiichiTenbous();
    }

    /// <summary>
    /// 牌谱流局后延迟切换下一局
    /// </summary>
    private System.Collections.IEnumerator GotoNextRoundAfterDelay(float delaySeconds) {
        int scheduledGeneration = _recordPlaybackGeneration;
        yield return new WaitForSeconds(delaySeconds);
        if (scheduledGeneration != _recordPlaybackGeneration) yield break;
        int nextRound = currentRoundIndex + 1;
        if (gameRecord != null &&
            gameRecord.gameRound != null &&
            gameRecord.gameRound.rounds != null) {
            if (gameRecord.gameRound.rounds.ContainsKey(nextRound)) {
                GotoSelectRound(nextRound, false);
            } else {
                FinishRecordMatch();
            }
        }
    }

    /// <summary>
    /// 牌谱和牌结算点击确认后，推进到下一个行动节点（可能是shuhewei或end）
    /// </summary>
    public void AdvanceToNextAction() {
        TryResumeAfterRecordCuoheContinue();
        RestoreRecordSelfHandContainer();
        NextAction();
        DrainClassicalFollowSettlementTicks();
    }

    /// <summary>
    /// 牌谱和牌结算点击确认后，延迟0.1s切换下一局
    /// </summary>
    public void DelayedGotoNextRoundAfterConfirm(float delaySeconds) {
        StartCoroutine(DelayedGotoNextRoundAfterConfirmCoroutine(delaySeconds));
    }

    private System.Collections.IEnumerator DelayedGotoNextRoundAfterConfirmCoroutine(float delaySeconds) {
        int scheduledGeneration = _recordPlaybackGeneration;
        yield return new WaitForSeconds(delaySeconds);
        if (scheduledGeneration != _recordPlaybackGeneration) yield break;
        if (gameRecord == null || gameRecord.gameRound?.rounds == null) yield break;
        int nextRound = currentRoundIndex + 1;
        if (gameRecord.gameRound.rounds.ContainsKey(nextRound)) {
            GotoSelectRound(nextRound, false);
        } else {
            FinishRecordMatch();
        }
    }

    /// <summary>
    /// 流局动画结束后自动推进到下一个行动节点（end），实现自动跳转下一局
    /// </summary>
    private System.Collections.IEnumerator AutoNextActionAfterDelay(float delay) {
        if (IsTimedSpectatorLive) yield break;
        int scheduledGeneration = _recordPlaybackGeneration;
        int scheduledRoundIndex = currentRoundIndex;
        // 本协程从 NextAction 的分支内启动，公共收尾尚未执行 currentNode++。
        int scheduledNodeIndex = currentNode + 1;
        _pendingRecordDelayedAdvanceCount++;
        yield return new WaitForSeconds(delay);

        if (scheduledGeneration != _recordPlaybackGeneration) {
            yield break;
        }
        _pendingRecordDelayedAdvanceCount = Mathf.Max(0, _pendingRecordDelayedAdvanceCount - 1);
        if (gameRecord != null &&
            currentRoundIndex == scheduledRoundIndex &&
            currentNode == scheduledNodeIndex &&
            gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData) &&
            roundData.actionTicks != null &&
            currentNode < roundData.actionTicks.Count) {
            NextAction();
        }
    }

    // 长沙杠后多张补牌会连续写入 c tick；同一批全部打完才轮到下一家。
    private bool ContinuesChangshaRecordDiscards(int node) {
        if (ReadGameTitleString(gameRecord.gameTitle, "rule", "") != "changsha"
            || !gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round round)
            || node < 0 || node + 1 >= round.actionTicks.Count) return false;
        var tick = round.actionTicks[node];
        var next = round.actionTicks[node + 1];
        return tick.Count >= 3 && tick[0] == "c" && ParseTickBool(tick, 2)
            && next.Count >= 3 && next[0] == "c" && ParseTickBool(next, 2);
    }

    private int NextRecordPlayerAfterCut(int playerIndex, int node, HashSet<int> huPlayers = null) {
        return ContinuesChangshaRecordDiscards(node) ? playerIndex : NextRecordPlayerIndex(playerIndex, huPlayers);
    }

    private int RemoveTileForCut(List<int> tileList, int tileId, bool isMoqie) {
        if (tileList.Count == 0) return 0;
        if (isMoqie) {
            int lastIndex = tileList.Count - 1;
            if (tileList[lastIndex] == tileId) {
                tileList.RemoveAt(lastIndex);
                return lastIndex;
            }
        }
        int index = tileList.IndexOf(tileId);
        if (index < 0) {
            return 0;
        }
        tileList.RemoveAt(index);
        return index;
    }

    private void RemoveOneTile(List<int> tileList, int tileId) {
        int index = tileList.IndexOf(tileId);
        if (index >= 0) {
            tileList.RemoveAt(index);
        }
    }

    /// <summary>
    /// 从牌河认走被吃/碰/明杠的弃牌。对齐服务端 pop(-1) 与对局端 RemoveClaimedDiscardFromRiver：
    /// 优先删末张，否则 LastIndexOf（勿用 IndexOf，同牌面多张时会误删早期弃牌）。
    /// 同步剔除同序的 discardIsMoqie / discardRiichiFlags。
    /// </summary>
    private void RemoveClaimedDiscardFromRecordRiver(RecordPlayer dpRecord, int claimedTile, bool capturePendingRiichiHorizontal) {
        if (dpRecord?.discardTiles == null || dpRecord.discardTiles.Count == 0) {
            return;
        }

        int lastIdx = dpRecord.discardTiles.Count - 1;
        int idx;
        if (claimedTile >= 10 && dpRecord.discardTiles[lastIdx] == claimedTile) {
            idx = lastIdx;
        } else if (claimedTile >= 10) {
            idx = dpRecord.discardTiles.LastIndexOf(claimedTile);
            if (idx < 0) {
                idx = lastIdx;
            }
        } else {
            idx = lastIdx;
        }

        dpRecord.discardTiles.RemoveAt(idx);
        if (dpRecord.discardIsMoqie != null && idx < dpRecord.discardIsMoqie.Count) {
            dpRecord.discardIsMoqie.RemoveAt(idx);
        }
        if (dpRecord.discardRiichiFlags != null && idx < dpRecord.discardRiichiFlags.Count) {
            bool stolenHorizontal = dpRecord.discardRiichiFlags[idx];
            dpRecord.discardRiichiFlags.RemoveAt(idx);
            if (capturePendingRiichiHorizontal && stolenHorizontal) {
                dpRecord.pendingRiichiHorizontal = true;
            }
        }
    }

    private void RemoveTileForBuhua(List<int> tileList, int tileId, bool isMoBuhua) {
        if (tileList.Count == 0) return;
        if (isMoBuhua && tileList[tileList.Count - 1] == tileId) {
            tileList.RemoveAt(tileList.Count - 1);
            return;
        }
        RemoveOneTile(tileList, tileId);
    }

    private static void ApplyRecordAngangHandCardRemoval(List<int> removedTiles, bool isMoGang) {
        if (removedTiles == null || removedTiles.Count == 0) return;
        if (isMoGang) {
            GameCanvas.Instance.ChangeHandCards("RemoveGetCard", removedTiles[0], null, null);
            if (removedTiles.Count > 1) {
                GameCanvas.Instance.ChangeHandCards(
                    "RemoveCombinationCard", 0, removedTiles.Skip(1).ToArray(), null);
            }
        } else {
            GameCanvas.Instance.ChangeHandCards("RemoveCombinationCard", 0, removedTiles.ToArray(), null);
        }
    }

    private RuleManifest RecordManifest() {
        if (gameRecord?.gameTitle == null) return null;
        string rule = ReadGameTitleString(gameRecord.gameTitle, "rule", "");
        string subRule = ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "");
        return RuleRegistry.Resolve(rule, subRule);
    }

    private bool IsHongqueRecord() {
        return RecordManifest()?.RecordKongHasMeldIndex == true;
    }

    private int[] BuildJiagangMask(RecordPlayer recordPlayer, int jiagangTile, int actualJiaTile, IReadOnlyList<string> tick) {
        if (IsHongqueRecord()) {
            if ((tick.Count != 4 && tick.Count != 5) || !int.TryParse(tick[3], out int meldIndex))
                throw new System.InvalidOperationException("虹雀牌谱缺少杠牌目标组，请先运行一次性牌谱迁移脚本。");
            return HongqueDisplayOrder.ExtendRecordedMeld(recordPlayer.combinationMasks,
                recordPlayer.combinationTiles, meldIndex, HongqueReplayKong.AddedTiles(tick));
        }
        string kCombo = GameRecordMeldCodec.BuildCombinationKey('k', jiagangTile);
        int idx = GameRecordMeldCodec.FindCombinationIndex(recordPlayer.combinationTiles, kCombo);
        if (idx >= 0) {
            recordPlayer.combinationTiles[idx] = GameRecordMeldCodec.BuildCombinationKey('g', jiagangTile);
            List<int> updatedMask = new List<int>(recordPlayer.combinationMasks[idx]);
            for (int j = 0; j < updatedMask.Count; j++) {
                if (updatedMask[j] == 1) {
                    updatedMask.Insert(j, actualJiaTile);
                    updatedMask.Insert(j, 3);
                    break;
                }
            }
            recordPlayer.combinationMasks[idx] = updatedMask.ToArray();
            return recordPlayer.combinationMasks[idx];
        }
        int[] fallbackMask = new int[] { 0, jiagangTile, 3, actualJiaTile, 1, jiagangTile, 0, jiagangTile };
        recordPlayer.combinationTiles.Add($"g{jiagangTile}");
        recordPlayer.combinationMasks.Add(fallbackMask);
        return fallbackMask;
    }

    private string GetRelativePosition(int selfIndex, int otherIndex) {
        return TableMirror.RelativeSeat(selfIndex, otherIndex, RecordPlayerCount);
    }

    private bool turnButtonsDirty;
    private bool roundButtonsDirty;

    private void BuildTurnIndex() {
        xunmuToNode.Clear();
        xunmuNodeList.Clear();
        turnButtonsDirty = true;

        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData) || roundData.actionTicks == null) {
            recordXunmuItemContainer.gameObject.SetActive(false);
            return;
        }

        int simulateCurrentPlayerIndex = roundData.startPlayerIndex;
        int simulateLastDiscardPlayerIndex = -1;
        var huPlayers = new HashSet<int>();
        int xunmu = 0;
        int selectedIndex = selectedPlayerIndex;

        // 固定将 node=0 作为第0巡
        xunmuToNode[0] = 0;
        xunmuNodeList.Add(0);

        for (int node = 0; node < roundData.actionTicks.Count; node++) {
            List<string> tick = roundData.actionTicks[node];
            if (tick == null || tick.Count == 0) continue;
            string action = tick[0];

            if (action == "reset") {
                simulateCurrentPlayerIndex = ParseTickInt(tick, 1);
                continue;
            }
            if (action == "bh" || action == "bd" || action == "nuki" || action == "nd") {
                simulateCurrentPlayerIndex = GameRecordJsonDecoder.ResolveRecordActingPlayerIndex(
                    tick, action, simulateCurrentPlayerIndex);
                continue;
            }

            if (action == "d") {
                simulateCurrentPlayerIndex = ResolveRecordActingPlayerIndex(tick, action,
                    simulateCurrentPlayerIndex, simulateLastDiscardPlayerIndex);
            }
            if (action == "c") {
                simulateLastDiscardPlayerIndex = simulateCurrentPlayerIndex;
                if (simulateCurrentPlayerIndex == selectedIndex && node > 0 && !ContinuesChangshaRecordDiscards(node - 1)) {
                    xunmu++;
                    xunmuToNode[xunmu] = node;
                    xunmuNodeList.Add(node);
                }
                simulateCurrentPlayerIndex = NextRecordPlayerAfterCut(simulateCurrentPlayerIndex, node, huPlayers);
            } else if (action == "cl" || action == "cm" || action == "cr" || action == "p" || action == "g") {
                simulateCurrentPlayerIndex = ParseTickInt(tick, 2);
            } else if (IsRecordHuClass(action)) {
                int winner = ParseTickInt(tick, 1);
                if (IsBloodBattleRecord()) huPlayers.Add(winner);
                simulateCurrentPlayerIndex = RecordTurnAfterWin(winner, simulateCurrentPlayerIndex, huPlayers);
            }
        }

        if (xunmuScrollView.gameObject.activeSelf) EnsureTurnButtons();
    }

    private void EnsureTurnButtons() {
        if (!turnButtonsDirty) return;
        turnButtonsDirty = false;
        ClearTransformChildren(recordXunmuItemContainer);
        for (int i = 0; i < xunmuNodeList.Count; i++) {
            int xunmuIndex = i;
            int targetNode = xunmuNodeList[i];
            GameObject itemObj = Instantiate(recordNodeItemPrefab, recordXunmuItemContainer);
            RecordNodeItem item = itemObj.GetComponent<RecordNodeItem>();
            if (item != null) {
                item.Initialize(xunmuIndex, targetNode);
            }
        }
        recordXunmuItemContainer.gameObject.SetActive(xunmuNodeList.Count > 0);
    }

    private void InvalidateRoundButtons() {
        roundButtonsDirty = true;
        if (roundScrollView.gameObject.activeSelf) EnsureRoundButtons();
    }

    private void EnsureRoundButtons() {
        if (!roundButtonsDirty) return;
        roundButtonsDirty = false;
        ClearTransformChildren(recordRoundItemContainer);
        if (_roundsListForInspector == null || _roundsListForInspector.Count == 0) {
            recordRoundItemContainer.gameObject.SetActive(false);
            return;
        }
        string rule = gameRecord.gameTitle["rule"].ToString().Trim().Trim('"').ToLowerInvariant();
        if (recordRoundItemPrefab == null) {
            Debug.LogError("BuildRoundNodeItems: recordRoundItemPrefab 未分配，无法创建局数按钮。");
            return;
        }

        foreach (Round round in _roundsListForInspector) {
            int honba = 0;
            if (rule == "riichi" && round.riichi != null) {
                honba = round.riichi.honba;
            }
            GameObject itemObj = Instantiate(recordRoundItemPrefab, recordRoundItemContainer);
            RecordRoundItem item = itemObj.GetComponent<RecordRoundItem>();
            if (item != null) {
                string roundRule = rule == "guobiao"
                    ? (ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "") == "guobiao/sanma" ? "guobiao/sanma" : "guobiao/standard") : rule;
                item.Initialize(roundRule, round.roundIndex, round.currentRound, honba);
            }
        }
        recordRoundItemContainer.gameObject.SetActive(true);
    }

    private bool IsRecordSilentTick(List<string> tick) {
        if (tick == null || tick.Count == 0) return true;
        string action = tick[0];
        return action == "reset" || action == "ask_hand" || action == "ask_other"
            || (RecordReplay.IsSilentTick?.Invoke(tick) ?? RecordReplay.SilentActions.Contains(action));
    }

    private void ApplyRecordSilentTick(List<string> tick) {
        if (tick == null || tick.Count == 0) return;
        tick = NormalizeRecordRuleTick(tick);
        if (ApplyRecordRuleActionBeforeMutation(tick)) {
            RecordReplay.AfterSilentMutation?.Invoke(tick);
            return;
        }
        if (tick[0] == "reset") currentPlayerIndex = ParseTickInt(tick, 1);
    }

    private void ShowRecordedSeatEvent(IReadOnlyList<string> tick, string rule, string eventName, string action) {
        if (tick.Count >= 3 && tick[0] == rule && tick[1] == eventName
            && int.TryParse(tick[2], out int actor) && indexToPosition.TryGetValue(actor, out var seat))
            GameCanvas.Instance?.ShowActionDisplay(seat, action, rule);
    }

    private void ConsumeRecordSilentTicks(Round roundData) {
        if (roundData?.actionTicks == null) return;
        while (currentNode < roundData.actionTicks.Count && IsRecordSilentTick(roundData.actionTicks[currentNode])) {
            ApplyRecordSilentTick(roundData.actionTicks[currentNode]);
            // 声明仍不占独立操作步；仅顺序播放报声，GotoAction 的状态重建保持静音。
            RecordReplay.AnnounceAfterSilentAction?.Invoke(roundData.actionTicks[currentNode]);
            currentNode++;
        }
    }

    private void ConsumeDuocaiTrailingSnapshots(Round roundData) {
        if(RecordRuleManifest?.RuleId!="duocai"||roundData?.actionTicks==null)return;
        while(currentNode<roundData.actionTicks.Count) {
            var tick=roundData.actionTicks[currentNode];
            bool snapshot=tick?.Count>1&&tick[0]=="duocai"&&(tick[1]=="state"||tick[1]=="waits");
            bool ask=tick?.Count>0&&(tick[0]=="ask_hand"||tick[0]=="ask_other");
            if(!snapshot&&!ask)break;
            ApplyRecordSilentTick(tick);currentNode++;
        }
    }

    private int FindPreviousUserStepNode(int node) {
        if (node <= 0) return Mathf.Max(FirstSichuanOpeningNode, node - 1);
        if (!gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round roundData) || roundData.actionTicks == null) {
            return Mathf.Max(0, node - 1);
        }
        int lastVisible = -1;
        for (int i = node - 1; i >= 0; i--) {
            if (!IsRecordSilentTick(roundData.actionTicks[i])) {
                lastVisible = i;
                break;
            }
        }
        if (lastVisible < 0) return 0;
        int start = lastVisible;
        while (start > 0 && IsRecordSilentTick(roundData.actionTicks[start - 1])) {
            start--;
        }
        return start;
    }

    /// <summary>
    /// 从牌谱构建带 score_history 的玩家数据并刷新计分表。按局顺序汇总四家 score_history（格式如 "+24","-8","0"），original_player_index 为 0～3。
    /// </summary>
    public void RefreshRecordScoreTable() {
        if (gameRecord?.gameRound?.rounds == null || ScoreHistoryPanel.Instance == null) return;
        string rule = ReadGameTitleString(gameRecord.gameTitle, "rule", "").ToLowerInvariant();
        int p0Id = ReadGameTitleInt(gameRecord.gameTitle, "p0_uid", 0);
        int p1Id = ReadGameTitleInt(gameRecord.gameTitle, "p1_uid", 0);
        int p2Id = ReadGameTitleInt(gameRecord.gameTitle, "p2_uid", 0);
        int p3Id = ReadGameTitleInt(gameRecord.gameTitle, "p3_uid", 0);
        string name0 = userIdToUsername.TryGetValue(p0Id, out string n0) ? n0 : p0Id.ToString();
        string name1 = userIdToUsername.TryGetValue(p1Id, out string n1) ? n1 : p1Id.ToString();
        string name2 = userIdToUsername.TryGetValue(p2Id, out string n2) ? n2 : p2Id.ToString();
        string name3 = userIdToUsername.TryGetValue(p3Id, out string n3) ? n3 : p3Id.ToString();
        var hist0 = new List<string>();
        var hist1 = new List<string>();
        var hist2 = new List<string>();
        var hist3 = new List<string>();
        // 每行对应的局号(current_round)，与日麻/国标对齐：连庄或错和会出现同一局号多行
        var roundNumberHistory = new List<int>();
        var recordRoundIndices = new List<int>();
        // 每次结算一行展开（国标同局多次错和各占一行），分值、局号、主番快照严格对齐
        var rows = ScoreHistoryRecordSettlementExtractor.ExtractScoreRows(gameRecord, includeUnsettledRounds: true);
        var settlements = new List<RoundSettlementSnapshot>();
        foreach (var row in rows) {
            int[] sc = row.scoreChangesByOriginal;
            hist0.Add(sc == null ? "" : FormatScoreChange(sc.Length > 0 ? sc[0] : 0));
            hist1.Add(sc == null ? "" : FormatScoreChange(sc.Length > 1 ? sc[1] : 0));
            hist2.Add(sc == null ? "" : FormatScoreChange(sc.Length > 2 ? sc[2] : 0));
            hist3.Add(sc == null ? "" : FormatScoreChange(sc.Length > 3 ? sc[3] : 0));
            roundNumberHistory.Add(row.roundNumber > 0 ? row.roundNumber : roundNumberHistory.Count + 1);
            recordRoundIndices.Add(row.roundIndex);
            settlements.Add(row.snapshot);
        }
        int[] startingScores = GetRecordStartingScoresByOriginal();
        var player_to_info = new Dictionary<string, PlayerInfoClass> {
            { "self", new PlayerInfoClass { original_player_index = 0, username = name0, score = AbsoluteScoreFromHistory(startingScores, 0, hist0), score_history = hist0, round_number_history = new List<int>(roundNumberHistory) } },
            { "right", new PlayerInfoClass { original_player_index = 1, username = name1, score = AbsoluteScoreFromHistory(startingScores, 1, hist1), score_history = hist1, round_number_history = new List<int>(roundNumberHistory) } },
            { "top", new PlayerInfoClass { original_player_index = 2, username = name2, score = AbsoluteScoreFromHistory(startingScores, 2, hist2), score_history = hist2, round_number_history = new List<int>(roundNumberHistory) } },
            { "left", new PlayerInfoClass { original_player_index = 3, username = name3, score = AbsoluteScoreFromHistory(startingScores, 3, hist3), score_history = hist3, round_number_history = new List<int>(roundNumberHistory) } }
        };
        // 牌谱只展示真实记录的局，不根据预定赛程补空局（虹雀 max_round 本身就是局数）。
        if (RecordPlayerCount == 3) {
            player_to_info.Remove("left");
        }
        string subRule = ReadGameTitleString(gameRecord.gameTitle, "sub_rule", "");
        ScoreHistoryPanel.Instance.UpdateScoreRecord(rule, player_to_info, settlements,
            subRuleFallback: subRule, recordRoundIndices: recordRoundIndices);
    }

    /// <summary>刷新计分板失败不得打断 currentNode++，否则同一条和牌会循环播放。</summary>
    private void TryRefreshRecordScoreTable() {
        try {
            GameSceneUIManager.Instance?.UpdateScoreRecord();
        } catch (Exception e) {
            Debug.LogError($"牌谱刷新计分板失败: {e}");
        }
    }

    private static int AbsoluteScoreFromHistory(int[] startingScores, int originalIndex, List<string> history) {
        int start = (startingScores != null && originalIndex >= 0 && originalIndex < startingScores.Length)
            ? startingScores[originalIndex]
            : 0;
        if (history == null) return start;
        int sum = 0;
        for (int i = 0; i < history.Count; i++) {
            string entry = history[i];
            if (string.IsNullOrEmpty(entry)) continue;
            if (entry.StartsWith("+") || entry.StartsWith("-")) {
                if (int.TryParse(entry.Substring(1), out int abs)) {
                    sum += entry.StartsWith("-") ? -abs : abs;
                }
            } else if (int.TryParse(entry, out int plain)) {
                sum += plain;
            }
        }
        return start + sum;
    }

    private static string FormatScoreChange(int delta) {
        if (delta > 0) return "+" + delta;
        if (delta < 0) return delta.ToString();
        return "0";
    }

    // ---- IRecordReplayContext 与统一生命周期调度 ----

    GameRecord IRecordReplayContext.Record => gameRecord;
    int IRecordReplayContext.CurrentRoundIndex => currentRoundIndex;
    int IRecordReplayContext.CurrentNode => currentNode;
    string IRecordReplayContext.RuleId => ReadGameTitleString(gameRecord?.gameTitle, "rule", "");
    string IRecordReplayContext.SubRule => ReadGameTitleString(gameRecord?.gameTitle, "sub_rule", "");
    bool IRecordReplayContext.IsSpectating => IsSpectating;
    int IRecordReplayContext.SelectedPlayerIndex => selectedPlayerIndex;
    int IRecordReplayContext.SelectedPlayerOriginalIndex => selectedPlayerOriginalIndex;
    IReadOnlyDictionary<int, string> IRecordReplayContext.IndexToPosition => indexToPosition;
    IReadOnlyList<int> IRecordReplayContext.CurrentWallTiles => currentTilesList;
    IReadOnlyList<int> IRecordReplayContext.CurrentWallOriginalIndices => currentOriginalIndices;
    int IRecordReplayContext.DeadWallCount { get => recordDeadWallCount; set => recordDeadWallCount = value; }
    string IRecordReplayContext.DeadWallMode { get => recordDeadWallMode; set => recordDeadWallMode = value; }

    int IRecordReplayContext.ReadTitleInt(string key, int fallback) => ReadGameTitleInt(gameRecord?.gameTitle, key, fallback);
    string IRecordReplayContext.ReadTitleString(string key, string fallback) => ReadGameTitleString(gameRecord?.gameTitle, key, fallback);
    bool IRecordReplayContext.ReadTitleBool(string key, bool fallback) => ReadGameTitleBool(gameRecord?.gameTitle, key, fallback);
    int IRecordReplayContext.ReadRoundInt(string key, int fallback) {
        if (gameRecord?.gameRound?.rounds != null && gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round r) && r != null) {
            if (key == "dealer_index") return r.dealerIndex;
            if (key == "round_index") return r.roundIndex;
        }
        return fallback;
    }
    string IRecordReplayContext.ReadRoundString(string key, string fallback) {
        if (gameRecord?.gameRound?.rounds != null && gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round r) && r != null) {
            if (key == "duplicate_wall_layout") return r.duplicateWallLayout ?? fallback;
        }
        return fallback;
    }
    bool IRecordReplayContext.TryGetCurrentRound(out Round round) {
        round = null;
        return gameRecord?.gameRound?.rounds != null && gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out round);
    }
    bool IRecordReplayContext.TryConsumeWallFront(out int tileId) {
        tileId = 0;
        if (currentTilesList == null || currentTilesList.Count == 0) return false;
        tileId = currentTilesList[0];
        currentTilesList.RemoveAt(0);
        if (currentOriginalIndices != null && currentOriginalIndices.Count > 0) currentOriginalIndices.RemoveAt(0);
        consumedFromFront++;
        return true;
    }
    bool IRecordReplayContext.TryConsumeWallTail(out int tileId) {
        tileId = 0;
        if (currentTilesList == null || currentTilesList.Count == 0) return false;
        int last = currentTilesList.Count - 1;
        tileId = currentTilesList[last];
        if (currentOriginalIndices != null && last < currentOriginalIndices.Count) {
            consumedBackIndices.Add(currentOriginalIndices[last]);
            currentOriginalIndices.RemoveAt(last);
        }
        currentTilesList.RemoveAt(last);
        return true;
    }
    void IRecordReplayContext.SetPlayerTag(int playerIndex, string tag) {
        if (indexToPosition != null && indexToPosition.TryGetValue(playerIndex, out string pos))
            GameCanvas.Instance?.GetPlayerPanel(pos)?.SetPlayerVariable(GamePlayerPanel.VariableDeclaredReady, tag);
    }
    void IRecordReplayContext.RemovePlayerTag(int playerIndex, string tag) {
        if (indexToPosition != null && indexToPosition.TryGetValue(playerIndex, out string pos))
            GameCanvas.Instance?.GetPlayerPanel(pos)?.SetPlayerVariable(GamePlayerPanel.VariableDeclaredReady, null);
    }
    void IRecordReplayContext.SetPlayerVariable(int playerIndex, string key, string value) {
        if (indexToPosition != null && indexToPosition.TryGetValue(playerIndex, out string pos))
            GameCanvas.Instance?.GetPlayerPanel(pos)?.SetPlayerVariable(key, value);
    }

    private void OnEnable() {
        OnTileListViewEnabled();
    }

    private void LateUpdate() {
        OnInfoLateTick();
    }

    private void OnDisable() {
        OnTileListViewDisabled();
    }

    private void OnDestroy() {
        DisposeActiveReplayHandler();
    }
}
