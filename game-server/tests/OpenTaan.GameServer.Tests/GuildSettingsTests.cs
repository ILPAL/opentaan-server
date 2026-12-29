using System.Buffers;
using Microsoft.Extensions.Configuration;
using OpenTaan.GameServer.Guilds;
using OpenTaan.Protocol.Guilds;
using OpenTaan.Transport;

namespace OpenTaan.Tests.GameServer;

/// <summary>What founding and joining a guild takes: the shipped settings, and those the server refuses to start with.</summary>
public sealed class GuildSettingsTests
{
    [Fact]
    public void TheShippedSettingsAreWhatTheClientsOwnMessagesSay()
    {
        var shipped = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false)
            .Build()
            .GetSection(GuildOptions.Section)
            .Get<GuildOptions>()!;

        Assert.Equal((11, 2000u, 50, TimeSpan.FromDays(3)),
            (shipped.MinimumLevel, shipped.FoundingCost, shipped.MostMembers, shipped.RejoinWait));
        Assert.Equal(("Chủ guild", "Phó guild", "Thành viên"),
            (shipped.GroupNames[GuildGrade.Master], shipped.GroupNames[GuildGrade.Officer], shipped.GroupNames[GuildGrade.Member]));
        Assert.True(new GuildOptionsValidation().Validate(null, shipped).Succeeded);

        var harness = SessionHarness.ShippedGuildOptions();
        Assert.Equal((shipped.MinimumLevel, shipped.FoundingCost, shipped.MostMembers, shipped.RejoinWait),
            (harness.MinimumLevel, harness.FoundingCost, harness.MostMembers, harness.RejoinWait));
        Assert.Equal(shipped.GroupNames.OrderBy(name => name.Key), harness.GroupNames.OrderBy(name => name.Key));
    }

    [Theory]
    [InlineData("no members", nameof(GuildOptions.MostMembers))]
    [InlineData("too many members", nameof(GuildOptions.MostMembers))]
    [InlineData("a negative wait", nameof(GuildOptions.RejoinWait))]
    [InlineData("a grade with no name", nameof(GuildGrade.Officer))]
    [InlineData("a blank name", nameof(GuildGrade.Member))]
    [InlineData("a name too long", nameof(GuildGrade.Master))]
    public void SettingsNoGuildCanBeRunByAreRefusedNamingWhatIsWrong(string settings, string named)
    {
        var options = SessionHarness.ShippedGuildOptions();
        var names = options.GroupNames.ToDictionary();
        options.GroupNames = names;
        switch (settings)
        {
            case "no members":
                options.MostMembers = 0;
                break;
            case "too many members":
                options.MostMembers = GuildOptions.MostMembersAllowed + 1;
                break;
            case "a negative wait":
                options.RejoinWait = TimeSpan.FromSeconds(-1);
                break;
            case "a grade with no name":
                names.Remove(GuildGrade.Officer);
                break;
            case "a blank name":
                names[GuildGrade.Member] = " ";
                break;
            case "a name too long":
                names[GuildGrade.Master] = new string('ồ', GuildOptions.LongestGroupName + 1);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(settings));
        }

        var result = new GuildOptionsValidation().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(named, result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLargestGuildAllowedFillsLessThanHalfAPacket()
    {
        var longest = new string('ồ', GuildOptions.LongestGroupName);
        var packet = new PcUpdateGuild(new GuildInfo(uint.MaxValue, new string('ồ', GuildNames.MaximumLength), new string('ồ', Guild.LongestNotice), 1,
            [.. Enum.GetValues<GuildGrade>().Select(grade => new GuildGroup((uint)grade, longest, grade.Rights()))],
            [.. Enumerable.Range(1, GuildOptions.MostMembersAllowed).Select(id => new GuildMember((uint)id, 0, new string('ồ', 16), 100))]));
        var body = new ArrayBufferWriter<byte>();
        packet.Write(body);

        Assert.InRange(body.WrittenCount, 1, TransportLimits.MaxEncryptedBody / 2);
    }

    [Fact]
    public void AHigherGradesRightsAreTheGreaterNumberAsTheClientComparesThem()
    {
        Assert.Equal([0x00, 0x15, 0x9D], Enum.GetValues<GuildGrade>().Order().Select(grade => (int)grade.Rights()));
    }
}
