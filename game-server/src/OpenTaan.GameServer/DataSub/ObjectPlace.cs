namespace OpenTaan.GameServer.DataSub;

/// <summary>
/// A place in the client's records that holds an object of the class <typeparamref name="T"/>:
/// either the object itself, written there for the first time, or one written before it,
/// named by the key the record stream gave it.
/// </summary>
/// <remarks>
/// The client files each new object under its key before it reads the object's fields, so
/// an object's fields can name the object itself, as a shop row names the stock it is in.
/// </remarks>
/// <typeparam name="T">The class of the object.</typeparam>
/// <param name="ObjectKey">The key the record stream gives the object.</param>
/// <param name="Written">The object, when it is written here; null when the place names one written before it.</param>
public sealed record ObjectPlace<T>(ushort ObjectKey, T? Written)
    where T : class;

/// <summary>An entry of one of the client's maps: the key it files the object under, and the object's place.</summary>
/// <typeparam name="T">The class of the object.</typeparam>
/// <param name="Key">The key the map files the object under.</param>
/// <param name="Place">The object.</param>
public sealed record KeyedPlace<T>(uint Key, ObjectPlace<T> Place)
    where T : class;
