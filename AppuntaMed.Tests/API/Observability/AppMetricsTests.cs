using AppuntaMed.API.Observability;
using System.Diagnostics.Metrics;

namespace AppuntaMed.Tests.API.Observability
{
	public class AppMetricsTests
	{
		/// <summary>The meter factory of the tests: each test gets its own meters, so counters never mix between tests.</summary>
		private sealed class TestMeterFactory : IMeterFactory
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

		/// <summary>Adds up what the counters of one factory report, by instrument name.</summary>
		private static Dictionary<string, long> Listen(TestMeterFactory factory, Action act)
		{
			var totals = new Dictionary<string, long>();
			using var listener = new MeterListener
			{
				InstrumentPublished = (instrument, l) =>
				{
					if (ReferenceEquals(instrument.Meter.Scope, factory) && instrument.Meter.Name == AppMetrics.MeterName)
						l.EnableMeasurementEvents(instrument);
				}
			};
			listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
				totals[instrument.Name] = totals.GetValueOrDefault(instrument.Name) + value);
			listener.Start();

			act();

			return totals;
		}

		[Fact]
		public void OutboxRun_CountsDeliveredFailedAndDead()
		{
			using var factory = new TestMeterFactory();
			var metrics = new AppMetrics(factory);

			var totals = Listen(factory, () =>
			{
				metrics.OutboxRun(delivered: 3, failed: 2, dead: 1);
				metrics.OutboxRun(delivered: 1, failed: 0, dead: 0);
			});

			Assert.Equal(4, totals["appuntamed.outbox.delivered"]);
			Assert.Equal(2, totals["appuntamed.outbox.failed"]);
			Assert.Equal(1, totals["appuntamed.outbox.dead"]);
		}

		[Fact]
		public void OutboxRun_WithNothingToReport_RecordsNothing()
		{
			using var factory = new TestMeterFactory();
			var metrics = new AppMetrics(factory);

			var totals = Listen(factory, () => metrics.OutboxRun(0, 0, 0));

			Assert.Empty(totals);
		}

		[Fact]
		public void TheMeterIsCalledAppuntaMed()
		{
			Assert.Equal("AppuntaMed", AppMetrics.MeterName);
		}
	}
}
