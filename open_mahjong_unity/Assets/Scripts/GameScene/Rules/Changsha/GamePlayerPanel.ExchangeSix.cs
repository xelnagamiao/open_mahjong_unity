using System;
using System.Collections.Generic;

public partial class GamePlayerPanel {
    public const string VariableChangshaDeclaration = "changsha_declaration";
    public const string VariableChangshaCombinedDeclaration = "changsha_combined_declaration";
    private readonly List<string> changshaStatusLabels = new List<string>(4);

    public void SetChangshaDeclarations(ChangshaExchangeSixPublic state, int seat, bool showDiceResult) {
        changshaStatusLabels.Clear();
        if (ContainsSeat(state?.reported_ready_seats, seat)) changshaStatusLabels.Add("报听");
        if (ContainsSeat(state?.open_hand_seats, seat)) changshaStatusLabels.Add("明牌");
        if (ContainsSeat(state?.disqualified_seats, seat)) changshaStatusLabels.Add("相公");
        if (showDiceResult && state?.small_hu_forbidden_seat == seat) changshaStatusLabels.Add("禁小胡");
        int count = changshaStatusLabels.Count;
        SetPlayerVariable(VariableChangshaDeclaration, count == 1 ? changshaStatusLabels[0] : null);
        SetPlayerVariable(VariableChangshaCombinedDeclaration, count > 1 ? string.Join(" / ", changshaStatusLabels) : null);
    }

    private static bool ContainsSeat(int[] seats, int seat) => seats != null && Array.IndexOf(seats, seat) >= 0;
}
