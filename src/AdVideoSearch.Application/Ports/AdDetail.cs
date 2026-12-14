namespace AdVideoSearch.Application.Ports;

/// <summary>
/// The detail behind one card: the card itself plus its resolved media, when the source has any.
/// Fields the source cannot supply are already expressed by its capability map, so they are not
/// repeated here.
/// </summary>
public sealed record AdDetail(AdCard Card, MediaDescriptor? Media);
