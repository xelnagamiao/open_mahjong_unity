"""Original stack positions in the undealt Changchun wall."""
from itertools import islice


def supplement_position(ids, wall_size):
    # IDs are offsets in the undealt wall. Its last tile is the bottom of the last stack.
    if len(ids) > 1 and (wall_size - 1 - ids[-1]) % 2 == 0 and ids[-2] == ids[-1] - 1:
        return -2
    return -1


def bao_candidates(ids, wall_size, used):
    top_positions = (i for i in range(len(ids) - 2, -1, -1)
                     if (wall_size - ids[i]) % 2 == 0 and ids[i + 1] == ids[i] + 1)
    return [(die, pos) for die, pos in enumerate(islice(top_positions, 6), 1) if ids[pos] not in used]
