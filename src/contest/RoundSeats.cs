using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Contest;

public static class RoundSeats
{
    public static bool Valid(ContestMatch match, int game) =>
        game is 1 or 2 || (game == 3 && match.DecisiveAttackerTeam is 0 or 1 &&
            TuringSignalRelay.RelayDuelDefinition.UsesDecisiveGame(match.SeriesRulesVersion));

    public static int RedSeat(ContestMatch match, int game) => game switch
    {
        1 => 0,
        2 => 1,
        3 when Valid(match, game) => match.DecisiveAttackerTeam,
        _ => throw new ArgumentOutOfRangeException(nameof(game))
    };
}

