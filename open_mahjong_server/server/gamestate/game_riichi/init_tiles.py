"""
立直麻将牌堆初始化（136 张：万筒索 4 花色 + 东南西北白发中字牌，每种 4 张）
- 可选的赤宝牌：在生成阶段，5 万 / 5 饼 / 5 索 的其中一张替换为 105/205/305（赤 5）。
- 牌山在洗牌后，最后 14 张作为王牌（dead wall），王牌倒数第 6 张为宝牌指示牌。
"""
import random
from ..public.random_seed_manager import derive_round_seed


def init_riichi_tiles(self):
    tile_ids = [
        11, 12, 13, 14, 15, 16, 17, 18, 19,
        21, 22, 23, 24, 25, 26, 27, 28, 29,
        31, 32, 33, 34, 35, 36, 37, 38, 39,
        41, 42, 43, 44,
        45, 46, 47,
    ]
    if getattr(self, 'sub_rule', None) == 'riichi/sanma':
        tile_ids = [tile for tile in tile_ids if tile not in range(12, 19)]
    self.tiles_list = []
    for tile in tile_ids:
        self.tiles_list.extend([tile] * 4)

    if getattr(self, "red_dora", False):
        for aka_id, normal_id in ((105, 15), (205, 25), (305, 35)):
            if normal_id in self.tiles_list:
                self.tiles_list.remove(normal_id)
                self.tiles_list.append(aka_id)

    from ...game_calculation.riichi.kansai import RULE, make_tiles as kansai_tiles
    if getattr(self, 'sub_rule', None) == RULE:
        self.tiles_list = kansai_tiles(self.detailed_config)
    from ...game_calculation.riichi.washizu_tiles import SUB_RULES, make_tiles
    if getattr(self, 'sub_rule', None) in SUB_RULES:
        self.tiles_list = make_tiles()
    _shuffle_and_deal(self)


def _shuffle_and_deal(self) -> None:
    self.round_random_seed = derive_round_seed(self.master_seed, self.round_index)
    random.Random(self.round_random_seed).shuffle(self.tiles_list)

    if getattr(self, 'sub_rule', None) == 'riichi/kansai':
        # 空位只参与定门。将开门处旋转到表头，牌尾前四墩按上、下的顺序补摸。
        rng = random.Random(self.round_random_seed ^ 0xCA51)
        self.kansai_dice = [rng.randint(1, 6), rng.randint(1, 6)]
        side = (sum(self.kansai_dice) - 1 + self.player_list[0].original_player_index) % 4
        offset = (0, 28, 54, 82)[side]
        self.tiles_list = self.tiles_list[offset:] + self.tiles_list[:offset]
        for n in (4, 4, 4, 1):
            for player in self.player_list:
                for _ in range(n):
                    player.get_tile(self.tiles_list, mark_draw_slot=False)
        self.tiles_list[-8:] = [t for i in range(-8, 0, 2) for t in (self.tiles_list[i + 1], self.tiles_list[i])]
        self.dead_wall_count = 10
        self._dora_slots = [self.tiles_list[-10 - 2 * i] for i in range(5)]
        self._ura_slots = [self.tiles_list[-9 - 2 * i] for i in range(5)]
        self.dora_indicators, self.ura_dora_indicators = self._dora_slots[:1], self._ura_slots[:1]
        self.kan_dora_indicators, self.ura_kan_dora_indicators = [], []
        self.rinshan_count = 0
        return

    # 每人 13 张
    for player in self.player_list:
        for _ in range(13):
            player.get_tile(self.tiles_list, mark_draw_slot=False)

    # 王牌区（dead wall）：最后 14 张固定保留；倒数第 6 张为首张宝牌指示牌，倒数第 5 张为首张里宝牌指示牌。
    from .washizu import enabled, init_pool_after_deal
    if enabled(self):
        init_pool_after_deal(self)
        return
    self.dead_wall_count = 14
    offset = 6
    self._dora_slots = [self.tiles_list[-offset - 2 * i] for i in range(5)]
    self._ura_slots = [self.tiles_list[-offset + 1 - 2 * i] for i in range(5)]
    self.dora_indicators = [self._dora_slots[0]]
    self.kan_dora_indicators = []
    self.ura_dora_indicators = [self._ura_slots[0]]
    self.ura_kan_dora_indicators = []
    self.rinshan_count = 0
