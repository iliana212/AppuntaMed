using AppuntaMed.API.Observability;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Telemetry;
using AppuntaMed.Application.UseCases.Outbox.ProcessOutbox;
using AppuntaMed.Application.Utilities.Mediator;
using OpenTelemetry;

namespace AppuntaMed.API.Jobs
{
	/// <summary>
	/// One turn of the outbox job: look for due messages and, only if there are any, deliver them.
	/// It exists apart from the job (a BackgroundService that loops forever) so it can be tested.
	/// </summary>
	public class OutboxPoller(IOutboxRepository outbox, IMediator mediator, AppMetrics metrics, ILogger<OutboxPoller> logger,
		TimeProvider timeProvider)
	{
		public async Task PollAsync()
		{
			bool anythingDue;

			// This question is asked every few seconds and almost always the answer is no: with tracing on, it would fill
			// the traces with identical SELECTs and bury the requests that matter. Suppressed, it leaves no span.
			using (SuppressInstrumentationScope.Begin())
			{
				anythingDue = await outbox.HasDue(timeProvider.GetUtcNow().UtcDateTime);
			}

			if (!anythingDue)
				return;

			// A real run is traced as ONE trace: the queries and every delivery hang from this span.
			using var run = AppTelemetry.Source.StartActivity("appuntamed.outbox.run");

			var result = await mediator.Send(new ProcessOutboxCommand());

			run?.SetTag("outbox.delivered", result.Delivered);
			run?.SetTag("outbox.failed", result.Failed);

			Report(result);
		}

		/// <summary>The handler only returns what happened: here it becomes logs and counters.</summary>
		private void Report(ProcessOutboxResult result)
		{
			metrics.OutboxRun(result.Delivered, result.Failed, result.Dead);

			if (result.Delivered > 0)
				logger.LogInformation("Outbox: {Delivered} message(s) delivered", result.Delivered);

			// No addresses or message bodies in the logs: the ids are enough to find the row.
			foreach (var failure in result.Failures)
			{
				if (failure.IsDead)
					logger.LogError("Outbox message {MessageId} ({Type}) is dead after {Attempts} attempts and will not be retried: {Error}",
						failure.MessageId, failure.Type, failure.Attempts, failure.Error);
				else
					logger.LogWarning("Outbox message {MessageId} ({Type}) failed on attempt {Attempts} and will be retried: {Error}",
						failure.MessageId, failure.Type, failure.Attempts, failure.Error);
			}
		}
	}
}
