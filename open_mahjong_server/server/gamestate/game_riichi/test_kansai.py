"""关西三人麻将的实牌、打牌、计分、统计与牌谱回放。"""
import asyncio
from collections import Counter
from types import SimpleNamespace
from unittest.mock import AsyncMock, patch

import pytest

from ...game_calculation.riichi import kansai as k
from ...game_calculation.riichi.rule_config import normalize_riichi_config
from .RiichiGameState import RiichiGameState
from .test_double_riichi import make_game
from .init_tiles import init_riichi_tiles
from . import kansai_actions as actions, kansai_settlement as money, kansai_bot as bot


def game(**config):
    old, _ = make_game(0)
    g = RiichiGameState(old.game_server, dict(player_list=[100, 101, 102], room_id='825005',
        room_rule='riichi', sub_rule=k.RULE, detailed_config=config, room_type='custom',
        round_timer=20, step_timer=5, tips=True, allow_spectator=False), old.calculation_service, None, 'test')
    for i, p in enumerate(g.player_list):
        p.player_index = p.original_player_index = i
        p.score = 35000
    g.master_seed = 17
    g.game_record = {'game_title': {}, 'game_round': {'round_index_1': {'action_ticks': []}}}
    g.game_server.user_id_to_connection = {}
    g.game_server.gamestate_manager = SimpleNamespace(cleanup_game_state_complete=AsyncMock())
    g.game_server.room_manager = SimpleNamespace(finish_custom_game_room=AsyncMock())
    g.bot_speed = 'instant'
    return g


@pytest.mark.parametrize('color,offset', k.COLORS.items())
@pytest.mark.parametrize('tile', k.FACES)
def test_physical_wall(color, offset, tile):
    g = game(kansai_color=color, kansai_tile=tile)
    init_riichi_tiles(g)
    wall = g.tiles_list + sum((p.hand_tiles for p in g.player_list), [])
    assert len(wall) == 108 and len(g.tiles_list) == 69
    assert Counter(map(k.face, wall)) == dict.fromkeys(k.FACES, 4)
    assert wall.count(205) == wall.count(305) == 2 and wall.count(tile + offset) == 1
    assert g.dead_wall_count == 10 and g.dora_indicators == [g.tiles_list[-10]]
    assert g.max_round == 2 and g.starting_score == 35000


@pytest.mark.parametrize('bad', [{'kansai_color':'red'}, {'kansai_tile':12}, {'kansai_tile':33.0}, {'other':1}])
def test_invalid_options(bad):
    with pytest.raises(ValueError):
        normalize_riichi_config(bad, k.RULE)


@pytest.mark.parametrize('seed', [17, 31])
def test_live_bots_and_record(seed, caplog):
    async def run():
        g = game()
        g.room_random_seed = seed
        for p, uid in zip(g.player_list, (0, 2, 3)):
            p.user_id = uid
        sleep = asyncio.sleep

        async def instant(_):
            await sleep(0)

        prefix = 'server.gamestate.game_riichi.RiichiGameState.'
        with patch(prefix+'asyncio.sleep', instant), patch(prefix+'run_synced_hu_ready_phase', new=AsyncMock()), \
                patch(prefix+'run_result_ready_phase', new=AsyncMock()), patch(prefix+'vote_checkpoint', new=AsyncMock()):
            await asyncio.wait_for(g.game_loop_riichi(), 45)
        return g
    g = asyncio.run(run())
    assert not any(r.levelname == 'ERROR' for r in caplog.records)
    assert g._riichi_finalized
    assert sum(p.riichi_points for p in g.player_list) == pytest.approx(0)
    from ..verifier.record_sim.goto_action import RecordSim, stringify_tick
    sim = RecordSim(g.game_record)
    for key, rd in g.game_record['game_round'].items():
        sim.load_round(key)
        assert rd['riichi']['dora_marker'] == sim.current_tiles_list[-10]
        assert rd['action_ticks'][-1] == ['end']
        for raw in rd['action_ticks']:
            tick = stringify_tick(raw)
            if tick[0] in ('d', 'nd', 'gd'):
                assert int(tick[1]) == sim.current_tiles_list[0 if tick[0] == 'd' else -1]
            if tick[0] == 'c':
                assert k.face(int(tick[1])) != 44
            sim.apply_tick(tick)
            assert sim.current_player_index in range(3)


def tiles(notation):
    import re
    return [10 * ('mpsz'.index(suit)+1) + int(n)
            for digits, suit in re.findall(r'(\d+)([mpsz])', notation) for n in digits]


def test_north_after_riichi_and_legal_okurikan():
    from .rule_logic import ankan_allowed
    g = game()
    p = g.player_list[0]
    p.tag_list = ['riichi']
    p.hand_tiles = tiles('444z11z123789s67p1z')
    assert actions.can_extract(g, p)
    p.hand_tiles = tiles('123456p123789s4z1z')
    assert not actions.can_extract(g, p)
    p.hand_tiles[-1] = 8044
    assert actions.can_extract(g, p)
    choices = []
    actions.restrict_cuts(p, choices)
    assert not choices and 8044 in p.kuikae_forbidden_tiles
    p.hand_tiles = tiles('555567p123789s1z8p')
    assert ankan_allowed(g, p, 25)
    p.hand_tiles = tiles('1111223456p123s5p')
    assert not ankan_allowed(g, p, 21)
    p.tag_list.clear()
    p.hand_tiles = [44] + tiles('123456789p1z')
    p.combination_tiles = ['k44']
    assert not actions.can_extract(g, p)


@pytest.mark.parametrize('live', [0, 1, 2])
def test_north_claim_priority_and_last_draw(live):
    g = game()
    init_riichi_tiles(g)
    g.tiles_list = g.tiles_list[:10 + live]
    p, q, r = g.player_list
    q.hand_tiles = tiles('123456p123789s4z')
    q.waiting_tiles = k.waits(q.hand_tiles)
    q.tag_list = ['riichi', 'ippatsu']
    r.hand_tiles = tiles('444z111789p123s1z')
    g.result_dict = {}
    claims = actions.north_claims(g, 44)
    assert 'hu_first' in claims[1]
    names = g.result_dict['hu_first']['yaku']
    assert '一发' in names and '枪杠' not in names and '人和' not in names
    assert ('河底捞鱼' in names) == (live == 0)
    assert ('peng' in claims[2]) == (live >= 1)
    assert ('gang' in claims[2]) == (live >= 2)
    q.discard_origin_tiles = [44]
    assert 'hu_first' not in actions.north_claims(g, 44)[1]


def test_replacements_consume_only_indicators():
    g = game()
    init_riichi_tiles(g)
    p = g.player_list[0]
    p.get_tile(g.tiles_list)
    supplements = g.tiles_list[:-9:-1]
    assert len(g.tiles_list) - g.dead_wall_count == 58
    for i in range(8):
        if i % 2 == 1:
            asyncio.run(g._reveal_kan_dora(broadcast=False))
        p.get_gang_tile(g.tiles_list, g)
        assert p.hand_tiles[-1] == supplements[i]
        assert len(g.tiles_list) - g.dead_wall_count == 58 - 2*((i+1)//2)
    assert g.kan_dora_indicators == g._dora_slots[1:]


def test_bonus_chips_require_real_yaku_and_closed_red():
    closed = tiles('123456p234678s33z')
    closed[4], closed[7] = 205, 7033
    ctx = dict(is_tsumo=True, nuki_tiles=[44], dora_indicators=[24, 43])
    win = k.score(closed, [], [], 38, ctx)
    assert win['fu'] == 30 and win['han'] == 6 and win['chips'] == 2
    assert win['yaku_han'] == 1 and '平和' in win['yaku']
    win = k.score(closed, [], [], 38, dict(ctx, is_riichi=True, is_ippatsu=True, ura_dora_indicators=[43]))
    assert win['chips'] == 4 and win['han'] == 9
    hand = closed[3:]
    assert not k.score(hand, ['k11'], [], 38, ctx)['is_valid']
    assert k.score(hand, ['k45'], [], 38, ctx)['chips'] == 1
    hand[4] = 8033
    assert k.score(hand, ['k45'], [], 38, ctx)['chips'] == 2
    hand[4] = 33
    assert k.score(hand, ['k45'], [[1,45,0,8045,0,45]], 38, ctx)['chips'] == 2
    assert k.score(hand, ['k45'], [], 38, dict(ctx, nuki_tiles=[8044]))['chips'] == 2


@pytest.mark.parametrize('notation,names', [
    ('22223355667788p', {'大车轮'}), ('22223355667788s', {'大竹林'}),
    ('222233446688s66z', {'绿一色'}), ('11123456789995s', {'九莲宝灯'}),
    ('19m19p19s12345677z', {'国士无双'}), ('11122233344455z', {'四暗刻','大四喜','字一色'}),
    ('11122255566644z', {'四暗刻','字一色'}), ('11122233355544z', {'四暗刻','小四喜','字一色'}),
    ('111999m111999p11s', {'四暗刻','清老头'}),
    ('555666777z123p44s', {'大三元'}),
])
def test_single_yakuman_and_stacking(notation, names):
    hand = tiles(notation)
    assert hand[-1] in k.waits(hand[:-1])
    result = k.score(hand, [], [], hand[-1], dict(is_tsumo=True))
    assert set(result['yaku']) == names
    assert result['yakuman'] == len(names) and result['score'] == 32000*len(names)+2000


@pytest.mark.parametrize('immediate', [True,False])
def test_four_concealed_kongs_need_pair_for_suuankou(immediate):
    win = k.score([41] if immediate else [41,41], ['G23','G24','G32','G34'], [], 41,
                  dict(is_tsumo=True), immediate=immediate)
    assert win['yakuman'] == (1 if immediate else 2)
    assert ('四暗刻' in win['yaku']) != immediate


def test_split_pao_cash_and_chips():
    g = game()
    g.honba = 1
    g.player_list[1].pao_liability = {'大三元': 0}
    result = dict(yakuman=2, yaku=['大三元','字一色'], chips=2, cost=dict(main=64000))
    pay, tips = money.payments(g, 1, result)
    assert pay == {0:44000, 2:8000} and tips == {0:32, 2:12}
    pay, tips = money.payments(g, 1, result, 2)
    assert pay == {0:17000, 2:48000} and tips == {0:9, 2:24}
    g._rinshan_daiminkan_liable = 2
    pay, tips = money.payments(g, 1, result)
    assert sum(pay.values()) == 52000 and sum(tips.values()) == 44


def test_nagashi_and_noten_tobi_order():
    g = game()
    g.honba, g.riichi_sticks = 1, 2
    for p in g.player_list[:2]:
        p.discard_tiles = p.discard_origin_tiles = [41, 19, 29]
    assert money.draw(g, []) == {0:20000, 1:10000, 2:-28000}
    assert g.riichi_sticks == 0 and not any(p.kansai_chips for p in g.player_list)
    g = game()
    g.player_list[2].score = 1000
    assert money.draw(g, [0,1]) == {0:1000, 1:1000, 2:-1000}
    assert [p.kansai_tobi for p in g.player_list] == [1,0,-1]
    money.finalize(g)
    assert [p.riichi_points for p in g.player_list] == [35,25,-60]


@pytest.mark.parametrize('round_no,top,low,end', [
    (5,50000,1000,False), (6,40000,1000,True), (6,39000,1000,False),
    (7,41000,2000,True), (8,39000,3000,False), (9,35000,35000,True), (1,39000,0,True),
])
def test_end_including_dealer_repeat(round_no, top, low, end):
    from .rule_logic import match_should_end
    g = game()
    g.current_round = round_no
    g.player_list[0].score, g.player_list[1].score = top, low
    assert match_should_end(g, True, round_no) is end


@pytest.mark.parametrize('han,fu,limit,expected', [
    (1, 30, 0, (2000, 1000, 2000, 2000, 2000)),
    (1, 40, 0, (2000, 2000, 2000, 2000, 2000)),
    (1, 50, 0, (3000, 2000, 2000, 2000, 2000)),
    (1, 60, 0, (3000, 2000, 2000, 2000, 2000)),
    (1, 70, 0, (4000, 3000, 3000, 3000, 2000)),
    (1, 80, 0, (4000, 3000, 3000, 3000, 2000)),
    (1, 90, 0, (5000, 3000, 3000, 3000, 2000)),
    (1, 100, 0, (5000, 4000, 3000, 3000, 2000)),
    (1, 110, 0, (6000, 4000, None, None, None)),
    (2, 30, 0, (3000, 2000, 2000, 2000, 2000)),
    (2, 40, 0, (4000, 3000, 3000, 3000, 2000)),
    (2, 50, 0, (5000, 4000, 3000, 3000, 2000)),
    (2, 60, 0, (6000, 4000, 3000, 3000, 2000)),
    (2, 70, 0, (7000, 5000, 4000, 4000, 3000)),
    (2, 80, 0, (8000, 6000, 4000, 4000, 3000)),
    (2, 90, 0, (9000, 6000, 4000, 4000, 3000)),
    (2, 100, 0, (10000, 7000, 5000, 5000, 3000)),
    (2, 110, 0, (11000, 8000, 5000, 5000, 3000)),
    (3, 30, 0, (6000, 4000, 3000, 3000, 2000)),
    (3, 40, 0, (8000, 6000, 4000, 4000, 3000)),
    (3, 50, 0, (10000, 7000, 5000, 5000, 3000)),
    (3, 60, 0, (12000, 8000, 5000, 5000, 3000)),
    (4, 30, 0, (12000, 8000, 5000, 5000, 3000)),
    (5, 30, 0, (12000, 8000, 5000, 5000, 3000)),
    (6, 30, 0, (18000, 12000, 7000, 7000, 4000)),
    (8, 30, 0, (24000, 16000, 9000, 9000, 5000)),
    (11, 30, 0, (36000, 24000, 13000, 13000, 7000)),
    (14, 30, 0, (48000, 32000, 17000, 17000, 9000)),
    (13, 30, 1, (48000, 32000, 17000, 17000, 9000)),
    (26, 30, 2, (96000, 64000, 33000, 33000, 17000)),
    (39, 30, 3, (144000, 96000, 49000, 49000, 25000)),
    (52, 30, 4, (192000, 128000, 65000, 65000, 33000)),
])
def test_complete_payment_table(han, fu, limit, expected):
    def result(dealer, tsumo):
        return k._result({'ordinary': han}, ['limit'] * limit, fu, [], True,
                         dict(is_tsumo=tsumo, player_wind=0 if dealer else 1))
    g = game()
    dealer = money.payments(g, 0, result(True, True))[0]
    child = money.payments(g, 1, result(False, True))[0]
    actual = (result(True, False)['score'], result(False, False)['score'], dealer[1], child[0], child[2])
    for value, want in zip(actual, expected):
        if want is not None:
            assert value == want


@pytest.mark.parametrize('uid,options,hand,expected', [
    (0, ['cut','hu_self','riichi_cut','nuki'], [44,23,7033], ('cut',True,7033)),
    (0, ['cut','nuki'], [23,33,8044], ('nuki',False,None)),
    (0, ['peng','hu_first','pass'], [45,45], ('pass',False,None)),
    (2, ['hu_first','pass'], [23], ('hu_first',False,None)),
    (2, ['cut','nuki'], [44,23], ('nuki',False,None)),
])
def test_bot_actions(uid, options, hand, expected):
    g=game()
    p=g.player_list[0]
    p.hand_tiles, p.user_id, p.has_draw_slot=hand,uid,True
    with patch.object(bot, 'submit_bot_action', new=AsyncMock()) as send:
        asyncio.run(bot.play(g,0,options,g.game_status))
        assert send.await_args.args[3:6] == expected


def test_efficiency_reaches_tenpai_and_keeps_bonus():
    hand=tiles('123456p23467s33z1m')
    assert bot.best_cut(hand,0,Counter(hand),[],Counter()) == 11
    hand[-1]=7033
    assert bot.best_cut(hand,0,Counter(map(k.face,hand)),[],Counter()) != 7033


@pytest.mark.parametrize('choice,supplier,hu', [('pass',None,None),('hu_self',None,'hu_self'),('hu_self',2,'hu_first')])
def test_fourth_kan_window(choice,supplier,hu):
    g=game()
    p=g.player_list[0]
    p.combination_tiles=['G23','G24','G32','g34' if supplier is not None else 'G34']
    p.hand_tiles=[41]
    g._last_kan_type='daiminkan' if supplier is not None else 'ankan'
    g._pending_daiminkan_pao_liable=supplier
    g._rinshan_daiminkan_liable=None
    g.result_dict={}
    g.broadcast_ask_hand_action=AsyncMock()

    async def choose():
        assert g.action_dict[0]==['hu_self','pass']
        g.game_status='END' if choice=='hu_self' else 'deal_card_after_gang'
        g.hu_class='hu_self' if choice=='hu_self' else None

    g.wait_action=choose
    assert asyncio.run(actions.fourth_kan(g)) == bool(hu)
    assert g.hu_class==hu
    if hu:
        assert g.result_dict[hu]['instant_kan'] and g.result_dict[hu]['yaku']==['四杠子']
    p.combination_tiles.pop()
    g.current_player_index=0
    assert asyncio.run(actions.fourth_kan(g)) and g.hu_class=='four_kan_abort'


def test_first_bust_on_double_ron_does_not_reduce_second_award():
    g=game()
    g.honba=1
    g.player_list[0].score=9000
    for w in (1,2):
        g.hu_class=('hu_first','hu_second')[w-1]
        money.settle_win(g,w,dict(yaku=['平和'],chips=1,cost={'main':8000}))
    assert [p.score for p in g.player_list]==[0,44000,44000]
    assert [p.kansai_tobi for p in g.player_list]==[-1,1,0]
    assert [p.kansai_chips for p in g.player_list]==[-2,1,1]


def test_independent_record_statistics_and_persisted_fields():
    from ...database.riichi.record_stats import write_stats
    from ...database.statistics_catalog import selection
    from unittest.mock import Mock
    cursor=Mock()
    g=game()
    g.game_record['game_title'].update(rule='riichi', sub_rule=k.RULE, starting_score=35000)
    g.game_record['game_round']['round_index_1'].update(seats=[0,1,2], action_ticks=[
        ['d',44],['nuki',0,44,'T'],['nd',7033],
        ['hu_riichi',0,'hu_self',5,30,['平和','蓝宝牌*1','北宝牌*2','赤宝牌*1'],[10000,-5000,-5000]],['end']])
    g.game_record['game_round']['round_index_2']=dict(seats=[0,1,2],action_ticks=[
        ['ryuukyoku',[],[34000,-17000,-17000],'nagashi_yakuman',[0]],['end']])
    stats=write_stats(cursor,'kansai',100,g.game_record,0,79000,1)
    assert stats['total_fan_score']==18 and stats['win_count']==2
    assert stats['fan_stats']==dict(pinfu=1,blue_dora=1,north_dora=2,akadora=1,nagashi_yakuman=1)
    assert stats['total_round_score']==44000 and stats['fulu_round_count']==0
    assert cursor.execute.call_args.args[1][-1].adapted==stats
    assert selection(k.RULE)['custom_modes']==['2/3']


@pytest.mark.parametrize("scores,sticks,tobi,chips,expected", [
    ([81000, 55000, 0], 0, [0, 1, -1], [0, 15, -15], [35, 70, -105]),
    ([35000, 35000, 35000], 0, [0, 0, 0], [2, -1, -1], [6, -3, -3]),
    ([43000, 43000, 18000], 1, [0, 0, 0], [0, 0, 0], [16, 16, -32]),
    ([45000, 40000, 20000], 0, [0, 0, 0], [0, 0, 0], [30, 0, -30]),
])
def test_return_points_deposits_and_rank_before_chips(scores, sticks, tobi, chips, expected):
    g = game()
    g.riichi_sticks = sticks
    for i, p in enumerate(g.player_list):
        p.score, p.kansai_tobi, p.kansai_chips = scores[i], tobi[i], chips[i]
    g.player_list = g.player_list[1:] + g.player_list[:1]
    money.finalize(g)
    title = g.game_record['game_title']
    assert g.riichi_sticks == 0
    assert list(g._riichi_final_tie_scores.values()) == scores
    assert title['riichi_final_scores'] == ([43500, 43500, 18000] if sticks else scores)
    assert title['kansai_chips'] == chips and title['kansai_tobi'] == tobi
    assert [p.riichi_points for p in sorted(g.player_list, key=lambda p: p.original_player_index)] == expected


def test_bust_is_not_cancelled_by_another_payout_in_the_same_draw():
    from .rule_logic import match_should_end
    g = game()
    g.current_round = 1
    for p in g.player_list[:2]:
        p.discard_origin_tiles = p.discard_tiles = [41, 29]
    g.player_list[0].score = 1000
    money.draw(g, [])
    assert g.player_list[0].score > 0
    assert [p.kansai_tobi for p in g.player_list] == [-1, 1, 0]
    assert match_should_end(g, True, 1)
    money.finalize(g)
    from ...database.riichi.record_stats import analyze_riichi_record
    g.game_record['game_title'].update(rule='riichi', sub_rule=k.RULE)
    stats = analyze_riichi_record(g.game_record, 0, g.player_list[0].score)
    assert stats['riichi_details']['busted_count'] == 1
