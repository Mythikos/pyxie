using Pyxie.Data.Entities;

namespace Pyxie.Data.Media;

/// <summary>What a round that is about to open gets of its card's media (see <see cref="MediaStore.InputsFor"/>).</summary>
/// <param name="Files">The files chosen for the round, oldest first.</param>
/// <param name="OmittedFiles">How many files of earlier challenges and proof checks the limit left out.</param>
/// <param name="OmittedBytes">How many bytes the files that were left out have together.</param>
public sealed record RoundMediaSelection(IReadOnlyList<MediaFile> Files, int OmittedFiles, long OmittedBytes);
