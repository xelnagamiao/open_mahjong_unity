using System.Collections.Generic;

namespace Riichi {
    /// <summary>
    /// 立直麻将和牌计算上下文。
    /// 与服务端 riichi_hepai_check.py 的 context 字段对齐，客户端本地计算时填入。
    /// </summary>
    public class RiichiHandContext {
        public bool IsTsumo;
        public bool IsRiichi;
        public bool IsDaburuRiichi;
        public bool IsRinshan;
        public bool IsChankan;
        public bool IsHaitei;
        public bool IsHoutei;
        public bool IsTenhou;
        public bool IsChiihou;
        public bool IsRiichiDeclarationRon;
        public bool IsPostKanDiscardRon;
        public bool IsSanma;
        public bool IsKansai;
        public bool IsAotenjou;
        public string AotenjouYakumanMode = "compound";
        public string AotenjouKokushiFu = "standard";
        public bool IsRenhou;
        public List<int> ExtractedNorth;
        public int NukiCount;
        public string SanmaTsumo = "loss";

        /// <summary>门风：41=东 42=南 43=西 44=北</summary>
        public int PlayerWind = RiichiTileUtil.East;

        /// <summary>场风：41=东 42=南</summary>
        public int RoundWind = RiichiTileUtil.East;

        public bool HasOpenTanyao = true;
        public bool RedDora = true;
        public bool IsIppatsu;
        public bool IppatsuEnabled = true;
        public bool UraDoraEnabled = true;
        public bool DoubleYakuman;
        public bool MultipleYakuman = true;
        public int YakumanLimit = 6;
        public bool KiriageMangan;
        public string KazoeLimit = "yakuman";
        public int DoubleWindPairFu = 4;
        public int MinimumYakuHan = 1;
        public int MinimumWinScore;
        public bool LocalRiichiDiscardRon;
        public bool LocalPostKanDiscardRon;
        public bool LocalFourOpenMelds;
        public bool LocalThreeConsecutiveTriplets;
        public bool LocalFiveTileGroups;
        public bool LocalThreeIdenticalSequences;
        public bool LocalDaisharin;
        internal int WinningSetIndex = -1;

        public void ApplyRuleOptions(IDictionary<string, object> values) {
            if (values == null) return;
            bool Flag(string key, bool fallback) => values.TryGetValue(key, out var v) && bool.TryParse(v?.ToString(), out bool b) ? b : fallback;
            int Number(string key, int fallback) => values.TryGetValue(key, out var v) && int.TryParse(v?.ToString(), out int n) ? n : fallback;
            HasOpenTanyao = Flag("open_tanyao", true);
            IppatsuEnabled = Flag("ippatsu", true); UraDoraEnabled = Flag("ura_dora", true);
            DoubleYakuman = Flag("double_yakuman", false); MultipleYakuman = Flag("multiple_yakuman", true);
            KiriageMangan = Flag("kiriage_mangan", false); YakumanLimit = Number("yakuman_limit", 6);
            DoubleWindPairFu = Number("double_wind_pair_fu", 4);
            MinimumWinScore = Number("minimum_win_score", 0);
            LocalRiichiDiscardRon = Flag("local_riichi_discard_ron", false);
            LocalPostKanDiscardRon = Flag("local_post_kan_discard_ron", false);
            LocalFourOpenMelds = Flag("local_four_open_melds", false);
            LocalThreeConsecutiveTriplets = Flag("local_three_consecutive_triplets", false);
            LocalFiveTileGroups = Flag("local_five_tile_groups", false);
            LocalThreeIdenticalSequences = Flag("local_three_identical_sequences", false);
            LocalDaisharin = Flag("local_daisharin", false);
            KazoeLimit = values.TryGetValue("kazoe_limit", out var kazoe) ? kazoe.ToString() : "yakuman";
            SanmaTsumo = values.TryGetValue("sanma_tsumo", out var sanma) ? sanma.ToString() : "loss";
            AotenjouYakumanMode = values.TryGetValue("aotenjou_yakuman_mode", out var ym) ? ym.ToString() : "compound";
            AotenjouKokushiFu = values.TryGetValue("aotenjou_kokushi_fu", out var kf) ? kf.ToString() : "standard";
        }

        public List<int> DoraIndicators = new List<int>();
        public List<int> UraDoraIndicators = new List<int>();

        /// <summary>副露 combination_mask，与 combination_tiles 同序</summary>
        public List<int[]> CombinationMasks = null;

        /// <summary>副露 combination_tiles（与 CombinationMasks 同序；无 mask 时用于宝牌/赤宝统计）</summary>
        public List<string> OpenCombinationTiles = null;

        /// <summary>和牌时手牌区真实 ID（含和牌张，不含副露）；与服务端 hepai hand_list 口径一致</summary>
        public List<int> WinHandTileIds = null;

        /// <summary>赤宝牌数量（null 时根据手牌与 mask 自动推断）</summary>
        public int? AkaCount = null;

        /// <summary>立直选牌阶段：即将宣告立直，尚未写入 tag_list</summary>
        public bool IsPendingRiichi;
    }
}
