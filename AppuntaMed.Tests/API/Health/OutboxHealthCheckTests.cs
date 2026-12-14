using AppuntaMed.API.Health;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Tests.Utilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using NSubstitute;

namespace AppuntaMed.Tests.API.Health
{
	public class OutboxHealthCheckTests
	{
		private readonly IOutboxRepository _outbox = Substitute.For<IOutboxRepository>();
		private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero));

		private static IConfiguration NoSettings() => new ConfigurationBuilder().Build();

		private Task<HealthCheckResult> Check(OutboxStats stats, IConfiguration? config = null)
		{
			_outbox.GetStats(Arg.Any<DateTime>(), Arg.Any<TimeSpan>()).Returns(Task.FromResult(stats));
			return new OutboxHealthCheck(_outbox, _clock, config ?? NoSettings()).CheckHealthAsync(new HealthCheckContext());
		}

		[Fact]
		public async Task NothingWrong_IsHealthy_EvenWithPendingMessages()
		{
			var result = await Check(new OutboxStats(Pending: 7, Stuck: 0, Dead: 0));

			Assert.Equal(HealthStatus.Healthy, result.Status);
			Assert.Equal(7, result.Data["pending"]);
		}

		[Fact]
		public async Task ADeadMessage_IsDegraded()
		{
			var result = await Check(new OutboxStats(Pending: 0, Stuck: 0, Dead: 1));

			Assert.Equal(HealthStatus.Degraded, result.Status);
			Assert.Equal(1, result.Data["dead"]);
		}

		[Fact]
		public async Task AStuckMessage_IsDegraded()
		{
			var result = await Check(new OutboxStats(Pending: 3, Stuck: 2, Dead: 0));

			Assert.Equal(HealthStatus.Degraded, result.Status);
			Assert.Equal(2, result.Data["stuck"]);
		}

		[Fact]
		public async Task TheStuckTimeIsTenMinutesByDefault()
		{
			await Check(new OutboxStats(0, 0, 0));

			await _outbox.Received(1).GetStats(_clock.GetUtcNow().UtcDateTime, TimeSpan.FromMinutes(10));
		}

		[Fact]
		public async Task TheStuckTimeCanBeConfigured()
		{
			var config = new ConfigurationBuilder()
				.AddInMemoryCollection(new Dictionary<string, string?> { ["Outbox:StuckMinutes"] = "30" })
				.Build();

			await Check(new OutboxStats(0, 0, 0), config);

			await _outbox.Received(1).GetStats(Arg.Any<DateTime>(), TimeSpan.FromMinutes(30));
		}
	}
}
