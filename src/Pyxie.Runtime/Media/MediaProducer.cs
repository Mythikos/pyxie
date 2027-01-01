using Pyxie.Data.Enums;

namespace Pyxie.Runtime.Media;

/// <summary>What handing in a file needs to know of the round that produced it.</summary>
/// <param name="Id">The round's identifier.</param>
/// <param name="Sequence">Its position in the card's history.</param>
/// <param name="Kind">Its kind.</param>
internal sealed record MediaProducer(int Id, int Sequence, RoundKind Kind);
