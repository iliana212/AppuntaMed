using AppuntaMed.Application.Idempotency;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Application.UseCases.Idempotency.PurgeIdempotencyKeys;
using AppuntaMed.Application.UseCases.Outbox.PurgeOutbox;
using AppuntaMed.Application.Utilities.Mediator;
using AppuntaMed.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AppuntaMed.Tests.Integration
{
	/// <summary>The cleanup against a real database: it deletes only what is old AND no longer needed.</summary>
	[Collection(ApiCollection.Name)]
	[Trait("Category", "Integration")]
	public sealed class OutboxPurgeTests(ApiFactory factory) : IntegrationTestBase(factory)
	{
		private async Task<TResponse> Send<TResponse>(IRequest<TResponse> request)
		{
			await using var scope = Factory.Services.CreateAsyncScope();
			return await scope.ServiceProvider.GetRequiredService<IMediator>().Send(request);
		}

		private static OutboxMessage Message(DateTime createdAt) =>
			new(OutboxMessageTypes.AppointmentConfirmation, "{}", createdAt);

		private Task<bool> Exists(Guid messageId) => InDb(db => db.OutboxMessages.AnyAsync(m => m.Id == messageId));

		[Fact]
		public async Task PurgeOutbox_DeletesOldDeliveredMessages_AndKeepsTheRest()
		{
			var now = DateTime.UtcNow;

			var oldDelivered = Message(now.AddDays(-30));
			oldDelivered.MarkProcessed(now.AddDays(-20));

			var recentDelivered = Message(now.AddDays(-2));
			recentDelivered.MarkProcessed(now.AddDays(-1));

			var oldPending = Message(now.AddDays(-30));

			var oldDead = Message(now.AddDays(-30));
			for (var i = 0; i < OutboxMessage.MaxAttempts; i++)
				oldDead.MarkFailed(now.AddDays(-29), "mailbox does not exist");

			await InDb(async db =>
			{
				db.OutboxMessages.AddRange(oldDelivered, recentDelivered, oldPending, oldDead);
				return await db.SaveChangesAsync();
			});

			var deleted = await Send(new PurgeOutboxCommand { Retention = TimeSpan.FromDays(7) });

			Assert.True(deleted >= 1);
			Assert.False(await Exists(oldDelivered.Id));
			Assert.True(await Exists(recentDelivered.Id));
			Assert.True(await Exists(oldPending.Id));
			Assert.True(await Exists(oldDead.Id));
		}

		[Fact]
		public async Task PurgeIdempotencyKeys_DeletesOldRecords_AndKeepsTheRecentOnes()
		{
			var now = DateTime.UtcNow;
			var old = new IdempotencyRecord("user-purge", "CreateAppointment", Guid.NewGuid().ToString(), "hash", Guid.NewGuid(), now.AddDays(-3));
			var recent = new IdempotencyRecord("user-purge", "CreateAppointment", Guid.NewGuid().ToString(), "hash", Guid.NewGuid(), now.AddHours(-1));

			await InDb(async db =>
			{
				db.IdempotencyRecords.AddRange(old, recent);
				return await db.SaveChangesAsync();
			});

			var deleted = await Send(new PurgeIdempotencyKeysCommand { Retention = TimeSpan.FromHours(24) });

			Assert.True(deleted >= 1);
			Assert.False(await InDb(db => db.IdempotencyRecords.AnyAsync(r => r.Id == old.Id)));
			Assert.True(await InDb(db => db.IdempotencyRecords.AnyAsync(r => r.Id == recent.Id)));
		}
	}
}
