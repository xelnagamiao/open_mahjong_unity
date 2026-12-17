using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 单个动作的可序列化包装类（用于 Inspector 显示）
/// </summary>
[Serializable]
public class ActionTickDisplay {
    public string actionString;

    public ActionTickDisplay(List<string> actionList) {
        actionString = string.Join(", ", actionList);
    }
}

/// <summary>
/// 立直麻将单局扩展字段
/// </summary>
[Serializable]
public class RiichiRoundExtras {
    public int honba;
    public int riichiSticks;
    public int doraMarker;
}

/// <summary>
/// 单局数据
/// </summary>
[Serializable]
public class WashizuRoundExtras {
    public int version;
    public int draw_limit = 70;
    public int[] dora_indicators;
    public int dead_wall_count = 13;
}

[Serializable]
public class Round {
    public WashizuRoundExtras washizu;
    public int roundIndex;
    public int currentRound;
    public List<int> seats;
    public int dealerIndex;
    public int startPlayerIndex;
    public Dictionary<int, int> dingqueSuits;
    public int[][] sichuanExchangeStartHands;
    public int[] sichuanExchangeDice;
    public Dictionary<int, int[]> sichuanExchangeOutgoing;
    public int sichuanExchangeDirection;
    public int[][] sichuanExchangeGroups;
    public Dictionary<int, SortedDictionary<int, int>> sbrPassedFans;
    public RiichiRoundExtras riichi;
    public HongKongInfo hongkong;
    public GuizhouInfo guizhou;
    public YixingInfo yixing;
    public MalaysiaInfo malaysia;
    public NanjingInfo nanjing;
    public FuzhouInfo fuzhou;
    public HangzhouInfo hangzhou;
    public WenzhouInfo wenzhou;
    public NanchangInfo nanchang;
    public ShangraoInfo shangrao;
    public NewChineseInfo newChinese;
    public RegionalTurnInfo regionalTurn;
    public SanhuaInfo sanhua;
    public BeijingInfo beijing;
    public Dictionary<int,BeijingHints> beijingHints;
    public DuocaiInfo duocai;
    public Dictionary<int,DuocaiHints> duocaiHints;
    public Dictionary<int, ShangraoHints> shangraoHints;
    public Dictionary<int, Dictionary<string, NanchangWait[]>> nanchangHints;
    public Dictionary<int, Dictionary<string, WenzhouWait[]>> wenzhouWaits;
    public Dictionary<string, object> detailedConfig;
    public int p0UserId;
    public int p1UserId;
    public int p2UserId;
    public int p3UserId;
    public List<int> p0Tiles;
    public List<int> p1Tiles;
    public List<int> p2Tiles;
    public List<int> p3Tiles;
    public List<int> tilesList;
    public List<List<int>> duplicateWalls;
    public List<int> duplicateCommonWall;
    public string duplicateWallLayout;
    public List<List<string>> actionTicks;

    /// <summary>
    /// 本局结算分数变化 [original0..3]，从 hu_* / ryuukyoku 累加
    /// </summary>
    public List<int> scoreChanges;

    [SerializeField] private List<ActionTickDisplay> _actionTicksDisplay;

    public void UpdateActionTicksDisplay() {
        _actionTicksDisplay = new List<ActionTickDisplay>();
        _actionTicksDisplay.Clear();
        foreach (var action in actionTicks) {
            _actionTicksDisplay.Add(new ActionTickDisplay(action));
        }
    }

    public Round() {
        roundIndex = 0;
        currentRound = 0;
        seats = new List<int>();
        p0Tiles = new List<int>();
        p1Tiles = new List<int>();
        p2Tiles = new List<int>();
        p3Tiles = new List<int>();
        tilesList = new List<int>();
        actionTicks = new List<List<string>>();
        scoreChanges = null;
    }
}

/// <summary>
/// 游戏轮次数据（包含所有局）
/// </summary>
[Serializable]
public class GameRound {
    public Dictionary<int, Round> rounds;

    public GameRound() {
        rounds = new Dictionary<int, Round>();
    }

    /// <summary>
    /// 获取所有局的列表（按 roundIndex 排序）
    /// </summary>
    public List<Round> GetRoundsList() {
        var result = new List<Round>();
        if (rounds == null) return result;
        foreach (var round in rounds.Values) {
            if (round != null) result.Add(round);
        }
        result.Sort((a, b) => a.roundIndex.CompareTo(b.roundIndex));
        return result;
    }
}

/// <summary>
/// 完整牌谱数据
/// </summary>
[Serializable]
public class GameRecord {
    public Dictionary<string, object> gameTitle;
    public GameRound gameRound;
    public RecordMatchResult matchResult;

    public GameRecord() {
        gameRound = new GameRound();
    }
}
