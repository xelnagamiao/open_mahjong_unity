using UnityEngine;
using System;
using System.Threading.Tasks;
using NativeWebSocket;
using Newtonsoft.Json;

/// <summary>
/// 游戏状态网络管理器：<c>gamestate/*</c> 消息的前缀路由 + 回合制通用出站请求。
///
/// 入站：<c>gamestate/{rule}/{suffix}</c> 全部交给当前族 GameState（RuleRegistry.ActiveGameState）；
/// 本类不认识任何规则名，也不认识任何后缀语义。两段式公共消息（观战列表/表情/投票）在此直接处理。
/// </summary>
public class GameStateNetworkManager : MonoBehaviour {

    public static GameStateNetworkManager Instance { get; private set; }

    public SpectatorInfo[] LatestSpectatorList { get; private set; } = Array.Empty<SpectatorInfo>();
    public int SpectatorCount { get; private set; } = -1;
    public float SpectatorCountReceivedAt { get; private set; } = float.NegativeInfinity;
    public event Action SpectatorCountChanged;

    public void InvalidateSpectatorCount() {
        LatestSpectatorList = Array.Empty<SpectatorInfo>();
        SpectatorCount = -1;
        SpectatorCountReceivedAt = float.NegativeInfinity;
        SpectatorCountChanged?.Invoke();
    }


    private void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    /// <summary>
    /// 获取 websocket 连接（通过 NetworkManager）
    /// </summary>
    private WebSocket GetWebSocket() {
        return NetworkManager.Instance.GetWebSocket();
    }

    /// <summary>
    /// 处理游戏状态相关的服务器响应消息。
    /// </summary>
    public void HandleGameStateMessage(Response response) => TryHandleGameStateMessage(response);

    internal bool TryHandleGameStateMessage(Response response) {
        if (response.type == "gamestate/timeout_auto_moqie") {
            if (!string.IsNullOrEmpty(response.gamestate_id)
                && !string.IsNullOrEmpty(GameSession.Current.GamestateId)
                && response.gamestate_id != GameSession.Current.GamestateId) {
                return false;
            }
            bool active = response.timeout_auto_moqie ?? response.active ?? false;
            AutoActionPolicy.Current.ApplyServerTimeoutAutoMoqie(active);
            return true;
        }
        if (response.type == "gamestate/closed") {
            if (!string.IsNullOrEmpty(response.gamestate_id)
                && response.gamestate_id == UserDataManager.Instance.GamestateId) {
                PostGameNavigator.ExitToLobby(forceTeardown: true);
                NotificationManager.Instance.ShowTip("对局", false,
                    string.IsNullOrEmpty(response.message) ? "对局已结束" : response.message);
            }
            return false;
        }
        if (RuleRegistry.TryParseGameStateType(response.type, out string rule, out string suffix)) {
            bool snapshot = suffix == "game_start" || suffix == "reconnect";
            if (snapshot) {
                string origin = response.gamestate_id ?? response.game_info?.gamestate_id;
                string expected = AutoReconnect.ExpectedGameId;
                if (string.IsNullOrEmpty(expected)) expected = PlayerSession.Current.GamestateId;
                if (string.IsNullOrEmpty(expected)
                    && (GameSession.Current.IsGameActive || GameSession.Current.IsRealtimeSpectator))
                    expected = GameSession.Current.GamestateId;
                // A snapshot may initialize an idle table, but cannot replace an
                // active game or the game selected by a pending spectator entry.
                if (!string.IsNullOrEmpty(expected) && !string.IsNullOrEmpty(origin)
                    && origin != expected) return false;
            }
            // Login can reconnect the transport before the player accepts table
            // restoration. An explicit start/reconnect snapshot establishes the table;
            // broadcasts received on the login screen belong to the old session.
            if (suffix != "game_start" && suffix != "reconnect") {
                if (string.IsNullOrEmpty(GameSession.Current.RoomRule)) return false;
                // Only a start/reconnect snapshot can establish another game.
                // Delayed actions or settlement from the previous game must not
                // replace the current rule instance or finish the new table.
                if (!string.IsNullOrEmpty(response.gamestate_id)
                    && response.gamestate_id != GameSession.Current.GamestateId) return false;
            }
            if (!SettlementSync.Accept(response.settlement_sync, snapshot, response.received_monotonic)) return !snapshot;
            if ((suffix == "show_result" || suffix == "show_shuhewei")
                && !SettlementSync.Present(response.settlement_sync, response.settlement_sync?.restore == true)) {
                SettlementSync.ApplyReadyStatus();
                return true;
            }
            IGameState state = ResolveGameStateForMessage(rule, suffix, response.game_info?.sub_rule);
            if (state == null) {
                Debug.LogWarning($"没有可承载的族 GameState: {response.type}");
                return false;
            }
            bool handled = false;
            SettlementSync.Dispatch(response, () => {
                handled = state.HandleMessage(suffix, response);
                if (!handled)
                    Debug.LogWarning($"族 {state.StateId} 未处理的游戏状态消息: {response.type}");
            });
            if (snapshot && response.timeout_auto_moqie.HasValue) {
                AutoActionPolicy.Current.ApplyServerTimeoutAutoMoqie(response.timeout_auto_moqie.Value);
            }
            if (snapshot && response.settlement_restore != null) {
                foreach (Response restored in response.settlement_restore) HandleGameStateMessage(restored);
            }
            SettlementSync.ApplyReadyStatus();
            if (snapshot && handled && !GameSession.Current.IsRealtimeSpectator
                && NetworkManager.Instance?.AwaitingTableSync != true) AutoReconnect.OnGameRestored();
            return handled;
        }

        if (response.type == "switch_seat" || response.type == "refresh_player_tag_list") {
            if (string.IsNullOrEmpty(GameSession.Current.RoomRule)) return false;
            if (!string.IsNullOrEmpty(response.gamestate_id)
                && response.gamestate_id != GameSession.Current.GamestateId) return false;
        }
        switch (response.type) {
            case "switch_seat":
                HandleSwitchSeat(response);
                break;
            case "refresh_player_tag_list":
                HandleRefreshPlayerTagList(response);
                break;
            case "gamestate/get_spectator_list":
                HandleGetSpectatorListResponse(response);
                break;
            case "gamestate/broadcast_sticker":
                HandleBroadcastSticker(response);
                break;
            case "gamestate/unlimited_update":
                if (response.gamestate_id == NormalGameStateManager.Instance.gamestateId
                    && NormalGameStateManager.Instance.IsGameActive)
                    UnlimitedRoundPanel.Instance?.ApplyState(response.unlimited_info);
                break;
            case "gamestate/vote_update":
                HandleVoteUpdate(response);
                break;
            case "gamestate/vote_end":
                HandleVoteEnd(response);
                break;
            default:
                Debug.LogWarning($"未知的游戏状态消息类型: {response.type}");
                break;
        }
        return true;
    }

    /// <summary>
    /// 决定这条消息由哪个族实例处理：
    /// - game_start（新对局/重连/下一局）或尚无族实例：按消息里的 rule 段建/换族；
    /// - 消息属于另一个已注册族：换族；
    /// - 其余（含 GB/nanque 等出站通道回包）沿用当前族，不因通道名切换实例。
    /// </summary>
    private static IGameState ResolveGameStateForMessage(string rule, string suffix, string subRule) {
        subRule ??= rule == RuleRegistry.Current?.RuleId ? RuleRegistry.CurrentSubRule : null;
        IGameState active = RuleRegistry.ActiveGameState;
        if (active == null || suffix == "game_start") {
            return RuleRegistry.SetCurrent(rule, subRule);
        }
        if (RuleRegistry.TryResolve(rule, subRule, out RuleManifest manifest) && manifest != RuleRegistry.Current) {
            return RuleRegistry.SetCurrent(rule, subRule);
        }
        return active;
    }

    /// <summary>
    /// 处理换位消息
    /// </summary>
    private void HandleSwitchSeat(Response response) {
        Debug.Log($"收到换位消息: {response.message}");
        NormalGameStateManager.Instance.HandleSwitchSeat(response.switch_seat_info.current_round);
    }

    /// <summary>
    /// 处理刷新玩家标签列表消息
    /// </summary>
    private void HandleRefreshPlayerTagList(Response response) {
        Debug.Log($"收到刷新玩家标签列表消息: {response.message}");
        RefreshPlayerTagListInfo tagInfo = response.refresh_player_tag_list_info;
        NormalGameStateManager.Instance.RefreshPlayerTagList(tagInfo.player_to_tag_list);
    }

    /// <summary>
    /// 处理获取观战列表响应
    /// </summary>
    private void HandleGetSpectatorListResponse(Response response) {
        if (response.success) LatestSpectatorList = response.spectator_list ?? Array.Empty<SpectatorInfo>();
        SpectatorCount = response.success ? 0 : -1;
        if (response.success && response.spectator_list != null)
            foreach (var item in response.spectator_list) if (item != null) SpectatorCount++;
        SpectatorCountReceivedAt = Time.realtimeSinceStartup;
        SpectatorCountChanged?.Invoke();
        Debug.Log($"收到观战列表: {response.message}");
        SpectatorPanel.Instance?.GetSpectatorListResponse(response.success, response.message, response.spectator_list);
        EventDetailPanel.Instance?.OnSpectatorList(response.spectator_list);
    }

    // ========== 游戏状态相关的发送方法 ==========

    /// <summary>
    /// 发送国标卡牌方法（切牌）
    /// </summary>
    public async void SendChineseGameTile(bool cutClass, int tileId, int cutIndex) {
        if (NetworkManager.Instance.TableInputHeld) return;
        if (NormalGameStateManager.Instance.IsRealtimeSpectator) return;
        try {
            var request = new SendChineseGameTileRequest {
                type = $"gamestate/{OutboundChannel}/cut_tile",
                cutClass = cutClass,
                TileId = tileId,
                cutIndex = cutIndex,
                gamestate_id = UserDataManager.Instance.GamestateId,
                action_tick = NormalGameStateManager.Instance != null
                    ? NormalGameStateManager.Instance.LastAskActionTick
                    : (int?)null
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发送切牌消息失败: {e.Message}");
        }
    }

    /// <summary>
    /// 发送吃碰杠回应
    /// </summary>
    public async void SendAction(string action, int targetTile, int chiComboIndex = 0, System.Collections.Generic.List<int> selectedTiles = null, string choiceId = null) {
        if (NetworkManager.Instance.TableInputHeld) return;
        if (NormalGameStateManager.Instance.IsRealtimeSpectator) return;
        try {
            var request = new SendActionRequest {
                type = $"gamestate/{OutboundChannel}/send_action",
                gamestate_id = UserDataManager.Instance.GamestateId,
                action = action,
                settlement_id = action == "ready" || action == "dealer_continue" || action == "dealer_end" ? SettlementSync.ResultId : null,
                targetTile = targetTile,
                chiComboIndex = chiComboIndex,
                action_tick = NormalGameStateManager.Instance.LastAskActionTick,
                selectedTiles = selectedTiles != null ? selectedTiles.ToArray() : null,
                choice_id = choiceId,
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发送操作消息失败: {e.Message}");
        }
    }

    /// <summary>回合制出站通道段：由当前规则清单声明（默认 "GB"）。</summary>
    private static string OutboundChannel => RuleRegistry.Current?.OutboundChannel ?? "GB";

    internal static string ReadyDeclarationChannelFor(RuleManifest manifest) {
        string channel = manifest?.OutboundChannel ?? "GB";
        // GB 的普通出牌与吃碰共用入口；立直/报听仍走服务端保留的 riichi 入口。
        return channel == "GB" ? "riichi" : channel;
    }

    public async void SetRyuukyokuTenpai(bool tenpai) {
        if (NetworkManager.Instance.TableInputHeld) return;
        if (NormalGameStateManager.Instance.IsRealtimeSpectator) return;
        try {
            var request = new SetRyuukyokuTenpaiRequest {
                type = "gamestate/riichi/set_ryuukyoku_tenpai",
                gamestate_id = UserDataManager.Instance.GamestateId,
                tenpai = tenpai
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发送流局听牌申报失败: {e.Message}");
        }
    }

    public async void SendWashizuHandOrder(int[] tiles, int[] keys, int drawIndex, bool drawPinned, int round, int revision, int requestId) {
        if (NetworkManager.Instance.TableInputHeld) return;
        if (GameSession.Current.IsRealtimeSpectator || !WashizuTile.IsRealtimeSubRule(GameSession.Current.SubRule)) return;
        try {
            var request = new {
                type = GameSession.Current.SubRule == GuobiaoGameState.TransparentRealtimeSubRule
                    ? "gamestate/guobiao/reorder_hand" : "gamestate/riichi/reorder_hand", gamestate_id = UserDataManager.Instance.GamestateId,
                tiles, keys, draw_index = drawIndex, draw_pinned = drawPinned,
                round_index = round, revision, request_id = requestId
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发送手牌排列失败: {e.Message}");
        }
    }

    /// <summary>
    /// 发送对局表情包（格式 pack/id，如 turtle/3）。实时观战者不发送。
    /// </summary>
    public async void SendSticker(string sticker) {
        if (NormalGameStateManager.Instance.IsRealtimeSpectator) return;
        if (string.IsNullOrEmpty(sticker)) return;
        try {
            var request = new SendStickerRequest {
                type = "gamestate/send_sticker",
                gamestate_id = UserDataManager.Instance.GamestateId,
                sticker = sticker
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发送表情包失败: {e.Message}");
        }
    }

    private void HandleBroadcastSticker(Response response) {
        if (response?.sticker_info == null) return;
        GameCanvas.Instance.ShowSticker(
            response.sticker_info.original_player_index,
            response.sticker_info.player_index,
            response.sticker_info.sticker);
    }

    // ========== 房间对局投票暂停/结束 ==========

    public async void SendUnlimitedEnd(bool withdrawn) {
        if (NormalGameStateManager.Instance.IsRealtimeSpectator) return;
        try {
            var request = new {
                type = "gamestate/unlimited_end",
                gamestate_id = UserDataManager.Instance.GamestateId,
                withdrawn
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发送结束／回归游戏失败: {e.Message}");
        }
    }

    private void HandleVoteUpdate(Response response) {
        VotePanel.Instance?.ApplyState(response.vote_info);
        ClearGameTimerIfVoteRequires(response.vote_info);
    }

    private void HandleVoteEnd(Response response) {
        if (!string.IsNullOrEmpty(response.gamestate_id)
            && response.gamestate_id != UserDataManager.Instance.GamestateId) return;
        VotePanel.Instance?.Hide();
        ClearGameActionTimer();
        // 投票结束对局通过：直接回主菜单（强制清理对局场景）
        PostGameNavigator.ExitToLobby(forceTeardown: true);
    }

    /// <summary>
    /// 对局已真正挂起或即将结束时，清掉客户端步时/操作 UI。
    /// 注意：pause_pending 仍在等当前这一步做完，不可 ClearAction（否则人不能操作，只能耗时摸切）。
    /// </summary>
    private static void ClearGameTimerIfVoteRequires(VoteInfo info) {
        if (info == null || string.IsNullOrEmpty(info.phase)) return;
        switch (info.phase) {
            case "voting" when info.vote_type == "redeal" || info.vote_type == "early_birds":
            case "paused":
            case "resume_voting":
            case "resume_countdown":
                ClearGameActionTimer();
                break;
        }
    }

    private static void ClearGameActionTimer() {
        NormalGameStateManager.Instance.SwitchCurrentPlayer("None", "ClearAction", 0);
    }

    /// <summary>发起投票（vote_type: "pause" / "end"）。仅自定义房间对局真人玩家可发。</summary>
    public async void SendVoteStart(string voteType, int? dealId = null) {
        if (NormalGameStateManager.Instance.IsRealtimeSpectator) return;
        try {
            var request = new VoteStartRequest {
                type = "gamestate/vote_start",
                gamestate_id = UserDataManager.Instance.GamestateId,
                vote_type = voteType, deal_id = dealId,
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发起投票失败: {e.Message}");
        }
    }

    /// <summary>提交投票（vote: "agree" / "refuse"）。</summary>
    public async void SendVoteResponse(string vote, string exchangeVoteId = null) {
        if (NormalGameStateManager.Instance.IsRealtimeSpectator) return;
        try {
            var request = new VoteResponseRequest {
                type = "gamestate/vote_response",
                gamestate_id = UserDataManager.Instance.GamestateId,
                vote = vote, exchange_vote_id = exchangeVoteId,
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"提交投票失败: {e.Message}");
        }
    }

    /// <summary>请求解除暂停。</summary>
    public async void SendVoteResume() {
        if (NormalGameStateManager.Instance.IsRealtimeSpectator) return;
        try {
            var request = new VoteResumeRequest {
                type = "gamestate/vote_resume",
                gamestate_id = UserDataManager.Instance.GamestateId,
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"请求解除暂停失败: {e.Message}");
        }
    }

    /// <summary>
    /// 获取观战列表
    /// </summary>
    public async void GetSpectatorList() {
        try {
            var request = new GetSpectatorListRequest {
                type = "gamestate/get_spectator_list"
            };
            Debug.Log($"发送获取观战列表消息: {request.type}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"获取观战列表失败: {e.Message}");
            SpectatorPanel.Instance?.GetSpectatorListResponse(false, e.Message, null);
        }
    }

    /// <summary>
    /// 添加观战
    /// </summary>
    public async void AddSpectator(string gamestate_id) {
        if (LobbyStateGuard.BlockIfInMatchQueueForSpectator()) return;
        if (GameSessionGuard.BlockIfExclusiveSessionForDelayedSpectate("进入延时观战")) return;

        try {
            if (NetworkManager.HasPendingMatchSpectatorSession) {
                NetworkManager.Instance?.LeaveMatchSpectator();
            }
            GameRecordManager.PrepareDelayedSpectatorSession(gamestate_id);
            var request = new AddSpectatorRequest {
                type = "gamestate/GB/add_spectator",
                gamestate_id = gamestate_id
            };
            Debug.Log($"发送添加观战消息: {request.type}, gamestate_id: {gamestate_id}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            GameRecordManager.ClearDelayedSpectatorSessionIfMatching(gamestate_id);
            Debug.LogError($"添加观战失败: {e.Message}");
            NotificationManager.Instance.ShowTip("观战", false, $"添加观战失败: {e.Message}");
        }
    }

    /// <summary>
    /// 移除观战
    /// </summary>
    public async System.Threading.Tasks.Task RemoveSpectator(string gamestate_id) {
        var request = new RemoveSpectatorRequest {
            type = "gamestate/GB/remove_spectator",
            gamestate_id = gamestate_id
        };
        Debug.Log($"发送移除观战消息: {request.type}, gamestate_id: {gamestate_id}");
        await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
    }

    /// <summary>
    /// 立直切牌请求
    /// </summary>
    public async void SendRiichiCut(bool cutClass, int tileId, int cutIndex) {
        if (NetworkManager.Instance.TableInputHeld) return;
        if (NormalGameStateManager.Instance.IsRealtimeSpectator) return;
        try {
            var request = new SendChineseGameTileRequest {
                type = $"gamestate/{ReadyDeclarationChannelFor(RuleRegistry.Current)}/riichi_cut",
                cutClass = cutClass,
                TileId = tileId,
                cutIndex = cutIndex,
                gamestate_id = UserDataManager.Instance.GamestateId,
                action_tick = NormalGameStateManager.Instance != null
                    ? NormalGameStateManager.Instance.LastAskActionTick
                    : (int?)null
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发送立直切牌消息失败: {e.Message}");
        }
    }
}
