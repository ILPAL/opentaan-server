using OpenTaan.Protocol;
using OpenTaan.Protocol.Items;

namespace OpenTaan.Tests.Protocol;

/// <summary>An item's options and their bytes, for every packet that carries them.</summary>
internal static class ItemSamples
{
    /// <summary>An ability and a bonus, with invented values.</summary>
    public static OptionList Options { get; } = new([new ItemOption(0x21, 7.5f), new ItemOption(0x65, -2.25f)]);

    /// <summary><see cref="Options"/> written out by hand from the client's layout.</summary>
    public static byte[] OptionsBytes { get; } =
    [
        .. Encoded.UInt32(OptionList.RegistryId), .. Encoded.UInt32(2),
        .. Encoded.UInt32(RegistryIds.Of("IoAbility")), 0x21, 0x00, .. Encoded.Single(7.5f),
        .. Encoded.UInt32(RegistryIds.Of("IoBonus")), 0x65, 0x01, .. Encoded.Single(-2.25f),
    ];
}
