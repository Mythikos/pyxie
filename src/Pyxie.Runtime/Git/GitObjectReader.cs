using System.Buffers;
using System.Globalization;
using System.Text;

using Pyxie.Runtime.Processes;

namespace Pyxie.Runtime.Git;

/// <summary>Reads the trees and contents of a repository by their hashes, byte for byte, from one git process that answers for as long as it is asked (<c>git cat-file --batch-command</c>). Following the links of a large repository or comparing many versions of its files reads thousands of objects, and a process for each would take longer than the work. The process starts with the first read. Not safe for use by two callers at once.</summary>
public sealed class GitObjectReader : IAsyncDisposable
{
	private const int BufferSize = 64 * 1024;

	// The longest answer about an object is its hash, its type, and its size.
	private const int MaxAnswerLength = 1024;

	private readonly Func<ProcessSession> _start;
	private readonly int _maxTreeBytes;
	private readonly byte[] _buffer = new byte[BufferSize];
	private int _next;
	private int _end;
	private ProcessSession? _session;

	/// <summary>Initializes a new instance of the <see cref="GitObjectReader"/> class.</summary>
	/// <param name="start">Starts the git process, or throws a <see cref="GitException"/>.</param>
	/// <param name="maxTreeBytes">The largest tree that is read.</param>
	internal GitObjectReader(Func<ProcessSession> start, int maxTreeBytes)
	{
		_start = start;
		_maxTreeBytes = maxTreeBytes;
	}

	/// <summary>Reads one folder.</summary>
	/// <param name="tree">The full hash of the folder's tree, or of a commit for its root.</param>
	/// <param name="cancellationToken">A token to cancel the operation, after which the reader cannot be used any more.</param>
	/// <returns>What the folder holds, by name.</returns>
	/// <exception cref="GitException">There is no such tree, or it is larger than Pyxie reads.</exception>
	public async Task<IReadOnlyDictionary<GitPath, GitObject>> ReadTreeAsync(string tree, CancellationToken cancellationToken)
	{
		(string id, _, ReadOnlyMemory<byte>? content) = await ReadAsync($"{Checked(tree)}^{{tree}}", "tree", _maxTreeBytes, cancellationToken);

		return ParseTree(content ?? throw new GitException($"The folder {tree} has more entries than Pyxie can read."), hashBytes: id.Length / 2);
	}

	/// <summary>Reads the content of a file or a link.</summary>
	/// <param name="blob">The full hash of the content.</param>
	/// <param name="maxBytes">The most to read. Nothing of a larger content is read.</param>
	/// <param name="cancellationToken">A token to cancel the operation, after which the reader cannot be used any more.</param>
	/// <returns>The content, or <see langword="null"/> when it is larger than <paramref name="maxBytes"/>.</returns>
	/// <exception cref="GitException">There is no such content.</exception>
	public async Task<ReadOnlyMemory<byte>?> ReadBlobAsync(string blob, int maxBytes, CancellationToken cancellationToken)
	{
		return (await ReadAsync(Checked(blob), "blob", maxBytes, cancellationToken)).Content;
	}

	/// <summary>Ends the git process.</summary>
	/// <returns>A task that completes when it is gone.</returns>
	public async ValueTask DisposeAsync()
	{
		if (_session is not null)
		{
			await _session.DisposeAsync();
		}
	}

	// A request is a line, so nothing but a hash may become one.
	private static string Checked(string id)
	{
		return id.Length > 0 && id.All(char.IsAsciiHexDigit) ? id : throw new ArgumentException($"'{id}' is not a full hash.", nameof(id));
	}

	// An entry is the mode, a space, the name, a NUL, and the hash as bytes.
	private static Dictionary<GitPath, GitObject> ParseTree(ReadOnlyMemory<byte> tree, int hashBytes)
	{
		Dictionary<GitPath, GitObject> entries = [];
		for (ReadOnlySpan<byte> rest = tree.Span; !rest.IsEmpty;)
		{
			int space = rest.IndexOf((byte)' ');
			int end = rest.IndexOf((byte)0);
			if (space < 0 || end < space || rest.Length < end + 1 + hashBytes)
			{
				throw GitRecords.Unreadable();
			}

			// A tree has the mode of a folder without the zero that git prints in front of it.
			string mode = Encoding.ASCII.GetString(rest[..space]).PadLeft(6, '0');
			entries.Add(new GitPath(rest[(space + 1)..end]), new GitObject(mode, Convert.ToHexStringLower(rest.Slice(end + 1, hashBytes))));
			rest = rest[(end + 1 + hashBytes)..];
		}

		return entries;
	}

	// The size is asked for first, so a content that is too large is never sent.
	private async Task<(string Id, long Size, ReadOnlyMemory<byte>? Content)> ReadAsync(string name, string type, int maxBytes, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		ProcessSession session = _session ??= _start();

		// Killing the process ends a read that is waiting for it, on every system.
		using CancellationTokenRegistration cancelling = cancellationToken.Register(session.Kill);
		try
		{
			(string id, long size) = await AskAsync(session, "info", name, type);
			if (size > maxBytes)
			{
				return (id, size, null);
			}

			if (await AskAsync(session, "contents", name, type) != (id, size))
			{
				throw GitRecords.Unreadable();
			}

			byte[] content = new byte[size];
			await TakeAsync(session, content);
			byte[] lineBreak = new byte[1];
			await TakeAsync(session, lineBreak);

			return lineBreak[0] == '\n' ? (id, size, content) : throw GitRecords.Unreadable();
		}
		catch (Exception exception) when (exception is IOException or GitException)
		{
			cancellationToken.ThrowIfCancellationRequested();

			throw exception as GitException ?? Ended(session);
		}
	}

	private async Task<(string Id, long Size)> AskAsync(ProcessSession session, string command, string name, string type)
	{
		await session.Input.WriteAsync(Encoding.ASCII.GetBytes($"{command} {name}\n"));
		await session.Input.FlushAsync();
		string answer = await TakeLineAsync(session);
		string[] words = answer.Split(' ');
		if (words.Length != 3 || !long.TryParse(words[2], NumberStyles.None, CultureInfo.InvariantCulture, out long size))
		{
			throw new GitException($"git cat-file failed: {answer}.");
		}

		return words[1] == type ? (words[0], size) : throw new GitException($"git cat-file failed: {name} is a {words[1]}, not a {type}.");
	}

	private async Task<string> TakeLineAsync(ProcessSession session)
	{
		ArrayBufferWriter<byte> line = new();
		while (true)
		{
			await FillAsync(session);
			ReadOnlySpan<byte> waiting = _buffer.AsSpan(_next, _end - _next);
			int end = waiting.IndexOf((byte)'\n');
			ReadOnlySpan<byte> taken = end < 0 ? waiting : waiting[..end];
			line.Write(taken);
			_next += taken.Length + (end < 0 ? 0 : 1);
			if (line.WrittenCount > MaxAnswerLength)
			{
				throw GitRecords.Unreadable();
			}

			if (end >= 0)
			{
				return Encoding.ASCII.GetString(line.WrittenSpan);
			}
		}
	}

	private async Task TakeAsync(ProcessSession session, Memory<byte> content)
	{
		while (!content.IsEmpty)
		{
			await FillAsync(session);
			int taken = Math.Min(content.Length, _end - _next);
			_buffer.AsMemory(_next, taken).CopyTo(content);
			_next += taken;
			content = content[taken..];
		}
	}

	// Waits until there is something in the buffer.
	private async Task FillAsync(ProcessSession session)
	{
		if (_next < _end)
		{
			return;
		}

		_next = 0;
		_end = await session.Output.ReadAsync(_buffer);
		if (_end == 0)
		{
			throw Ended(session);
		}
	}

	private static GitException Ended(ProcessSession session)
	{
		string errors = session.Errors.Trim();

		return new GitException($"git cat-file failed: {(session.IsTimedOut ? "it timed out." : "it ended.")}{(errors.Length == 0 ? string.Empty : $"\n{errors}")}");
	}
}
