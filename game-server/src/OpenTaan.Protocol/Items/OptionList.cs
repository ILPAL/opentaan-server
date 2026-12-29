namespace OpenTaan.Protocol.Items;

/// <summary>The abilities of one item, or of every item a character in a room wears.</summary>
/// <remarks>
/// The client only shows and applies the abilities it is sent: it never picks an item's
/// own. It puts the lists of everything worn together, and looks an ability up there by
/// its <see cref="ItemOption.Type"/>.
/// </remarks>
/// <param name="Options">The abilities, in the order the client lists them.</param>
[WireClass("OptionList")]
public sealed record OptionList(IReadOnlyList<ItemOption> Options)
{
    /// <summary>A list of no abilities.</summary>
    public static OptionList Empty { get; } = new([]);

    /// <summary>The id that leads it, computed from the wire name.</summary>
    public static uint RegistryId => WireIdentity<OptionList>.RegistryId;

    /// <summary>The abilities, in the order the client lists them.</summary>
    public IReadOnlyList<ItemOption> Options { get; } = Options ?? throw new ArgumentNullException(nameof(Options));

    /// <summary>
    /// The value of the ability of <paramref name="type"/>, or null when there is none. Of
    /// several, only the first counts, as in the client: they never add up.
    /// </summary>
    public float? ValueOf(byte type)
    {
        foreach (var option in Options)
        {
            if (option.Type == type)
            {
                return option.Value;
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="other"/> holds the same abilities in the same order.</summary>
    public bool Equals(OptionList? other) => other is not null && Options.SequenceEqual(other.Options);

    /// <summary>A hash of every ability, consistent with <see cref="Equals(OptionList)"/>.</summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var option in Options)
        {
            hash.Add(option);
        }

        return hash.ToHashCode();
    }

    internal static OptionList ReadFrom(ref PacketReader reader)
    {
        reader.ExpectRegistryId(RegistryId);
        return new OptionList(reader.ReadList(ItemOption.Size, ItemOption.ReadFrom));
    }

    internal void WriteTo(PacketWriter writer)
    {
        writer.WriteUInt32(RegistryId);
        writer.WriteList(Options, static (list, option) => option.WriteTo(list));
    }
}
