"""补花广播：补花与补花摸牌拆成两条 do_action，中间固定间隔（与杠后摸牌对齐）。"""
import asyncio
import time

from ..public.hand_slot_utils import has_draw_slot, resolve_is_mo_buhua
from ..public.game_record_manager import player_action_record_buhua, player_action_record_deal
from .broadcast import broadcast_do_action
from . import transparent
from ..game_riichi import realtime_hand
from ...game_calculation import guobiao_four_jokers as joker_rules

# 手补/手杠后岭上摸牌的显示间隔（秒）；服务端真实等待，客户端即时处理即可
HAND_SETTLE_GAP_SEC = 0.3


class OpeningFlowerTiming:
    """各座位独立播放。下一次补花可以结束上一次补摸归位，首问前只需等最后一次归位。"""

    FLY_SECONDS = 0.30
    ARRANGE_SECONDS = 0.30
    DRAW_REFLOW_SECONDS = 0.16
    # 给 Unity 在移牌、飞牌和收拢协程之间的逐帧切换留出余量。
    FRAME_ALLOWANCE_SECONDS = 0.05
    # 客户端收到首问后才开始全桌收拢，各家并行。
    HANDOFF_SECONDS = ARRANGE_SECONDS + FRAME_ALLOWANCE_SECONDS

    def __init__(self):
        self._flower_ends: dict[int, float] = {}

    def note_replacement(self, seat: int, is_drawn_flower: bool, sent_at: float) -> None:
        start = max(sent_at, self._flower_ends.get(seat, sent_at))
        duration = self.FLY_SECONDS + self.FRAME_ALLOWANCE_SECONDS
        if not is_drawn_flower:
            duration += self.ARRANGE_SECONDS
        self._flower_ends[seat] = start + duration

    @property
    def replacements_ready_at(self) -> float | None:
        if self._flower_ends:
            return max(self._flower_ends.values()) + self.DRAW_REFLOW_SECONDS
        return None


async def broadcast_buhua_then_deal(
    game_state,
    *,
    action_player: int,
    max_tile: int,
    deal_tile: int,
    is_mo_buhua: bool,
    public_hand_snapshot=None,
    realtime_layout_snapshot=None,
) -> None:
    """先广播补花，等待 HAND_SETTLE_GAP_SEC，再广播补花摸牌。"""
    await broadcast_do_action(
        game_state,
        action_list=["buhua"],
        action_player=action_player,
        buhua_tile=max_tile,
        is_mo_buhua=is_mo_buhua,
        public_hand_snapshot=public_hand_snapshot,
        realtime_layout_snapshot=realtime_layout_snapshot,
    )
    await asyncio.sleep(HAND_SETTLE_GAP_SEC)
    await broadcast_do_action(
        game_state,
        action_list=["deal_buhua_tile"],
        action_player=action_player,
        deal_tile=deal_tile,
    )


async def perform_buhua_and_broadcast(
    game_state,
    player_index: int,
    *,
    refresh_waiting: bool = False,
    huapai_before_draw: bool = True,
    instant: bool = False,
    opening_timing: OpeningFlowerTiming | None = None,
) -> int:
    """
    执行补花逻辑并广播。返回补花后摸到的 deal_tile。
    instant=True：开局补花轮光速摸牌，补花与摸牌合并为一条 do_action（与历史行为一致）；
    instant=False：对局中补花，拆成两条 do_action 并在中间等待 HAND_SETTLE_GAP_SEC。
    huapai_before_draw=True：开局补花轮顺序（先 huapai 再 get_gang_tile）；
    False：对局中补花（refresh → get_gang_tile → huapai）。
    """
    from .duplicate_rules import duplicate_rules_for
    duplicate_rules = duplicate_rules_for(game_state)
    if duplicate_rules and not duplicate_rules.can_draw(player_index):
        raise ValueError("本人牌山已空，不能补花")
    player = game_state.player_list[player_index]
    hand = player.hand_tiles
    max_tile = max(tile for tile in hand if joker_rules.is_flower(game_state, tile))
    is_mo_buhua = resolve_is_mo_buhua(hand, max_tile, draw_slot=has_draw_slot(player))
    hand.remove(max_tile)
    before_replacement = transparent.public_hands(game_state)
    before_layouts = ({p.player_index: realtime_hand.layouts_for_viewer(game_state, p.player_index) for p in game_state.player_list}
                      if realtime_hand.enabled(game_state) else None)

    if refresh_waiting:
        from .action_check import refresh_waiting_tiles
        from .four_jokers_runtime import evaluate_actions
        await evaluate_actions(game_state, refresh_waiting_tiles, player_index)

    if huapai_before_draw:
        player.huapai_list.append(max_tile)
        player.get_gang_tile(game_state.tiles_list, game_state)
    else:
        player.get_gang_tile(game_state.tiles_list, game_state)
        player.huapai_list.append(max_tile)

    deal_tile = player.hand_tiles[-1]
    player_action_record_buhua(
        game_state,
        max_tile=max_tile,
        action_player=player_index,
        is_mo_buhua=is_mo_buhua,
    )
    player_action_record_deal(
        game_state,
        deal_tile=deal_tile,
        deal_type="bd",
        action_player=player_index,
    )
    if instant:
        await broadcast_do_action(
            game_state,
            action_list=["buhua", "deal_buhua_tile"],
            action_player=player_index,
            buhua_tile=max_tile,
            deal_tile=deal_tile,
            is_mo_buhua=is_mo_buhua,
        )
        if opening_timing is not None:
            opening_timing.note_replacement(player_index, is_mo_buhua, time.monotonic())
    else:
        await broadcast_buhua_then_deal(
            game_state,
            action_player=player_index,
            max_tile=max_tile,
            deal_tile=deal_tile,
            is_mo_buhua=is_mo_buhua,
            public_hand_snapshot=before_replacement,
            realtime_layout_snapshot=before_layouts,
        )
    return deal_tile
