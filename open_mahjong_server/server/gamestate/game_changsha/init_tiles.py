# 长沙麻将牌堆初始化
import random
from ..public.random_seed_manager import derive_round_seed


def init_changsha_tiles(self):
    """初始化长沙麻将牌堆（庄家14张，闲家13张）。"""
    # 长沙麻将使用 108 张数牌：万、筒、条各 1-9，每张 4 枚。
    sth_tiles_set = {
        11, 12, 13, 14, 15, 16, 17, 18, 19,  # 万
        21, 22, 23, 24, 25, 26, 27, 28, 29,  # 筒
        31, 32, 33, 34, 35, 36, 37, 38, 39,  # 条
    }
    self.tiles_list = []
    for tile in sth_tiles_set:
        self.tiles_list.extend([tile] * 4)

    # 生成本局随机种子并洗牌
    _shuffle_and_deal_changsha(self)


def _shuffle_and_deal_changsha(self) -> None:
    """长沙：种子生成、洗牌、发牌。"""
    deal_number = self.round_index if getattr(self, "exchange_six", None) is not None else self.current_round
    self.round_random_seed = derive_round_seed(self.master_seed, deal_number)
    if getattr(self, "exchange_six", None) is not None:
        self.exchange_six.prepare_deal()
    random.seed(self.round_random_seed)
    random.shuffle(self.tiles_list)
    for player in self.player_list:
        player.has_draw_slot = False

    debug_mode = getattr(self, 'Debug', False)
    if debug_mode:
        self.player_list[0].hand_tiles = [11, 12, 13, 14, 15, 16, 17, 18, 19, 22, 22, 31, 31]
        self.player_list[0].combination_tiles = []
        self.player_list[0].combination_mask = []
        self.player_list[1].hand_tiles = []
        self.player_list[2].hand_tiles = []
        self.player_list[3].hand_tiles = []

        for tile in self.player_list[0].hand_tiles:
            self.tiles_list.remove(tile)
        for tile in self.player_list[1].hand_tiles:
            self.tiles_list.remove(tile)
        for tile in self.player_list[2].hand_tiles:
            self.tiles_list.remove(tile)
        for tile in self.player_list[3].hand_tiles:
            self.tiles_list.remove(tile)

        for player in self.player_list:
            if not player.hand_tiles:
                for _ in range(13):
                    player.get_tile(self.tiles_list, mark_draw_slot=False)
    else:
        for player in self.player_list:
            for _ in range(13):
                player.get_tile(self.tiles_list, mark_draw_slot=False)

    # 长沙：庄家开局多一张，首个 game_start 就应体现 14/13/13/13。
    # 不标记摸牌区：与国标一致，客户端 InitHandCards 把 14 张平铺展示（无 currentGetTile），
    # 庄家首打一律按手切处理，开局不区分手摸切。
    if self.player_list and len(self.player_list[0].hand_tiles) == 13:
        self.player_list[0].get_tile(self.tiles_list, mark_draw_slot=False)
