using AppuntaMed.Application.Outbox;
using AppuntaMed.Tests.Integration.Infrastructure;
using System.Net;

namespace AppuntaMed.Tests.Integration
{
	[Collection(ApiCollection.Name)]
	[Trait("Category", "Integration")]
	public sealed class HealthEndpointsTests(ApiFactory factory) : IntegrationTestBase(factory)
	{
		[Fact]
		public async Task OutboxHealth_WithADeadMessage_IsDegraded_ButTheApiHealthIsStillHealthy()
		{
			var now = DateTime.UtcNow;
			var dead = new OutboxMessage(OutboxMessageTypes.AppointmentConfirmation, "{}", now.AddHours(-2));
			for (var i = 0; i < OutboxMessage.MaxAttempts; i++)
				dead.MarkFailed(now.AddHours(-1), "mailbox does not exist");

			await InDb(async db =>
			{
				db.OutboxMessages.Add(dead);
				return await db.SaveChangesAsync();
			});

			var outbox = await Anonymous().GetAsync("/health/outbox");
			var api = await Anonymous().GetAsync("/health");

			// Degraded still answers 200: it is a warning for whoever watches, it must not make the API look down.
			Assert.Equal(HttpStatusCode.OK, outbox.StatusCode);
			Assert.Equal("Degraded", await outbox.Content.ReadAsStringAsync());
			Assert.Equal(HttpStatusCode.OK, api.StatusCode);
			Assert.Equal("Healthy", await api.Content.ReadAsStringAsync());
		}
	}
}
