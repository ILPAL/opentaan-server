using OpenTaan.GameServer.Matches;
using OpenTaan.Protocol.Matches;

namespace OpenTaan.Tests.GameServer;

/// <summary>Which of a mission's levels a client may ask for, and when a mission is cleared.</summary>
public sealed class MissionLevelsTests
{
    [Fact]
    public void ALevelBeginsOnlyWhenItIsTheNextOne()
    {
        var levels = new MissionLevels(4);

        Assert.Equal(LevelAnswer.Ignore, levels.Ask(Asking(0), out _));
        Assert.Equal(LevelAnswer.Ignore, levels.Ask(Asking(2), out _));
        Assert.Equal(0, levels.Current);

        Assert.Equal(LevelAnswer.Announce, levels.Ask(Asking(1), out var reason));
        Assert.Null(reason);
        Assert.Equal(1, levels.Current);

        // Every other client asks for the same level.
        Assert.Equal(LevelAnswer.Ignore, levels.Ask(Asking(1), out reason));
        Assert.NotNull(reason);
        Assert.Equal(LevelAnswer.Ignore, levels.Ask(Asking(3), out _));
        Assert.Equal(LevelAnswer.Announce, levels.Ask(Asking(2), out _));
        Assert.Equal(2, levels.Current);
    }

    [Fact]
    public void NoLevelPastTheMissionsLastBegins()
    {
        var levels = new MissionLevels(2);
        levels.Ask(Asking(1), out _);
        levels.Ask(Asking(2), out _);

        Assert.Equal(LevelAnswer.Ignore, levels.Ask(Asking(3), out _));
        Assert.Equal(2, levels.Current);
    }

    [Fact]
    public void AMissionIsClearedOnlyWhileItsLastLevelRuns()
    {
        var levels = new MissionLevels(3);

        Assert.Equal(LevelAnswer.Ignore, levels.Ask(Asking(PqGameSessionStartMissionLevel.NoNextLevel), out var early));
        Assert.NotNull(early);

        levels.Ask(Asking(1), out _);
        levels.Ask(Asking(2), out _);
        Assert.Equal(LevelAnswer.Ignore, levels.Ask(Asking(PqGameSessionStartMissionLevel.NoNextLevel), out _));

        levels.Ask(Asking(3), out _);
        Assert.Equal(LevelAnswer.Clear, levels.Ask(Asking(PqGameSessionStartMissionLevel.NoNextLevel), out var reason));
        Assert.Null(reason);
    }

    [Fact]
    public void AMissionOfOneLevelIsClearedOnceThatLevelRuns()
    {
        var levels = new MissionLevels(1);

        Assert.Equal(LevelAnswer.Announce, levels.Ask(Asking(1), out _));
        Assert.Equal(LevelAnswer.Clear, levels.Ask(Asking(PqGameSessionStartMissionLevel.NoNextLevel), out _));
    }

    [Fact]
    public void WhetherALevelsEnemiesTakeTurnsIsTheRequestThatBeganItsSay()
    {
        var levels = new MissionLevels(3);
        Assert.False(levels.WantsEnemyTurns);

        levels.Ask(Asking(1), out _);
        Assert.True(levels.WantsEnemyTurns);

        // A copy of the request saying otherwise changes nothing; the next level's says anew.
        levels.Ask(Asking(1, wantsEnemyTurns: false), out _);
        Assert.True(levels.WantsEnemyTurns);
        levels.Ask(Asking(2, wantsEnemyTurns: false), out _);
        Assert.False(levels.WantsEnemyTurns);

        // Nor does any other request the mission cannot take now.
        levels.Ask(Asking(1), out _);
        levels.Ask(Asking(PqGameSessionStartMissionLevel.NoNextLevel), out _);
        Assert.False(levels.WantsEnemyTurns);
    }

    [Fact]
    public void ALevelsTurnLimitIsTheRequestThatBeganItsSay()
    {
        var levels = new MissionLevels(3);
        Assert.Null(levels.TurnLimit);

        levels.Ask(Asking(1, turnLimit: 40), out _);
        Assert.Equal(40u, levels.TurnLimit);

        // A copy of the request saying otherwise changes nothing; the next level's says anew.
        levels.Ask(Asking(1, turnLimit: 1), out _);
        Assert.Equal(40u, levels.TurnLimit);
        levels.Ask(Asking(2, turnLimit: 7), out _);
        Assert.Equal(7u, levels.TurnLimit);

        // Nor does any other request the mission cannot take now.
        levels.Ask(Asking(PqGameSessionStartMissionLevel.NoNextLevel, turnLimit: 1), out _);
        Assert.Equal(7u, levels.TurnLimit);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(PqGameSessionStartMissionLevel.NoValue)]
    public void ARequestWithNoValueForItsTurnLimitGivesTheLevelNone(uint turnLimit)
    {
        var levels = new MissionLevels(2);
        levels.Ask(Asking(1, turnLimit: 40), out _);

        levels.Ask(Asking(2, turnLimit), out _);

        Assert.Null(levels.TurnLimit);
    }

    [Fact]
    public void ALevelsTurnLimitIsTheServersOwnWhereItHasOneWhateverTheRequestSays()
    {
        var levels = new MissionLevels(3, turnLimits: [40, 7, 12]);
        Assert.Null(levels.TurnLimit);

        levels.Ask(Asking(1, turnLimit: 1), out _);
        Assert.Equal(40u, levels.TurnLimit);
        levels.Ask(Asking(2, turnLimit: 0), out _);
        Assert.Equal(7u, levels.TurnLimit);
        levels.Ask(Asking(3, turnLimit: PqGameSessionStartMissionLevel.NoValue), out _);
        Assert.Equal(12u, levels.TurnLimit);
    }

    private static PqGameSessionStartMissionLevel Asking(byte level, uint turnLimit = 0x0102, bool wantsEnemyTurns = true) =>
        new(level, turnLimit, KillTarget: 0x0304, wantsEnemyTurns);
}
