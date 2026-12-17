"""MIL Nanchang 2026 room validation, with the existing room lifecycle."""

from typing import Any

from pydantic import Field, StrictBool, StrictInt, field_validator

from .room_validators import GBRoomValidator
from .standard_room import create_standard_room, handle_create_standard_room

from ..game_calculation.nanchang.rules import (
    RULE_VERSION as EDITION, SUB_RULE, STANDARD_SUB_RULE, NEW_SUB_RULE, VERSIONS, normalize_config)


def normalize_nanchang_config(value=None, sub_rule=SUB_RULE):
    return normalize_config(value, sub_rule)


class NanchangRoomValidator(GBRoomValidator):
    sub_rule: str = SUB_RULE
    game_round: StrictInt = 4
    round_timer: StrictInt = 20
    step_timer: StrictInt = 5
    tips: StrictBool = True
    count_tips: StrictBool = False
    pointer_tips: StrictBool = True
    tourist_limit: StrictBool = False
    allow_spectator: StrictBool = True
    use_flowers: StrictBool = False
    claim_protection: StrictBool = False
    open_cuohe: StrictBool = False
    tactical_call: StrictBool = True
    tian_di_ren_he: StrictBool = False
    detailed_config: dict[str, Any] = Field(default_factory=dict, validate_default=True)

    @field_validator("sub_rule")
    @classmethod
    def valid_profile(cls, value):
        if value not in VERSIONS:
            raise ValueError("不支持的南昌麻将子规则")
        return value

    @field_validator("detailed_config", mode="before")
    @classmethod
    def valid_config(cls, value, info):
        sub_rule = info.data.get("sub_rule", SUB_RULE)
        if sub_rule == STANDARD_SUB_RULE and info.data.get("game_round") != 4:
            raise ValueError("南昌麻将（标准）固定四圈")
        return normalize_nanchang_config(value, sub_rule)

    @field_validator("use_flowers", "claim_protection", "open_cuohe", "tian_di_ren_he")
    @classmethod
    def fixed_false(cls, value):
        if value:
            raise ValueError("南昌 MIL 2026 不支持此选项")
        return False


async def create_nanchang_room(manager, player_id, *, gameround=4, sub_rule=SUB_RULE, **config):
    return await create_standard_room(
        manager, player_id, NanchangRoomValidator, 'nanchang', gameround=gameround, sub_rule=sub_rule,
        extra_room_fields={"hepai_limit": int(sub_rule not in (STANDARD_SUB_RULE, NEW_SUB_RULE))}, **config
    )


async def handle_create_nanchang_room(server, connection_id, message, websocket):
    await handle_create_standard_room(server, connection_id, message, websocket, create_nanchang_room, SUB_RULE)
