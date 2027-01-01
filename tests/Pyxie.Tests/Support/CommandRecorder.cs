using System.Collections.Concurrent;
using System.Data.Common;

using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Pyxie.Tests.Support;

/// <summary>Records the SQL of every query, so a test can say what a service reads and what it leaves alone.</summary>
public sealed class CommandRecorder : DbCommandInterceptor
{
	private readonly ConcurrentQueue<string> _queries = new();

	/// <summary>Gets the SQL of the queries since the last <see cref="Clear"/>, in order.</summary>
	public IReadOnlyList<string> Queries => [.. _queries];

	/// <summary>Forgets the queries so far, such as those that set the test up.</summary>
	public void Clear()
	{
		_queries.Clear();
	}

	/// <inheritdoc/>
	public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
	{
		_queries.Enqueue(command.CommandText);

		return ValueTask.FromResult(result);
	}
}
