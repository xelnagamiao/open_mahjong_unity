using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public partial class BoardCanvas : MonoBehaviour {
    [Header("游戏中心盘信息")]
    [SerializeField] private TMP_Text remiansTilesText;      // 剩余牌数文本
    [SerializeField] private TMP_Text CurrentRoundText;      // 当前回合文本

    [Header("玩家信息")]
    [SerializeField] private TMP_Text player_self_score;       // 玩家分数文本
    [SerializeField] private TMP_Text player_self_index;       // 玩家索引文本
    [SerializeField] private Image player_self_current_image;    // 玩家回合标记

    [SerializeField] private TMP_Text player_left_score;         // 玩家分数文本
    [SerializeField] private TMP_Text player_left_index;         // 玩家索引文本
    [SerializeField] private Image player_left_current_image;      // 玩家回合标记

    [SerializeField] private TMP_Text player_top_score;          // 玩家分数文本
    [SerializeField] private TMP_Text player_top_index;          // 玩家索引文本
    [SerializeField] private Image player_top_current_image;       // 玩家回合标记

    [SerializeField] private TMP_Text player_right_score;        // 玩家分数文本
    [SerializeField] private TMP_Text player_right_index;        // 玩家索引文本
    [SerializeField] private Image player_right_current_image;     // 玩家回合标记

    private Dictionary<int, string> PositionToChineseCharacter = new Dictionary<int, string>(){
        {0, "东"},
        {1, "南"},
        {2, "西"},
        {3, "北"}
    };

    public static BoardCanvas Instance { get; private set; }
    public bool HasDealerState { get; private set; }
    public string DealerPosition { get; private set; }
    private Dictionary<TMP_Text, string> originalScores = new Dictionary<TMP_Text, string>(); // 运行时临时还原用（每次展示前由 baseline 复制）

    // 基准分数（永远保存“真实分数”，不允许被分差文本污染）
    private readonly Dictionary<TMP_Text, string> baselineScores = new Dictionary<TMP_Text, string>();

    private bool isShowingScoreDifference = false;

    private void Awake(){
        if (Instance != null && Instance != this){
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void OnEnable() {
        ConfigManager.OnLanguageChanged += RefreshSeatWindLabels;
        RefreshSeatWindLabels();
    }

    private void OnDisable() {
        ConfigManager.OnLanguageChanged -= RefreshSeatWindLabels;
    }

    private void RefreshSeatWindLabels() {
        RefreshSeatWindLabel(player_self_index);
        RefreshSeatWindLabel(player_left_index);
        RefreshSeatWindLabel(player_top_index);
        RefreshSeatWindLabel(player_right_index);
    }

    private static void RefreshSeatWindLabel(TMP_Text label) {
        if (!label) return;
        var binding = label.GetComponent<LocalizedPlatformLabel>();
        SetSeatWindLabel(label, binding && !string.IsNullOrEmpty(binding.Source) ? binding.Source : label.text);
    }

    private static void SetSeatWindLabel(TMP_Text label, string wind) {
        if (!label) return;
        string key = TableText.SeatWindKey(wind);
        TableText.Set(label, key);
        var binding = label.GetComponent<LocalizedPlatformLabel>();
        // This presenter owns only the four compact badges. Keep their source keys for dealer detection.
        binding.followSourceChanges = false;
        binding.enabled = false;
        int index = key == "table.wind.east" ? 0 : key == "table.wind.south" ? 1
            : key == "table.wind.west" ? 2 : key == "table.wind.north" ? 3 : -1;
        string initials = (ConfigManager.CurrentLanguage == AppLanguage.French || ConfigManager.CurrentLanguage == AppLanguage.Spanish) ? "ESON"
            : ConfigManager.CurrentLanguage == AppLanguage.German ? "OSWN"
            : ConfigManager.CurrentLanguage == AppLanguage.Russian ? "ВЮЗС" : null;
        if (index >= 0 && initials != null) label.text = initials[index].ToString();
    }

    private string SeatWindText(int playerIndex) {
        // 方位由服务器座位决定；川麻换庄不改变东南西北身份。
        return PositionToChineseCharacter.TryGetValue(playerIndex, out string text) ? text : "?";
    }

    private void SetDealerSeat(int? dealerIndex, Dictionary<int, string> indexToPosition, string roomRule = null) {
        HasDealerState = indexToPosition != null;
        // 只有庄家固定为逻辑东位的旧国标/日麻快照可省略庄位；川麻等规则不得猜测。
        if (!dealerIndex.HasValue && (roomRule == "guobiao" || roomRule == "riichi")) dealerIndex = 0;
        DealerPosition = dealerIndex.HasValue && indexToPosition != null && indexToPosition.TryGetValue(dealerIndex.Value, out string position)
            ? position : null;
    }

    public void InitializeBoardInfo(GameInfo gameInfo,Dictionary<int, string> indexToPosition){
        SetDealerSeat(gameInfo.dealer_index, indexToPosition, gameInfo.room_rule);
        BigHuPoints = gameInfo.exchange_six_info?["big_hu_points"]?.ToObject<int[]>();
        // 换位/新局会关掉黄条但不清缓存；同座首行动会因 shownCurrentPlayer 早退导致指示不亮
        CoroutineManager.Instance?.StopNamed(CoroutineKeys.BoardCurrentFlash);
        shownCurrentPlayer = null;

        // 初始化玩家信息
        // 设置玩家位置、分数、索引(东南西北)、回合标记
        foreach (var player in gameInfo.players_info){
            if (!indexToPosition.TryGetValue(player.player_index, out string position)) continue;
            string wind = SeatWindText(player.player_index);
            if (position == "self"){ // 通过player_index确定玩家位置
                player_self_score.text = FormatBoardScore(player.score, player.player_index); // 设置玩家分数
                SetSeatWindLabel(player_self_index, wind);
                player_self_current_image.gameObject.SetActive(false); // 设置玩家回合标记
            } else if (position == "left"){
                player_left_score.text = FormatBoardScore(player.score, player.player_index);
                SetSeatWindLabel(player_left_index, wind);
                player_left_current_image.gameObject.SetActive(false);
            } else if (position == "top"){
                player_top_score.text = FormatBoardScore(player.score, player.player_index);
                SetSeatWindLabel(player_top_index, wind);
                player_top_current_image.gameObject.SetActive(false);
            } else if (position == "right"){
                player_right_score.text = FormatBoardScore(player.score, player.player_index);
                SetSeatWindLabel(player_right_index, wind);
                player_right_current_image.gameObject.SetActive(false);
            }
        }
        ApplyOccupiedSeatClusters(indexToPosition);

        // 设置剩余牌数
        TableText.Set(remiansTilesText, $"余:{gameInfo.tile_count}");

        // 所有规则统一经过 RoundTextDictionary；新增规则只登记一处局名映射，
        // 中心盘不再维护一份容易漏项的规则分支。
        TableText.Set(CurrentRoundText, RoundTextDictionary.GetRoundName(
            string.IsNullOrEmpty(gameInfo.sub_rule) ? gameInfo.room_rule : gameInfo.sub_rule,
            gameInfo.current_round));
    }

    // 从牌谱记录初始化中心盘信息
    public void InitializeBoardInfoFromRecord(
        List<GameRecordManager.RecordPlayer> recordPlayerList,
        Dictionary<int, string> indexToPosition,
        Dictionary<int, int> userIdToScore,
        string roomType,
        int currentRound,
        int remainTiles,
        string subRule = null,
        int? dealerIndex = null
    ) {
        SetDealerSeat(dealerIndex, indexToPosition, roomType);
        BigHuPoints = null;
        CoroutineManager.Instance?.StopNamed(CoroutineKeys.BoardCurrentFlash);
        shownCurrentPlayer = null;

        foreach (var recordPlayer in recordPlayerList) {
            if (!indexToPosition.TryGetValue(recordPlayer.playerIndex, out string position)) {
                continue;
            }

            int score = 0;
            if (userIdToScore != null && userIdToScore.TryGetValue(recordPlayer.userId, out int parsedScore)) {
                score = parsedScore;
            }
            string playerIndexText = SeatWindText(recordPlayer.playerIndex);

            if (position == "self") {
                player_self_score.text = score.ToString();
                SetSeatWindLabel(player_self_index, playerIndexText);
                player_self_current_image.gameObject.SetActive(false);
            } else if (position == "left") {
                player_left_score.text = score.ToString();
                SetSeatWindLabel(player_left_index, playerIndexText);
                player_left_current_image.gameObject.SetActive(false);
            } else if (position == "top") {
                player_top_score.text = score.ToString();
                SetSeatWindLabel(player_top_index, playerIndexText);
                player_top_current_image.gameObject.SetActive(false);
            } else if (position == "right") {
                player_right_score.text = score.ToString();
                SetSeatWindLabel(player_right_index, playerIndexText);
                player_right_current_image.gameObject.SetActive(false);
            }
        }

        TableText.Set(remiansTilesText, $"余:{Mathf.Max(remainTiles, 0)}");

        TableText.Set(CurrentRoundText, RoundTextDictionary.GetRoundName(string.IsNullOrEmpty(subRule) ? roomType : subRule, currentRound));

        baselineScores[player_self_score] = player_self_score.text;
        baselineScores[player_left_score] = player_left_score.text;
        baselineScores[player_top_score] = player_top_score.text;
        baselineScores[player_right_score] = player_right_score.text;
        ApplyOccupiedSeatClusters(indexToPosition);
    }

    // 显示玩家分数分差
    public void ShowScoreDifference() {
        RestoreBaselineScores();
        CoroutineManager.Ensure();
        CoroutineManager.Instance?.RunNamed(
            CoroutineKeys.BoardScoreDifference,
            ShowScoreDifferenceCoroutine(),
            restartIfRunning: true
        );
    }

    private IEnumerator ShowScoreDifferenceCoroutine() {
        isShowingScoreDifference = true;

        // 1) 确保 baseline 已初始化（只在“正常分数显示状态”下更新）
        EnsureBaselineScores();

        // 2) 复制 baseline 到 originalScores（本次展示结束后用于恢复）
        originalScores.Clear();
        originalScores[player_self_score] = baselineScores[player_self_score];
        originalScores[player_left_score] = baselineScores[player_left_score];
        originalScores[player_top_score] = baselineScores[player_top_score];
        originalScores[player_right_score] = baselineScores[player_right_score];

        // 3) 基于 baseline 解析分数（避免解析到彩色标签/分差文本）
        int selfScore = ParseScore(originalScores[player_self_score]);
        int leftScore = ParseScore(originalScores[player_left_score]);
        int topScore = ParseScore(originalScores[player_top_score]);
        int rightScore = ParseScore(originalScores[player_right_score]);
        // 计算分差（玩家分数 - 其他玩家分数；负值表示落后）
        int leftDiff = selfScore - leftScore;
        int topDiff = selfScore - topScore;
        int rightDiff = selfScore - rightScore;
        // 显示分差（玩家自己的分数显示为原始分数，其他位置显示分差）
        player_self_score.text = originalScores[player_self_score];
        player_left_score.text = FormatScoreDifference(leftDiff);
        player_top_score.text = FormatScoreDifference(topDiff);
        player_right_score.text = FormatScoreDifference(rightDiff);
        // 等待3秒
        yield return new WaitForSeconds(2f);
        // 恢复基准分数文本
        RestoreBaselineScores();
        isShowingScoreDifference = false;
    }

    private void EnsureBaselineScores()
    {
        // 如果 baseline 为空，直接用当前文本初始化（此时应当是“真实分数”）
        if (!baselineScores.ContainsKey(player_self_score)) baselineScores[player_self_score] = player_self_score.text;
        if (!baselineScores.ContainsKey(player_left_score)) baselineScores[player_left_score] = player_left_score.text;
        if (!baselineScores.ContainsKey(player_top_score)) baselineScores[player_top_score] = player_top_score.text;
        if (!baselineScores.ContainsKey(player_right_score)) baselineScores[player_right_score] = player_right_score.text;

        // 如果当前不在展示分差，则允许刷新 baseline（例如服务器更新了分数）
        if (!isShowingScoreDifference)
        {
            baselineScores[player_self_score] = player_self_score.text;
            baselineScores[player_left_score] = player_left_score.text;
            baselineScores[player_top_score] = player_top_score.text;
            baselineScores[player_right_score] = player_right_score.text;
        }
    }

    private void RestoreBaselineScores()
    {
        // 如果 baseline 未初始化就先初始化
        EnsureBaselineScores();

        player_self_score.text = baselineScores[player_self_score];
        player_left_score.text = baselineScores[player_left_score];
        player_top_score.text = baselineScores[player_top_score];
        player_right_score.text = baselineScores[player_right_score];
    }

    // 解析分数文本（处理可能的非数字字符）
    public int[] BigHuPoints { get; set; }

    private string FormatBoardScore(int score, int seat) {
        if (BigHuPoints == null || seat < 0 || seat >= BigHuPoints.Length) return score.ToString();
        string label = $"{score} 大{BigHuPoints[seat]}";
        // 中心盘分数栏只有一行，长分数按可用宽度缩小。
        float width = player_self_score.GetPreferredValues(label).x;
        float available = player_self_score.rectTransform.rect.width;
        if (available <= 0 || width <= available) return label;
        int percent = Mathf.FloorToInt(98f * available / width);
        return $"<size={percent}%>{label}</size>";
    }

    private int ParseScore(string scoreText) {
        int suffix = scoreText.IndexOf('大');
        if (suffix >= 0) scoreText = Regex.Replace(scoreText.Substring(0, suffix), "<[^>]+>", "");
        // 移除所有非数字字符（除了负号）
        string cleanText = Regex.Replace(scoreText, @"[^\d-]", "");
        if (int.TryParse(cleanText, out int score)) {
            return score;
        }
        return 0;
    }

    // 格式化分差显示（正数绿色+xx，负数红色-xx）
    private string FormatScoreDifference(int difference) {
        if (difference > 0) {
            return $"<color=#00ff00>+{difference}</color>"; // 正数显示绿色
        } else if (difference < 0) {
            return $"<color=#ff0000>{difference}</color>"; // 负数显示红色
        } else {
            return "<color=#ffffff>0</color>"; // 零显示白色
        }
    }

    // 更新玩家分数（用于结算后更新计分板）
    public void UpdatePlayerScores(Dictionary<int, int> player_to_score, Dictionary<int, string> indexToPosition) {
        // 如果正在显示分差，先恢复到基准分数
        if (isShowingScoreDifference) {
            CoroutineManager.Instance?.StopNamed(CoroutineKeys.BoardScoreDifference);
            RestoreBaselineScores();
            isShowingScoreDifference = false;
        }

        // 更新每个玩家的分数
        foreach (var player in player_to_score) {
            int playerIndex = player.Key;
            int newScore = player.Value;

            if (indexToPosition.ContainsKey(playerIndex)) {
                string position = indexToPosition[playerIndex];
                TMP_Text scoreText = null;

                // 根据位置获取对应的分数文本组件
                switch (position) {
                    case "self":
                        scoreText = player_self_score;
                        break;
                    case "left":
                        scoreText = player_left_score;
                        break;
                    case "top":
                        scoreText = player_top_score;
                        break;
                    case "right":
                        scoreText = player_right_score;
                        break;
                }

                // 更新分数文本
                if (scoreText != null) {
                    scoreText.text = FormatBoardScore(newScore, playerIndex);
                    // 同时更新基准分数
                    baselineScores[scoreText] = scoreText.text;
                }
            }
        }
    }

    /// <summary>没有玩家的座位隐藏中心盘分数簇；indexToPosition 为 null 时全部显示（退出对局）。</summary>
    public void ApplyOccupiedSeatClusters(Dictionary<int, string> indexToPosition) {
        if (indexToPosition == null) {
            SetDealerSeat(null, null);
            SetSeatClusterActive(player_self_score, true);
            SetSeatClusterActive(player_left_score, true);
            SetSeatClusterActive(player_top_score, true);
            SetSeatClusterActive(player_right_score, true);
            return;
        }
        var occupied = GameCanvas.OccupiedSeats(indexToPosition);
        SetSeatClusterActive(player_self_score, occupied.Contains("self"));
        SetSeatClusterActive(player_left_score, occupied.Contains("left"));
        SetSeatClusterActive(player_top_score, occupied.Contains("top"));
        SetSeatClusterActive(player_right_score, occupied.Contains("right"));
    }

    private static void SetSeatClusterActive(TMP_Text score, bool active) {
        if (score == null || score.transform.parent == null) return;
        score.transform.parent.gameObject.SetActive(active);
    }
}
