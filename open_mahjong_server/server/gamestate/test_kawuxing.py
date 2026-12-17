import pytest
from server.game_calculation.kawuxing import SUB_RULE, THREE_PLAYER_SUB_RULE, TILES_3, TILES_4
from server.gamestate.game_kawuxing import KawuxingGameState
from server.room.kawuxing_room import KawuxingRoomValidator

@pytest.mark.parametrize(('count','sub','tiles'),[(4,SUB_RULE,TILES_4),(3,THREE_PLAYER_SUB_RULE,TILES_3)])
def test_kawuxing_room_deals_supported_tile_wall(count,sub,tiles):
    room={"room_id":"kw-test","player_list":list(range(1,count+1)),"room_rule":"kawuxing","sub_rule":sub,"game_round":1,"detailed_config":{"rule_version":"platform-composite-2026","suits":"筒条万" if count==4 else "筒条"}}
    game=KawuxingGameState(room_data=room,calculation_service=object())
    game.initialize_round()
    assert all(len(player.hand_tiles)==14-(player.player_index!=game.dealer_index) for player in game.player_list)
    assert len(game.tiles_list)==len(tiles)*4-(13*count+1)
    assert game.build_game_start_payload(game.dealer_index)["game_info"]["tile_count"] == len(game.tiles_list)
    assert set(game.tiles_list).issubset(set(tiles))

def test_kawuxing_room_validator_keeps_four_and_three_player_profiles_distinct():
    for sub,count,suits in ((SUB_RULE,4,'筒条万'),(THREE_PLAYER_SUB_RULE,3,'筒条')):
        room=KawuxingRoomValidator(room_name='卡五星测试',game_round=1,round_timer=20,step_timer=5,
            sub_rule=sub,detailed_config={'rule_version':'platform-composite-2026','suits':suits})
        assert count== (3 if room.sub_rule==THREE_PLAYER_SUB_RULE else 4)
