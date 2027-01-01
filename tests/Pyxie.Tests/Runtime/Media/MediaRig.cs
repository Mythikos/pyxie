using System.Text;

using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Pyxie.Data.Entities;
using Pyxie.Data.Media;
using Pyxie.Data.Projects;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Media;
using Pyxie.Runtime.Processes;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Media;

internal sealed class MediaRig : IAsyncDisposable
{
	public MediaRig(MediaOptions? options = null, TimeProvider? clock = null, params IInterceptor[] interceptors)
	{
		Pipeline = new PipelineRig(interceptors);
		Folder = TempFolder.Create("pyxie-media");
		Project = new Project { Id = 1, Name = "Media", Folder = Folder };
		Open.Set(Project);
		Storage = new MediaStorage(Open, Pipeline.Database.ContextSource, Pipeline.Database.Clock, Options.Create(options ?? new MediaOptions()));
		Cards = new CardMediaService(Open, Pipeline.Database.ContextSource, Pipeline.Database.Clock);
		Rounds = new RoundMedia(Pipeline.Database.ContextSource, Storage, clock ?? TimeProvider.System);
		Maintenance = new MediaMaintenance(Open, Pipeline.Database.ContextSource, Storage, Pipeline.Database.Clock, NullLogger<MediaMaintenance>.Instance);
	}

	public string Folder { get; }
	public Project Project { get; }
	public OpenProject Open { get; } = new();
	public PipelineRig Pipeline { get; }
	public MediaStorage Storage { get; }
	public CardMediaService Cards { get; }
	public RoundMedia Rounds { get; }
	public MediaMaintenance Maintenance { get; }
	public static CancellationToken Token => TestContext.Current.CancellationToken;

	public async Task<CardMediaSession> BeginAsync(WorkCard? card = null) => ResultAssert.Succeeded(await Cards.BeginAsync(Project.Id, card?.Id, card?.Version, Token));

	public async Task<MediaFile> UploadAsync(CardMediaSession session, string content = "context", string name = "context.txt")
	{
		using MemoryStream stream = new(Encoding.UTF8.GetBytes(content));
		return ResultAssert.Succeeded(await Storage.UploadAsync(Project, session.UploadId, name, stream, Token));
	}

	/// <summary>Hands the round its media in a folder of the rig's own, as the executor does before the agent starts.</summary>
	/// <returns>The line for the round's report, or null when there is none.</returns>
	public async Task<string?> HandInAsync(PipelineWork work, string folder = "in")
	{
		using ProcessRunner runner = new(TimeProvider.System);
		SandboxSpec spec = new("test", "test", "test", work.CardId, SandboxRole.Worker, Path.Combine(Folder, folder), Path.Combine(Folder, "out"));
		await using LocalSandbox sandbox = new(runner, spec, Path.Combine(Folder, "work-folder"));
		await Rounds.HandInAsync(Project, work.RoundId, work.Kind, sandbox, Token);

		return (await MediaReceipt.ReadAsync(Folder, work.CardId, work.RoundId, Token)).Problems.SingleOrDefault();
	}

	/// <summary>Reads the manifest <see cref="HandInAsync"/> wrote.</summary>
	/// <returns>The manifest's text.</returns>
	public async Task<string> ReadManifestAsync(string folder = "in")
	{
		return await File.ReadAllTextAsync(Path.Combine(Folder, folder, "media", "manifest.json"), Token);
	}

	/// <summary>Makes the records of files a round published, without bytes, so a test does not write hundreds of megabytes.</summary>
	/// <returns>The files, to record with the round.</returns>
	public IReadOnlyList<MediaFile> Publish(PipelineWork work, long length, string? caption, params string[] names)
	{
		Pipeline.Database.Clock.Advance(TimeSpan.FromMinutes(1));

		return [.. names.Select((name, index) => new MediaFile { Id = Guid.NewGuid(), CardId = work.CardId, RoundId = work.RoundId, PublicationKey = $"files/{index}", Name = name, Caption = caption, Length = length, Sha256 = new string('A', 64), CreatedUtc = Pipeline.Database.Clock.UtcNow.AddMilliseconds(index) })];
	}

	public async ValueTask DisposeAsync()
	{
		Maintenance.Dispose();
		Storage.Dispose();
		await Pipeline.DisposeAsync();
		await TempFolder.DeleteAsync(Folder);
	}
}
