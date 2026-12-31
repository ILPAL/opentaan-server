using OpenTaan.GameServer.Accounts;
using OpenTaan.GameServer.Guilds;
using OpenTaan.GameServer.Inventories;
using OpenTaan.GameServer.Matches;
using OpenTaan.GameServer.Quests;
using OpenTaan.GameServer.Rankings;
using OpenTaan.GameServer.SoulMates;
using OpenTaan.Protocol.Characters;
using OpenTaan.Protocol.Results;

namespace OpenTaan.GameServer.Characters;

/// <summary>Characters held in memory, gone when the process stops. The store until the database stage.</summary>
public sealed partial class InMemoryCharacterStore : ICharacterStore
{
    // The first character id the reference sessions record.
    private const uint FirstCharacterId = 1001;

    private readonly Dictionary<uint, Character> _characters = [];
    private readonly Dictionary<string, uint> _names = new(CharacterNames.Comparer);
    private readonly Dictionary<uint, uint> _accounts = [];

    // Each character paid for each match, and whether that payment included Soul Points.
    private readonly Dictionary<(Guid MatchId, uint CharacterId), bool> _paid = [];
    private readonly HashSet<Guid> _matches = [];
    private readonly Dictionary<(Guid MatchId, uint CharacterId), CardState> _cards = [];
    private readonly Lock _lock = new();
    private uint _nextId = FirstCharacterId;
    private InMemorySoulMateStore? _soulMates;
    private InMemoryGuildStore? _guilds;
    private InMemoryRankingStore? _rankings;

    /// <summary>Characters with no account store: a purchase for cash finds no cash to spend.</summary>
    public InMemoryCharacterStore()
    {
    }

    /// <summary>Characters whose purchases for cash spend the cash of their accounts in <paramref name="accounts"/>.</summary>
    public InMemoryCharacterStore(InMemoryAccountStore accounts)
    {
        AccountStore = accounts ?? throw new ArgumentNullException(nameof(accounts));
    }

    /// <summary>The client's items, which say what each is made to be worn as.</summary>
    public ItemTable ItemTable { get; init; } = ItemTable.None;

    // Where the cash of the characters' accounts is kept, if anywhere.
    private InMemoryAccountStore? AccountStore { get; }

    // Social rows and the character lookups they depend on share one lock in memory.
    internal Lock SyncRoot => _lock;

    internal void AttachSoulMateStore(InMemorySoulMateStore soulMates)
    {
        ArgumentNullException.ThrowIfNull(soulMates);
        lock (_lock)
        {
            if (_soulMates is not null)
            {
                throw new InvalidOperationException("The character catalog already has a soul mate store.");
            }

            _soulMates = soulMates;
        }
    }

    internal void AttachGuildStore(InMemoryGuildStore guilds)
    {
        ArgumentNullException.ThrowIfNull(guilds);
        lock (_lock)
        {
            if (_guilds is not null)
            {
                throw new InvalidOperationException("The character catalog already has a guild store.");
            }

            _guilds = guilds;
        }
    }

    internal void AttachRankingStore(InMemoryRankingStore rankings)
    {
        ArgumentNullException.ThrowIfNull(rankings);
        lock (_lock)
        {
            if (_rankings is not null)
            {
                throw new InvalidOperationException("The character catalog already has a ranking store.");
            }

            _rankings = rankings;
        }
    }

    // Every character as the ranking compares them, for a caller that holds SyncRoot.
    internal IEnumerable<CharacterInfo> Infos() => _characters.Values.Select(character => character.Info);

    // Takes gold the caller has seen, under the same lock, that the character has. Returns what is left.
    internal uint SpendGold(uint characterId, uint gold)
    {
        lock (_lock)
        {
            var character = _characters[characterId];
            var left = checked(character.Info.Gold - gold);
            _characters[characterId] = character with { Info = character.Info with { Gold = left } };
            return left;
        }
    }

    internal Character? FindById(uint characterId)
    {
        lock (_lock)
        {
            return _characters.TryGetValue(characterId, out var character) ? Dressed(character) : null;
        }
    }

    internal Character? FindByName(string name)
    {
        lock (_lock)
        {
            return _names.TryGetValue(name, out var characterId) ? Dressed(_characters[characterId]) : null;
        }
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<Character>> FindByAccountAsync(uint accountId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            IReadOnlyList<Character> characters = _accounts.TryGetValue(accountId, out var characterId)
                ? [Dressed(_characters[characterId])]
                : [];
            return ValueTask.FromResult(characters);
        }
    }

    /// <inheritdoc/>
    public ValueTask<Character?> FindByIdAsync(uint characterId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(FindById(characterId));

    /// <inheritdoc/>
    public ValueTask<bool> IsNameTakenAsync(string name, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return ValueTask.FromResult(_names.ContainsKey(name));
        }
    }

    /// <inheritdoc/>
    public ValueTask<CharacterCreation> CreateAsync(
        uint accountId,
        string name,
        Func<uint, Character> build,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(build);

        lock (_lock)
        {
            if (_accounts.ContainsKey(accountId))
            {
                return ValueTask.FromResult(new CharacterCreation(CharacterCreationOutcome.AccountHasCharacter, null));
            }

            if (_names.ContainsKey(name))
            {
                return ValueTask.FromResult(new CharacterCreation(CharacterCreationOutcome.NameTaken, null));
            }

            var character = build(_nextId);
            if (character.CharacterId != _nextId || character.AccountId != accountId || character.Name != name)
            {
                throw new InvalidOperationException("A character must be built with the id, account and name it is created under.");
            }

            _nextId++;
            _characters.Add(character.CharacterId, character);
            _names.Add(name, character.CharacterId);
            _accounts.Add(accountId, character.CharacterId);
            return ValueTask.FromResult(new CharacterCreation(CharacterCreationOutcome.Created, character));
        }
    }

    /// <inheritdoc/>
    public async ValueTask<bool> DeleteAsync(uint accountId, uint characterId, CancellationToken cancellationToken) =>
        await DeleteWithStatusAsync(accountId, characterId, cancellationToken).ConfigureAwait(false) == CharacterDeletion.Deleted;

    /// <inheritdoc/>
    public ValueTask<CharacterDeletion> DeleteWithStatusAsync(uint accountId, uint characterId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_characters.TryGetValue(characterId, out var character) || character.AccountId != accountId)
            {
                return ValueTask.FromResult(CharacterDeletion.NotOwned);
            }

            var ties = new CharacterTies(_guilds?.HasMember(characterId) == true, _soulMates?.HasRelationship(characterId) == true);
            if (ties.Refusal is { } refusal)
            {
                return ValueTask.FromResult(refusal);
            }

            _characters.Remove(characterId);
            _mailboxes.Remove(characterId);
            _items.Remove(characterId);
            _bingoCards.Remove(characterId);
            _quests.Remove(characterId);
            _rankings?.Forget(characterId);
            _names.Remove(character.Name);
            _accounts.Remove(accountId);
            return ValueTask.FromResult(CharacterDeletion.Deleted);
        }
    }

    /// <inheritdoc/>
    public ValueTask<bool> FinishTutorialAsync(uint characterId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_characters.TryGetValue(characterId, out var character) || character.HasFinishedTutorial)
            {
                return ValueTask.FromResult(false);
            }

            _characters[characterId] = character with { HasFinishedTutorial = true };
            return ValueTask.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyDictionary<uint, CharacterProgress>> KeepMatchAsync(MatchRecord match, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(match);

        lock (_lock)
        {
            var kept = new Dictionary<uint, CharacterProgress>();
            var paidFrom = new Dictionary<uint, ushort>();
            foreach (var payment in match.Payments)
            {
                if (!_characters.TryGetValue(payment.CharacterId, out var character))
                {
                    continue;
                }

                if (_paid.TryAdd((match.MatchId, payment.CharacterId), false))
                {
                    paidFrom.Add(payment.CharacterId, character.Info.Level);
                    character = character.WithProgress(
                        CharacterProgress.Of(character.Info).After(payment.Experience, payment.Gold, payment.Won, payment.Medals));
                    _characters[payment.CharacterId] = character;
                }

                kept[payment.CharacterId] = CharacterProgress.Of(character.Info);
            }

            foreach (var offer in match.Cards)
            {
                _cards.TryAdd((match.MatchId, offer.CharacterId), new CardState(offer.Kind, offer.Amount, null));
            }

            var isNew = _matches.Add(match.MatchId);
            if (isNew && _soulMates is { } soulMates && match.SoulMateAwards.Count > 0)
            {
                var played = match.Payments.Where(payment => payment.Ending == MatchEnding.Played)
                    .Select(payment => payment.CharacterId).ToHashSet();
                foreach (var award in match.SoulMateAwards.DistinctBy(award => (award.FirstCharacterId, award.SecondCharacterId)))
                {
                    if (award.Points > 0 && played.Contains(award.FirstCharacterId) && played.Contains(award.SecondCharacterId)
                        && kept.ContainsKey(award.FirstCharacterId) && kept.ContainsKey(award.SecondCharacterId)
                        && soulMates.Credit(award, match.Ended))
                    {
                        CreditSoulPoints(match.MatchId, award.FirstCharacterId, award.Points);
                        CreditSoulPoints(match.MatchId, award.SecondCharacterId, award.Points);
                    }
                }
            }

            foreach (var payment in match.Payments)
            {
                var id = payment.CharacterId;
                if (kept.TryGetValue(id, out var progress) && _paid[(match.MatchId, id)])
                {
                    kept[id] = progress with { SoulPoints = _characters[id].Info.SoulPoints };
                }

                if (payment.GuildPoints > 0 && kept.TryGetValue(id, out progress) && _guilds?.HasMember(id) == true)
                {
                    if (isNew)
                    {
                        _guilds.AddPoints(id, payment.GuildPoints);
                    }

                    kept[id] = progress with { GuildPoints = payment.GuildPoints };
                }
            }

            foreach (var payment in QuestPayment.Of(match, isNew, kept, paidFrom))
            {
                kept[payment.CharacterId] = kept[payment.CharacterId] with { Quests = KeepQuestGainsLocked(payment) };
            }

            return ValueTask.FromResult<IReadOnlyDictionary<uint, CharacterProgress>>(kept);
        }
    }

    private void CreditSoulPoints(Guid matchId, uint characterId, uint points)
    {
        var character = _characters[characterId];
        var balance = (uint)Math.Min((ulong)character.Info.SoulPoints + points, uint.MaxValue);
        _characters[characterId] = character with { Info = character.Info with { SoulPoints = balance } };
        _paid[(matchId, characterId)] = true;
    }

    /// <inheritdoc/>
    public ValueTask<CharacterProgress?> KeepCardAsync(
        Guid matchId,
        uint characterId,
        byte cardIndex,
        CancellationToken cancellationToken)
    {
        if (cardIndex >= PrResultSelectCard.CardCount)
        {
            throw new ArgumentOutOfRangeException(nameof(cardIndex), cardIndex, "A result card is numbered from 0 to 7.");
        }

        lock (_lock)
        {
            if (!_cards.TryGetValue((matchId, characterId), out var card))
            {
                throw new InvalidOperationException($"Match {matchId} has no card offer for character {characterId}.");
            }

            if (card.PickedCardIndex is { } previous && previous != cardIndex)
            {
                throw new InvalidOperationException(
                    $"Character {characterId} in match {matchId} already picked card {previous}, not card {cardIndex}.");
            }

            if (!_characters.TryGetValue(characterId, out var character))
            {
                return ValueTask.FromResult<CharacterProgress?>(null);
            }

            if (card.PickedCardIndex is null)
            {
                if (_cards.Any(entry => entry.Key.MatchId == matchId && entry.Value.PickedCardIndex == cardIndex))
                {
                    throw new InvalidOperationException($"Card {cardIndex} in match {matchId} belongs to another character.");
                }

                var progress = CharacterProgress.Of(character.Info).AfterCard(card.Kind, card.Amount);
                character = character.WithProgress(progress);
                _characters[characterId] = character;
                _cards[(matchId, characterId)] = card with { PickedCardIndex = cardIndex };
            }

            return ValueTask.FromResult<CharacterProgress?>(CharacterProgress.Of(character.Info));
        }
    }

    private readonly record struct CardState(CardRewardKind Kind, uint Amount, byte? PickedCardIndex);
}
