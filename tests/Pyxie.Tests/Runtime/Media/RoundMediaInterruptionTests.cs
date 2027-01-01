using Microsoft.Extensions.Options;

using Pyxie.Runtime.Media;
using Pyxie.Tests.Runtime.Processes;

using Xunit;

namespace Pyxie.Tests.Runtime.Media;

/// <summary>Stops a collection at every file it stores, in manifests that mix entries that can be stored with every kind that cannot. Each receipt left on disk reads as valid, and the collection that goes on from it ends as one that was never stopped.</summary>
public sealed class RoundMediaInterruptionTests
{
	private const string Uncollected = "This round's files could not all be collected. Any it published that are not attached to it are lost.";
	private const string NotSupplied = "Not supplied to this round.";

	// g: a good file, m: a missing one, d: the first good path again, o: over the size limit, c: an invalid caption, n: a null entry, p: a null path.
	private static readonly string[] s_manifests = ["g", "gg", "mgdg", "nmgog", "ggdnpcomg", "omg", "gcgdgmg", "pgngogcg"];

	private static readonly MediaOptions s_options = new() { MaxFileBytes = 8 };

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	/// <summary>Gets every manifest with and without a line from hand-in.</summary>
	public static TheoryData<string, bool> Manifests
	{
		get
		{
			TheoryData<string, bool> rows = [];
			foreach (string manifest in s_manifests)
			{
				rows.Add(manifest, false);
				rows.Add(manifest, true);
			}

			return rows;
		}
	}

	// Cancelled after the file is stored and before the receipt has it, which is as far as a receipt can be behind.
	[Theory]
	[MemberData(nameof(Manifests))]
	public async Task Cancelled_AtAnyFile_IsFinishedByTheNextCollection(string manifest, bool handedIn)
	{
		await using MediaRig rig = new(s_options);
		MediaCollection whole = await CollectWholeAsync(rig, manifest, handedIn);
		for (int stopAt = 1; stopAt <= whole.Files.Count; stopAt++)
		{
			int round = stopAt + 1;
			string output = await ArrangeAsync(rig, round, manifest, handedIn);
			using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
			using MediaStorage storage = Storage(rig, At(stopAt, stop.Cancel));

			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Rounds(rig, storage).CollectAsync(rig.Project, 1, round, output, null, stop.Token));

			await AssertFinishesAsync(rig, round, output, whole, kept: stopAt - 1);
		}
	}

	[Theory]
	[MemberData(nameof(Manifests))]
	public async Task OutOfTime_AtAnyFile_KeepsThatFileAndIsOver(string manifest, bool handedIn)
	{
		await using MediaRig rig = new(s_options);
		MediaCollection whole = await CollectWholeAsync(rig, manifest, handedIn);
		for (int stopAt = 1; stopAt < whole.Files.Count; stopAt++)
		{
			int round = stopAt + 1;
			string output = await ArrangeAsync(rig, round, manifest, handedIn);
			ManualTimeProvider limit = new();
			using MediaStorage storage = Storage(rig, At(stopAt, () => limit.Advance(TimeSpan.FromMinutes(6))));

			MediaCollection collected = await new RoundMedia(rig.Pipeline.Database.ContextSource, storage, limit).CollectAsync(rig.Project, 1, round, output, null, Token);
			MediaCollection left = await MediaReceipt.ReadAsync(rig.Folder, 1, round, Token);
			MediaCollection again = await rig.Rounds.CollectAsync(rig.Project, 1, round, output, null, Token);

			Assert.Equal(whole.Files.Take(stopAt).Select(file => file.PublicationKey), collected.Files.Select(file => file.PublicationKey));
			Assert.Equal(Uncollected, collected.Problems[^1]);
			Assert.True(left.Complete);
			Assert.Equal(collected.Files.Select(file => file.Id), again.Files.Select(file => file.Id));
			Assert.Equal(collected.Problems, again.Problems);
		}
	}

	[Theory]
	[MemberData(nameof(Manifests))]
	public async Task StorageThatTakesNoMoreReceipts_FromAnyFileOn_IsFinishedByTheNextCollection(string manifest, bool handedIn)
	{
		await using MediaRig rig = new(s_options);
		MediaCollection whole = await CollectWholeAsync(rig, manifest, handedIn);
		for (int stopAt = 1; stopAt <= whole.Files.Count; stopAt++)
		{
			int round = stopAt + 1;
			string output = await ArrangeAsync(rig, round, manifest, handedIn);
			string blocked = MediaPaths.Receipt(rig.Folder, round) + ".part";
			using MediaStorage storage = Storage(rig, At(stopAt, () => Directory.CreateDirectory(blocked)));

			Exception? failure = await Record.ExceptionAsync(() => Rounds(rig, storage).CollectAsync(rig.Project, 1, round, output, null, Token));
			Assert.True(failure is IOException or UnauthorizedAccessException, $"The caller has to know that nothing was recorded: {failure}");
			MediaCollection noted = await rig.Rounds.NoteUncollectedAsync(rig.Project, 1, round, Token);
			Assert.Equal(Uncollected, noted.Problems[^1]);
			Directory.Delete(blocked);

			await AssertFinishesAsync(rig, round, output, whole, kept: stopAt - 1);
		}
	}

	[Theory]
	[MemberData(nameof(Manifests))]
	public async Task StorageThatRefusesOneReceipt_ChangesNothing(string manifest, bool handedIn)
	{
		await using MediaRig rig = new(s_options);
		MediaCollection whole = await CollectWholeAsync(rig, manifest, handedIn);
		for (int stopAt = 1; stopAt < whole.Files.Count; stopAt++)
		{
			int round = stopAt + 1;
			string output = await ArrangeAsync(rig, round, manifest, handedIn);
			string blocked = MediaPaths.Receipt(rig.Folder, round) + ".part";
			using MediaStorage storage = Storage(rig, file => BlockOnly(file, stopAt, blocked));

			AssertSame(whole, await Rounds(rig, storage).CollectAsync(rig.Project, 1, round, output, null, Token));
			AssertSame(whole, await MediaReceipt.ReadAsync(rig.Folder, 1, round, Token));
		}
	}

	private static void BlockOnly(int file, int refused, string blocked)
	{
		if (file == refused)
		{
			Directory.CreateDirectory(blocked);
		}
		else if (file == refused + 1)
		{
			Directory.Delete(blocked);
		}
	}

	private static async Task AssertFinishesAsync(MediaRig rig, int round, string output, MediaCollection whole, int kept)
	{
		MediaCollection left = await MediaReceipt.ReadAsync(rig.Folder, 1, round, Token);
		Assert.Equal((false, kept), (left.Complete, left.Files.Count));

		MediaCollection resumed = await rig.Rounds.CollectAsync(rig.Project, 1, round, output, null, Token);

		AssertSame(whole, resumed);
		Assert.Equal(left.Files.Select(file => file.Id), resumed.Files.Take(kept).Select(file => file.Id));
	}

	private static void AssertSame(MediaCollection expected, MediaCollection actual)
	{
		Assert.Equal(expected.Files.Select(file => (file.PublicationKey, file.Name, file.Sha256)), actual.Files.Select(file => (file.PublicationKey, file.Name, file.Sha256)));
		Assert.Equal(expected.Problems, actual.Problems);
		Assert.Equal((expected.Complete, expected.Examined), (actual.Complete, actual.Examined));
	}

	private static async Task<MediaCollection> CollectWholeAsync(MediaRig rig, string manifest, bool handedIn)
	{
		MediaCollection whole = await rig.Rounds.CollectAsync(rig.Project, 1, 1, await ArrangeAsync(rig, 1, manifest, handedIn), null, Token);
		Assert.Equal((manifest.Count(kind => kind == 'g'), manifest.Count(kind => kind != 'g') + (handedIn ? 1 : 0), manifest.Length), (whole.Files.Count, whole.Problems.Count, whole.Examined));

		return whole;
	}

	private static RoundMedia Rounds(MediaRig rig, MediaStorage storage) => new(rig.Pipeline.Database.ContextSource, storage, TimeProvider.System);

	private static Action<int> At(int file, Action act) => stored =>
	{
		if (stored == file)
		{
			act();
		}
	};

	private static MediaStorage Storage(MediaRig rig, Action<int> act) => new(rig.Open, rig.Pipeline.Database.ContextSource, new ActingTimeProvider(act), Options.Create(s_options));

	// The output folder is the same for every round, so the problems name the same paths.
	private static async Task<string> ArrangeAsync(MediaRig rig, int round, string manifest, bool handedIn)
	{
		string output = Path.Combine(rig.Folder, "out");
		Directory.CreateDirectory(Path.Combine(output, "media", "files"));
		List<string> entries = [];
		for (int index = 0; index < manifest.Length; index++)
		{
			char kind = manifest[index];
			if (kind is not 'm')
			{
				await File.WriteAllTextAsync(Path.Combine(output, "media", "files", $"{index}.txt"), kind == 'o' ? "over the limit" : $"{index}", Token);
			}

			entries.Add(kind switch
			{
				'n' => "null",
				'p' => "{\"path\":null,\"name\":\"nowhere.txt\"}",
				'd' => $"{{\"path\":\"files/{manifest.IndexOf('g', StringComparison.Ordinal)}.txt\",\"name\":\"again.txt\"}}",
				'c' => $"{{\"path\":\"files/{index}.txt\",\"name\":\"{index}.txt\",\"caption\":\"{new string('a', 1001)}\"}}",
				_ => $"{{\"path\":\"files/{index}.txt\",\"name\":\"{index}.txt\"}}",
			});
		}

		await File.WriteAllTextAsync(Path.Combine(output, "media", "manifest.json"), $"{{\"version\":1,\"files\":[{string.Join(',', entries)}]}}", Token);
		if (handedIn)
		{
			await MediaReceipt.WriteAsync(rig.Folder, round, new MediaCollection([], [NotSupplied]), Token);
		}

		return output;
	}
}
