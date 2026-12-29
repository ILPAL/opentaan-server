using OpenTaan.GameServer.Rankings;

namespace OpenTaan.Tests.GameServer;

/// <summary>A ranking store whose reads fail while a test says so, as with its database down.</summary>
internal sealed class FailingRankingStore(IRankingStore store) : IRankingStore
{
    public bool Fails { get; set; }

    /// <summary>Run before a page is read, as an update between the reads of one search would be.</summary>
    public Func<Task>? BeforePage { get; set; }

    public ValueTask<bool> UpdateAsync(DateTimeOffset due, CancellationToken cancellationToken) => store.UpdateAsync(due, cancellationToken);

    public async ValueTask<RankingPage> PageAsync(uint page, CancellationToken cancellationToken)
    {
        if (BeforePage is { } before)
        {
            await before();
        }

        return await UnlessFailing(() => store.PageAsync(page, cancellationToken));
    }

    public ValueTask<RankedCharacter?> FindAsync(uint characterId, CancellationToken cancellationToken) =>
        UnlessFailing(() => store.FindAsync(characterId, cancellationToken));

    public ValueTask<RankedCharacter?> FindByNameAsync(string name, CancellationToken cancellationToken) =>
        UnlessFailing(() => store.FindByNameAsync(name, cancellationToken));

    public ValueTask<RankedCharacter?> FindByPlaceAsync(uint place, CancellationToken cancellationToken) =>
        UnlessFailing(() => store.FindByPlaceAsync(place, cancellationToken));

    private ValueTask<T> UnlessFailing<T>(Func<ValueTask<T>> read) =>
        Fails ? ValueTask.FromException<T>(new IOException("The ranking cannot be reached.")) : read();
}
