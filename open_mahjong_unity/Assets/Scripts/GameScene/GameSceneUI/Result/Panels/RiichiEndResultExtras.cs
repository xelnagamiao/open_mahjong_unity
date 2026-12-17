using System.Collections.Generic;

/// <summary>
/// 立直麻将结算所需的附加信息，由服务器 show_result 广播中的字段填充，
/// 交由 EndResultPanel 在日麻分支下渲染。
/// </summary>
public class RiichiEndResultExtras {
    public int Han;
    public int Fu;
    public int AkaCount;
    public int DoraCount;
    public int UraDoraCount;
    public List<int> DoraIndicators = new List<int>();
    public List<int> UraDoraIndicators = new List<int>();
    public int Honba;
    public int RiichiSticksCollected;
    public Dictionary<int, int> ScoreChanges;
    public Dictionary<int, int> ScoreHistoryChanges;
    /// <summary>荒牌流局时各家听牌张，键为 player_index，值为听张 ID 列表；未听家不出现。</summary>
    public Dictionary<int, int[]> TenpaiTiles;
    /// <summary>荒牌流局时听牌家的实际手牌，用于四家统一倒牌展示。</summary>
    public Dictionary<int, int[]> TenpaiHands;
    /// <summary>荒牌流局是否发生不听罚符点棒。</summary>
    public bool NotenPenaltyAfterDraw;
    public int[] NagashiManganWinners;
    /// <summary>浪涌和牌基础收分（乘倍数后，不含本场/供托）。</summary>
    public int LangyongScoredPoints;
    /// <summary>浪涌展示倍数（含浪潮 +1；自摸时为各支付方倍数最大值）。</summary>
    public int LangyongMultiplier;
    /// <summary>责任支付者座位；大明杠岭上包付时有值。</summary>
    public int? PaoLiablePlayerIndex;
    /// <summary>责任支付原因，例如“大明杠岭上包付”。</summary>
    public string PaoType;
    public int[] KansaiChips;
}
