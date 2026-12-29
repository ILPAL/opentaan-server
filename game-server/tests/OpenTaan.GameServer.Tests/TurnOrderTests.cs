using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Rooms;

namespace OpenTaan.Tests.GameServer;

/// <summary>
/// Whose turn comes next: the teams take turns, each going round its own characters, the
/// least delayed first. Slots 0, 1, 4 and 5 are the first team, and 2, 3, 6 and 7 the second.
/// </summary>
public sealed class TurnOrderTests
{
    [Fact]
    public void TwoAgainstTwoTakeTurnsTeamByTeamEachInSlotOrder() =>
        Assert.Equal([2, 1, 3, 0, 2, 1], Turns(first: 0, inPlay: [0, 1, 2, 3], count: 6));

    [Fact]
    public void FourAgainstFourGoThroughEveryCharacterBeforeAnyPlaysAgain() =>
        Assert.Equal([2, 1, 3, 4, 6, 5, 7, 0, 2], Turns(first: 0, inPlay: [0, 1, 2, 3, 4, 5, 6, 7], count: 9));

    [Fact]
    public void ATeamOfOneTakesEveryOtherTurn() =>
        Assert.Equal([2, 1, 2, 0, 2, 1], Turns(first: 0, inPlay: [0, 1, 2], count: 6));

    [Fact]
    public void TheSecondTeamMayStart() =>
        Assert.Equal([0, 3, 1, 2, 0], Turns(first: 2, inPlay: [0, 1, 2, 3], count: 5));

    [Fact]
    public void PlayersAllOnOneTeamGoInSlotOrderAndRoundAgain() =>
        Assert.Equal([1, 4, 0, 1], Turns(first: 0, inPlay: [0, 1, 4], count: 4));

    [Fact]
    public void ATeamWithNoCharacterInPlayIsPassedOver() =>
        Assert.Equal([1, 0, 1], Turns(first: 0, inPlay: [0, 1], count: 3));

    [Fact]
    public void ACharacterOutOfPlayIsPassedOver() =>
        Assert.Equal([2, 0, 3, 0, 2], Turns(first: 0, inPlay: [0, 2, 3], count: 5));

    [Fact]
    public void ATeamGoesOnFromItsLastToPlayEvenOnceThatCharacterIsOut()
    {
        var order = new TurnOrder();
        foreach (var slot in new byte[] { 0, 2, 1, 3, 4, 6 })
        {
            order.Played(slot);
        }

        // The first team's last to play, in slot 4, is out: its next is still the one after it.
        Assert.Equal((byte)5, order.After(6, [0, 1, 5, 2, 3, 6, 7]));
    }

    [Fact]
    public void TheOnlyCharacterInPlayPlaysAgain()
    {
        var order = new TurnOrder();
        order.Played(3);

        Assert.Equal((byte)3, order.After(3, [3]));
    }

    [Fact]
    public void ARoundGoesToTheLeastDelayedFirstAndToTheLowestSlotOfSeveral()
    {
        // The first round goes in slot order, and takes 0 the longest and 4 and 5 the same.
        var order = new TurnOrder();
        var delays = new Dictionary<byte, uint> { [0] = 90, [1] = 40, [4] = 50, [5] = 50, [2] = 10 };
        Assert.Equal([0, 1, 4, 5], FirstTeams(order, delays, turns: 4));

        // The next takes 1 so long that all its turns together come to more than the others'.
        delays[1] = 60;
        Assert.Equal([1, 4, 5, 0], FirstTeams(order, delays, turns: 4));
        Assert.Equal([1, 4, 5, 0], FirstTeams(order, delays, turns: 4));
        Assert.Equal([4, 5, 1, 0], FirstTeams(order, delays, turns: 4));
    }

    [Fact]
    public void NobodyHasASecondTurnBeforeEveryTeammateHasHadOneHoweverFastItPlays()
    {
        var order = new TurnOrder();
        var delays = new Dictionary<byte, uint> { [0] = 170, [1] = 0, [4] = 170, [5] = 1u << 31, [2] = 0 };

        for (var round = 0; round < 50; round++)
        {
            var had = FirstTeams(order, delays, turns: 4);

            // However long 5 says its turns take, all together they still count as the longest.
            Assert.Equal([0, 1, 4, 5], [.. had.Order()]);
            Assert.Equal((byte)5, had[^1]);
        }
    }

    [Fact]
    public void ATeamThatPlaysAloneGivesNobodyTwoTurnsInARow()
    {
        // 1 is by far the least delayed, and has the last turn of the first round.
        var order = new TurnOrder();
        order.Played(0);
        order.Delayed(0, 100);
        order.Played(1);
        order.Delayed(1, 1);

        Assert.Equal((byte)0, order.After(1, [0, 1]));
    }

    [Fact]
    public void ACharacterOutOfPlayIsNotWaitedForInItsRound()
    {
        var order = new TurnOrder();
        order.Played(0);
        order.Delayed(0, 30);
        order.Played(2);
        order.Played(1);
        order.Delayed(1, 20);

        // 4 is still to play this round, but once it is out the next one starts.
        Assert.Equal((byte)4, order.After(2, [0, 1, 4, 2]));
        Assert.Equal((byte)1, order.After(2, [0, 1, 2]));
    }

    [Fact]
    public void WithoutDelaysEveryTurnGoesOnFromItsTeamsLastToPlayInSlotOrderWhoeverIsTakenOut()
    {
        var random = new Random(20);
        for (var match = 0; match < 2_000; match++)
        {
            var inPlay = Enumerable.Range(0, 8).Select(slot => (byte)slot).Where(_ => random.Next(4) > 0).ToList();
            if (inPlay.Count == 0)
            {
                continue;
            }

            var order = new TurnOrder();
            var last = new Dictionary<int, byte>();
            var slot = inPlay[0];
            for (var turn = 0; turn < 40 && inPlay.Count > 0; turn++)
            {
                // Now and then the character handed the turn is out before it starts, and it goes to the lowest slot.
                slot = inPlay.Contains(slot) ? slot : inPlay[0];
                order.Played(slot);
                last[Seating.TeamOf(slot)] = slot;
                inPlay.RemoveAll(_ => random.Next(30) == 0);

                var next = InSlotOrder(3 - Seating.TeamOf(slot)) ?? InSlotOrder(Seating.TeamOf(slot));
                Assert.Equal(next, order.After(slot, inPlay));
                slot = next ?? slot;
                inPlay.RemoveAll(_ => random.Next(30) == 0);
            }

            byte? InSlotOrder(int team)
            {
                var members = inPlay.Where(member => Seating.TeamOf(member) == team).ToArray();
                return members.Length == 0 ? null : members.FirstOrDefault(member => last.TryGetValue(team, out var before) && member > before, members[0]);
            }
        }
    }

    [Fact]
    public void NoTurnFollowsWhenNoCharacterIsInPlay() => Assert.Null(new TurnOrder().After(0, []));

    // The first team's next turns against slot 2 alone, each turn taking what delays says.
    private static byte[] FirstTeams(TurnOrder order, Dictionary<byte, uint> delays, int turns)
    {
        var had = new List<byte>();
        for (var turn = 0; turn < turns; turn++)
        {
            had.Add(order.After(2, [.. delays.Keys])!.Value);
            foreach (var slot in new[] { had[^1], (byte)2 })
            {
                order.Played(slot);
                order.Delayed(slot, delays[slot]);
            }
        }

        return [.. had];
    }

    // The turns after the first, each going to the character the order names.
    private static byte[] Turns(byte first, byte[] inPlay, int count)
    {
        var order = new TurnOrder();
        order.Played(first);
        var turns = new List<byte>();
        var slot = first;
        for (var turn = 0; turn < count; turn++)
        {
            slot = order.After(slot, inPlay)!.Value;
            order.Played(slot);
            turns.Add(slot);
        }

        return [.. turns];
    }
}
