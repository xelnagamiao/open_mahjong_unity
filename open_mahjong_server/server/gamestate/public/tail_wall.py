"""Consume the top and bottom of each two-tile stack at the back of a wall."""


# These editions previously popped the last array element for every supplement.
PREVIOUSLY_LAST_TILE = (
    "beijing/chipengti", "shanghai/qiaoma", "shanghai/qinghunpeng", "shanghai/lajihe",
    "nanjing/mil2024", "wenzhou/mil2024", "shenyang/mil2025", "guangdong/tuidao_mil2024",
    "yixing/standard", "zhongyong/nanque", "taiwan/standard", "singapore/spgg2024",
    "filipino/classic16", "vietnamese/classic160", "malaysia/traditional84",
)


def tail_index(size: int, upper_next: bool) -> int:
    return -2 if upper_next and size > 1 else -1


class UpperFirstTail:
    tail_upper_next = True
    def _tail_position(self) -> int:
        return tail_index(len(self.tiles_list), self.tail_upper_next)

    def _pop_tail_upper_first(self) -> int:
        tile = self.tiles_list.pop(self._tail_position())
        self.tail_upper_next = not self.tail_upper_next
        return tile
