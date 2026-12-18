from dataclasses import asdict
from typing import Any, Dict, Optional, Union

from pydantic import BaseModel, Field, StrictBool, StrictInt, ValidationInfo, field_validator, model_validator

from ..game_calculation.riichi.rule_config import normalize_riichi_config, validate_riichi_sub_rule
from ..game_calculation.riichi.washizu_tiles import SUB_RULES as WASHIZU_SUB_RULES
from ..game_calculation.shanghai import lajihe
from ..game_calculation.shanghai.qiaoma import normalize_room_config as normalize_qiaoma_config
from ..game_calculation.sichuan.xueliu_rules import validate_sichuan_sub_rule
from ..game_calculation.taiwan.rules import TaiwanRules
from ..gamestate.public.random_seed_manager import parse_user_master_seed


class GBRoomValidator(BaseModel):
    jinluo_mode: StrictBool = False
    jinluo_weather: str = "dragon_pairs"

    @field_validator("jinluo_weather", mode="before")
    @classmethod
    def validate_jinluo_weather(cls, value):
        from ..game_calculation.guobiao_jinluo import WEATHERS
        if not isinstance(value, str) or value not in WEATHERS:
            raise ValueError("请选择有效的金锣赛七对天气")
        return value

    joker_multi_wait: StrictBool = False
    black_flower_progressive: StrictBool = True
    no_joker_bonus: str = "add8"

    @field_validator("no_joker_bonus", mode="before")
    @classmethod
    def validate_no_joker_bonus(cls, value):
        if value not in ("add8", "double", "none"):
            raise ValueError("无癞子奖励必须为+8分、翻倍或不额外加分")
        return value

    use_flowers: bool = True
    tian_di_ren_he: bool = False
    room_name: str
    game_round: int
    round_timer: int
    step_timer: int
    random_seed: Union[int, str] = 0
    open_cuohe: bool = False
    cuohe_type: int = 0  # 0=错和者-30/其余+10；1=错和者-40/其余+0
    show_moqie_hint: bool = False
    tactical_call: bool = False
    claim_protection: StrictBool = True

    @field_validator('room_name')
    @classmethod
    def validate_room_name(cls, v):
        if not v.strip():
            raise ValueError('房间名不能为空')
        return v.strip()

    @field_validator('game_round')
    @classmethod
    def validate_game_round(cls, v):
        if v < 1 or v > 4:
            raise ValueError('游戏圈数必须在1-4之间')
        return v

    @field_validator('round_timer')
    @classmethod
    def validate_timers(cls, v):
        if v < 0 or v > 1000:
            raise ValueError('局时不能小于0或大于1000')
        return v

    @field_validator('step_timer')
    @classmethod
    def validate_step_timer(cls, v):
        if v < 0 or v > 100:
            raise ValueError('步时不能小于0或大于100')
        return v

    @field_validator('random_seed')
    @classmethod
    def validate_random_seed(cls, v):
        try:
            return parse_user_master_seed(v)
        except ValueError as e:
            raise ValueError(str(e)) from e

    @field_validator('cuohe_type')
    @classmethod
    def validate_cuohe_type(cls, v):
        if v not in (0, 1):
            raise ValueError('错和形式必须在 0 或 1 之间')
        return v


class ShanghaiRoomValidator(GBRoomValidator):
    sub_rule: str = "shanghai/qiaoma"
    hepai_limit: int = 0  # 一番和：0 关闭，1 开启，仅敲麻可用。
    detailed_config: Optional[Dict[str, object]] = Field(default=None, validate_default=True)

    @field_validator('sub_rule')
    @classmethod
    def validate_sub_rule(cls, value):
        if value not in ("shanghai/qiaoma", "shanghai/qinghunpeng", "shanghai/lajihe"):
            raise ValueError('不支持的上海麻将子规则')
        return value

    @field_validator("hepai_limit", mode="before")
    @classmethod
    def validate_hepai_limit(cls, value, info: ValidationInfo):
        values = info.data
        if type(value) is not int or value not in (0, 1):
            raise ValueError("一番和配置必须为 0（关闭）或 1（开启）")
        if value and values.get("sub_rule") != "shanghai/qiaoma":
            raise ValueError("一番和仅适用于上海敲麻")
        return value

    @field_validator("detailed_config", mode="before")
    @classmethod
    def validate_detailed_config(cls, value, info: ValidationInfo):
        values = info.data
        sub_rule = values.get("sub_rule", "shanghai/qiaoma")
        if sub_rule == lajihe.SUB_RULE:
            config = {} if value is None else value
            if not isinstance(config, dict):
                raise ValueError("不支持的上海垃圾和细则")
            enabled = config.get(lajihe.SELF_DRAW_EXTRA_BASE, False)
            if type(enabled) is not bool:
                raise ValueError("自摸再加一底配置必须为布尔值")
            normalize_qiaoma_config({k: v for k, v in config.items() if k != lajihe.SELF_DRAW_EXTRA_BASE}, sub_rule)
            return {lajihe.SELF_DRAW_EXTRA_BASE: enabled}
        if isinstance(value, dict) and lajihe.SELF_DRAW_EXTRA_BASE in value:
            raise ValueError("自摸再加一底仅适用于上海垃圾和")
        return normalize_qiaoma_config(value, sub_rule, hepai_limit=values.get("hepai_limit", 0))


class RiichiRoomValidator(BaseModel):
    @model_validator(mode='before')
    @classmethod
    def kansai_settings(cls, data):
        if isinstance(data, dict) and data.get('sub_rule') == 'riichi/kansai':
            from ..game_calculation.riichi.kansai import ROOM
            return {**data, **ROOM}
        return data

    claim_protection: StrictBool = False
    sub_rule: str = 'riichi/standard'
    detailed_config: Dict[str, object] = Field(default_factory=dict, validate_default=True)

    @field_validator('sub_rule')
    @classmethod
    def validate_sub_rule(cls, value):
        return validate_riichi_sub_rule(value)

    @field_validator('detailed_config', mode="before")
    @classmethod
    def validate_detailed_config(cls, value, info: ValidationInfo):
        return normalize_riichi_config(value, info.data.get('sub_rule'))

    @field_validator('open_tobi', mode="before")
    @classmethod
    def captain_tobi(cls, value, info: ValidationInfo):
        return True if info.data.get('sub_rule') == 'riichi/washizu_doubles' else value

    starting_score: Optional[int] = Field(default=None, validate_default=True)

    @field_validator('red_dora', 'open_xiru', mode="before")
    @classmethod
    def washizu_fixed_flags(cls, value, info: ValidationInfo):
        return False if info.data.get('sub_rule') in WASHIZU_SUB_RULES else value

    @field_validator('starting_score', mode="before")
    @classmethod
    def validate_starting_score(cls, v, info: ValidationInfo):
        sub_rule = info.data.get('sub_rule')
        if v is None:
            from ..game_calculation.riichi.sanma import starting_score
            v = starting_score(sub_rule)
        max_score = 500000000 if sub_rule == 'riichi/aotenjou' else 1000000
        if type(v) is not int or not 1000 <= v <= max_score or v % 100:
            raise ValueError(f'起始点数必须为 1000–{max_score} 之间的整数，且为 100 的倍数')
        return v

    room_name: str
    game_round: int
    round_timer: int
    step_timer: int
    random_seed: Union[int, str] = 0
    open_cuohe: bool = False
    show_moqie_hint: bool = False
    dora_tips: bool = True
    hepai_limit: int = 1  # 只计算实际役番，不含宝牌；起和线另由 detailed_config.minimum_win_score 控制。
    red_dora: bool = Field(default=True, validate_default=True)
    allow_kuikae: bool = False  # 允许食替（吃什么打什么）；默认关即标准日麻禁切
    hepai_way: str = Field(default="multi_ron", validate_default=True)  # head_bump / multi_ron / three_ron_abort
    open_xiru: bool = Field(default=True, validate_default=True)   # 西入（非全庄时预定局数打完后按点数/连庄延长）
    open_tobi: bool = Field(default=True, validate_default=True)   # 击飞（任一家低于 0 分则本局结束后整场终了）

    @field_validator('room_name')
    @classmethod
    def validate_room_name(cls, v):
        if not v.strip():
            raise ValueError('房间名不能为空')
        return v.strip()

    @field_validator('game_round')
    @classmethod
    def validate_game_round(cls, v):
        if v < 1 or v > 4:
            raise ValueError('游戏圈数必须在1-4之间')
        return v

    @field_validator('round_timer')
    @classmethod
    def validate_timers(cls, v):
        if v < 0 or v > 1000:
            raise ValueError('局时不能小于0或大于1000')
        return v

    @field_validator('step_timer')
    @classmethod
    def validate_step_timer(cls, v):
        if v < 0 or v > 100:
            raise ValueError('步时不能小于0或大于100')
        return v

    @field_validator('random_seed')
    @classmethod
    def validate_random_seed(cls, v):
        try:
            return parse_user_master_seed(v)
        except ValueError as e:
            raise ValueError(str(e)) from e

    @field_validator('hepai_way')
    @classmethod
    def validate_hepai_way(cls, v, info: ValidationInfo):
        if v not in ("head_bump", "multi_ron", "three_ron_abort"):
            raise ValueError('hepai_way 必须在 head_bump / multi_ron / three_ron_abort 中')
        return 'head_bump' if info.data.get('sub_rule') in WASHIZU_SUB_RULES else v

    @field_validator('hepai_limit')
    @classmethod
    def validate_hepai_limit(cls, v):
        if v < 1 or v > 64:
            raise ValueError('起和番数必须在 1-64 之间')
        return v


class SichuanRoomValidator(BaseModel):
    sub_rule: str = "sichuan/standard"
    hepai_limit: int = Field(default=0, validate_default=True)  # 0 番允许平和，沿用川麻默认规则。
    room_name: str
    game_round: int
    round_timer: int
    step_timer: int
    random_seed: Union[int, str] = 0
    hide_moqie: StrictBool = False
    show_moqie_hint: bool = False
    tactical_call: bool = True
    claim_protection: StrictBool = True
    blood_battle: bool = Field(default=True, validate_default=True)  # 血战到底：开=和牌后续打至三家和或流局；关=一家和牌即结束本盘

    @field_validator('sub_rule')
    @classmethod
    def validate_sub_rule(cls, v):
        return validate_sichuan_sub_rule(v)

    @field_validator('hepai_limit', mode="before")
    @classmethod
    def validate_hepai_limit(cls, v):
        if type(v) is not int or not 0 <= v <= 64:
            raise ValueError('起和番数必须是 0-64 之间的整数')
        return v

    @field_validator('blood_battle')
    @classmethod
    def doubles_blood_battle(cls, v, info: ValidationInfo):
        sub_rule = info.data.get('sub_rule')
        if sub_rule in ('sichuan/xueliu_doubles', 'sichuan/xueliu_doubles_duplicate'):
            return False
        return True if sub_rule in ('sichuan/doubles', 'sichuan/doubles_duplicate', 'sichuan/xuezhan_exchange') else v

    @field_validator('hide_moqie')
    @classmethod
    def doubles_duplicate_hide_moqie(cls, v, info: ValidationInfo):
        return bool(v) if info.data.get('sub_rule') == 'sichuan/doubles_duplicate' else False

    @field_validator('show_moqie_hint')
    @classmethod
    def doubles_show_moqie_hint(cls, v, info: ValidationInfo):
        if info.data.get('hide_moqie'):
            return False
        return bool(v) if info.data.get('sub_rule') in ('sichuan/doubles', 'sichuan/doubles_duplicate') else False

    @field_validator('room_name')
    @classmethod
    def validate_room_name(cls, v):
        if not v.strip():
            raise ValueError('房间名不能为空')
        return v.strip()

    @field_validator('game_round')
    @classmethod
    def validate_game_round(cls, v):
        if v < 1 or v > 4:
            raise ValueError('游戏圈数必须在1-4之间')
        return v

    @field_validator('round_timer')
    @classmethod
    def validate_timers(cls, v):
        if v < 0 or v > 1000:
            raise ValueError('局时不能小于0或大于1000')
        return v

    @field_validator('step_timer')
    @classmethod
    def validate_step_timer(cls, v):
        if v < 0 or v > 100:
            raise ValueError('步时不能小于0或大于100')
        return v

    @field_validator('random_seed')
    @classmethod
    def validate_random_seed(cls, v):
        try:
            return parse_user_master_seed(v)
        except ValueError as e:
            raise ValueError(str(e)) from e


class ChangshaRoomValidator(BaseModel):
    exchange_selection_seconds: int = 30
    first_exchange_wait_seconds: int = 2
    early_birds_enabled: StrictBool = False
    big_hu_points_enabled: StrictBool = False
    exchange_round_count: Optional[int] = None

    @field_validator('exchange_round_count', mode="before")
    @classmethod
    def validate_exchange_round_count(cls, v):
        if v is None:
            return None
        if type(v) is not int or not 1 <= v <= 99:
            raise ValueError('换六张局数必须为1到99之间的整数')
        return v

    @field_validator('first_exchange_wait_seconds', mode="before")
    @classmethod
    def validate_first_exchange_wait_seconds(cls, v):
        if type(v) is not int or not 0 <= v <= 2:
            raise ValueError('首轮不换等待时间必须为0到2秒的整数')
        return v

    @field_validator('exchange_selection_seconds', mode="before")
    @classmethod
    def validate_exchange_selection_seconds(cls, v):
        if type(v) is not int or not 10 <= v <= 60:
            raise ValueError('选六张时间必须为10到60秒的整数')
        return v

    room_name: str
    game_round: int
    round_timer: int
    step_timer: int
    random_seed: Union[int, str] = 0
    open_cuohe: bool = False
    show_moqie_hint: bool = False
    tactical_call: bool = False
    claim_protection: StrictBool = True
    open_kong_replacement_count: int = 2
    initial_hu_si_xi: bool = True
    initial_hu_ban_ban_hu: bool = True
    initial_hu_que_yi_se: bool = True
    initial_hu_liu_liu_shun: bool = True
    initial_hu_san_tong: bool = True
    bird_count: int = 2
    dealer_bird: bool = True
    base_score_no_dealer: bool = False
    small_hu_score: int = 2
    big_hu_score: int = 8
    small_hu_self_draw_only: StrictBool = False
    score_cap_type: str = "none"
    score_cap_value: StrictInt = Field(default=0, validate_default=True)
    count_tips: StrictBool = False
    pointer_tips: StrictBool = True

    @field_validator('score_cap_type')
    @classmethod
    def validate_score_cap_type(cls, v):
        if v not in ("none", "big_hu", "score"):
            raise ValueError('长沙封顶类型无效')
        return v

    @field_validator('score_cap_value')
    @classmethod
    def validate_score_cap_value(cls, v, info: ValidationInfo):
        if info.data.get('score_cap_type') == 'none':
            return 0
        if not 1 <= v <= 1000000:
            raise ValueError('长沙封顶数值必须在1到1000000之间')
        return v

    @field_validator('room_name')
    @classmethod
    def validate_room_name(cls, v):
        if not v.strip():
            raise ValueError('room_name must not be empty')
        return v.strip()

    @field_validator('game_round')
    @classmethod
    def validate_game_round(cls, v):
        if v not in (1, 2, 4):
            raise ValueError('changsha game_round must be 1, 2, or 4 for 4/8/16 hands')
        return v

    @field_validator('round_timer')
    @classmethod
    def validate_timers(cls, v):
        if v < 0 or v > 1000:
            raise ValueError('round_timer must be between 0 and 1000')
        return v

    @field_validator('step_timer')
    @classmethod
    def validate_step_timer(cls, v):
        if v < 0 or v > 100:
            raise ValueError('step_timer must be between 0 and 100')
        return v

    @field_validator('random_seed')
    @classmethod
    def validate_random_seed(cls, v):
        try:
            return parse_user_master_seed(v)
        except ValueError as e:
            raise ValueError(str(e)) from e

    @field_validator('open_kong_replacement_count')
    @classmethod
    def validate_open_kong_replacement_count(cls, v):
        if v not in (2, 4):
            raise ValueError('长沙开杠张数必须是2或4')
        return v

    @field_validator('bird_count')
    @classmethod
    def validate_bird_count(cls, v):
        if v not in (0, 1, 2, 4):
            raise ValueError('bird_count must be 0, 1, 2, or 4')
        return v

    @field_validator('small_hu_score', 'big_hu_score')
    @classmethod
    def validate_base_score(cls, v):
        if v < 1 or v > 999:
            raise ValueError('长沙基础分必须在1到999之间')
        return v


class ZhongyongRoomValidator(BaseModel):
    """Validate only options used by the first-win Nanque room."""

    room_name: str
    game_round: int
    round_timer: int
    step_timer: int
    random_seed: Union[int, str] = 0
    tactical_call: bool = False
    claim_protection: StrictBool = True

    @field_validator('room_name')
    @classmethod
    def validate_room_name(cls, v):
        if not v.strip():
            raise ValueError('房间名不能为空')
        return v.strip()

    @field_validator('game_round')
    @classmethod
    def validate_game_round(cls, v):
        if v < 1 or v > 4:
            raise ValueError('游戏圈数必须在1-4之间')
        return v

    @field_validator('round_timer')
    @classmethod
    def validate_round_timer(cls, v):
        if v < 0 or v > 1000:
            raise ValueError('局时不能小于0或大于1000')
        return v

    @field_validator('step_timer')
    @classmethod
    def validate_step_timer(cls, v):
        if v < 0 or v > 100:
            raise ValueError('步时不能小于0或大于100')
        return v

    @field_validator('random_seed')
    @classmethod
    def validate_random_seed(cls, v):
        try:
            return parse_user_master_seed(v)
        except ValueError as e:
            raise ValueError(str(e)) from e


class TaiwanRoomValidator(BaseModel):
    room_name: str
    game_round: int
    round_timer: int
    step_timer: int
    random_seed: Union[int, str] = 0
    tips: bool = False
    open_cuohe: bool = False
    cuohe_type: int = 0
    sub_rule: str = "taiwan/standard"
    detailed_config: Optional[Dict[str, Any]] = Field(default=None, validate_default=True)

    @field_validator('room_name')
    @classmethod
    def validate_room_name(cls, v):
        if not v.strip():
            raise ValueError('房间名不能为空')
        return v.strip()

    @field_validator('game_round')
    @classmethod
    def validate_game_round(cls, v):
        if v < 1 or v > 4:
            raise ValueError('游戏圈数必须在1-4之间')
        return v

    @field_validator('round_timer')
    @classmethod
    def validate_round_timer(cls, v):
        if v < 0 or v > 1000:
            raise ValueError('局时不能小于0或大于1000')
        return v

    @field_validator('step_timer')
    @classmethod
    def validate_step_timer(cls, v):
        if v < 0 or v > 100:
            raise ValueError('步时不能小于0或大于100')
        return v

    @field_validator('random_seed')
    @classmethod
    def validate_random_seed(cls, v):
        try:
            return parse_user_master_seed(v)
        except ValueError as e:
            raise ValueError(str(e)) from e

    @field_validator('open_cuohe')
    @classmethod
    def validate_tips_and_cuohe(cls, v, info: ValidationInfo):
        if v and info.data.get('tips'):
            raise ValueError('提示与错和不能同时开启')
        return v

    @field_validator('cuohe_type')
    @classmethod
    def validate_cuohe_type(cls, v):
        if v not in (0, 1):
            raise ValueError('错和形式必须在 0 或 1 之间')
        return v

    @field_validator('sub_rule')
    @classmethod
    def validate_sub_rule(cls, v):
        if v != "taiwan/standard":
            raise ValueError('台湾麻将仅支持 taiwan/standard 子规则')
        return v

    @field_validator('detailed_config', mode="before")
    @classmethod
    def validate_detailed_config(cls, v):
        return asdict(TaiwanRules.from_dict(v))


class FreeRoomValidator(BaseModel):
    """自由模式只校验房间名、主种子和牌墙勾选。"""

    room_name: str
    random_seed: Union[int, str] = 0
    wall_wan: bool = True
    wall_tong: bool = True
    wall_suo: bool = True
    wall_winds: bool = True
    wall_dragons: bool = True
    wall_flowers: bool = True

    @field_validator('room_name')
    @classmethod
    def validate_room_name(cls, v):
        if not v.strip():
            raise ValueError('房间名不能为空')
        return v.strip()

    @field_validator('random_seed')
    @classmethod
    def validate_random_seed(cls, v):
        try:
            return parse_user_master_seed(v)
        except ValueError as e:
            raise ValueError(str(e)) from e


class MMCValidator(BaseModel):
    pass
