using AppuntaMed.Application.Telemetry;
using AppuntaMed.Application.UseCases.Idempotency.PurgeIdempotencyKeys;
using AppuntaMed.Application.UseCases.Outbox.PurgeOutbox;
using AppuntaMed.Application.Utilities.Mediator;

namespace AppuntaMed.API.Jobs
{
	/// <summary>
	/// Delivers the emails saved in the outbox (see OutboxMessage; the work of each turn is in OutboxPoller) and,
	/// once in a while, deletes what is not needed anymore.
	/// Settings (all optional):
	///   Outbox:PollingSeconds       10    how often pending emails are delivered
	///   Outbox:PurgeEveryMinutes    60    how often the cleanup runs
	///   Outbox:RetentionDays        7     delivered messages older than this are deleted (pending and dead ones are kept)
	///   Idempotency:RetentionHours  24    idempotency keys older than this are deleted (the key can be used again)
	///   Outbox:StuckMinutes (10) is read by the /health/outbox check, not by this job.
	/// </summary>
	public class OutboxProcessorJob(IServiceScopeFactory scopeFactory, ILogger<OutboxProcessorJob> logger, IConfiguration config,
		TimeProvider timeProvider) : BackgroundService
	{
		private readonly TimeSpan interval = TimeSpan.FromSeconds(Math.Max(1, config.GetValue<int?>("Outbox:PollingSeconds") ?? 10));
		private readonly TimeSpan purgeEvery = TimeSpan.FromMinutes(Math.Max(1, config.GetValue<int?>("Outbox:PurgeEveryMinutes") ?? 60));
		private readonly TimeSpan outboxRetention = TimeSpan.FromDays(Math.Max(1, config.GetValue<int?>("Outbox:RetentionDays") ?? 7));
		private readonly TimeSpan idempotencyRetention = TimeSpan.FromHours(Math.Max(1, config.GetValue<int?>("Idempotency:RetentionHours") ?? 24));

		private DateTime nextPurge = DateTime.MinValue;

		protected override async Task ExecuteAsync(CancellationToken stoppingToken)
		{
			while (!stoppingToken.IsCancellationRequested)
			{
				try
				{
					using var scope = scopeFactory.CreateScope();
					await scope.ServiceProvider.GetRequiredService<OutboxPoller>().PollAsync();
				}
				catch (Exception ex) when (ex is not OperationCanceledException)
				{
					logger.LogError(ex, "The outbox run failed");
				}

				try
                {
					await PurgeIfDue();
				}
				catch (Exception ex) when (ex is not OperationCanceledException)
                {
					logger.LogError(ex, "The cleanup of the outbox and the idempotency keys failed");
				}

				await Task.Delay(interval, stoppingToken);
            }
		}

		private async Task PurgeIfDue()
		{
			var now = timeProvider.GetUtcNow().UtcDateTime;

			if (now < nextPurge)
				return;

			// Set before running: if it fails it is tried again at the next turn, not at every poll.
			nextPurge = now + purgeEvery;

			// Once an hour: its own trace, with the two DELETEs inside.
			using var activity = AppTelemetry.Source.StartActivity("appuntamed.outbox.purge");

			using var scope = scopeFactory.CreateScope();
			var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

			var messages = await mediator.Send(new PurgeOutboxCommand { Retention = outboxRetention });
			var keys = await mediator.Send(new PurgeIdempotencyKeysCommand { Retention = idempotencyRetention });

			activity?.SetTag("purge.outbox_messages", messages);
			activity?.SetTag("purge.idempotency_keys", keys);

			if (messages > 0 || keys > 0)
				logger.LogInformation("Cleanup: {Messages} delivered outbox messages and {Keys} idempotency keys deleted", messages, keys);
		}
	}
}
