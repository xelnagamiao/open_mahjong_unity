"""Keep a discard on the table through MIL declarations and upward revisions."""

import asyncio

from ..game_zhongyong import broadcast as wire
from ..public import game_record_manager as record
from ..public.tactical_claim import is_decline_action
from .actions import empty_actions
from .state_machine import Phase as P
from .timing import ActionClock


class NanchangTactical:
    def _remember_force_pass_offers(self, tick, actions):
        if self.tactical_call:
            self._force_pass_offers[tick] = {seat for seat, choices in actions.items() if "force_pass" in choices}

    def accepts_prior_force_pass(self, seat, tick):
        # A user's definitive opt-out may cross the broadcast of a newer ask.
        # It never withdraws a standing claim or opts out of the next discard.
        return (type(tick) is int and self._tactical_recheck_active
                and seat in self._force_pass_offers.get(tick, ())
                and "force_pass" in self.action_dict.get(seat, ()))

    def _claim_rank(self, action, seat):
        # A closer ron can interrupt a farther ron in single-winner Nanchang.
        return self.action_priority[action], -((seat - self.current_player_index) % 4)

    def _claim_announcement_payload(self, viewer):
        action, seat, tile = self._current_claim_application
        payload = wire.visible_action_payload(self, viewer, dict(
            action=action, player=seat, tile=tile, cut_from_player=self.current_player_index))
        payload["do_action_info"]["is_claim"] = True
        return self._adapt(payload, viewer)

    def _queue_claim_announcement(self, action, seat, tile):
        self._current_claim_application = (action, seat, tile)
        if self._has_active_round_record():
            record.track_claim_application(self, seat, action, tile)
        for viewer in range(4):
            self.outbound_payloads.append(self._claim_announcement_payload(viewer))

    def _recheck_actions(self, opening, claim, declarer, withdrawn):
        actions = empty_actions()
        for seat, offered in opening.items():
            if seat == declarer or seat in withdrawn or not offered:
                continue
            if claim and seat == claim[1]:
                continue
            choices = []
            for action in offered:
                if is_decline_action(action) or action == "nc_jingdiao":
                    continue
                if claim and self._claim_rank(action, seat) <= self._claim_rank(*claim):
                    continue
                # After 精吊 only the other two seats can claim the original cut.
                if declarer is None or action in ("peng", "gang", "hu"):
                    choices.append(action)
            if choices:
                actions[seat] = choices + [a for a in offered if is_decline_action(a)]
        return actions

    def _begin_recheck(self, window, actions, declaration_deadline):
        self._tactical_recheck_active = True
        self.server_action_tick += 1
        self._waiting_action_tick = window["action_tick"] = self.server_action_tick
        self.action_dict = actions
        self._remember_force_pass_offers(self.server_action_tick, actions)
        self.waiting_players_list = [seat for seat, choices in actions.items() if choices]
        now = self._timing_now()
        self._action_deadlines = {}
        self._action_clocks = {}
        for seat in self.waiting_players_list:
            if declaration_deadline is None:
                self._action_clocks[seat] = ActionClock(self.tactical_grace_seconds, 0.)
            else:
                deadline = self._jingdiao_deadlines.get(seat, declaration_deadline)
                self._action_clocks[seat] = ActionClock(max(0., deadline - now), 0., started_at=now)
            self.action_events[seat].clear()
            self.outbound_payloads.append(self._ask_payload(seat, window))

    def _finish_opening_clocks(self, at, responses):
        for seat, clock in self._action_clocks.items():
            if responses.get(seat, {}).get("is_timeout_action"):
                continue
            end = min(at, clock.received_at) if clock.received_at is not None else at
            self.player_list[seat].remaining_time = clock.remaining_bank(end)

    async def _collect_discard_claims(self, window):
        # 'opening' stays immutable. A lower declaration or a normal pass does not
        # discard its owner's original right to win when someone interrupts.
        opening = window["actions"]
        withdrawn = set()
        claim = declarer = declaration_deadline = None
        responses = await self.wait_action(until_claim=True)
        times = [d["_receipt_time"] for d in responses.values()
                 if "_receipt_time" in d and not is_decline_action(d["action_type"])
                 and (self.tactical_call or d["action_type"] == "nc_jingdiao")]
        if times:
            self._finish_opening_clocks(min(times), responses)
        while True:
            changed = False
            for seat, reply in sorted(responses.items(), key=lambda item: item[1].get("_receipt_time", 0)):
                action = reply["action_type"]
                if action == "force_pass":
                    withdrawn.add(seat)
                if is_decline_action(action):
                    continue
                if action == "nc_jingdiao":
                    if not claim or claim[0] != "hu":
                        self.declare_jingdiao(seat)
                        declarer = seat
                        declaration_deadline = self._timing_now() + self.tactical_grace_seconds
                        changed = True
                    continue
                if claim is None or self._claim_rank(action, seat) > self._claim_rank(*claim):
                    claim = (action, seat)
                    if self.tactical_call:
                        self._queue_claim_announcement(action, seat, window["tile"])
                    changed = True

            if not changed or not self.tactical_call and declarer is None:
                break
            # If optional ordinary revisions are disabled the mandatory 精吊
            # recheck still runs once, including players who passed the first ask.
            if not self.tactical_call and self._tactical_recheck_active:
                break
            options = self._recheck_actions(opening, claim, declarer, withdrawn)
            if declaration_deadline is not None:
                for seat in options:
                    if self._timing_now() >= self._jingdiao_deadlines.get(seat, declaration_deadline):
                        options[seat] = []
            if not any(options.values()):
                break
            self._begin_recheck(window, options, declaration_deadline)
            await self.flush_outbound_payloads()
            responses = await self.wait_action(until_claim=True)

        # Close ingress before the final broadcasts. Never issue a provisional
        # draw (even privately) before the declaration's waiting period expires.
        self.action_dict = empty_actions()
        self.waiting_players_list = []
        await self.flush_outbound_payloads()
        if declarer is not None and claim is None:
            declaration_deadline = max([declaration_deadline, *self._jingdiao_deadlines.values()])
            await asyncio.sleep(max(0., declaration_deadline - self._timing_now()))
        complete = {seat: dict(action_type="pass") for seat, offered in opening.items() if offered}
        if declarer is not None:
            complete[declarer] = dict(action_type="nc_jingdiao")
        if claim is not None:
            action, seat = claim
            complete[seat] = dict(action_type=action)
            if self.tactical_call:
                self._announced_claim = claim
                if self._has_active_round_record():
                    record.flush_unexecuted_claim_applications(self, window["tile"],
                        executed_player=seat, executed_action_type=action)
        return complete

    async def resolve_action_window(self, timeout=None, *, settlements=None):
        window = self.live_pending_window
        if settlements:
            raise ValueError("客户端不能提交南昌结算")
        if window and window["status"] in (P.RESPONSE.value, P.ROB_KONG.value):
            if self.tactical_call or any("nc_jingdiao" in choices for choices in window["actions"].values()):
                responses = await self._collect_discard_claims(window)
                return self.apply_action_results(window, responses, settlements=settlements)
        if window and window.get("predraw"):
            responses = await self.wait_action(timeout)
            if responses[window["player"]]["action_type"] == "nc_jingdiao":
                self.declare_jingdiao(window["player"])
                await self.flush_outbound_payloads()
                await asyncio.sleep(self.tactical_grace_seconds)
            return self.apply_action_results(window, responses, settlements=settlements)
        return await super().resolve_action_window(timeout, settlements=settlements)
