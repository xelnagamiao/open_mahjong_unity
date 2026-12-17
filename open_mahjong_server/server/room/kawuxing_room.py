from pydantic import Field, field_validator, model_validator
from ..game_calculation.kawuxing import SUB_RULE, THREE_PLAYER_SUB_RULE
from .room_validators import ZhongyongRoomValidator
from .standard_room import create_standard_room, handle_create_standard_room

class KawuxingRoomValidator(ZhongyongRoomValidator):
    sub_rule: str = SUB_RULE
    tips: bool = True
    count_tips: bool = False
    pointer_tips: bool = True
    claim_protection: bool = False
    detailed_config: dict = Field(default_factory=dict)
    max_player: int = 4

    @field_validator("game_round")
    @classmethod
    def valid_round(cls, value):
        if value < 1:
            raise ValueError("局数必须为正数")
        return value

    @field_validator("sub_rule")
    @classmethod
    def valid_sub_rule(cls, value):
        if value not in (SUB_RULE, THREE_PLAYER_SUB_RULE):
            raise ValueError("卡五星子规则无效")
        return value

    @field_validator("detailed_config", mode="before")
    @classmethod
    def valid_config(cls, value):
        if value not in (None, {}, {"rule_version": "platform-composite-2026", "suits": "筒条万"}, {"rule_version": "platform-composite-2026", "suits": "筒条"}):
            raise ValueError("卡五星规则配置无效")
        return value or {}

    @model_validator(mode="after")
    def set_fixed_profile(self):
        expected = "筒条" if self.sub_rule == THREE_PLAYER_SUB_RULE else "筒条万"
        if self.detailed_config.get("suits", expected) != expected:
            raise ValueError("卡五星花色须与子规则一致")
        self.detailed_config = {"rule_version": "platform-composite-2026", "suits": expected}
        self.max_player = 3 if self.sub_rule == THREE_PLAYER_SUB_RULE else 4
        return self

async def create_kawuxing_room(manager, player_id, *, sub_rule=SUB_RULE, **config):
    player_count = 3 if sub_rule == THREE_PLAYER_SUB_RULE else 4
    return await create_standard_room(manager, player_id, KawuxingRoomValidator, "kawuxing",
        sub_rule=sub_rule, max_player=player_count, **config)

async def handle_create_kawuxing_room(server, connection_id, message, websocket):
    await handle_create_standard_room(server, connection_id, message, websocket, create_kawuxing_room,
        SUB_RULE, default_gameround=4, forwarded_keys=())



