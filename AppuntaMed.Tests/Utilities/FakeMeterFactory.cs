using System.Diagnostics.Metrics;

namespace AppuntaMed.Tests.Utilities
{
	/// <summary>A meter factory for tests: its meters belong to it and are disposed with it, so they never mix between tests.</summary>
	public sealed class FakeMeterFactory : IMeterFactory
	{
		private readonly List<Meter> _meters = [];

		public Meter Create(MeterOptions options)
		{
			var meter = new Meter(options.Name, options.Version, options.Tags, scope: this);
			_meters.Add(meter);
			return meter;
		}

		public void Dispose() => _meters.ForEach(m => m.Dispose());
	}
}