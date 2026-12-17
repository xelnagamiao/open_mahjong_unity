from pydantic import Field, field_validator

from ..game_calculation.xiangshan import RULE_VERSION, SUB_RULE
from .room_validators import ZhongyongRoomValidator
from .standard_room import create_standard_room, handle_create_standard_room


class XiangshanRoomValidator(ZhongyongRoomValidator):
    sub_rule: str = SUB_RULE
    tips: bool = True
    count_tips: bool = False
    pointer_tips: bool = True
    claim_protection: bool = False
    use_flowers: bool = True
    hepai_limit: int = 1
    detailed_config: dict = Field(default_factory=lambda: {"rule_version": RULE_VERSION})

    @field_validator("game_round")
    @classmethod
    def validate_game_round(cls, value):
        if value != 4:
            raise ValueError("象山麻将使用四圈全庄")
        return value

    @field_validator("sub_rule")
    @classmethod
    def valid_profile(cls, value):
        if value != SUB_RULE:
            raise ValueError("象山麻将子规则无效")
        return value

    @field_validator("detailed_config", mode="before")
    @classmethod
    def valid_config(cls, value):
        if value not in (None, {}, {"rule_version": RULE_VERSION}):
            raise ValueError("象山麻将规则配置无效")
        return {"rule_version": RULE_VERSION}


async def create_xiangshan_room(manager, player_id, *, sub_rule=SUB_RULE, **config):
    return await create_standard_room(manager, player_id, XiangshanRoomValidator, "xiangshan",
                                      sub_rule=sub_rule, **config)


async def handle_create_xiangshan_room(server, connection_id, message, websocket):
    await handle_create_standard_room(server, connection_id, message, websocket, create_xiangshan_room,
                                      SUB_RULE, forwarded_keys=())
