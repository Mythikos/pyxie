namespace Pyxie.FakeHarness;

/// <summary>A file a run publishes to the card.</summary>
/// <param name="OutputFolder">The sandbox's output folder on the host, whose <c>media</c> folder takes publications.</param>
/// <param name="Name">The file's name.</param>
/// <param name="Content">The file's text.</param>
internal sealed record FakeAttachment(string OutputFolder, string Name, string Content);
