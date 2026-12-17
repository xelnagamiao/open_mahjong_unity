using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

public partial class GameRecordManager {
    private RegionalTurnInfo regionalRecord;

    internal RuleReplayModule CreateRegionalTurnReplay(bool xiangshan, bool kawuxing) {
        return new RuleReplayModule {
            StateActions = { "xiangshan", "four_seas", "kawuxing" },
            Reset = () => {
                regionalRecord = gameRecord.gameRound.rounds.TryGetValue(currentRoundIndex, out Round round)
                    ? round.regionalTurn : null;
                var config = GetDetailedConfigSnapshot();
                recordDeadWallCount = xiangshan || kawuxing || config?.TryGetValue("high_minimum", out var high) == true
                    && bool.TryParse(high?.ToString(), out bool enabled) && enabled ? 0 : 14;
            },
            Clear = () => {
                regionalRecord = null;
                GameCanvas.Instance?.ClearXueliuExchangePresentation();
            },
            IsSilentTick = tick => IsRegionalTick(tick) && tick[1] == "state",
            ApplyBeforeMutation = ApplyRegionalRecordTick,
            AfterVisibleMutation = PresentRegionalRecordTick,
            SuppressDrawSlotOnRegularDraw = xiangshan,
            ConsumeWallTile = action => {
                if (action != "gd" || xiangshan || kawuxing) return false;
                ConsumeStandardRecordWallTile(action);
                if (recordDeadWallCount > 0) recordDeadWallCount--;
                return true;
            },
            IsRobKongWin = word => word != "hu_self" && lastJiagangPlayerIndex >= 0,
            PopulateRecordTipsContext = (ctx, player, round) => {
                ctx.RegionalTurn = regionalRecord;
                ctx.RegionalLastDrawTile = player.showHandDrawSlotActive ? player.tileList.LastOrDefault() : 0;
            },
        };
    }

    private static bool IsRegionalTick(IReadOnlyList<string> tick) =>
        tick.Count >= 2 && (tick[0] == "xiangshan" || tick[0] == "four_seas" || tick[0] == "kawuxing");

    private bool ApplyRegionalRecordTick(IReadOnlyList<string> tick) {
        if (!IsRegionalTick(tick)) {
            if (tick.Count >= 6 && tick[0] == "hu_self" && ParseHuFanList(tick.ToList(), 3).Contains("人和")) {
                int winner = int.Parse(tick[1]);
                var player = recordPlayerList.First(p => p.playerIndex == winner);
                player.tileList.Add(int.Parse(tick[5]));
                player.showHandDrawSlotActive = true;
            }
            return false;
        }
        if (tick[1] == "state" && tick.Count >= 3) {
            regionalRecord = JsonConvert.DeserializeObject<RegionalTurnInfo>(tick[2]);
            return true;
        }
        if (tick[0] == "kawuxing" && tick[1] == "ready" && tick.Count >= 3) {
            regionalRecord ??= new RegionalTurnInfo();
            int seat = int.Parse(tick[2]);
            regionalRecord.declared_ready = (regionalRecord.declared_ready ?? Array.Empty<int>()).Concat(new[] { seat }).Distinct().ToArray();
            return true;
        }
        if (tick[0] == "kawuxing" && tick[1] == "rob_kan" && tick.Count >= 4) {
            int seat = int.Parse(tick[2]);
            int face = int.Parse(tick[3]);
            var player = recordPlayerList.First(p => p.playerIndex == seat);
            int offset = player.tileList.LastIndexOf(face);
            if (offset >= 0) player.tileList.RemoveAt(offset);
            player.showHandDrawSlotActive = false;
            lastJiagangPlayerIndex = seat;
            lastWinnableTileId = face;
            return true;
        }
        if (tick[0] == "kawuxing" && (tick[1] == "kong" || tick[1] == "ready_payment")) {
            var deltas = JsonConvert.DeserializeObject<int[]>(tick[tick.Count - 1]);
            if (deltas != null && deltas.Length >= RecordPlayerCount) {
                var bySeat = new Dictionary<int, int>();
                MapTickScoreChangesToDeltas(deltas, bySeat);
                ApplyScoreDeltas(bySeat, out _, out _);
            }
            return true;
        }
        if (tick[1] == "transfer" && tick.Count >= 3) {
            var faces = JsonConvert.DeserializeObject<int[]>(tick[2]);
            var seats = recordPlayerList.Where(p => faces[p.playerIndex] > 0).OrderBy(p => p.playerIndex).ToArray();
            bool[] retainsDraw = seats.Select(p => p.showHandDrawSlotActive && p.tileList.Count > 0
                && (p.tileList.Last() != faces[p.playerIndex] || p.tileList.Take(p.tileList.Count - 1).Contains(faces[p.playerIndex]))).ToArray();
            foreach (var p in seats) p.tileList.Remove(faces[p.playerIndex]);
            for (int i = 0; i < seats.Length; i++) {
                int recipient = (i + 1) % seats.Length;
                var hand = seats[recipient].tileList;
                hand.Insert(retainsDraw[recipient] ? hand.Count - 1 : hand.Count, faces[seats[i].playerIndex]);
            }
            return true;
        }
        if (tick[1] == "reveal_kongs" && tick.Count >= 4) {
            var player = recordPlayerList.First(p => p.playerIndex == int.Parse(tick[2]));
            RegionalTurnGameState.ApplyKongReveals(player.combinationTiles, player.combinationMasks,
                JsonConvert.DeserializeObject<int[][]>(tick[3]));
            return true;
        }
        if (tick.Count < 4 || !int.TryParse(tick[2], out int actor) || !int.TryParse(tick[3], out int tile)) return true;
        var owner = recordPlayerList.First(p => p.playerIndex == actor);
        if (tick[1] == "bury") {
            if (tile > 0) owner.tileList.Remove(tile);
            else if (owner.tileList.Count > 0) owner.tileList.RemoveAt(owner.tileList.Count - 1);
            owner.showHandDrawSlotActive = false;
            owner.buriedTile = tile;
            owner.huapaiList.Add(0);
        } else if (tick[1] == "reveal") {
            regionalRecord ??= new RegionalTurnInfo();
            regionalRecord.phase = "four_seas_reveal";
            regionalRecord.payer = actor;
            regionalRecord.claim_tile = tile;
            owner.buriedTile = 0;
            owner.huapaiList.Remove(0);
            owner.discardTiles.Add(tile);
            owner.discardIsMoqie.Add(false);
            owner.discardRiichiFlags.Add(false);
            lastDiscardTileId = lastWinnableTileId = tile;
            lastDiscardPlayerIndex = actor;
            lastJiagangPlayerIndex = -1;
        }
        return true;
    }

    private void PresentRegionalRecordTick(IReadOnlyList<string> tick) {
        if (!IsRegionalTick(tick)) return;
        if (tick[0] == "kawuxing" && tick[1] == "ready") {
            ShowRecordedSeatEvent(tick, "kawuxing", "ready", "kawuxing_liangdao");
            return;
        }
        var table = Game3DManager.Instance;
        if (table == null) return;
        if (tick[0] == "kawuxing" && tick[1] == "rob_kan" && tick.Count >= 4) {
            table.RemoveRobbedKanTile(indexToPosition[int.Parse(tick[2])], int.Parse(tick[3]), true);
            return;
        }
        if (tick[1] == "reveal_kongs" && tick.Count >= 4) {
            table.StartCoroutine(RegionalTurnGameState.RefreshRevealedKongs(table, indexToPosition[int.Parse(tick[2])]));
            return;
        }
        if (tick[1] == "transfer" && tick.Count >= 3) {
            void Refresh() {
                if (recordPlayer_to_info.TryGetValue("self", out var self))
                    GameCanvas.Instance?.ChangeHandCards("InitHandCardsFromRecord", 0, self.tileList.ToArray(), null);
                table.RefreshRecordHandDisplay();
            }
            var faces = JsonConvert.DeserializeObject<int[]>(tick[2]);
            if (GameCanvas.Instance?.PlayPublicSingleTileExchange(faces, indexToPosition, Refresh) != true) Refresh();
            return;
        }
        if (tick.Count < 4 || !int.TryParse(tick[2], out int actor)
            || !indexToPosition.TryGetValue(actor, out string seat) || !int.TryParse(tick[3], out int tile)) return;
        if (tick[1] == "bury") {
            GameCanvas.Instance?.ShowActionDisplay(seat, RegionalTurnGameState.Bury, "new_chinese");
            if (seat == "self") {
                var hand = recordPlayer_to_info[seat].tileList.ToArray();
                GameCanvas.Instance?.ChangeHandCards("InitHandCardsFromRecord", 0, hand, null);
            }
            table.Change3DTile("Buhua", tile, 0, seat, tick.Count > 4 && bool.TryParse(tick[4], out bool drawn) && drawn,
                null, concealedDiscard: true);
        } else if (tick[1] == "reveal") {
            var flowers = table.GetPosPanel(seat)?.buhuaPosition;
            if (flowers != null && flowers.childCount > 0)
                MahjongObjectPool.Instance?.Return(-1, flowers.GetChild(flowers.childCount - 1).gameObject);
            table.Change3DTile("SetDiscardWithoutAnimation", tile, 0, seat, false, null);
        }
    }
}
