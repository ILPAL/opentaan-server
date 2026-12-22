using NetArchTest.Rules;
using OpenTaan.GameServer.DataSub;
using OpenTaan.GameServer.Storage;
using OpenTaan.Protocol;
using OpenTaan.Transport;
using TestResult = NetArchTest.Rules.TestResult;

namespace OpenTaan.Architecture.Tests;

/// <summary>
/// Dependency rules between projects. Project references already stop the
/// obvious mistakes; these rules also catch the ones a new package reference
/// would let through.
/// </summary>
public sealed class LayeringTests
{
    [Fact]
    public void TransportDependsOnNoGameDatabaseOrHostingCode()
    {
        var result = Types.InAssembly(typeof(TransportAssemblyMarker).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "OpenTaan.Protocol",
                "OpenTaan.Persistence",
                "OpenTaan.Game",
                "Npgsql",
                "Microsoft.Extensions.Hosting")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void ProtocolDependsOnNoTransportGameDatabaseOrHostingCode()
    {
        // Codecs turn bodies into packets and back. Framing and encryption happen
        // on the other side of the body, so neither layer needs the other.
        var result = Types.InAssembly(typeof(ProtocolAssemblyMarker).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "OpenTaan.Transport",
                "OpenTaan.Persistence",
                "OpenTaan.Game",
                "Npgsql",
                "Microsoft.Extensions.Hosting")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void OnlyTheGameServersStorageTalksToTheDatabase()
    {
        // Every other part works through the stores' interfaces, which know no database,
        // so the in-memory stores the tests use can stand in for the real ones.
        var result = Types.InAssembly(typeof(StorageServices).Assembly)
            .That()
            .DoNotResideInNamespace("OpenTaan.GameServer.Storage")
            .ShouldNot()
            .HaveDependencyOn("Npgsql")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void TheClientDataCoreDependsOnNothingElseOfTheGameServer()
    {
        // It reads and writes the client's data files for the server now, and for a tool of
        // their own later, so it must be able to leave the server as it is. The rest of the
        // server is every other namespace of it, and by name each type of the namespace the
        // core's own sits in.
        const string Core = "OpenTaan.GameServer.DataSub";
        const string Server = "OpenTaan.GameServer";
        var server = typeof(ClientDataFile).Assembly.GetTypes();
        string[] elsewhere =
        [
            .. server.Select(type => type.Namespace)
                .OfType<string>()
                .Where(name => name.StartsWith($"{Server}.", StringComparison.Ordinal) && name != Core && !name.StartsWith($"{Core}.", StringComparison.Ordinal))
                .Distinct(),
            .. server.Where(type => type.Namespace == Server && !type.IsNested).Select(type => type.FullName!),
            "OpenTaan.Transport",
            "Microsoft.Extensions",
            "Npgsql",
        ];

        var result = Types.InAssembly(typeof(ClientDataFile).Assembly)
            .That()
            .ResideInNamespace(Core)
            .ShouldNot()
            .HaveDependencyOnAny(elsewhere)
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    private static string Describe(TestResult result) =>
        "Forbidden dependency in: " + string.Join(", ", result.FailingTypeNames ?? []);
}
