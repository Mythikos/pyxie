namespace Pyxie.Tests.Runtime.Media;

/// <summary>A clock that does something when it is asked the time. The storage asks once for each file it has received, before the file counts as stored, so a test can act at a chosen file.</summary>
internal sealed class ActingTimeProvider : TimeProvider
{
	private static readonly DateTimeOffset s_now = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

	private readonly Action<int> _act;
	private int _asked;

	/// <summary>Initializes a new instance of the <see cref="ActingTimeProvider"/> class.</summary>
	/// <param name="act">What to do, given how often the time was asked, this time included.</param>
	public ActingTimeProvider(Action<int> act)
	{
		_act = act;
	}

	/// <inheritdoc/>
	public override DateTimeOffset GetUtcNow()
	{
		_act(++_asked);

		return s_now;
	}
}
