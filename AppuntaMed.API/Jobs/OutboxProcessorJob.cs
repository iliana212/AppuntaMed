using AppuntaMed.Application.UseCases.Outbox.ProcessOutbox;
using AppuntaMed.Application.Utilities.Mediator;

namespace AppuntaMed.API.Jobs
{
	public class OutboxProcessorJob(IServiceScopeFactory scopeFactory, ILogger<OutboxProcessorJob> logger, IConfiguration config) : BackgroundService
	{
		private readonly TimeSpan interval = TimeSpan.FromSeconds(Math.Max(1, config.GetValue<int?>("Outbox:PollingSeconds") ?? 10));

		protected override async Task ExecuteAsync(CancellationToken stoppingToken)
		{
			while (!stoppingToken.IsCancellationRequested)
			{
				try
				{
					using var scope = scopeFactory.CreateScope();
					var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
					await mediator.Send(new ProcessOutboxCommand());
				}
				catch (Exception ex) when(ex is not OperationCanceledException)
				{
					logger.LogError(ex, "The outbox run failed");
				}

				await Task.Delay(interval, stoppingToken);
            }
        }
    }
}
