from ..game_hongzhong.timing import ActionClock as BaseClock, TimedActionQueue, Window
from ..game_taiwan.wait_action import collect_timed_claims

CLAIMS = frozenset(('waiting_action_after_cut', 'waiting_action_qianggang'))
PHASES = CLAIMS | {'waiting_hand_action'}


class ActionClock(BaseClock):
    def ensure(self):
        if self.state.game_status not in PHASES:
            return None
        key = self.key()
        if self.window is None or self.window.key != key:
            banks = {p.player_index: self.balances.setdefault(p.player_index, float(p.remaining_time))
                     for p in self.state.player_list}
            self.window = Window(key, self.now(), max(0, self.state.step_time), banks)
        return self.window


async def collect_responses(state):
    if state.game_status not in CLAIMS:
        from ..game_hongzhong.timing import collect_responses as collect
        return await collect(state)
    clock, w = state.action_clock, state.action_clock.ensure()
    allowed = {i: list(a) for i, a in state.action_dict.items() if a}
    pending = set(allowed) - w.resolved
    return await collect_timed_claims(
        state, allowed, pending, {i: clock.deadline(i) for i in pending}, clock.now,
        lambda i, data: state.action_queues[i].last_received_at, clock.charge, revisable=True, check_tick=False)
