using System.Collections.Generic;
using System.Linq;

namespace Riichi {
    /// <summary>
    /// 立直麻将和牌计算主入口。整合：
    ///   1) 调用 RiichiCombinationSolver 求所有一般型拆解 + 七对子 + 国士无双
    ///   2) 每个候选结构用 RiichiYakuDetector 求役 + RiichiFuCalc 求符
    ///   3) 选择最高点数的组合，用 RiichiScoreCalc 计算出得分
    /// </summary>
    public class RiichiHandCalculator {
        private static readonly HashSet<int> Yaojiu = new HashSet<int> {
            11, 19, 21, 29, 31, 39, 41, 42, 43, 44, 45, 46, 47
        };

        public RiichiHandResult Calculate(List<int> handList, List<string> tilesCombination,
                                          int winTile, RiichiHandContext context) {
            return CalculateCore(handList, tilesCombination, winTile, context, false);
        }

        /// <summary>仅供听牌提示试算：允许加入已被自家副露用尽的第5张和牌张，不改变实际和牌校验。</summary>
        public RiichiHandResult CalculateWaitHint(List<int> handList, List<string> tilesCombination,
                                                 int winTile, RiichiHandContext context) {
            return CalculateCore(handList, tilesCombination, winTile, context, true);
        }

        private RiichiHandResult CalculateCore(List<int> handList, List<string> tilesCombination,
                                              int winTile, RiichiHandContext context, bool isWaitHint) {
            context = context ?? new RiichiHandContext();
            handList = handList ?? new List<int>();
            tilesCombination = tilesCombination ?? new List<string>();
            context.WinHandTileIds = new List<int>(handList);
            context.OpenCombinationTiles = tilesCombination != null
                ? new List<string>(tilesCombination)
                : null;
            var result = new RiichiHandResult();
            var allTiles = new List<int>(handList);
            foreach (var combo in tilesCombination) allTiles.AddRange(RiichiYakuDetector.TilesFromCombination(combo));
            int winNorm = RiichiTileUtil.Normalize(winTile);
            bool invalidCopies = allTiles.GroupBy(RiichiTileUtil.Normalize).Any(g => g.Count() > 4
                && !(isWaitHint && g.Key == winNorm && g.Count() == 5
                    && handList.Count(t => RiichiTileUtil.Normalize(t) == winNorm) <= 4));
            if ((context.IsSanma && allTiles.Any(t => (RiichiTileUtil.Normalize(t) >= 12 && RiichiTileUtil.Normalize(t) <= 18))) || handList.Count != 14 - 3 * tilesCombination.Count || invalidCopies) {
                result.Error = "手牌张数不合法"; return result;
            }

            // 归一化手牌（把赤 5 还原到普通 5 用于拆解）
            var normalizedHand = handList.Select(RiichiTileUtil.Normalize).ToList();
            normalizedHand.Sort();

            // 检查胜牌是否包含在手牌中（按归一化值比较，忽略赤 5 与普通 5 差异）
            bool winTileInHand = false;
            foreach (int t in handList) {
                if (RiichiTileUtil.Normalize(t) == winNorm) { winTileInHand = true; break; }
            }
            if (!winTileInHand) {
                result.IsValid = false;
                result.Error = "胜牌不在手牌中";
                return result;
            }

            // 赤宝牌计数（若 context 未指定；口径与服务端 _collect_all_tile_ids 一致）
            if (!context.AkaCount.HasValue) {
                int aka = handList.Count(RiichiTileUtil.IsRedFive);
                if (context.CombinationMasks != null && context.CombinationMasks.Count > 0) {
                    foreach (var mask in context.CombinationMasks) {
                        aka += RiichiTileUtil.CountAkaInTiles(RiichiTileUtil.TilesFromMask(mask));
                    }
                } else if (context.OpenCombinationTiles != null) {
                    foreach (var combo in context.OpenCombinationTiles) {
                        aka += RiichiTileUtil.CountAkaInTiles(RiichiYakuDetector.TilesFromCombination(combo));
                    }
                }
                result.AkaCount = context.RedDora ? aka : 0;
            }
            else result.AkaCount = context.RedDora ? context.AkaCount.Value : 0;

            // --- 检测国士/七对 ---
            RiichiYakuDetector.DetectResult bestDetect = null;
            int bestScore = -1;
            int bestHan = 0, bestFu = 0;

            int YakuHan(RiichiYakuDetector.DetectResult det) => det.YakumanMultiplier > 0 && !(context.IsAotenjou && context.AotenjouYakumanMode == "compound")
                ? det.YakumanMultiplier * 13 : det.Yaku.Where(y => !y.IsBonus).Sum(y => y.Han);
            int KansaiScore(int han, int fu, int limits, bool dealer, bool tsumo) {
                int basic = limits > 0 ? 8000 * limits : han >= 14 ? 8000 : han >= 11 ? 6000 :
                    han >= 8 ? 4000 : han >= 6 ? 3000 : han == 5 ? 2000 : System.Math.Min(2000, fu << (han + 2));
                int RoundUp(int points) => (points + 999) / 1000 * 1000;
                return tsumo ? RoundUp(basic * 2) + RoundUp(dealer ? basic * 2 : basic) + 2000
                    : RoundUp(basic * (dealer ? 6 : 4));
            }
            int StandardScore(RiichiYakuDetector.DetectResult det, int han, int fu) =>
                context.IsKansai ? KansaiScore(han, fu, det.YakumanMultiplier, false, false) :
                context.IsAotenjou ? RiichiScoreCalc.CalculateAotenjouTotalScore(
                    han - det.Yaku.Where(y => y.Name == "里宝牌").Sum(y => y.Han), fu, false, false,
                    det.YakumanMultiplier > 0, context.AotenjouYakumanMode) :
                RiichiScoreCalc.CalculateTotalScore(han - det.Yaku.Where(y => y.Name == "里宝牌").Sum(y => y.Han), fu, false, false, det.YakumanMultiplier,
                    context.KiriageMangan, context.KazoeLimit);
            int TotalScore(RiichiYakuDetector.DetectResult det, int han, int fu) =>
                context.IsAotenjou
                    ? RiichiScoreCalc.CalculateAotenjouTotalScore(han, fu, context.PlayerWind == RiichiTileUtil.East,
                        context.IsTsumo, det.YakumanMultiplier > 0, context.AotenjouYakumanMode)
                    : RiichiScoreCalc.CalculateTotalScore(han, fu, context.PlayerWind == RiichiTileUtil.East,
                        context.IsTsumo, det.YakumanMultiplier, context.KiriageMangan, context.KazoeLimit,
                        context.IsSanma ? 3 : 4, context.SanmaTsumo);
            int KokushiFu() => !context.IsAotenjou ? 25
                : context.AotenjouKokushiFu == "fixed_30" ? 30
                : context.AotenjouKokushiFu == "fixed_25" ? 25
                : (context.IsTsumo ? 30 : 40);
            bool Qualifies(RiichiYakuDetector.DetectResult det, int han, int fu) => det != null
                && YakuHan(det) >= System.Math.Max(1, context.MinimumYakuHan)
                && StandardScore(det, han, fu) >= context.MinimumWinScore;
            bool Prefer(RiichiYakuDetector.DetectResult det, int han, int fu, ref int score) {
                if (context.IsKansai) {
                    score = KansaiScore(han, fu, det.YakumanMultiplier, context.PlayerWind == RiichiTileUtil.East, context.IsTsumo);
                    if (score == bestScore && bestDetect != null && det.YakumanMultiplier != bestDetect.YakumanMultiplier)
                        return det.YakumanMultiplier > bestDetect.YakumanMultiplier;
                }
                bool qualifies = Qualifies(det, han, fu);
                bool bestQualifies = Qualifies(bestDetect, bestHan, bestFu);
                if (qualifies != bestQualifies) return qualifies;
                return score > bestScore || (score == bestScore && (han > bestHan || (han == bestHan && fu > bestFu)));
            }

            var detector = new RiichiYakuDetector(context);

            // 国士无双：直接在计算器内判定十三面，不借助 YakuDetector 的 set 展开
            if (tilesCombination.Count == 0 && CheckKokushi(normalizedHand, winNorm, out int pairTileForKokushi)) {
                var kokushiSets = new List<RiichiSet> { new RiichiSet { Type = RiichiSetType.Pair, Tile = pairTileForKokushi } };
                var det = detector.Detect(kokushiSets,
                    context.IsTenhou && context.DoubleYakuman ? pairTileForKokushi : winNorm, HandShape.Kokushi);
                int mult = det.YakumanMultiplier;
                int han = context.IsAotenjou && context.AotenjouYakumanMode == "compound"
                    ? det.Yaku.Sum(y => y.Han)
                    : mult * 13;
                int fu = KokushiFu();
                int score = TotalScore(det, han, fu);
                if (Prefer(det, han, fu, ref score)) {
                    bestScore = score; bestDetect = det;
                    bestHan = han; bestFu = fu;
                }
            }

            // 七对子
            if (tilesCombination.Count == 0 && CheckChiitoitsu(normalizedHand, context.IsKansai, out var chiitoiSets)) {
                var det = detector.Detect(chiitoiSets, winTile, HandShape.Chiitoitsu);
                if (det.HasYaku) {
                    int han = det.YakumanMultiplier > 0 && !(context.IsAotenjou && context.AotenjouYakumanMode == "compound")
                        ? det.YakumanMultiplier * 13 : det.Yaku.Sum(y => y.Han);
                    int fu = RiichiFuCalc.Calculate(chiitoiSets, winTile, RiichiWaitType.Tanki, context, det, HandShape.Chiitoitsu);
                    int score = TotalScore(det, han, fu);
                    if (Prefer(det, han, fu, ref score)) {
                        bestScore = score; bestDetect = det;
                        bestHan = han; bestFu = fu;
                    }
                }
            }

            // 一般型：使用 RiichiCombinationSolver 求所有拆解
            var allDecompositions = SolveNormal(normalizedHand, tilesCombination);
            List<int> tenhouWinningTiles = context.IsTenhou && context.DoubleYakuman ? normalizedHand.Distinct().ToList() : null;
            foreach (var decomp in allDecompositions) {
                int winCount = tenhouWinningTiles != null ? tenhouWinningTiles.Count : 1;
                for (int wi = 0; wi < winCount; wi++) {
                    int winningTile = tenhouWinningTiles != null ? tenhouWinningTiles[wi] : winNorm;
                    for (int setIndex = 0; setIndex < decomp.Count; setIndex++) {
                        var winningSet = decomp[setIndex];
                        if (winningSet.Opened || winningSet.Type == RiichiSetType.Kan || !winningSet.Tiles().Contains(winningTile)) continue;
                        context.WinningSetIndex = setIndex;
                        var det = detector.Detect(decomp, winningTile, HandShape.Normal);
                        if (!det.HasYaku) continue;
                        int han = det.YakumanMultiplier > 0 && !(context.IsAotenjou && context.AotenjouYakumanMode == "compound")
                            ? det.YakumanMultiplier * 13 : det.Yaku.Sum(y => y.Han);
                        int fu = RiichiFuCalc.Calculate(decomp, winningTile, det.WaitType, context, det, HandShape.Normal);
                        int score = TotalScore(det, han, fu);
                        if (Prefer(det, han, fu, ref score)) {
                            bestScore = score; bestDetect = det;
                            bestHan = han; bestFu = fu;
                        }
                    }
                }
            }
            context.WinningSetIndex = -1;

            if (bestDetect == null || !bestDetect.HasYaku) {
                result.IsValid = false;
                result.Error = "无役";
                return result;
            }

            if (bestDetect.YakumanMultiplier > 0) {
                if (!context.IsAotenjou) {
                    bestFu = context.IsKansai ? 0 : 25;
                    bestHan = bestDetect.YakumanMultiplier * 13;
                } else if (context.AotenjouYakumanMode != "compound") {
                    bestHan = bestDetect.YakumanMultiplier * 13;
                }
            }

            result.IsValid = true;
            result.Han = bestHan;
            result.YakuHan = YakuHan(bestDetect);
            result.StandardRonScore = StandardScore(bestDetect, bestHan, bestFu);
            result.Fu = bestFu;
            result.Score = bestScore;
            result.YakumanMultiplier = bestDetect.YakumanMultiplier;
            foreach (var y in bestDetect.Yaku) {
                string display = y.Han > 0 && !y.IsYakuman ? $"{y.Name}({y.Han}han)" : y.Name;
                result.Yaku.Add(display);
            }
            return result;
        }

        // ---------- 拆解：调用现有 solver ----------

        private static readonly RiichiCombinationSolver SharedSolver = new RiichiCombinationSolver();

        private List<List<RiichiSet>> SolveNormal(List<int> normalizedHand, List<string> tilesCombination) {
            var decompositions = new List<List<RiichiSet>>();
            int completeStep = tilesCombination.Count * 3;
            var pt = new RiichiPlayerTiles(normalizedHand, tilesCombination, completeStep);
            var doneList = new List<RiichiPlayerTiles>();
            SharedSolver.NormalCheck(pt, doneList);

            foreach (var item in doneList) {
                decompositions.Add(RiichiSet.ParseCombinationList(item.CombinationList));
            }
            return decompositions;
        }

        // ---------- 七对子 / 国士 ----------

        private static bool CheckChiitoitsu(List<int> hand, bool splitQuads, out List<RiichiSet> sets) {
            sets = null;
            if (hand.Count != 14) return false;
            var counts = new Dictionary<int, int>();
            foreach (int t in hand) counts[t] = counts.TryGetValue(t, out int c) ? c + 1 : 1;
            if (splitQuads && counts.Values.All(n => n == 2 || n == 4)) {
                sets = counts.SelectMany(kv => Enumerable.Range(0, kv.Value / 2)
                    .Select(_ => new RiichiSet { Type = RiichiSetType.Pair, Tile = kv.Key })).ToList();
                return true;
            }
            if (counts.Count != 7) return false;
            foreach (var kv in counts) if (kv.Value != 2) return false;
            sets = counts.Keys.Select(t => new RiichiSet { Type = RiichiSetType.Pair, Tile = t, Opened = false }).ToList();
            // 七对子不是 4+1，但我们用 7 个 Pair 表示即可；下游只需要 CollectAllTiles
            return true;
        }

        private static bool CheckKokushi(List<int> hand, int winTile, out int pairTile) {
            pairTile = -1;
            if (hand.Count != 14) return false;
            var yaoSet = new HashSet<int>();
            int duplicated = -1;
            foreach (int t in hand) {
                if (!Yaojiu.Contains(t)) return false;
                if (!yaoSet.Add(t)) {
                    if (duplicated != -1 && duplicated != t) return false;
                    duplicated = t;
                }
            }
            if (yaoSet.Count != 13 || duplicated == -1) return false;
            pairTile = duplicated;
            return true;
        }
    }
}
