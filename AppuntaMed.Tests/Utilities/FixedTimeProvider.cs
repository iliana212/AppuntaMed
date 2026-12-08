namespace AppuntaMed.Tests.Utilities
{
	/// <summary>A clock the test controls: "now" does not move unless Advance is called.</summary>
	public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
	{
		private DateTimeOffset _now = now;
		public override DateTimeOffset GetUtcNow() => _now;
		public void Advance(TimeSpan by) => _now += by;
	}
}
