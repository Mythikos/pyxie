namespace Pyxie.Tests.Runtime.Media;

/// <summary>A clock on which every time limit has run out the moment it is set.</summary>
internal sealed class ExpiredTimeProvider : TimeProvider
{
	/// <inheritdoc/>
	public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
	{
		if (dueTime != Timeout.InfiniteTimeSpan)
		{
			callback(state);
		}

		return base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
	}
}
