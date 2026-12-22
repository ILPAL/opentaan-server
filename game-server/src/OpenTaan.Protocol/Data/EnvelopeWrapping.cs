namespace OpenTaan.Protocol.Data;

/// <summary>
/// How a <see cref="DataEnvelope"/> wraps its contents, as its flags and key say, so that
/// contents taken out of one can be wrapped the same way again.
/// </summary>
/// <param name="Compressed">Whether the payload is compressed.</param>
/// <param name="ScrambleKey">
/// The key the payload is scrambled with, or 0 when it is not. An envelope scrambled with
/// the key 0 is reported as not scrambled: wrapped again, it is left as it is, and the
/// client reads the same contents from either.
/// </param>
public readonly record struct EnvelopeWrapping(bool Compressed, uint ScrambleKey);
