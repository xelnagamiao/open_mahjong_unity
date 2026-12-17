#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Riichi;
using UnityEngine;

/// <summary>青天井立直（riichi/aotenjou）本地算分、提示、配置、统计与独立客户端回归验证。</summary>
public static class RiichiAotenjouValidation {
    public static object Run() {
        var checks = new List<string>();
        void Check(bool condition, string name) {
            if (!condition) throw new InvalidOperationException("Aotenjou: " + name);
            checks.Add(name);
        }

        // 1. 大厅、名称字典、目录预设、统计与番种目录注册
        Check(RiichiLobby.SubRules.Any(r => r.Key == "riichi/aotenjou"), "lobby subrule registered");
        Check(RuleNameDictionary.GetWholeName("riichi/aotenjou").Contains("青天井"), "whole name registered");
        Check(RuleNameDictionary.GetShortName("riichi/aotenjou") == "青天井", "short name registered");
        Check(PlayerInfoRuleCatalog.Supports("riichi/aotenjou") && PlayerInfoRuleCatalog.HasFanStats("riichi/aotenjou") && PlayerInfoRuleCatalog.FanNames("riichi/aotenjou") != null, "stats catalog registered");

        var catalog = JObject.Parse(Resources.Load<TextAsset>("RiichiRuleOptions").text);
        var konamiPreset = RiichiRoomRules.Presets.FirstOrDefault(p => p.Id == "aotenjou_konami");
        var touhouPreset = RiichiRoomRules.Presets.FirstOrDefault(p => p.Id == "aotenjou_touhou");
        Check(konamiPreset != null && konamiPreset.SubRule == "riichi/aotenjou" && (int)konamiPreset.Room["starting_score"] == 120000 && (bool)konamiPreset.Room["open_tobi"], "konami preset");
        Check(touhouPreset != null && touhouPreset.SubRule == "riichi/aotenjou" && (int)touhouPreset.Room["starting_score"] == 5000000 && !(bool)touhouPreset.Room["open_tobi"], "touhou preset");
        Check(catalog["options"].Any(o => (string)o["key"] == "aotenjou_yakuman_mode"), "yakuman mode option");
        Check(catalog["options"].Any(o => (string)o["key"] == "aotenjou_kokushi_fu"), "kokushi fu option");

        // 2. 房间配置校验：支持 KONAMI 12万与东方幻想麻雀 500万，拒绝超界
        var roomKonami = new Riichi_Create_RoomConfig {
            RoomName = "aotenjou", SubRule = "riichi/aotenjou", GameRound = 2, RoundTimer = 20, StepTimer = 5,
            StartingScore = 120000, OpenTobi = true, HepaiWay = "multi_ron", HepaiLimit = 1,
        };
        Check(roomKonami.Validate(out _, false, false), "validate konami room");
        var roomTouhou = new Riichi_Create_RoomConfig {
            RoomName = "touhou", SubRule = "riichi/aotenjou", GameRound = 2, RoundTimer = 20, StepTimer = 5,
            StartingScore = 5000000, OpenTobi = false, HepaiWay = "multi_ron", HepaiLimit = 1,
        };
        Check(roomTouhou.Validate(out _, false, false), "validate touhou high starting score");
        var roomBad = new Riichi_Create_RoomConfig {
            RoomName = "bad", SubRule = "riichi/aotenjou", GameRound = 2, RoundTimer = 20, StepTimer = 5,
            StartingScore = 500000100, OpenTobi = false, HepaiWay = "multi_ron", HepaiLimit = 1,
        };
        Check(!roomBad.Validate(out _, false, false), "reject over-limit starting score");

        // 3. 青天井无封顶计分（满贯以上指数增长）
        var sixHanHand = new List<int> { 12, 13, 14, 12, 13, 14, 22, 23, 24, 34, 35, 36, 28, 28 };
        var ronCtx = new RiichiHandContext {
            IsAotenjou = true, IsTsumo = false, IsRiichi = true, PlayerWind = 42, RoundWind = 41,
            DoraIndicators = new List<int> { 27 },
        };
        var ronRes = RiichiExternal.FullHepaiCheck(sixHanHand, new List<string>(), 36, ronCtx);
        Check(ronRes.IsValid && ronRes.Han == 6 && ronRes.Fu == 30 && ronRes.Score == 30800, "6 han 30 fu child ron = 30800");

        var dealerCtx = new RiichiHandContext {
            IsAotenjou = true, IsTsumo = false, IsRiichi = true, PlayerWind = 41, RoundWind = 41,
            DoraIndicators = new List<int> { 27 },
        };
        var dealerRes = RiichiExternal.FullHepaiCheck(sixHanHand, new List<string>(), 36, dealerCtx);
        Check(dealerRes.IsValid && dealerRes.Score == 46100, "6 han 30 fu dealer ron = 46100");

        // 4. 役满三种模式（compound / yakuman_only / fixed_limit）
        var suuankouHand = new List<int> { 11, 11, 11, 12, 12, 12, 13, 13, 13, 24, 24, 24, 35, 35 };
        var compCtx = new RiichiHandContext {
            IsAotenjou = true, AotenjouYakumanMode = "compound", IsTsumo = true, IsRiichi = true,
            PlayerWind = 42, RoundWind = 41, DoubleYakuman = false, DoraIndicators = new List<int> { 34 },
        };
        var compRes = RiichiExternal.FullHepaiCheck(suuankouHand, new List<string>(), 35, compCtx);
        Check(compRes.IsValid && compRes.Han == 17 && compRes.Fu >= 40, "yakuman compound preserves fu and stacks bonus");

        var onlyCtx = new RiichiHandContext {
            IsAotenjou = true, AotenjouYakumanMode = "yakuman_only", IsTsumo = true, IsRiichi = true,
            PlayerWind = 42, RoundWind = 41, DoubleYakuman = false, DoraIndicators = new List<int> { 34 },
        };
        var onlyRes = RiichiExternal.FullHepaiCheck(suuankouHand, new List<string>(), 35, onlyCtx);
        Check(onlyRes.IsValid && onlyRes.Han == 13 && onlyRes.Fu == compRes.Fu && onlyRes.Score < compRes.Score, "yakuman_only uses formula without bonus");

        var fixedCtx = new RiichiHandContext {
            IsAotenjou = true, AotenjouYakumanMode = "fixed_limit", IsTsumo = true, IsRiichi = true,
            PlayerWind = 42, RoundWind = 41, DoubleYakuman = false, DoraIndicators = new List<int> { 34 },
        };
        var fixedRes = RiichiExternal.FullHepaiCheck(suuankouHand, new List<string>(), 35, fixedCtx);
        Check(fixedRes.IsValid && fixedRes.Han == 13 && fixedRes.Score == 10000000, "fixed_limit child yakuman = 10000000");

        // 5. 国士无双符数配置与 32 位安全钳位
        var kokushiHand = new List<int> { 11, 19, 21, 29, 31, 39, 41, 42, 43, 44, 45, 46, 47, 11 };
        Check(RiichiExternal.FullHepaiCheck(kokushiHand, new List<string>(), 19, new RiichiHandContext {
            IsAotenjou = true, AotenjouYakumanMode = "yakuman_only", AotenjouKokushiFu = "standard", IsTsumo = false, PlayerWind = 42
        }).Fu == 40, "kokushi standard ron 40 fu");
        Check(RiichiExternal.FullHepaiCheck(kokushiHand, new List<string>(), 19, new RiichiHandContext {
            IsAotenjou = true, AotenjouYakumanMode = "yakuman_only", AotenjouKokushiFu = "standard", IsTsumo = true, PlayerWind = 42
        }).Fu == 30, "kokushi standard tsumo 30 fu");
        Check(RiichiExternal.FullHepaiCheck(kokushiHand, new List<string>(), 19, new RiichiHandContext {
            IsAotenjou = true, AotenjouYakumanMode = "yakuman_only", AotenjouKokushiFu = "fixed_30", IsTsumo = false, PlayerWind = 42
        }).Fu == 30, "kokushi fixed_30");
        Check(RiichiExternal.FullHepaiCheck(kokushiHand, new List<string>(), 19, new RiichiHandContext {
            IsAotenjou = true, AotenjouYakumanMode = "yakuman_only", AotenjouKokushiFu = "fixed_25", IsTsumo = false, PlayerWind = 42
        }).Fu == 25, "kokushi fixed_25");

        var clamped = RiichiExternal.FullHepaiCheck(kokushiHand, new List<string>(), 11, new RiichiHandContext {
            IsAotenjou = true, AotenjouYakumanMode = "compound", DoubleYakuman = true, IsTsumo = false,
            PlayerWind = 42, DoraIndicators = new List<int> { 47, 47, 47, 47 },
        });
        Check(clamped.IsValid && clamped.Score == RiichiScoreCalc.AotenjouMaxChildRonScore, "int32 safe clamp on child ron");

        // 6. C# 听牌/和牌提示接入（RiichiTips.Describe）
        var hintRon = RiichiTips.Describe(new WaitHintQuery {
            SubRule = "riichi/aotenjou",
            HandWithWin = suuankouHand,
            Melds = new List<string>(),
            HepaiTile = 35,
            HepaiLimit = 1,
            SelfIndex = 1,
            CurrentRound = 1,
            DetailedConfig = new Dictionary<string, object> {
                ["aotenjou_yakuman_mode"] = "compound",
                ["double_yakuman"] = false,
            },
        });
        Check(hintRon.Kind == WaitTileHint.KindRon && hintRon.Label == "13番", "RiichiTips.Describe ron shows 13番");

        // 无役仅自摸场景（门清无役顺子牌型，荣和无役，自摸门前清自摸和 1 番）
        var tsumoOnlyHand = new List<int> { 11, 12, 13, 22, 23, 24, 31, 32, 33, 35, 36, 37, 45, 45 };
        var hintTsumo = RiichiTips.Describe(new WaitHintQuery {
            SubRule = "riichi/aotenjou",
            HandWithWin = tsumoOnlyHand,
            Melds = new List<string>(),
            HepaiTile = 37,
            HepaiLimit = 1,
            SelfIndex = 1,
            CurrentRound = 1,
        });
        Check(hintTsumo.Kind == WaitTileHint.KindTsumoOnly && hintTsumo.Label == "1番", "RiichiTips.Describe tsumo-only shows 1番");

        // 7. 结算面板总计展示（不添加额外画面注释）
        var totalDisplay = RiichiFanText.SettlementTotal(new SettlementTotalQuery {
            Rule = "riichi/aotenjou",
            HuScore = compRes.Score,
            Extras = new RiichiEndResultExtras { Han = compRes.Han, Fu = compRes.Fu },
        });
        Check(totalDisplay.FanText == "17番" && totalDisplay.FuText == $"{compRes.Fu}符" && totalDisplay.ScoreText == $"{compRes.Score}点", "settlement total display");

        Debug.Log($"[RiichiAotenjouValidation] PASS ({checks.Count} checks)");
        return new { passed = true, count = checks.Count, checks };
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void MaybeRunFromCommandLine() {
        var args = Environment.GetCommandLineArgs();
        int idx = Array.IndexOf(args, "--verify-aotenjou");
        if (idx < 0 || idx + 1 >= args.Length) return;
        string outputDir = args[idx + 1];
        Directory.CreateDirectory(outputDir);
        string resultPath = Path.Combine(outputDir, "result.json");
        try {
            object report = Run();
            File.WriteAllText(resultPath, JsonConvert.SerializeObject(report, Formatting.Indented));
            Application.Quit(0);
        } catch (Exception ex) {
            File.WriteAllText(resultPath, JsonConvert.SerializeObject(new { passed = false, error = ex.ToString() }, Formatting.Indented));
            Debug.LogError("[RiichiAotenjouValidation] FAILED: " + ex);
            Application.Quit(1);
        }
    }
}
#endif
