from ..public.disconnect_score import track_automatic_discard
"""四川麻将等待/处理玩家操作。

事件/优先级引擎沿用古典实现；动作处理替换为四川逻辑：
- 无吃牌；
- 切牌强制先打定缺花色（非定缺花色暗杠除外）；
- 刮风下雨记录用于退税；血战双打在副末支付，其他模式沿用原结算时机；
- 和牌（自摸/点炮/抢杠）不立即结束，交由主循环 settle_win 处理血战续打。
"""
import asyncio
from ..public.action_window import (
    expire_optional_claims, highest_action_decided, prepare_action_window, start_waiting_clocks,
)
from ..public.lifecycle import start_owned_task
import logging
from .action_check import (
    check_action_after_cut, check_action_jiagang, refresh_waiting_tiles,
    _xueliu_post_hu_kong_allowed, is_xueliu_required_hu, must_discard_drawn_dingque,
)
from .broadcast import broadcast_refresh_player_tag_list
from .shunhe import (
    activate_shunhe_if_tenpai_discard,
    apply_passed_win_shunhe,
    player_has_ron_hu_result,
    record_passed_self_draw_shunhe,
    ron_hu_eligible_indexes,
)
from .broadcast import broadcast_do_action, broadcast_ready_status, broadcast_ask_other_action
from ..public.game_record_manager import (
    player_action_record_cut, player_action_record_angang,
    player_action_record_jiagang, player_action_record_chipenggang,
    flush_unexecuted_claim_applications,
)
from ..public.hand_action_notify import apply_player_cut
from ..public.hand_slot_utils import (
    clear_draw_slot, has_draw_slot, infer_bot_cut_class, normalize_tile,
    pick_timeout_discard_tile, remove_angang_tiles, remove_cut_tile, resolve_is_mo_gang,
)
from ..public.logic_common import get_index_relative_position
from ..public.claim_protection import (
    begin_claim_protection_interval,
    finalize_claim_protection,
    )
from ..public.tactical_claim import (
    apply_tactical_claim_if_needed,
    is_decline_action,
    tactical_mark_player_force_passed,
    tactical_mark_player_committed,
)
from ..public.ask_timing import get_ask_elapsed
from .broadcast import _send_do_action_payload_to_viewer
from .real_time import initial_real_time, collect_real_time_claims, close_claim_clock

logger = logging.getLogger(__name__)


def _suit(tile: int) -> int:
    return tile // 10


def _enforce_dingque_first(player, tile_id: int):
    """若玩家手牌仍含定缺花色，强制返回一张定缺花色牌作为实际切牌（自动纠正非法切牌）。"""
    dingque = getattr(player, "dingque_suit", 0)
    if getattr(player, "can_hold_dingque", False) or dingque not in (1, 2, 3):
        return tile_id
    if _suit(tile_id) == dingque:
        return tile_id
    dingque_tiles = [t for t in player.hand_tiles if _suit(t) == dingque]
    if dingque_tiles:
        return dingque_tiles[0]
    return tile_id


def _enforce_xueliu_post_hu_cut(player, tile_id: int):
    """血流和后只能摸切：有摸牌槽时只能打刚摸到的牌。"""
    if getattr(player, "post_hu_lock", False) and has_draw_slot(player) and player.hand_tiles:
        return player.hand_tiles[-1]
    return tile_id


def _prepare_dingque_cut_action(player, action_data: dict):
    """定缺纠正须在 apply_player_cut 之前进行，避免先删错牌且无法回滚导致双删。

    返回 (用于 apply_player_cut 的 action_data, 是否发生定缺纠正)。
    纠正后 cutIndex 置空，由客户端按 cut_tile 的 tileId 删牌。
    """
    requested = action_data.get("TileId")
    corrected = _enforce_dingque_first(player, requested)
    corrected = _enforce_xueliu_post_hu_cut(player, corrected)
    if corrected == requested:
        return action_data, False
    out = dict(action_data)
    out["TileId"] = corrected
    draw_slot = has_draw_slot(player)
    out["cutClass"] = infer_bot_cut_class(
        player.hand_tiles, corrected, None, draw_slot=draw_slot,
    )
    out["cutIndex"] = None
    return out, True


async def _handle_cut_shunhe(self, player, was_tenpai: bool):
    """听牌出牌后激活待生效顺和。"""
    if getattr(self, "is_doubles", False):
        return
    if activate_shunhe_if_tenpai_discard(player, was_tenpai):
        await broadcast_refresh_player_tag_list(self)


def _has_winning_hand_after_peng(self, player, tile_id):
    """SBR 顺和例外：碰后先检查完整和型，不能将待切的手牌当作听牌手牌。"""
    args = (player.hand_tiles, player.combination_tiles, [], tile_id, player.dingque_suit)
    if getattr(self, "is_xueliu", False):
        fan, names = self.calculation_service.Sichuan_xueliu_hepai_check(
            *args, meld_count=self.xueliu_meld_count
        )
    else:
        fan, names = self.calculation_service.Sichuan_hepai_check(*args)
    return bool(names) and fan >= self.hepai_limit


async def wait_action(self):
    prepare_action_window(self)
    start_waiting_clocks(self)

    player_index = None
    action_data = None
    action_type = None
    multi_ron_window = self.game_status in (
        "waiting_action_after_cut", "waiting_action_qianggang"
    )
    peng_offers = []
    if getattr(self, "is_sbr_exchange", False) and self.game_status == "waiting_action_after_cut":
        peng_offers = [i for i, options in self.action_dict.items() if "peng" in options]
    submitted_actions = {}
    timeout_grace = 0 if self.game_status == "waiting_ready" else self.step_time

    # 必和不等待点击或超时；其他玩家仍独立响应，保留一炮多响窗口。
    for index in list(self.waiting_players_list):
        if not is_xueliu_required_hu(self, index):
            continue
        submitted_actions[index] = "hu"
        tactical_mark_player_committed(self, index)
        self.action_dict[index] = []
        self.waiting_players_list.remove(index)
        if action_type is None:
            action_type, player_index, action_data = "hu", index, {"action_type": "hu"}

    if initial_real_time(self):
        action_type, player_index, action_data = await collect_real_time_claims(
            self, submitted_actions, action_type, player_index, action_data)
    else:
        while self.waiting_players_list:
            expire_optional_claims(self)
            if highest_action_decided(self, action_type, ("hu",) if multi_ron_window else ()):
                self.waiting_players_list.clear()
                break
            if not any(self.player_list[i].remaining_time + timeout_grace > get_ask_elapsed(self, i)
                       for i in self.waiting_players_list):
                break
            task_list = []
            task_to_player = {}
            for waiting_player_index in self.waiting_players_list:
                action_task = start_owned_task(self, self.action_events[waiting_player_index].wait())
                task_list.append(action_task)
                task_to_player[action_task] = waiting_player_index
            timer_task = start_owned_task(self, asyncio.sleep(1))
            task_list.append(timer_task)

            done, pending = await asyncio.wait(task_list, return_when=asyncio.FIRST_COMPLETED)
            for task in pending:
                task.cancel()

            for task in done:
                if task == timer_task:
                    continue
                else:
                    temp_player_index = task_to_player[task]
                    temp_action_data = await self.action_queues[temp_player_index].get()
                    temp_action_type = temp_action_data.get("action_type")
                    action_tick = temp_action_data.get("_action_tick")
                    if action_tick is not None and action_tick != self.server_action_tick:
                        if self.action_queues[temp_player_index].empty():
                            self.action_events[temp_player_index].clear()
                        continue
                    if temp_action_type not in self.action_dict.get(temp_player_index, []):
                        if self.action_queues[temp_player_index].empty():
                            self.action_events[temp_player_index].clear()
                        continue
                    actor = self.player_list[temp_player_index]
                    if temp_action_type in ("angang", "jiagang") and must_discard_drawn_dingque(self, actor):
                        if self.action_queues[temp_player_index].empty():
                            self.action_events[temp_player_index].clear()
                        continue
                    from .duplicate_wall import can_draw
                    if temp_action_type in ("gang", "angang", "jiagang") and not can_draw(self, temp_player_index):
                        continue
                    if getattr(self, "is_xueliu", False) and actor.post_hu_lock and temp_action_type in ("gang", "angang", "jiagang"):
                        target = temp_action_data.get("target_tile")
                        if temp_action_type == "gang":
                            # 明杠以实际弃牌为准，不信任客户端自行提供的目标牌。
                            discards = self.player_list[self.current_player_index].discard_tiles
                            target = discards[-1] if discards else None
                        if not _xueliu_post_hu_kong_allowed(self, actor, temp_action_type, target):
                            if self.action_queues[temp_player_index].empty():
                                self.action_events[temp_player_index].clear()
                            continue
                    submitted_actions[temp_player_index] = temp_action_type
                    if temp_action_type == "hu":
                        tactical_mark_player_committed(self, temp_player_index)
                    if temp_action_type == "force_pass":
                        tactical_mark_player_force_passed(self, temp_player_index)
                    temp_action_data = dict(temp_action_data)
                    used_int_time = int(get_ask_elapsed(self, temp_player_index))
                    if timeout_grace > 0 and used_int_time >= timeout_grace:
                        self.player_list[temp_player_index].remaining_time -= (used_int_time - timeout_grace)
                    self.action_dict[temp_player_index] = []
                    # 主询问 pass 不记入战术 passed（见 tactical_claim.py）
                    if temp_player_index in self.waiting_players_list:
                        self.waiting_players_list.remove(temp_player_index)

                    if not action_data:
                        action_data = dict(temp_action_data)
                        action_type = temp_action_type
                        player_index = temp_player_index
                    elif self.action_priority[temp_action_type] > self.action_priority[action_type]:
                        action_data = dict(temp_action_data)
                        action_type = temp_action_type
                        player_index = temp_player_index

        if self.waiting_players_list:
            for i in self.waiting_players_list:
                self.player_list[i].remaining_time = 0

        # 已胡后对手点炮必须胡：断线/超时也不能绕过；队友点炮仍可选择过。
        for i in self.waiting_players_list:
            if self.action_dict.get(i) == ["hu"]:
                submitted_actions[i] = "hu"
                tactical_mark_player_committed(self, i)
                if action_type != "hu":
                    action_type, player_index, action_data = "hu", i, {"action_type": "hu"}
                self.action_dict[i] = []

    if multi_ron_window and self.tactical_call and action_type == "hu":
        # 一炮多响以最远的已报和者触发再问；较近者已经报和，也不应截掉
        # 中间座位在更远者报和后重新选择的机会。结果仍保留全部已确认者。
        player_index = max((i for i, action in submitted_actions.items() if action == "hu"),
                           key=lambda i: self._distance_from(self.current_player_index, i))
        action_data = {"action_type": "hu"}

    action_type, player_index, action_data, _ = await apply_tactical_claim_if_needed(
        self,
        action_type,
        player_index,
        action_data,
        broadcast_do_action=broadcast_do_action,
        broadcast_ask_other_action=broadcast_ask_other_action,
        submitted_actions=submitted_actions,
    )

    if peng_offers:
        discarded = self.player_list[self.current_player_index].discard_tiles[-1]
        for seat in peng_offers:
            if is_decline_action(submitted_actions.get(seat)) or action_type not in ("hu", "peng", "gang"):
                self.player_list[seat].passed_pungs.add(discarded)

    close_claim_clock(self, clear_actions=True)

    if multi_ron_window:
        # 标准血战与血流都允许一炮多响，但可和不等于已报和。
        # 每位候选须独立响应；过、放弃及超时者仅记录顺和，不参与本次结算。
        # 战术再问中抢断碰/杠的和牌也属于本轮有效响应，不能被主询问的集合过滤掉。
        if action_type == "hu" and player_index is not None:
            submitted_actions[player_index] = "hu"
        accepted_winners = {i for i, action in submitted_actions.items() if action == "hu"}
        skipped = set(self.sichuan_hu_results) - accepted_winners
        if action_type == "peng":
            # 碰代替和须先判断碰后的完整手牌，不能在执行碰牌前施加顺和。
            skipped.discard(player_index)
        if apply_passed_win_shunhe(self, skipped):
            await broadcast_refresh_player_tag_list(self)
        if action_type == "hu":
            self.sichuan_hu_results = {
                i: result for i, result in self.sichuan_hu_results.items() if i in accepted_winners
            }

    match self.game_status:
        case "waiting_hand_action":
            if action_data:
                if action_type == "cut":
                    player = self.player_list[player_index]
                    refresh_waiting_tiles(self, player_index)
                    was_tenpai = bool(player.waiting_tiles)
                    if record_passed_self_draw_shunhe(self, player_index):
                        await broadcast_refresh_player_tag_list(self)
                    cut_action_data, dingque_corrected = _prepare_dingque_cut_action(player, action_data)
                    cut_result = await apply_player_cut(self, player_index, cut_action_data)
                    if cut_result is None:
                        return
                    tile_id, is_moqie, cut_tile_index = cut_result
                    if getattr(self, "hide_moqie", False):
                        is_moqie = False
                    if dingque_corrected:
                        cut_tile_index = None
                    await _handle_cut_shunhe(self, player, was_tenpai)
                    self.player_list[player_index].discard_tiles.append(tile_id)
                    self.player_list[player_index].discard_moqie_flags.append(bool(is_moqie))
                    player_action_record_cut(self, cut_tile=tile_id, is_moqie=is_moqie)
                    if self.current_player_index == self.dealer_index:
                        self.xunmu += 1
                    refresh_waiting_tiles(self, self.current_player_index)
                    pre_action_dict = check_action_after_cut(self, tile_id)
                    begin_claim_protection_interval(self, pre_action_dict, self.current_player_index)
                    await broadcast_do_action(self, action_list=["cut"], action_player=self.current_player_index,
                                              cut_tile=tile_id, cut_class=is_moqie, cut_tile_index=cut_tile_index)
                    self.action_dict = pre_action_dict
                    self.last_action_was_gang = False  # 杠上炮仅对杠后那一张弃牌生效，检查后清除
                    if any(self.action_dict[i] for i in self.action_dict):
                        self.game_status = "waiting_action_after_cut"
                    else:
                        self._clear_paofen_pending(self.current_player_index)
                        self.game_status = "deal_card"

                elif action_type == "angang":
                    refresh_waiting_tiles(self, self.current_player_index)
                    if record_passed_self_draw_shunhe(self, self.current_player_index):
                        await broadcast_refresh_player_tag_list(self)
                    angang_tile = normalize_tile(action_data.get("target_tile"))
                    player = self.player_list[self.current_player_index]
                    dingque = getattr(player, "dingque_suit", 0)
                    if dingque in (1, 2, 3) and _suit(angang_tile) == dingque:
                        logger.warning(
                            f"四川暗杠失败：不能暗杠定缺花色, player_index={self.current_player_index}, "
                            f"tile={angang_tile}, dingque={dingque}"
                        )
                        return
                    draw_slot = has_draw_slot(player)
                    is_mo_gang = resolve_is_mo_gang(player.hand_tiles, angang_tile, draw_slot=draw_slot)
                    removed = remove_angang_tiles(player.hand_tiles, angang_tile, draw_slot=draw_slot)
                    clear_draw_slot(player)
                    player.combination_tiles.append(f"G{angang_tile}")
                    add_mask = [2, removed[0], 0, removed[1], 0, removed[2], 2, removed[3]]
                    player.combination_mask.append(add_mask)
                    if getattr(self, "is_xueliu", False) and player.post_hu_lock:
                        refresh_waiting_tiles(self, self.current_player_index)
                    # 下雨2：暗杠收未和牌每人 2 分
                    gang_changes = self._record_gang_score(self.current_player_index, angang_tile, "xiayu2")
                    player_action_record_angang(self, angang_tile=angang_tile, is_mo_gang=is_mo_gang, combination_mask=add_mask,
                                                  gang_score_changes=gang_changes)
                    await broadcast_do_action(self, action_list=["angang"], action_player=self.current_player_index,
                                              combination_mask=add_mask, combination_target=f"G{angang_tile}",
                                              is_mo_gang=is_mo_gang, gang_score_changes=gang_changes, gang_score_type="xiayu2")
                    await self._broadcast_kong_reveals()
                    self.last_action_was_gang = True
                    self.game_status = "deal_card_after_gang"

                elif action_type == "jiagang":
                    refresh_waiting_tiles(self, self.current_player_index)
                    if record_passed_self_draw_shunhe(self, self.current_player_index):
                        await broadcast_refresh_player_tag_list(self)
                    jiagang_tile = action_data.get("target_tile")
                    normal_jia = normalize_tile(jiagang_tile)
                    player = self.player_list[self.current_player_index]
                    draw_slot = has_draw_slot(player)
                    is_mo_gang = resolve_is_mo_gang(player.hand_tiles, normal_jia, draw_slot=draw_slot)
                    actual_jia = remove_cut_tile(player.hand_tiles, jiagang_tile, is_mo_gang, draw_slot=draw_slot)
                    clear_draw_slot(player)
                    combination_index = -1
                    for idx, combo in enumerate(player.combination_tiles):
                        if combo.startswith("k") and normalize_tile(int(combo[1:])) == normal_jia:
                            combination_index = idx
                            break
                    if combination_index < 0:
                        logger.error(
                            "非法jiagang：未找到可加杠的刻子 normal_jia=%s, combination_tiles=%s",
                            normal_jia,
                            player.combination_tiles,
                        )
                        self.game_status = "deal_card_after_gang"
                        return
                    for idx, mask in enumerate(player.combination_mask[combination_index]):
                        if mask == 1:
                            player.combination_mask[combination_index].insert(idx, actual_jia)
                            player.combination_mask[combination_index].insert(idx, 3)
                            break
                    player.combination_tiles[combination_index] = f"g{normal_jia}"
                    if getattr(self, "is_xueliu", False) and player.post_hu_lock:
                        refresh_waiting_tiles(self, self.current_player_index)
                    # 下雨1：摸牌加杠收未和牌每人 1 分；手牌加杠不收分（并清除待退税杠，避免杠上炮误退更早的刮风/下雨）
                    # 先保存前一个已完成杠的情境及退税对象；登记本次加杠会覆盖 paofen_watch。
                    # 非及时/无人付款的杠也能形成杠上炮，不能用是否有杠分代替情境判断。
                    self.jiagang_after_gang = not getattr(self, "is_xueliu", False) and self.last_action_was_gang
                    self.jiagang_previous_gang = (
                        self.paofen_watch[1] if self.jiagang_after_gang and self.paofen_watch
                        and self.paofen_watch[0] == self.current_player_index else None
                    )
                    gang_changes = None
                    if getattr(self, "is_xueliu", False):
                        # 每一杠都要成为后续输赢的独立番数；即使是手牌加杠，
                        # 也必须记录，抢杠和时再由统一退回逻辑移除。
                        gang_changes = self._record_gang_score(self.current_player_index, normal_jia, "xiayu1")
                    elif is_mo_gang:
                        gang_changes = self._record_gang_score(self.current_player_index, normal_jia, "xiayu1")
                    elif getattr(self, "is_doubles", False):
                        gang_changes = self._record_gang_score(self.current_player_index, normal_jia, "non_timely")
                    else:
                        self._clear_paofen_pending(self.current_player_index)
                    player_action_record_jiagang(self, jiagang_tile=normal_jia, is_mo_gang=is_mo_gang,
                                                 gang_score_changes=gang_changes)
                    await broadcast_do_action(self, action_list=["jiagang"], action_player=self.current_player_index,
                                              combination_mask=player.combination_mask[combination_index],
                                              combination_target=f"k{normal_jia}", is_mo_gang=is_mo_gang,
                                              gang_score_changes=gang_changes, gang_score_type="xiayu1" if is_mo_gang else None)
                    self.jiagang_tile = normal_jia
                    self.last_action_was_gang = True
                    self.action_dict = check_action_jiagang(self, normal_jia)
                    if any(self.action_dict[i] for i in self.action_dict):
                        self.game_status = "waiting_action_qianggang"
                    else:
                        self.jiagang_after_gang = False
                        self.jiagang_previous_gang = None
                        self.game_status = "deal_card_after_gang"
                        await self._broadcast_kong_reveals()
                    return

                elif action_type == "hu_self":
                    self.pending_win = {"type": "zimo", "discarder": None}
                    self.game_status = "settle_win"
                    return
                else:
                    logger.error(f"四川 waiting_hand_action 非法 action_type: {action_type}")
                    return
            else:
                # 超时自动出牌（强制定缺优先）
                player = self.player_list[self.current_player_index]
                refresh_waiting_tiles(self, self.current_player_index)
                was_tenpai = bool(player.waiting_tiles)
                if record_passed_self_draw_shunhe(self, self.current_player_index):
                    await broadcast_refresh_player_tag_list(self)
                draw_slot = has_draw_slot(player)
                is_moqie = draw_slot
                tile_id = player.hand_tiles[-1] if draw_slot else pick_timeout_discard_tile(player.hand_tiles)
                tile_id = _enforce_dingque_first(player, tile_id)
                tile_id = _enforce_xueliu_post_hu_cut(player, tile_id)
                if _suit(tile_id) == getattr(player, "dingque_suit", 0) and not (draw_slot and player.hand_tiles[-1] == tile_id):
                    is_moqie = False
                remove_cut_tile(player.hand_tiles, tile_id, is_moqie, draw_slot=draw_slot)
                clear_draw_slot(player)
                if getattr(self, "hide_moqie", False):
                    is_moqie = False
                await _handle_cut_shunhe(self, player, was_tenpai)
                player.discard_tiles.append(tile_id)
                player.discard_moqie_flags.append(bool(is_moqie))
                track_automatic_discard(self, player)
                player_action_record_cut(self, cut_tile=tile_id, is_moqie=is_moqie)
                if self.current_player_index == self.dealer_index:
                    self.xunmu += 1
                refresh_waiting_tiles(self, self.current_player_index)
                pre_action_dict = check_action_after_cut(self, tile_id)
                begin_claim_protection_interval(self, pre_action_dict, self.current_player_index)
                await broadcast_do_action(self, action_list=["cut"], action_player=self.current_player_index,
                                          cut_tile=tile_id, cut_class=is_moqie, is_timeout_action=True)
                self.action_dict = pre_action_dict
                self.last_action_was_gang = False
                if any(self.action_dict[i] for i in self.action_dict):
                    self.game_status = "waiting_action_after_cut"
                else:
                    self._clear_paofen_pending(self.current_player_index)
                    self.game_status = "deal_card"
                return

        case "waiting_action_after_cut":
            tile_id = self.player_list[self.current_player_index].discard_tiles[-1]
            combination_mask = []
            combination_target = ""
            if action_data:
                refresh_waiting_tiles(self, player_index)
                passed_hu_for_claim = (
                    action_type in ("peng", "gang") and player_has_ron_hu_result(self, player_index)
                )
                # 杠代替和：杠后摸牌会 clear_shunhe，此处先记上限供杠前抢杠窗口外的一致性
                if action_type == "gang" and passed_hu_for_claim and apply_passed_win_shunhe(
                    self, [player_index]
                ):
                    await broadcast_refresh_player_tag_list(self)
                if action_type == "peng":
                    if self.player_list[player_index].hand_tiles.count(tile_id) < 2:
                        self.game_status = "deal_card"
                        return
                    self.player_list[player_index].hand_tiles.remove(tile_id)
                    self.player_list[player_index].hand_tiles.remove(tile_id)
                    self.player_list[player_index].combination_tiles.append(f"k{tile_id}")
                    relative_position = get_index_relative_position(player_index, self.current_player_index)
                    combination_target = f"k{tile_id}"
                    if relative_position == "left":
                        combination_mask = [1, tile_id, 0, tile_id, 0, tile_id]
                    elif relative_position == "right":
                        combination_mask = [0, tile_id, 0, tile_id, 1, tile_id]
                    elif relative_position == "top":
                        combination_mask = [0, tile_id, 1, tile_id, 0, tile_id]
                    # SBR：碰代替和后须仍处于可和牌状态，本次放弃才构成顺和
                    if passed_hu_for_claim:
                        refresh_waiting_tiles(self, player_index)
                        if _has_winning_hand_after_peng(self, self.player_list[player_index], tile_id) and apply_passed_win_shunhe(
                            self, [player_index], activate=True
                        ):
                            await broadcast_refresh_player_tag_list(self)

                elif action_type == "gang":
                    if self.player_list[player_index].hand_tiles.count(tile_id) < 3:
                        self.game_status = "deal_card"
                        return
                    for _ in range(3):
                        self.player_list[player_index].hand_tiles.remove(tile_id)
                    self.player_list[player_index].combination_tiles.append(f"g{tile_id}")
                    relative_position = get_index_relative_position(player_index, self.current_player_index)
                    combination_target = f"g{tile_id}"
                    if relative_position == "left":
                        combination_mask = [1, tile_id, 0, tile_id, 0, tile_id, 0, tile_id]
                    elif relative_position == "right":
                        combination_mask = [0, tile_id, 0, tile_id, 0, tile_id, 1, tile_id]
                    elif relative_position == "top":
                        combination_mask = [0, tile_id, 1, tile_id, 0, tile_id, 0, tile_id]

                elif action_type == "hu":
                    flush_unexecuted_claim_applications(
                        self,
                        tile_id,
                        executed_player=player_index,
                        executed_action_type=action_type,
                    )
                    had_claim_protection = getattr(self, "_cp_active", False)

                    await finalize_claim_protection(self, _send_do_action_payload_to_viewer)

                    # 受保护观众后续帧走 outbound_pipe FIFO，此处不再全局 sleep
                    self.pending_win = {"type": "ron", "discarder": self.current_player_index, "hepai_tile": tile_id}
                    self.player_list[self.current_player_index].discard_tiles.pop(-1)
                    if self.player_list[self.current_player_index].discard_moqie_flags:
                        self.player_list[self.current_player_index].discard_moqie_flags.pop(-1)
                    self.game_status = "settle_win"
                    return

                if action_type in ("peng", "gang"):
                    discarder = self.current_player_index
                    self.player_list[discarder].discard_tiles.pop(-1)
                    if self.player_list[discarder].discard_moqie_flags:
                        self.player_list[discarder].discard_moqie_flags.pop(-1)
                    self.player_list[discarder].discard_origin_tiles.append(tile_id)
                    self.player_list[player_index].combination_mask.append(combination_mask)
                    clear_draw_slot(self.player_list[player_index])
                    if getattr(self, "is_xueliu", False) and self.player_list[player_index].post_hu_lock:
                        refresh_waiting_tiles(self, player_index)
                    # 点炮者上一杠的杠上炮可能性消失：玩家被碰/杠走了牌
                    self._clear_paofen_pending(discarder)
                    self.current_player_index = player_index
                    flush_unexecuted_claim_applications(
                        self,
                        tile_id,
                        executed_player=player_index,
                        executed_action_type=action_type,
                    )
                    gang_changes = None
                    if action_type == "gang":
                        gang_changes = self._record_gang_score(player_index, tile_id, "guafeng", payer_index=discarder)
                    player_action_record_chipenggang(self, action_type=action_type, mingpai_tile=tile_id,
                                                      action_player=player_index, combination_mask=combination_mask,
                                                      gang_score_changes=gang_changes)
                    if action_type == "gang":
                        # 刮风：点杠（明杠他人弃牌）收点杠者 2 分
                        await broadcast_do_action(self, action_list=["gang"], action_player=self.current_player_index,
                                                  combination_mask=combination_mask, combination_target=combination_target,
                                                  gang_score_changes=gang_changes, gang_score_type="guafeng",
                                                  cut_from_player=discarder, cut_tile=tile_id)
                        await self._broadcast_kong_reveals()
                        self.last_action_was_gang = True
                        self.game_status = "deal_card_after_gang"
                    else:
                        await broadcast_do_action(self, action_list=[action_type], action_player=self.current_player_index,
                                                  combination_mask=combination_mask, combination_target=combination_target,
                                                  cut_from_player=discarder, cut_tile=tile_id)
                        self.last_action_was_gang = False
                        self.game_status = "onlycut_after_action"
                    return

                if is_decline_action(action_type):
                    flush_unexecuted_claim_applications(self, tile_id)
                    await finalize_claim_protection(self, _send_do_action_payload_to_viewer)
                    if player_has_ron_hu_result(self, player_index):
                        refresh_waiting_tiles(self, player_index)
                    if apply_passed_win_shunhe(
                        self, [player_index] if player_has_ron_hu_result(self, player_index) else []
                    ):
                        await broadcast_refresh_player_tag_list(self)
                    self._clear_paofen_pending(self.current_player_index)
                    self.game_status = "deal_card"
                    return
            else:
                flush_unexecuted_claim_applications(self, tile_id)
                await finalize_claim_protection(self, _send_do_action_payload_to_viewer)
                for pi in ron_hu_eligible_indexes(self):
                    refresh_waiting_tiles(self, pi)
                if apply_passed_win_shunhe(self, ron_hu_eligible_indexes(self)):
                    await broadcast_refresh_player_tag_list(self)
                self._clear_paofen_pending(self.current_player_index)
                self.game_status = "deal_card"
                return

        case "onlycut_after_action":
            if action_data and action_type == "cut":
                player = self.player_list[self.current_player_index]
                was_tenpai = bool(player.waiting_tiles)
                cut_action_data, dingque_corrected = _prepare_dingque_cut_action(player, action_data)
                cut_result = await apply_player_cut(self, self.current_player_index, cut_action_data)
                if cut_result is None:
                    return
                tile_id, is_moqie, cut_tile_index = cut_result
                if getattr(self, "hide_moqie", False):
                    is_moqie = False
                if dingque_corrected:
                    cut_tile_index = None
                await _handle_cut_shunhe(self, player, was_tenpai)
                self.player_list[self.current_player_index].discard_tiles.append(tile_id)
                self.player_list[self.current_player_index].discard_moqie_flags.append(bool(is_moqie))
                player_action_record_cut(self, cut_tile=tile_id, is_moqie=is_moqie)
                self.last_action_was_gang = False
                refresh_waiting_tiles(self, self.current_player_index)
                pre_action_dict = check_action_after_cut(self, tile_id)
                begin_claim_protection_interval(self, pre_action_dict, self.current_player_index)
                await broadcast_do_action(self, action_list=["cut"], action_player=self.current_player_index,
                                          cut_tile=tile_id, cut_class=is_moqie, cut_tile_index=cut_tile_index)
                self.action_dict = pre_action_dict
                if any(self.action_dict[i] for i in self.action_dict):
                    self.game_status = "waiting_action_after_cut"
                else:
                    self.game_status = "deal_card"
                return
            else:
                player = self.player_list[self.current_player_index]
                was_tenpai = bool(player.waiting_tiles)
                tile_id = pick_timeout_discard_tile(player.hand_tiles)
                tile_id = _enforce_dingque_first(player, tile_id)
                tile_id = _enforce_xueliu_post_hu_cut(player, tile_id)
                remove_cut_tile(player.hand_tiles, tile_id, False, draw_slot=False)
                clear_draw_slot(player)
                await _handle_cut_shunhe(self, player, was_tenpai)
                player.discard_tiles.append(tile_id)
                player.discard_moqie_flags.append(False)
                track_automatic_discard(self, player)
                player_action_record_cut(self, cut_tile=tile_id, is_moqie=False)
                self.last_action_was_gang = False
                refresh_waiting_tiles(self, self.current_player_index)
                pre_action_dict = check_action_after_cut(self, tile_id)
                begin_claim_protection_interval(self, pre_action_dict, self.current_player_index)
                await broadcast_do_action(self, action_list=["cut"], action_player=self.current_player_index,
                                          cut_tile=tile_id, cut_class=False, is_timeout_action=True)
                self.action_dict = pre_action_dict
                if any(self.action_dict[i] for i in self.action_dict):
                    self.game_status = "waiting_action_after_cut"
                else:
                    self.game_status = "deal_card"
                return

        case "waiting_action_qianggang":
            temp_jiagang_tile = self.jiagang_tile
            self.jiagang_tile = None
            previous_gang = self.jiagang_previous_gang
            self.jiagang_after_gang = False
            self.jiagang_previous_gang = None
            if action_data and action_type == "hu":
                # 抢杠：加杠不成立 → 退回该加杠下雨分，杠回退为碰，并将牌判给抢杠者
                refund_changes = self._refund_last_gang(self.current_player_index, temp_jiagang_tile)
                if previous_gang is not None:
                    # 前一个杠仍成立，但因杠上炮不得杠分；普通场退款，双打取消副末待收款。
                    # 一炮多响在此统一处理一次，不能逐个和牌者重复退税。
                    for seat, amount in self._refund_gang_record(previous_gang).items():
                        refund_changes[seat] = refund_changes.get(seat, 0) + amount
                self._clear_paofen_pending(self.current_player_index)
                self.last_action_was_gang = False
                jia_player = self.player_list[self.current_player_index]
                revert_index = -1
                for idx, combo in enumerate(jia_player.combination_tiles):
                    if combo.startswith("g") and normalize_tile(int(combo[1:])) == temp_jiagang_tile:
                        revert_index = idx
                        break
                if revert_index >= 0:
                    jia_player.combination_tiles[revert_index] = f"k{temp_jiagang_tile}"
                    mask = jia_player.combination_mask[revert_index]
                    if 3 in mask:
                        i3 = mask.index(3)
                        del mask[i3:i3 + 2]
                self.pending_win = {
                    "type": "qianggang",
                    "discarder": self.current_player_index,
                    "hepai_tile": temp_jiagang_tile,
                    "gang_refund_changes": refund_changes,
                }
                self.game_status = "settle_win"
                return
            else:
                if action_data and is_decline_action(action_type):
                    passed_indexes = (
                        [player_index] if player_has_ron_hu_result(self, player_index) else []
                    )
                else:
                    passed_indexes = ron_hu_eligible_indexes(self)
                for pi in passed_indexes:
                    refresh_waiting_tiles(self, pi)
                if apply_passed_win_shunhe(self, passed_indexes):
                    await broadcast_refresh_player_tag_list(self)
                self.game_status = "deal_card_after_gang"
                await self._broadcast_kong_reveals()
                return

        case "waiting_ready":
            if action_data and action_type == "ready":
                await broadcast_ready_status(self)
                return True
            for wait_player_index, wait_actions in self.action_dict.items():
                if "ready" in wait_actions:
                    self.action_dict[wait_player_index] = []
            await broadcast_ready_status(self)
            return False
