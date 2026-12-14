using AppuntaMed.Application.Interfaces.Repositories;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AppuntaMed.API.Health
{
	/// <summary>
	/// Degraded when emails are not getting out: some message is dead (it failed too many times) or stuck
	/// (it was due for longer than Outbox:StuckMinutes, 10 by default, so the job is not delivering).
	/// It has its own endpoint (/health/outbox): /health stays about "is the API up", it does not change with the email.
	/// </summary>
	public class OutboxHealthCheck(IOutboxRepository outbox, TimeProvider timeProvider, IConfiguration config) : IHealthCheck
	{
		public const string Tag = "outbox";

		public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
		{
			var stuckAfter = TimeSpan.FromMinutes(Math.Max(1, config.GetValue<int?>("Outbox:StuckMinutes") ?? 10));
			var stats = await outbox.GetStats(timeProvider.GetUtcNow().UtcDateTime, stuckAfter);

			var data = new Dictionary<string, object>
           {
				["pending"] = stats.Pending,
				["stuck"] = stats.Stuck,
				["dead"] = stats.Dead
			};

			if (stats.Dead > 0 || stats.Stuck > 0)
				return HealthCheckResult.Degraded(
					$"{stats.Dead} dead and {stats.Stuck} stuck outbox messages ({stats.Pending} pending)", data: data);

			return HealthCheckResult.Healthy($"{stats.Pending} pending outbox messages", data);
		}
    }
}
