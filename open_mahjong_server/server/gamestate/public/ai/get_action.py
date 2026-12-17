# 玩家操作处理
import logging

from ..hand_slot_utils import hand_contains_tile, has_draw_slot, infer_bot_cut_class

logger = logging.getLogger(__name__)

def _normalize_tile(tile: int) -> int:
    from ....game_calculation.riichi.washizu_tiles import normalize
    return normalize(tile)

def _count_normalized(hand_tiles: list, normal_tile: int) -> int:
    return sum(1 for t in hand_tiles if _normalize_tile(t) == normal_tile)

def _is_kuikae_forbidden_cut(player, tile_id: int) -> bool:
    return _normalize_tile(tile_id) in {
        _normalize_tile(t) for t in (getattr(player, "kuikae_forbidden_tiles", None) or [])
    }

def _infer_jiagang_target(player):
    """从玩家已有碰牌与手牌推断可加杠目标，兼容赤 5 与客户端 targetTile 缺失。"""
    if getattr(player, "open_kong_locked", False):
        # 锁手期间加杠仅允许刚摸到的第四张，避免把摸牌换入原锁定手牌。
        if not has_draw_slot(player) or not getattr(player, "hand_tiles", None):
            return None
        drawn_tile = _normalize_tile(player.hand_tiles[-1])
        return drawn_tile if f"k{drawn_tile}" in (getattr(player, "combination_tiles", []) or []) else None
    for combo in getattr(player, "combination_tiles", []) or []:
        if not combo or combo[0] != "k":
            continue
        try:
            normal_tile = int(combo[1:])
        except ValueError:
            continue
        if _count_normalized(player.hand_tiles, normal_tile) > 0:
            return normal_tile
    return None

def _resolve_jiagang_target(player, target_tile):
    normal_target = _normalize_tile(target_tile) if target_tile is not None else None
    if getattr(player, "open_kong_locked", False):
        locked_target = _infer_jiagang_target(player)
        if locked_target is None:
            return None
        if normal_target is not None and normal_target != locked_target:
            return None
        return locked_target
    if normal_target is not None and f"k{normal_target}" in player.combination_tiles and _count_normalized(player.hand_tiles, normal_target) > 0:
        return normal_target
    return _infer_jiagang_target(player)

def _infer_angang_target(player):
    processed = set()
    for tile in getattr(player, "hand_tiles", []) or []:
        normal_tile = _normalize_tile(tile)
        if normal_tile in processed:
            continue
        processed.add(normal_tile)
        if _count_normalized(player.hand_tiles, normal_tile) >= 4:
            return normal_tile
    return None

def _resolve_buzhang_target(player, target_tile):
    normal_target = _normalize_tile(target_tile) if target_tile is not None else None
    if normal_target is not None:
        if f"k{normal_target}" in player.combination_tiles and _count_normalized(player.hand_tiles, normal_target) > 0:
            return normal_target
        if _count_normalized(player.hand_tiles, normal_target) >= 4:
            return normal_target
    return _infer_jiagang_target(player) or _infer_angang_target(player)

# 获取机器人AI行动（直接使用玩家索引，只检测逻辑合法性）
async def get_ai_action(game_state, player_index: int, action_type: str, cutClass: bool, TileId: int, cutIndex: int, target_tile: int, chi_combo_index: int = 0):
    """
    机器人AI操作处理
    直接使用玩家索引，只检测逻辑相关的合法性
    
    Args:
        game_state: 游戏状态对象
        player_index: 玩家索引（0-3）
        action_type: 操作类型
        cutClass: 切牌类型（仅用于cut操作）
        TileId: 切牌ID（仅用于cut操作）
        cutIndex: 切牌索引（仅用于cut操作）
        target_tile: 目标牌（用于angang、jiagang等操作）
        chi_combo_index: 立直麻将涉赤 5 时吃牌候选索引（默认 0 = 优先非赤 5）
    """
    try:
        # 验证玩家索引是否有效
        if player_index not in [0, 1, 2, 3]:
            logger.error(f"无效的玩家索引: {player_index}")
            return
        
        # 获取玩家对象
        current_player = game_state.player_list[player_index]
        
        # 验证玩家是否在等待列表中（只有等待中的玩家才能执行操作）
        if player_index not in game_state.waiting_players_list:
            logger.warning(f"不是当前玩家的回合, player_index={player_index}, waiting_players_list={game_state.waiting_players_list}")
            return

        # 在 waiting_hand_action 状态下，只允许当前玩家操作
        if game_state.game_status == "waiting_hand_action" and player_index != game_state.current_player_index:
            logger.warning(f"waiting_hand_action 状态下只允许当前玩家操作, current_player_index={game_state.current_player_index}, player_index={player_index}")
            return
        
        # 验证操作是否合法（检查操作是否在允许的操作列表中）
        if action_type not in game_state.action_dict.get(player_index, []):
            logger.warning(f"不是该玩家的合法行动, player_index={player_index}, action_type={action_type}, allowed_actions={game_state.action_dict.get(player_index, [])}")
            return

        from ..tactical_claim import tactical_player_is_committed
        if (
            tactical_player_is_committed(game_state, player_index)
            and action_type != "pass"
            and game_state.game_status in ("waiting_action_after_cut", "waiting_action_qianggang")
        ):
            logger.info(
                f"国标战术鸣牌：机器人已承诺鸣牌，拒绝改选 player_index={player_index}, action_type={action_type}"
            )
            return

        # A call chooses actual glass/opaque copies, not just their face value.
        if getattr(game_state, 'sub_rule', None) in ('riichi/kansai', 'riichi/washizu', 'riichi/washizu_realtime', 'riichi/washizu_doubles', 'guobiao/transparent', 'guobiao/transparent_realtime') and action_type in ('chi_left', 'chi_mid', 'chi_right', 'peng'):
            from ...game_riichi.washizu import valid_call_choice
            if not valid_call_choice(current_player, action_type, chi_combo_index):
                return

        # 操作合法，将操作数据放入队列
        if action_type == "cut" and getattr(game_state, "sub_rule", "") == "guobiao/huahun":
            from ....game_calculation.guobiao_huahun import legal_cut
            if not legal_cut(current_player, TileId, cutClass):
                return
        if action_type in ("cut", "riichi_cut"): # 切牌/立直切
            # 验证切牌的TileId是否在玩家手牌中
            if not hand_contains_tile(current_player.hand_tiles, TileId):
                logger.warning(f"错误：切牌操作的TileId不在玩家手牌中，player_index={player_index}, TileId={TileId}, hand_tiles={current_player.hand_tiles}")
                return  # 丢弃命令
            if _is_kuikae_forbidden_cut(current_player, TileId):
                logger.warning(f"食替禁切：丢弃机器人非法切牌, player_index={player_index}, TileId={TileId}, forbidden={current_player.kuikae_forbidden_tiles}")
                return

            cut_class = infer_bot_cut_class(
                current_player.hand_tiles,
                TileId,
                cutIndex,
                draw_slot=has_draw_slot(current_player),
            )
            action_data_to_queue = {
                "action_type": action_type,
                "cutClass": cut_class,
                "TileId": TileId,
                "cutIndex": cutIndex,
                "_action_tick": getattr(game_state, "server_action_tick", None),
            }
            # This queue writer is used for robots and server takeover of humans.
            if getattr(game_state, "room_type", None) == "match" and current_player.user_id > 10:
                action_data_to_queue["_server_automatic_discard"] = True
            logger.info(f"机器人放入队列: player_index={player_index}, action_data={action_data_to_queue}")
            await game_state.action_queues[player_index].put(action_data_to_queue)
            # 设置事件
            game_state.action_events[player_index].set()
        else: # 其他指令操作（buhua, angang, jiagang, hu_self, chi_left, chi_mid, chi_right, peng, gang, hu_first, hu_second, hu_third, pass）
            # 验证特殊操作的条件
            if action_type == "jiagang":
                # 加杠验证：要求组合牌中有碰牌形成的刻子
                target_tile = _resolve_jiagang_target(current_player, target_tile)
                if target_tile is None:
                    logger.warning(f"加杠失败：玩家没有可加杠的刻子, player_index={player_index}, target_tile={target_tile}, combination_tiles={current_player.combination_tiles}, hand_tiles={current_player.hand_tiles}")
                    return  # 丢弃命令
            elif action_type == "buzhang":
                target_tile = _resolve_buzhang_target(current_player, target_tile)
                if target_tile is None:
                    logger.warning(f"补张失败：玩家没有可补张的牌, player_index={player_index}, combination_tiles={current_player.combination_tiles}, hand_tiles={current_player.hand_tiles}")
                    return
            elif action_type == "angang":
                if getattr(game_state, "sub_rule", "") == "guobiao/four_jokers" and target_tile == 59:
                    return  # 红花只能参与和牌，不能用其他牌的暗杠权限杠红花。
                # 暗杠验证：要求目标牌在自己手上有4张
                target_tile = _normalize_tile(target_tile)
                tile_count = _count_normalized(current_player.hand_tiles, target_tile)
                single = getattr(game_state, "is_single_tile_kong", None)
                flower_kong = False
                if getattr(game_state, "sub_rule", "") == "guobiao/huahun" and target_tile == 51:
                    from ....game_calculation.guobiao_huahun import can_flower_kong
                    flower_kong = bool(game_state.tiles_list) and can_flower_kong(current_player.hand_tiles)
                if not flower_kong and tile_count < 4 and not (callable(single) and single(player_index, target_tile)):
                    logger.warning(f"暗杠失败：手牌中没有足够的牌进行暗杠, player_index={player_index}, target_tile={target_tile}, count={tile_count}, hand_tiles={current_player.hand_tiles}")
                    return  # 丢弃命令
            await game_state.action_queues[player_index].put({
                "action_type": action_type,
                "target_tile": target_tile,
                "chi_combo_index": chi_combo_index,
                "_action_tick": getattr(game_state, "server_action_tick", None),
            })
            # 设置事件
            game_state.action_events[player_index].set()
        
    except Exception as e:
        logger.error(f"处理机器人操作时发生错误: {e}", exc_info=True)
        raise Exception(f"处理机器人操作时发生错误: {e}") # 出现问题时中断游戏

# 获取玩家行动
async def get_action(game_state, player_id: str, action_type: str, cutClass: bool, TileId: int, cutIndex: int, target_tile: int, chi_combo_index: int = 0, action_tick: int = None, selected_tiles=None, selected_types=None):
    try:
        # 检测行动合法性
        # 从游戏服务器的PlayerConnection中获取user_id
        player_conn = game_state.game_server.players.get(player_id)
        if not player_conn:
            logger.warning(f"玩家连接不存在: {player_id}")
            return
        if not player_conn.user_id:
            logger.warning(f"玩家未登录，无法执行操作: {player_id}")
            return
        user_id = player_conn.user_id
        
        # 查找对应的玩家和索引
        current_player = None
        player_index = -1
        # 通过比对user_id获取玩家索引
        for player in game_state.player_list:
            if player.user_id == user_id:
                current_player = player
                player_index = player.player_index
                break
        
        # 验证玩家是否在当前房间的玩家列表中
        if current_player is None:
            logger.warning(f"当前玩家不存在当前房间玩家列表中, user_id={user_id}, 可能是玩家操作发送到了错误的房间")
            return
        
        # 验证玩家索引是否有效
        if player_index not in [0, 1, 2, 3]:
            logger.error(f"无效的玩家索引: {player_index}")
            return
        
        ingress_gate = getattr(game_state, 'accept_action_ingress', None)
        if callable(ingress_gate) and not ingress_gate(player_index, action_type):
            return

        from ..tactical_claim import (
            tactical_force_pass_is_live,
            tactical_mark_player_force_passed,
            tactical_player_is_committed,
        )
        live_force_pass = action_type == "force_pass" and tactical_force_pass_is_live(
            game_state, player_index, action_tick
        )

        # 验证玩家是否在等待列表中（只有等待中的玩家才能执行操作）。
        # 战鸣期内的 force_pass 例外：吃牌申请会立刻清空等待列表，放弃必须仍能记入本张弃牌。
        if player_index not in game_state.waiting_players_list and not live_force_pass:
            logger.warning(f"不是当前玩家的回合, player_index={player_index}, waiting_players_list={game_state.waiting_players_list}")
            return

        # 在 waiting_hand_action 状态下，只允许当前玩家操作
        if game_state.game_status == "waiting_hand_action" and player_index != game_state.current_player_index:
            logger.warning(f"waiting_hand_action 状态下只允许当前玩家操作, current_player_index={game_state.current_player_index}, player_index={player_index}")
            return
        
        # 验证操作是否合法（检查操作是否在允许的操作列表中）
        if action_type not in game_state.action_dict.get(player_index, []) and not live_force_pass:
            logger.warning(f"不是该玩家的合法行动, player_index={player_index}, action_type={action_type}, allowed_actions={game_state.action_dict.get(player_index, [])}")
            return

        if (
            tactical_player_is_committed(game_state, player_index)
            and action_type != "pass"
            and game_state.game_status in ("waiting_action_after_cut", "waiting_action_qianggang")
        ):
            logger.info(
                f"国标战术鸣牌：玩家已承诺鸣牌，拒绝改选 player_index={player_index}, action_type={action_type}"
            )
            return

        # 战术鸣牌防过期：在切牌后询问 / 抢杠询问阶段，客户端会回传本轮询问的 action_tick。
        # 若与当前询问帧不一致，说明这是上一轮询问的延迟到达提交（如战术鸣牌开启前点的取消/碰），予以丢弃，
        # 避免错误地消费掉本轮战术抢断（如战术碰断别人吃）的机会。
        # 定缺不走战术帧语义：waiting_dingque / dingque 豁免，避免旧 LastAskActionTick 把定缺打掉导致整桌空等到超时。
        # 仅本张弃牌的 force_pass 豁免：再问已换 tick 时，第一轮放弃仍应退出竞争。
        if (
            action_tick is not None
            and game_state.game_status not in ("waiting_ready", "waiting_dingque")
            and action_type != "dingque"
            and action_tick != getattr(game_state, "server_action_tick", action_tick)
            and not live_force_pass
        ):
            logger.info(
                f"丢弃过期操作：player_index={player_index}, action_type={action_type}, "
                f"client_tick={action_tick}, server_tick={getattr(game_state, 'server_action_tick', None)}"
            )
            return

        exchange_flow = getattr(game_state, "exchange_six", None)
        if exchange_flow is not None and game_state.game_status == "waiting_changsha_exchange_six":
            await exchange_flow.submit(player_index, action_type, action_tick=action_tick,
                                       selected_tiles=selected_tiles, target_tile=target_tile, tile_id=TileId)
            return

        if action_type == "force_pass" and live_force_pass:
            tactical_mark_player_force_passed(game_state, player_index)
            if player_index not in game_state.waiting_players_list:
                logger.info(
                    "战术鸣牌：主询问已结束仍收下放弃 player_index=%s",
                    player_index,
                )
                return

        # A call chooses actual glass/opaque copies, not just their face value.
        if getattr(game_state, 'sub_rule', None) in ('riichi/kansai', 'riichi/washizu', 'riichi/washizu_realtime', 'riichi/washizu_doubles', 'guobiao/transparent', 'guobiao/transparent_realtime') and action_type in ('chi_left', 'chi_mid', 'chi_right', 'peng'):
            from ...game_riichi.washizu import valid_call_choice
            if not valid_call_choice(current_player, action_type, chi_combo_index):
                return

        # 操作合法，将操作数据放入队列
        if action_type == "cut" and getattr(game_state, "sub_rule", "") == "guobiao/huahun":
            from ....game_calculation.guobiao_huahun import legal_cut
            if not legal_cut(current_player, TileId, cutClass):
                return
        if action_type in ("cut", "riichi_cut"): # 切牌/立直切
            # 验证切牌的TileId是否在玩家手牌中
            if not hand_contains_tile(current_player.hand_tiles, TileId):
                logger.warning(f"错误：切牌操作的TileId不在玩家手牌中，player_index={player_index}, user_id={user_id}, TileId={TileId}, hand_tiles={current_player.hand_tiles}")
                return  # 丢弃命令
            if _is_kuikae_forbidden_cut(current_player, TileId):
                logger.warning(f"食替禁切：丢弃玩家非法切牌, player_index={player_index}, user_id={user_id}, TileId={TileId}, forbidden={current_player.kuikae_forbidden_tiles}")
                return
            
            action_data_to_queue = {
                "action_type": action_type,
                "cutClass": cutClass,
                "TileId": TileId,
                "cutIndex": cutIndex,
                "_action_tick": action_tick,
            }
            logger.info(f"放入队列: player_index={player_index}, action_data={action_data_to_queue}")
            await game_state.action_queues[player_index].put(action_data_to_queue)
            # 设置事件
            game_state.action_events[player_index].set()
        elif action_type == "ready":  # 准备操作
            # 检查是否在等待准备状态
            if game_state.game_status != "waiting_ready":
                logger.warning(f"当前不在等待准备状态，无法准备，game_status={game_state.game_status}")
                return
            
            action_data_to_queue = {
                "action_type": "ready",
                # ready 确认当前结算，不属于最后一次出牌/鸣牌询问。
                # Unity 会沿用 LastAskActionTick；入口已验证 waiting_ready 和座位权限，
                # 入队时绑定当前帧，避免 wait_action 再按旧询问帧丢弃有效确认。
                "_action_tick": getattr(game_state, "server_action_tick", None),
            }
            logger.info(f"放入队列: player_index={player_index}, action_data={action_data_to_queue}")
            await game_state.action_queues[player_index].put(action_data_to_queue)
            # 设置事件
            game_state.action_events[player_index].set()
        elif action_type in ("xueliu_throw_three", "xueliu_exchange_three"):
            # 血流开局选三张：三张真实牌 ID 必须同花，并且都来自当前手牌。
            if action_type != getattr(game_state, "xueliu_opening_action", None):
                return
            if not hasattr(game_state, "_validate_xueliu_throw_tiles"):
                return
            chosen = game_state._validate_xueliu_throw_tiles(player_index, selected_tiles)
            if chosen is None:
                logger.warning("选三张参数非法: player_index=%s selected_tiles=%s", player_index, selected_tiles)
                return
            await game_state.action_queues[player_index].put({
                "action_type": action_type,
                "selected_tiles": chosen,
                "_action_tick": action_tick,
            })
            game_state.action_events[player_index].set()
        else: # 其他指令操作（buhua, angang, jiagang, hu_self, chi_left, chi_mid, chi_right, peng, gang, hu_first, hu_second, hu_third, pass）
            # 验证特殊操作的条件
            if action_type == "jiagang":
                # 加杠验证：要求组合牌中有碰牌形成的刻子
                target_tile = _resolve_jiagang_target(current_player, target_tile)
                if target_tile is None:
                    logger.warning(f"加杠失败：玩家没有可加杠的刻子, player_index={player_index}, user_id={user_id}, target_tile={target_tile}, combination_tiles={current_player.combination_tiles}, hand_tiles={current_player.hand_tiles}")
                    return  # 丢弃命令
            elif action_type == "buzhang":
                target_tile = _resolve_buzhang_target(current_player, target_tile)
                if target_tile is None:
                    logger.warning(f"补张失败：玩家没有可补张的牌, player_index={player_index}, user_id={user_id}, combination_tiles={current_player.combination_tiles}, hand_tiles={current_player.hand_tiles}")
                    return
            elif action_type == "angang":
                if getattr(game_state, "sub_rule", "") == "guobiao/four_jokers" and target_tile == 59:
                    return  # 红花只能参与和牌，不能用其他牌的暗杠权限杠红花。
                # 暗杠验证：要求目标牌在自己手上有4张
                target_tile = _normalize_tile(target_tile)
                tile_count = _count_normalized(current_player.hand_tiles, target_tile)
                single = getattr(game_state, "is_single_tile_kong", None)
                flower_kong = False
                if getattr(game_state, "sub_rule", "") == "guobiao/huahun" and target_tile == 51:
                    from ....game_calculation.guobiao_huahun import can_flower_kong
                    flower_kong = bool(game_state.tiles_list) and can_flower_kong(current_player.hand_tiles)
                if not flower_kong and tile_count < 4 and not (callable(single) and single(player_index, target_tile)):
                    logger.warning(f"暗杠失败：手牌中没有足够的牌进行暗杠, player_index={player_index}, user_id={user_id}, target_tile={target_tile}, count={tile_count}, hand_tiles={current_player.hand_tiles}")
                    return  # 丢弃命令
            queued_payload = {
                "action_type": action_type,
                "target_tile": target_tile,
                "chi_combo_index": chi_combo_index,
                "_action_tick": action_tick,
            }
            if action_type == "initial_hu" and selected_types is not None:
                if not isinstance(selected_types, (list, tuple)):
                    logger.warning("起手胡拆分选择参数非法: player_index=%s selected_types=%s", player_index, selected_types)
                    return
                if hasattr(game_state, "_select_initial_hu_subset"):
                    available = list(getattr(game_state, "initial_hu_types", {}).get(player_index, []))
                    chosen, _ = game_state._select_initial_hu_subset(available, list(selected_types))
                    if not chosen:
                        logger.warning("起手胡拆分选择为空或无效: player_index=%s selected_types=%s available=%s", player_index, selected_types, available)
                        return
                    queued_payload["selected_types"] = chosen
                else:
                    queued_payload["selected_types"] = list(selected_types)
            await game_state.action_queues[player_index].put(queued_payload)
            # 设置事件
            game_state.action_events[player_index].set()
        
    except Exception as e:
        logger.error(f"处理操作时发生错误: {e}", exc_info=True)
        raise Exception(f"处理操作时发生错误: {e}") # 出现问题时中断游戏
