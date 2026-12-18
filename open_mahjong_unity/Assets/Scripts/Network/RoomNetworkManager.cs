using UnityEngine;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NativeWebSocket;
using Newtonsoft.Json;

/// <summary>
/// 房间网络管理器 - 处理所有房间相关的网络通信
/// </summary>
public partial class RoomNetworkManager : MonoBehaviour {

    public static RoomNetworkManager Instance { get; private set; }

    /// <summary>
    /// 待进入的房间 ID。JoinRoom 设为具体 roomId；SyncMyRoom 设为 "*" 表示接受任意权威同步。
    /// 为空表示未请求进入，大厅中收到的滞后 refresh_room_info 应忽略，避免错误跳进房间页。
    /// </summary>
    private string _pendingEnterRoomId;
    private string _roomInstanceId;
    private string _leavingRoomId;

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
    /// 处理房间相关的服务器响应消息
    /// </summary>
    public void HandleRoomMessage(Response response) {
        switch (response.type) {
            case "room/minecraft_reveal_end":
                minecraftShares.Remove(response.request_id);
                RefreshMinecraftSharing();
                break;
            case "room/minecraft_reveal_prompt":
                if (!string.IsNullOrEmpty(response.request_id)) {
                    bool live = response.allow_live;
                    NotificationManager.Instance?.ShowModal(
                        live ? "公开本场手牌？" : "公开当前手牌？",
                        live ? "Minecraft 牌桌旁的所有人都能实时看到你的手牌和后续摸牌。换位、连庄、下一小局均继续公开，直到整场结束或你主动停止。"
                             : "Minecraft 实体桌旁的所有玩家都能看到你的当前手牌。之后的摸牌不会自动公开。",
                        new MessageAction("公开", () => RespondMinecraftHandReveal(response.request_id, true, live)),
                        new MessageAction("拒绝", () => RespondMinecraftHandReveal(response.request_id, false)));
                }
                break;
            case "room/create_room_done":
                HandleCreateRoomResponse(response);
                break;
            case "room/get_room_list":
                HandleGetRoomListResponse(response);
                break;
            case "room/refresh_room_info":
                HandleGetRoomInfoResponse(response);
                break;
            case "room/sync_not_in_room":
                HandleSyncNotInRoomResponse(response);
                break;
            case "room/join_room_done":
                HandleJoinRoomResponse(response);
                break;
            case "room/leave_room_done":
                HandleLeaveRoomResponse(response);
                break;
            default:
                Debug.LogWarning($"未知的房间消息类型: {response.type}");
                break;
        }
    }

    private readonly HashSet<string> minecraftShares = new HashSet<string>();
    private GameObject minecraftStop;

    private void RefreshMinecraftSharing() {
        if (minecraftShares.Count == 0) {
            if (minecraftStop) Destroy(minecraftStop);
            minecraftStop = null;
            return;
        }
        if (minecraftStop || !NotificationManager.Instance) return;
        minecraftStop = new GameObject("MinecraftStopSharing", typeof(RectTransform),
            typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button));
        var rect = (RectTransform)minecraftStop.transform;
        rect.SetParent(NotificationManager.Instance.ModalRoot, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1);
        rect.anchoredPosition = new Vector2(0, -8);
        rect.sizeDelta = new Vector2(228, 40);
        minecraftStop.GetComponent<UnityEngine.UI.Image>().color = new Color(.12f, .16f, .18f, .95f);
        var label = new GameObject("Label", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI))
            .GetComponent<TMPro.TextMeshProUGUI>();
        label.transform.SetParent(rect, false);
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.sizeDelta = Vector2.zero;
        label.alignment = TMPro.TextAlignmentOptions.Center;
        label.fontSize = 20;
        label.raycastTarget = false;
        label.text = "停止公开 MC 手牌";
        minecraftStop.GetComponent<UnityEngine.UI.Button>().onClick.AddListener(() => {
            foreach (string id in new List<string>(minecraftShares))
                RespondMinecraftHandReveal(id, false, false, true);
        });
    }

    private async void RespondMinecraftHandReveal(string requestId, bool accept, bool live = false, bool revoke = false) {
        try {
            await GetWebSocket().SendText(JsonConvert.SerializeObject(new {
                type = "room/minecraft_reveal_response", request_id = requestId, accept, live, revoke
            }));
            if (revoke) minecraftShares.Remove(requestId);
            else if (live && accept) minecraftShares.Add(requestId);
            RefreshMinecraftSharing();
        } catch (Exception error) {
            Debug.LogWarning("手牌公开响应发送失败: " + error.Message);
        }
    }

    /// <summary>
    /// 处理创建房间响应
    /// </summary>
    private void HandleCreateRoomResponse(Response response) {
        if (!response.success || response.room_info == null || string.IsNullOrEmpty(response.room_info.room_id)) {
            CancelPendingRoomEntry();
            NotificationManager.Instance.ShowTip(
                "create_room",
                false,
                string.IsNullOrEmpty(response.message) ? "创建房间失败" : response.message
            );
            return;
        }

        EventDetailPanel.Instance?.HideVenueCreate();
        _pendingEnterRoomId = response.room_info.room_id;
        NotificationManager.Instance.ShowTip("create_room", true, "创建房间成功");
        HandleGetRoomInfoResponse(response);
    }

    /// <summary>
    /// 处理获取房间列表响应（根据服务端回显的 show_tip 决定是否显示 tips）
    /// </summary>
    private void HandleGetRoomListResponse(Response response) {
        if (EventNetworkManager.Instance != null && EventNetworkManager.Instance.TryConsumePendingRoomListEventId(out _)) {
            EventNetworkManager.Instance.HandleVenueRoomList(response);
            return;
        }
        RoomListPanel.Instance?.GetRoomListResponse(response.success, response.message, response.room_list);
        if (response.show_tip) {
            NotificationManager.Instance.ShowTip("get_room_list", true, "刷新房间列表成功");
        }
    }

    /// <summary>
    /// 处理获取房间信息响应。
    /// 仅在「当前用户确实在房间内」且「已在房间页 / 正在请求进入 / 重连同步」时应用，
    /// 避免退出房间后滞后的 refresh_room_info 把用户错误带回房间页。
    /// </summary>
    private void HandleGetRoomInfoResponse(Response response) {
        Debug.Log("处理房间信息更新");
        if (!response.success || response.room_info == null) {
            Debug.LogWarning($"忽略无效的 refresh_room_info: success={response.success}");
            return;
        }

        int myId = UserDataManager.Instance.UserId;
        int[] playerList = response.room_info.player_list;
        bool iAmInRoom = playerList != null && Array.IndexOf(playerList, myId) >= 0;
        if (!iAmInRoom) {
            Debug.Log("忽略 refresh_room_info：当前用户不在 player_list 中");
            return;
        }

        if (!string.IsNullOrEmpty(pendingInvitationInstance)
            && response.room_info.instance_id != pendingInvitationInstance) return;
        string roomId = response.room_info.room_id;
        string currentWindow = WindowsManager.Instance.GetCurrentWindow();
        bool onRoomPage = currentWindow == "room";
        bool pendingOk = _pendingEnterRoomId == "*"
            || (!string.IsNullOrEmpty(_pendingEnterRoomId) && _pendingEnterRoomId == roomId);
        bool reconnectLobbySync = AutoReconnect.IsActive && !AutoReconnect.ExpectGameRestore;

        // 退出成功前仍是房间成员，必须接收更新；退出被拒绝时也不能屏蔽终局解锁广播。
        bool currentRoom = UserDataManager.Instance.RoomId == roomId;
        if (!pendingOk && !reconnectLobbySync && !currentRoom) return;
        if (currentRoom && !pendingOk && !string.IsNullOrEmpty(_roomInstanceId)
            && !string.IsNullOrEmpty(response.room_info.instance_id)
            && _roomInstanceId != response.room_info.instance_id) return;
        if (!onRoomPage && !pendingOk && !reconnectLobbySync && !currentRoom) {
            Debug.Log("忽略 refresh_room_info：未处于房间页且无匹配的待进入请求");
            return;
        }

        _roomInstanceId = response.room_info.instance_id;
        UserDataManager.Instance.SetRoomId(roomId);
        if (ShouldNavigateToRoomOnRefresh(roomId)) {
            WindowsManager.Instance.SwitchWindow("room");
        }
        ClearPendingRoomEntry();
        RoomPanel.Instance.GetRoomInfoResponse(
            response.success,
            response.message,
            response.room_info
        );
        AutoReconnect.OnRoomSyncDone();
        SharedRoomInvite.OnLobbySynchronized();
    }

    public void AcceptForcedRoomEntry(RoomInfo roomInfo) {
        if (roomInfo == null || string.IsNullOrEmpty(roomInfo.room_id)) return;
        _pendingEnterRoomId = roomInfo.room_id;
        HandleGetRoomInfoResponse(new Response {
            type = "room/refresh_room_info",
            success = true,
            message = "管理员组桌",
            room_info = roomInfo
        });
    }

    private void HandleSyncNotInRoomResponse(Response response) {
        Debug.Log($"房间同步: {response.message}");
        ClearPendingRoomEntry();
        if (AutoReconnect.IsActive && AutoReconnect.ExpectGameRestore) {
            ClearStaleLobbyState();
        } else {
            // A login sync also reports that the player is not in a room.
            // Only announce a departure when there actually was a room to leave.
            bool hadRoom = !string.IsNullOrEmpty(UserDataManager.Instance.RoomId)
                && UserDataManager.Instance.RoomId != UserDataManager.ROOM_ID_NONE;
            ApplyLeftRoomState(silent: AutoReconnect.IsActive || !hadRoom);
        }
        AutoReconnect.OnRoomSyncDone();
        SharedRoomInvite.OnLobbySynchronized();
    }

    private bool ShouldNavigateToRoomOnRefresh(string roomId) {
        if (AutoReconnect.IsActive) {
            if (AutoReconnect.ExpectGameRestore) return false;
            return AutoReconnect.OriginalWindow == "room";
        }
        string current = WindowsManager.Instance.GetCurrentWindow();
        if (current == "game") return false;
        if (current == "room") return true;
        if (_pendingEnterRoomId == "*") return true;
        if (!string.IsNullOrEmpty(_pendingEnterRoomId) && _pendingEnterRoomId == roomId) return true;
        return false;
    }

    /// <summary>加入/创建失败（error_message）时取消待进入状态，避免后续滞后广播误跳转。</summary>
    public void CancelPendingRoomEntry() {
        if (!string.IsNullOrEmpty(_pendingEnterRoomId)) {
            Debug.Log($"取消待进入房间: {_pendingEnterRoomId}");
        }
        ClearPendingRoomEntry();
    }

    private void ClearPendingRoomEntry() {
        _pendingEnterRoomId = null;
        pendingInvitationInstance = null;
    }

    /// <summary>
    /// 处理加入房间响应
    /// </summary>
    private void HandleJoinRoomResponse(Response response) {
        Debug.Log($"加入房间响应: {response.success}, {response.message}");
        if (response.success) {
            NotificationManager.Instance.ShowTip("join_room", true, "加入房间成功");
            // 房间信息由随后的 refresh_room_info 下发并跳转
        } else {
            ClearPendingRoomEntry();
            NotificationManager.Instance.ShowTip(
                "join_room",
                false,
                string.IsNullOrEmpty(response.message) ? "加入房间失败" : response.message
            );
        }
    }

    /// <summary>
    /// 处理离开房间响应
    /// </summary>
    private void HandleLeaveRoomResponse(Response response) {
        Debug.Log($"离开房间响应: {response.success}, {response.message}");
        if (response.success) {
            string current = UserDataManager.Instance.RoomId;
            if (!string.IsNullOrEmpty(response.room_id) && response.room_id != current
                && response.room_id != _leavingRoomId) return;
            if (response.room_id == current && !string.IsNullOrEmpty(_roomInstanceId)
                && !string.IsNullOrEmpty(response.room_instance_id)
                && _roomInstanceId != response.room_instance_id) return;
            // An old leave acknowledgment must not clear a newly joined lobby.
            if (current != UserDataManager.ROOM_ID_NONE && !string.IsNullOrEmpty(response.room_id)
                && current != response.room_id) return;
            _leavingRoomId = null;
            ApplyLeftRoomState();
        }
    }

    /// <summary>
    /// 离开/解散房间后重置客户端房间状态与 UI。
    /// </summary>
    public void ApplyLeftRoomState(bool silent = false) {
        bool leavingRoomPage = UserDataManager.Instance.RoomId != UserDataManager.ROOM_ID_NONE
            && WindowsManager.Instance.GetCurrentWindow() == "room";
        ClearPendingRoomEntry();
        ClearStaleLobbyState();
        if (leavingRoomPage) {
            WindowsManager.Instance.ReturnAfterLeavingRoom();
        }
        GetRoomList(showTipOnSuccess: false);
        if (!silent) {
            NotificationManager.Instance.ShowTip("leave_room", true, "离开房间成功");
        }
    }

    /// <summary>仅清理房间 ID 与 RoomPanel，不切换窗口（对局恢复期间用）。</summary>
    public void ClearStaleLobbyState() {
        _roomInstanceId = null;
        UserDataManager.Instance.SetRoomId("");
        RoomPanel.Instance?.ClearRoomState();
    }

    /// <summary>登出/重登：清掉待进入房间与大厅房间号缓存，不切窗口、不发退房请求。</summary>
    public void ResetForSessionEnd() {
        minecraftShares.Clear();
        RefreshMinecraftSharing();
        _leavingRoomId = null;
        ClearPendingRoomEntry();
        ClearStaleLobbyState();
    }

    // ========== 房间相关的发送方法 ==========

    private static bool BlockRoomEntryRequest() {
        return LobbyStateGuard.BlockIfInMatchQueueForRoom();
    }

    private bool TryBeginCreateRequest() {
        if (BlockRoomEntryRequest()) return false;
        _leavingRoomId = null;
        _pendingEnterRoomId = "*";
        return true;
    }

    /// <summary>解析场景复现主种子；未开启场景复现时返回空字符串。</summary>
    private static bool TryResolveRandomSeed(string raw, out string seedHex, out string error) {
        seedHex = "";
        error = null;
        if (string.IsNullOrEmpty(raw)) {
            return true;
        }
        return MasterSeedInputValidator.TryNormalizeHex(raw, out seedHex, out error);
    }

    /// <summary>
    /// 创建国标房间
    /// </summary>
    public async void Create_GB_Room(GB_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }

            var request = new CreateGBRoomRequest {
                type = "room/create_GB_room",
                rule = config.Rule,
                claim_protection = config.ClaimProtection,
                sub_rule = config.SubRule ?? "guobiao/standard",
                roomname = config.RoomName,
                gameround = config.GameRound,
                roundTimerValue = config.RoundTimer,
                stepTimerValue = config.StepTimer,
                tips = config.Tips,
                count_tips = config.CountTips,
                pointer_tips = config.PointerTips,
                password = config.Password,
                random_seed = randomSeed,
                duplicate_key = config.DuplicateKey,
                use_flowers = config.SubRule != "guobiao/lanshi" && config.UseFlowers,
                no_joker_bonus = config.NoJokerBonus, black_flower_progressive = config.BlackFlowerProgressive,
                joker_multi_wait = GuobiaoGameState.IsJokerSubRule(config.SubRule) && config.JokerMultiWait,
                tian_di_ren_he = (config.SubRule == "guobiao/standard" || config.SubRule == GuobiaoGameState.SanmaSubRule || config.SubRule == GuobiaoGameState.BloodBattleSubRule) && config.TianDiRenHe,
                jinluo_mode = config.JinluoMode, jinluo_weather = config.JinluoWeather,
                open_cuohe = config.CuoHe,
                cuohe_type = config.CuoheType,
                hepai_limit = config.HepaiLimit,
                tourist_limit = config.TouristLimit,
                allow_spectator = config.AllowSpectator,
                tactical_call = config.TacticalCall,
                event_id = string.IsNullOrEmpty(config.EventId) ? null : config.EventId
            };
            Debug.Log($"发送创建房间消息: {config.RoomName}, {config.GameRound}, {config.Password}, {config.SubRule}, {config.RoundTimer}, {config.StepTimer}, {config.Tips}, RandomSeed: {randomSeed}, CuoHe: {config.CuoHe}, CuoheType: {config.CuoheType}, HepaiLimit: {config.HepaiLimit}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }

    /// <summary>
    /// 创建青雀房间（规则字符串使用 qingque13，去掉错和配置，其他与国标类似）
    /// </summary>
    public async void Create_Qingque_Room(Qingque_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }

            var request = new CreateGBRoomRequest {
                type = "room/create_Qingque_room",
                rule = config.Rule,
                claim_protection = config.ClaimProtection,
                sub_rule = config.SubRule ?? "qingque/standard",
                roomname = config.RoomName,
                gameround = config.GameRound,
                unlimited_rounds = config.UnlimitedRounds,
                roundTimerValue = config.RoundTimer,
                stepTimerValue = config.StepTimer,
                tips = config.Tips,
                count_tips = config.CountTips,
                pointer_tips = config.PointerTips,
                password = config.Password,
                random_seed = randomSeed,
                open_cuohe = false,
                hepai_limit = 1,
                tourist_limit = config.TouristLimit,
                allow_spectator = config.AllowSpectator,
                tactical_call = config.TacticalCall,
                event_id = string.IsNullOrEmpty(config.EventId) ? null : config.EventId
            };
            Debug.Log($"发送创建青雀房间消息: {config.RoomName}, {config.GameRound}, {config.Password}, {config.SubRule}, {config.RoundTimer}, {config.StepTimer}, {config.Tips}, RandomSeed: {randomSeed}, TouristLimit: {config.TouristLimit}, AllowSpectator: {config.AllowSpectator}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }

    /// <summary>创建指定子规则的香港麻将房间。</summary>
    public async void Create_Vietnamese_Room(Vietnamese_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string seed, out string error)) {
                CancelPendingRoomEntry(); NotificationManager.Instance.ShowTip("create_room",false,error); return;
            }
            var request = new {
                type="room/create_Vietnamese_room",rule="vietnamese",sub_rule=config.SubRule??VietnameseGameState.Classic160,
                roomname=config.RoomName,gameround=config.GameRound,password=config.Password,random_seed=seed,
                roundTimerValue=config.RoundTimer,stepTimerValue=config.StepTimer,tips=config.Tips,
                count_tips=config.CountTips,pointer_tips=config.PointerTips,tourist_limit=config.TouristLimit,
                allow_spectator=config.AllowSpectator,event_id=string.IsNullOrEmpty(config.EventId)?null:config.EventId,
                detailed_config=config.NormalizedConfig(),
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry(); Debug.LogError($"创建越南麻将房间失败: {e.Message}");
        }
    }

    public async void Create_HongKong_Room(HongKong_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string seed, out string error)) {
                CancelPendingRoomEntry(); NotificationManager.Instance.ShowTip("create_room",false,error); return;
            }
            var request = new {
                type="room/create_HongKong_room",rule="hongkong",sub_rule=config.SubRule??HongKongGameState.Qingzhang,
                roomname=config.RoomName,gameround=config.GameRound,password=config.Password,random_seed=seed,
                roundTimerValue=config.RoundTimer,stepTimerValue=config.StepTimer,tips=config.Tips,
                count_tips=config.CountTips,pointer_tips=config.PointerTips,tourist_limit=config.TouristLimit,
                allow_spectator=config.AllowSpectator,event_id=string.IsNullOrEmpty(config.EventId)?null:config.EventId,
                detailed_config=config.NormalizedConfig(),
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry(); Debug.LogError($"创建香港麻将房间失败: {e.Message}");
        }
    }

    public async void Create_Filipino_Room(Filipino_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string seed, out string error)) {
                CancelPendingRoomEntry(); NotificationManager.Instance.ShowTip("create_room",false,error); return;
            }
            var request = new {
                type="room/create_Filipino_room",rule="filipino",sub_rule=config.SubRule??FilipinoGameState.Classic16,
                roomname=config.RoomName,gameround=config.GameRound,password=config.Password,random_seed=seed,
                roundTimerValue=config.RoundTimer,stepTimerValue=config.StepTimer,tips=config.Tips,
                count_tips=config.CountTips,pointer_tips=config.PointerTips,tourist_limit=config.TouristLimit,
                allow_spectator=config.AllowSpectator,event_id=string.IsNullOrEmpty(config.EventId)?null:config.EventId,
                detailed_config=config.NormalizedConfig(),
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry(); Debug.LogError($"创建菲律宾麻将房间失败: {e.Message}");
        }
    }

    /// <summary>创建台湾麻将标准规则房间。</summary>
    public async void Create_Taiwan_Room(Taiwan_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }

            var request = new CreateTaiwanRoomRequest {
                type = "room/create_Taiwan_room",
                rule = "taiwan",
                sub_rule = config.SubRule ?? "taiwan/standard",
                roomname = config.RoomName,
                gameround = config.GameRound,
                roundTimerValue = config.RoundTimer,
                stepTimerValue = config.StepTimer,
                tips = config.Tips,
                count_tips = config.CountTips,
                pointer_tips = config.PointerTips,
                password = config.Password,
                random_seed = randomSeed,
                tourist_limit = config.TouristLimit,
                allow_spectator = config.AllowSpectator,
                open_cuohe = config.CuoHe,
                cuohe_type = config.CuoheType,
                detailed_config = config.DetailedConfig,
                event_id = string.IsNullOrEmpty(config.EventId) ? null : config.EventId
            };
            Debug.Log($"发送创建台湾麻将房间消息: {config.RoomName}, {config.GameRound}, {config.SubRule}, {config.RoundTimer}, {config.StepTimer}, Tips: {config.Tips}, RandomSeed: {randomSeed}, CuoHe: {config.CuoHe}, CuoheType: {config.CuoheType}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }

    /// <summary>Create a Zhongyong family room using the shared no-flower room DTO.</summary>
    public async void Create_Zhongyong_Room(Zhongyong_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }

            var request = new CreateGBRoomRequest {
                type = "room/create_Zhongyong_room",
                rule = "zhongyong",
                sub_rule = config.SubRule ?? "zhongyong/standard",
                roomname = config.RoomName,
                gameround = config.GameRound,
                roundTimerValue = config.RoundTimer,
                stepTimerValue = config.StepTimer,
                tips = config.Tips,
                count_tips = config.CountTips,
                pointer_tips = config.PointerTips,
                password = config.Password,
                random_seed = randomSeed,
                open_cuohe = false,
                hepai_limit = 0,
                tourist_limit = config.TouristLimit,
                allow_spectator = config.AllowSpectator,
                tactical_call = false,
                event_id = string.IsNullOrEmpty(config.EventId) ? null : config.EventId
            };
            Debug.Log($"发送创建中庸／南雀房间消息: {config.RoomName}, {config.GameRound}, {config.SubRule}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }

    /// <summary>创建不写统计、不存牌谱的虹雀 v1.6 原型房间。</summary>
    public async void Create_Hongque_Room(Zhongyong_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }
            var request = new CreateGBRoomRequest {
                type = "room/create_Hongque_room",
                rule = "hongque",
                sub_rule = config.SubRule,
                hongque_colourless = (config as HongqueWRoomConfig)?.Colourless ?? true,
                hongque_min_fan = (config as HongqueWRoomConfig)?.MinimumFan ?? 0,
                hongque_min_points = (config as HongqueWRoomConfig)?.MinimumPoints ?? 0,
                roomname = config.RoomName,
                gameround = config.GameRound,
                roundTimerValue = config.RoundTimer,
                stepTimerValue = config.StepTimer,
                tips = config.Tips,
                count_tips = config.CountTips,
                pointer_tips = config.PointerTips,
                password = config.Password,
                random_seed = randomSeed,
                open_cuohe = false,
                hepai_limit = 0,
                tourist_limit = config.TouristLimit,
                allow_spectator = config.AllowSpectator,
                tactical_call = true,
                hepai_way = string.IsNullOrEmpty(config.HepaiWay) ? "multi_ron" : config.HepaiWay,
                event_id = string.IsNullOrEmpty(config.EventId) ? null : config.EventId,
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }
    
    /// <summary>
    /// 创建古典麻将房间
    /// </summary>
    public async void Create_Classical_Room(Qingque_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }

            var request = new CreateGBRoomRequest {
                type = "room/create_Classical_room",
                rule = config.Rule,
                sub_rule = config.SubRule ?? "classical/standard",
                roomname = config.RoomName,
                gameround = config.GameRound,
                roundTimerValue = config.RoundTimer,
                stepTimerValue = config.StepTimer,
                tips = config.Tips,
                count_tips = config.CountTips,
                pointer_tips = config.PointerTips,
                password = config.Password,
                random_seed = randomSeed,
                open_cuohe = false,
                hepai_limit = 1,
                tourist_limit = config.TouristLimit,
                allow_spectator = config.AllowSpectator,
                event_id = string.IsNullOrEmpty(config.EventId) ? null : config.EventId
            };
            Debug.Log($"发送创建古典麻将房间消息: {config.RoomName}, {config.GameRound}, {config.SubRule}, {config.RoundTimer}, {config.StepTimer}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }

    public async void Create_Tuidao_Room(Qingque_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }

            var request = new CreateGBRoomRequest {
                type = "room/create_Guangdong_room",
                rule = "guangdong",
                sub_rule = TuidaoRuleBootstrap.SubRule,
                roomname = config.RoomName,
                gameround = config.GameRound,
                roundTimerValue = config.RoundTimer,
                stepTimerValue = config.StepTimer,
                tips = config.Tips,
                count_tips = config.CountTips,
                pointer_tips = config.PointerTips,
                password = config.Password,
                random_seed = randomSeed,
                open_cuohe = false,
                tactical_call = config.TacticalCall,
                hepai_limit = 0,
                tourist_limit = config.TouristLimit,
                allow_spectator = config.AllowSpectator,
                event_id = string.IsNullOrEmpty(config.EventId) ? null : config.EventId
            };
            Debug.Log($"发送创建推倒和房间消息: {config.RoomName}, {config.GameRound}, {config.SubRule}, {config.RoundTimer}, {config.StepTimer}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }

    public async void Create_Shanghai_Room(Qingque_Create_RoomConfig config, bool oneFanMinimum = false, bool qing3Hun2Peng2 = false, bool enableTianQiao = false, bool selfDrawExtraBase = false, bool forbidLajiheDadiao = false) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }

            var request = new CreateShanghaiRoomRequest {
                type = "room/create_Shanghai_room",
                rule = config.Rule,
                sub_rule = config.SubRule ?? "shanghai/qiaoma",
                roomname = config.RoomName,
                gameround = config.GameRound,
                roundTimerValue = config.RoundTimer,
                stepTimerValue = config.StepTimer,
                tips = config.Tips,
                count_tips = config.CountTips,
                pointer_tips = config.PointerTips,
                password = config.Password,
                random_seed = randomSeed,
                open_cuohe = false,
                hepai_limit = (config.SubRule ?? "shanghai/qiaoma") == "shanghai/qiaoma" && oneFanMinimum ? 1 : 0,
                detailed_config = (config.SubRule ?? "shanghai/qiaoma") == "shanghai/qiaoma"
                    ? new Dictionary<string, object> {
                        { ShanghaiHandCalculator.Qing3Hun2Peng2Key, qing3Hun2Peng2 },
                        { ShanghaiHandCalculator.EnableTianQiaoKey, enableTianQiao },
                        { ShanghaiHandCalculator.ForbidLajiheDadiaoKey, oneFanMinimum && forbidLajiheDadiao },
                    } : config.SubRule == LajiheHandCalculator.SubRule
                        ? new Dictionary<string, object> { { LajiheHandCalculator.SelfDrawExtraBaseKey, selfDrawExtraBase } } : null,
                tourist_limit = config.TouristLimit,
                allow_spectator = config.AllowSpectator,
                event_id = string.IsNullOrEmpty(config.EventId) ? null : config.EventId
            };
            Debug.Log($"发送创建上海敲麻麻将房间消息: {config.RoomName}, {config.GameRound}, {config.SubRule}, {config.RoundTimer}, {config.StepTimer}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }

    public async void Create_Shanxi_Room(Qingque_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }

            var request = new CreateGBRoomRequest {
                type = "room/create_Shanxi_room",
                rule = config.Rule,
                sub_rule = config.SubRule ?? "shanxi/mil2023",
                roomname = config.RoomName,
                gameround = config.GameRound,
                roundTimerValue = config.RoundTimer,
                stepTimerValue = config.StepTimer,
                tips = config.Tips,
                count_tips = config.CountTips,
                pointer_tips = config.PointerTips,
                password = config.Password,
                random_seed = randomSeed,
                open_cuohe = false,
                hepai_limit = 0,
                tourist_limit = config.TouristLimit,
                allow_spectator = config.AllowSpectator,
                event_id = string.IsNullOrEmpty(config.EventId) ? null : config.EventId
            };
            Debug.Log($"发送创建山西麻将房间消息: {config.RoomName}, {config.GameRound}, {config.SubRule}, {config.RoundTimer}, {config.StepTimer}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }

    /// <summary>
    /// 创建四川麻将（血战到底）房间
    /// </summary>
    public async void Create_Sichuan_Room(Sichuan_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }

            var request = new CreateSichuanRoomRequest {
                real_time = SichuanLobby.IsDuplicate(config.SubRule) ? config.RealTime : (bool?)null,
                hide_moqie = config.SubRule == SichuanLobby.DoublesDuplicateSubRule ? config.HideMoqie : (bool?)null,
                tactical_grace_seconds = SichuanLobby.IsDuplicate(config.SubRule) ? config.TacticalGraceSeconds : (int?)null,
                wall_source = config.WallSource,
                reuse_training_room = config.ReuseTrainingRoom,
                type = "room/create_Sichuan_room",
                rule = config.Rule,
                claim_protection = config.ClaimProtection,
                sub_rule = config.SubRule ?? "sichuan/standard",
                duplicate_key = string.IsNullOrEmpty(config.DuplicateKey) ? null : config.DuplicateKey,
                duplicate_round_count = config.DuplicateRoundCount > 0 ? config.DuplicateRoundCount : (int?)null,
                duplicate_sync_mode = config.DuplicateSyncMode,
                roomname = config.RoomName,
                gameround = config.GameRound,
                roundTimerValue = config.RoundTimer,
                stepTimerValue = config.StepTimer,
                tips = config.Tips,
                count_tips = config.CountTips,
                pointer_tips = config.PointerTips,
                show_moqie_hint = config.ShowMoqieHint,
                password = config.Password,
                random_seed = randomSeed,
                tourist_limit = config.TouristLimit,
                allow_spectator = config.AllowSpectator,
                tactical_call = config.TacticalCall,
                blood_battle = config.BloodBattle,
                hepai_limit = config.HepaiLimit,
                event_id = string.IsNullOrEmpty(config.EventId) ? null : config.EventId
            };
            Debug.Log($"发送创建四川麻将房间消息: {config.RoomName}, {config.GameRound}, {config.SubRule}, blood_battle={config.BloodBattle}, tactical_call={config.TacticalCall}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }

    /// <summary>
    /// 创建长沙麻将房间
    /// </summary>
    public async void Create_Changsha_Room(Changsha_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }

            var request = new CreateChangshaRoomRequest {
                type = "room/create_Changsha_room",
                rule = config.Rule,
                claim_protection = config.ClaimProtection,
                sub_rule = config.SubRule ?? "changsha/classic_double_bird",
                exchange_selection_seconds = config.ExchangeSelectionSeconds,
                first_exchange_wait_seconds = config.FirstExchangeWaitSeconds,
                early_birds_enabled = config.EarlyBirdsEnabled,
                big_hu_points_enabled = config.BigHuPointsEnabled,
                exchange_round_count = config.SubRule == ChangshaGameState.ExchangeSixSubRule ? config.ExchangeRoundCount : null,
                roomname = config.RoomName,
                gameround = config.GameRound,
                roundTimerValue = config.RoundTimer,
                stepTimerValue = config.StepTimer,
                tips = config.Tips,
                count_tips = config.CountTips,
                pointer_tips = config.PointerTips,
                password = config.Password,
                random_seed = randomSeed,
                tourist_limit = config.TouristLimit,
                allow_spectator = config.AllowSpectator,
                tactical_call = config.TacticalCall,
                open_kong_replacement_count = config.OpenKongReplacementCount,
                initial_hu_si_xi = config.InitialHuSiXi,
                initial_hu_ban_ban_hu = config.InitialHuBanBanHu,
                initial_hu_que_yi_se = config.InitialHuQueYiSe,
                initial_hu_liu_liu_shun = config.InitialHuLiuLiuShun,
                initial_hu_san_tong = config.InitialHuSanTong,
                bird_count = config.BirdCount,
                dealer_bird = config.DealerBird,
                base_score_no_dealer = config.BaseScoreNoDealer,
                small_hu_score = config.SmallHuScore,
                big_hu_score = config.BigHuScore,
                small_hu_self_draw_only = config.SmallHuSelfDrawOnly,
                score_cap_type = config.ScoreCapType,
                score_cap_value = config.ScoreCapType == "none" ? 0 : config.ScoreCapValue,
                event_id = string.IsNullOrEmpty(config.EventId) ? null : config.EventId
            };
            Debug.Log($"发送创建长沙麻将房间消息: {config.RoomName}, {config.GameRound}, {config.SubRule}, open_kong={config.OpenKongReplacementCount}, bird_count={config.BirdCount}, dealer_bird={config.DealerBird}, no_dealer_score={config.BaseScoreNoDealer}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }

    /// <summary>
    /// 创建立直麻将房间
    /// </summary>
    public async void Create_Riichi_Room(Riichi_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }

            var request = new CreateRiichiRoomRequest {
                detailed_config = config.DetailedConfig,
                type = "room/create_Riichi_room",
                rule = config.Rule,
                claim_protection = config.ClaimProtection,
                sub_rule = config.SubRule ?? "riichi/standard",
                roomname = config.RoomName,
                gameround = config.GameRound,
                roundTimerValue = config.RoundTimer,
                stepTimerValue = config.StepTimer,
                tips = config.Tips,
                count_tips = config.CountTips,
                pointer_tips = config.PointerTips,
                dora_tips = config.DoraTips,
                password = config.Password,
                random_seed = randomSeed,
                open_cuohe = config.CuoHe,
                hepai_limit = config.HepaiLimit,
                red_dora = config.RedDora,
                starting_score = config.StartingScore,
                allow_kuikae = config.AllowKuikae,
                open_xiru = config.OpenXiru,
                open_tobi = config.OpenTobi,
                hepai_way = string.IsNullOrEmpty(config.HepaiWay) ? "multi_ron" : config.HepaiWay,
                tourist_limit = config.TouristLimit,
                allow_spectator = config.AllowSpectator,
                event_id = string.IsNullOrEmpty(config.EventId) ? null : config.EventId
            };
            Debug.Log($"发送创建立直麻将房间消息: {config.RoomName}, {config.GameRound}, {config.SubRule}, cuohe={config.CuoHe}, hepai_limit={config.HepaiLimit}, red_dora={config.RedDora}, allow_kuikae={config.AllowKuikae}, open_xiru={config.OpenXiru}, open_tobi={config.OpenTobi}, hepai_way={config.HepaiWay}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }

    /// <summary>
    /// 获取房间列表。show_tip 会随请求发送，服务端原样回显，客户端据此决定是否显示 tips。
    /// </summary>
    /// <param name="showTipOnSuccess">仅手动点击刷新按钮时为 true，自动刷新和切换菜单时为 false</param>
    public async void GetRoomList(bool showTipOnSuccess = false) {
        try {
            var request = new GetRoomListRequest {
                type = "room/get_room_list",
                show_tip = showTipOnSuccess
            };
            EventNetworkManager.Instance?.TrackRoomListRequest(null);
            Debug.Log($"发送获取房间列表消息{request.type}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            RoomListPanel.Instance.GetRoomListResponse(false, e.Message, null);
        }
    }

    /// <summary>重连后向服务端查询当前玩家是否在房间内，并同步 RoomPanel。</summary>
    public async void SyncMyRoom() {
        try {
            // 重连同步：接受随后任意权威 refresh_room_info
            _leavingRoomId = null;
            _pendingEnterRoomId = "*";
            var request = new SyncMyRoomRequest { type = "room/sync_my_room" };
            Debug.Log("发送房间同步请求");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            ClearPendingRoomEntry();
            Debug.LogError($"发送房间同步请求失败: {e.Message}");
        }
    }

    /// <summary>
    /// 加入房间
    /// </summary>
    public async void JoinRoom(string roomId, string password) {
        if (BlockRoomEntryRequest()) return;
        if (LobbyStateGuard.IsInRoom) {
            NotificationManager.Instance.ShowTip("join_room", false, "请先退出当前房间");
            return;
        }
        _leavingRoomId = null;
        _pendingEnterRoomId = roomId;
        var request = new JoinRoomRequest {
            type = "room/join_room",
            room_id = roomId,
            password = password
        };
        Debug.Log($"发送加入房间消息: {roomId}, {password}");
        try {
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            ClearPendingRoomEntry();
            Debug.LogError($"发送加入房间消息失败: {e.Message}");
            NotificationManager.Instance.ShowTip("join_room", false, "加入房间失败");
        }
    }

    /// <summary>
    /// 离开房间
    /// </summary>
    public async void LeaveRoom(string roomId) {
        _leavingRoomId = roomId;
        ClearPendingRoomEntry();
        // 服务端可能拒绝退出（例如双打对局锁定阵容）。收到成功回执后再清成员身份。
        // 此前 RoomId 仍阻止重复加入；成功后滞后广播由当前房间/待进入检查过滤。
        var request = new LeaveRoomRequest {
            type = "room/leave_room",
            room_id = roomId
        };
        await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
    }

    /// <summary>
    /// 开始游戏
    /// </summary>
    public async void StartGame(string roomId, int? rosterRevision = null) {
        try {
            var request = new StartGameRequest {
                type = "room/start_game",
                roster_revision = rosterRevision,
                room_id = roomId
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发送开始游戏请求失败: {e.Message}");
            NotificationManager.Instance?.ShowTip("start_game", false, "开始游戏请求失败，请检查连接后重试");
        }
    }

    /// <summary>
    /// 添加机器人到房间
    /// </summary>
    public async void AddBotToRoom(string roomId, int? seatIndex = null) {
        try {
            var request = new AddBotToRoomRequest {
                type = "room/add_bot",
                room_id = roomId,
                seat_index = seatIndex
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"添加机器人请求失败: {e.Message}");
            NotificationManager.Instance?.ShowTip("add_bot", false, "添加机器人失败，请检查连接后重试");
        }
    }

    public async void SetClaimProtection(string roomId, bool enabled) {
        try {
            var request = new { type = "room/set_claim_protection", room_id = roomId, claim_protection = enabled };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception) {
            NotificationManager.Instance.ShowTip("set_claim_protection", false, "调整失败，请检查连接后重试");
        }
    }

    public async void SetBotSpeed(string roomId, string speed) {
        try {
            var request = new { type = "room/set_bot_speed", room_id = roomId, bot_speed = speed };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (System.Exception exception) {
            Debug.LogError($"调整机器人速度失败: {exception.Message}");
            NotificationManager.Instance.ShowTip("set_bot_speed", false, "调整失败，请检查连接后重试");
        }
    }

    /// <summary>
    /// 添加牌效机器人到房间
    /// </summary>
    public async void AddSmartBotToRoom(string roomId, int? seatIndex = null) {
        try {
            var request = new AddBotToRoomRequest {
                type = "room/add_smart_bot",
                room_id = roomId,
                seat_index = seatIndex
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"添加牌效机器人请求失败: {e.Message}");
            NotificationManager.Instance?.ShowTip("add_smart_bot", false, "添加机器人失败，请检查连接后重试");
        }
    }

    /// <summary>
    /// 添加高性能罗伯特（user_id=3）到国标标准、国标血战到底或虹雀房间
    /// </summary>
    public async void AddGuobiaoHeuristicBotToRoom(string roomId, int? seatIndex = null) {
        try {
            var request = new AddBotToRoomRequest {
                type = "room/add_guobiao_heuristic_bot",
                room_id = roomId,
                seat_index = seatIndex
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"添加高性能机器人请求失败: {e.Message}");
            NotificationManager.Instance?.ShowTip("add_guobiao_heuristic_bot", false, "添加机器人失败，请检查连接后重试");
        }
    }

    /// <summary>
    /// 设置准备状态（非房主玩家可用）
    /// </summary>
    public async void SetReady(string roomId, bool ready, int? rosterRevision = null) {
        try {
            var request = new SetReadyRequest {
                type = "room/set_ready",
                roster_revision = rosterRevision,
                room_id = roomId,
                ready = ready
            };
            Debug.Log($"发送准备状态消息: roomId={roomId}, ready={ready}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发送准备状态请求失败: {e.Message}");
        }
    }

    /// <summary>
    /// 从房间移除玩家（仅房主可用）
    /// </summary>
    public async void KickPlayerFromRoom(string roomId, int targetUserId, int? seatIndex = null) {
        try {
            var request = new KickPlayerFromRoomRequest {
                type = "room/kick_player",
                room_id = roomId,
                target_user_id = targetUserId,
                seat_index = seatIndex
            };
            Debug.Log($"发送移除玩家消息: roomId={roomId}, targetUserId={targetUserId}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"发送移除玩家请求失败: {e.Message}");
            NotificationManager.Instance.ShowTip("kick_player", false, "移除玩家失败");
        }
    }

    public async void SetCaptainRole(string roomId, int revision, int seatIndex, int roleId) {
        try {
            await GetWebSocket().SendText(JsonConvert.SerializeObject(new {
                type = "room/set_team", room_id = roomId, roster_revision = revision,
                seat_index = seatIndex, role_id = roleId,
            }));
        } catch (Exception e) {
            NotificationManager.Instance.ShowTip("team", false, "身份选择失败：" + e.Message);
        }
    }

    public async void SetTeam(string roomId, int revision, int seatIndex, int teamId) {
        try {
            await GetWebSocket().SendText(JsonConvert.SerializeObject(new {
                type = "room/set_team", room_id = roomId, roster_revision = revision,
                seat_index = seatIndex, team_id = teamId,
            }));
        } catch (Exception e) {
            NotificationManager.Instance.ShowTip("team", false, "分队请求失败：" + e.Message);
        }
    }

    public async void MoveDuplicateSeat(string roomId, int revision, int seatIndex, int targetSeat) {
        try {
            await GetWebSocket().SendText(JsonConvert.SerializeObject(new {
                type = "room/move_duplicate_seat", room_id = roomId, roster_revision = revision,
                seat_index = seatIndex, target_seat = targetSeat,
            }));
        } catch (Exception e) {
            NotificationManager.Instance.ShowTip("seat", false, "调整座位失败：" + e.Message);
        }
    }

    public async void DuplicateLobbyAction(string roomId, int revision, string action,
        int? seatIndex = null, int? sourceSeat = null, int? userId = null, int? botKind = null) {
        try {
            var request = new {
                type = "room/duplicate_lobby_action", room_id = roomId, roster_revision = revision,
                action, seat_index = seatIndex, source_seat = sourceSeat,
                user_id = userId ?? UserDataManager.Instance.UserId, bot_kind = botKind
            };
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            Debug.LogError($"复式大厅操作失败: {e.Message}");
            NotificationManager.Instance?.ShowTip("duplicate_lobby_action", false, "操作失败，请检查连接后重试");
        }
    }

    /// <summary>创建自由模式房间：独立请求，不把墙勾选带进国标建房。</summary>
    public async void Create_Free_Room(Free_Create_RoomConfig config) {
        if (!TryBeginCreateRequest()) return;
        try {
            if (!TryResolveRandomSeed(config.RandomSeed, out string randomSeed, out string seedError)) {
                CancelPendingRoomEntry();
                NotificationManager.Instance.ShowTip("create_room", false, seedError);
                return;
            }
            var request = new CreateFreeRoomRequest {
                type = "room/create_Free_room",
                rule = "free",
                sub_rule = "free/standard",
                roomname = config.RoomName,
                password = config.Password,
                random_seed = randomSeed,
                tourist_limit = config.TouristLimit,
                pointer_tips = config.PointerTips,
                wall_wan = config.WallWan,
                wall_tong = config.WallTong,
                wall_suo = config.WallSuo,
                wall_winds = config.WallWinds,
                wall_dragons = config.WallDragons,
                wall_flowers = config.WallFlowers,
            };
            Debug.Log($"发送创建自由模式房间消息: {config.RoomName}");
            await GetWebSocket().SendText(JsonConvert.SerializeObject(request));
        } catch (Exception e) {
            CancelPendingRoomEntry();
            Debug.LogError($"创建房间失败: {e.Message}");
        }
    }
}
