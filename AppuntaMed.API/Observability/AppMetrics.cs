using System.Diagnostics.Metrics;

namespace AppuntaMed.API.Observability
{
	/// <summary>
	/// The application's own counters, with System.Diagnostics.Metrics (part of .NET, no package needed).
	/// They can be seen right now with: dotnet-counters monitor --counters AppuntaMed -n AppuntaMed.API
	/// and an OpenTelemetry exporter can send them anywhere later without changing this class.
	/// </summary>
	public sealed class AppMetrics
	{
		public const string MeterName = "AppuntaMed";

		private readonly Counter<long> _outboxDelivered;
		private readonly Counter<long> _outboxFailed;
		private readonly Counter<long> _outboxDead;

		public AppMetrics(IMeterFactory meterFactory)
		{
			var meter = meterFactory.Create(MeterName);

			_outboxDelivered = meter.CreateCounter<long>("appuntamed.outbox.delivered", unit: "{message}",
				description: "Outbox messages (emails) delivered");
			_outboxFailed = meter.CreateCounter<long>("appuntamed.outbox.failed", unit: "{attempt}",
				description: "Failed delivery attempts of outbox messages (each one is retried later, unless it was the last)");
			_outboxDead = meter.CreateCounter<long>("appuntamed.outbox.dead", unit: "{message}",
				description: "Outbox messages that used their last attempt and will not be retried");
		}

        public void OutboxRun(int delivered, int failed, int dead)
        {
			if (delivered > 0) _outboxDelivered.Add(delivered);
	        if (failed > 0) _outboxFailed.Add(failed);
	        if (dead > 0) _outboxDead.Add(dead);
	    }
    }
}
