using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AppuntaMed.Tests.Integration
{
	/// <summary>
	/// Claiming outbox messages against a real SQL Server: what counts as "due", and that two instances of the API
	/// never take the same message. The test messages are created in the distant past so they are the oldest in the
	/// table whatever the other tests left in it, and they are deleted at the end.
	/// </summary>
	[Collection(ApiCollection.Name)]
	[Trait("Category", "Integration")]
	public sealed class OutboxDueTests(ApiFactory factory) : IntegrationTestBase(factory)
	{
		private const string TestType = "OutboxDueTests";

		private static OutboxMessage New(int year, int month = 1, int day = 1) =>
			new(TestType, "{}", new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc));

		private async Task Insert(params OutboxMessage[] messages) =>
			await InDb(async db =>
			{
				db.OutboxMessages.AddRange(messages);
				return await db.SaveChangesAsync();
			});

		private async Task Delete(params OutboxMessage[] messages)
		{
			var ids = messages.Select(m => m.Id).ToList();
			await InDb(db => db.OutboxMessages.Where(m => ids.Contains(m.Id)).ExecuteDeleteAsync());
		}

		/// <summary>A request: its own scope, so its own DbContext, connection and transaction, like another instance.</summary>
		private (AsyncServiceScope Scope, IOutboxRepository Outbox, IUnitOfWork UnitOfWork) NewInstance()
		{
			var scope = Factory.Services.CreateAsyncScope();
			return (scope, scope.ServiceProvider.GetRequiredService<IOutboxRepository>(), scope.ServiceProvider.GetRequiredService<IUnitOfWork>());
 		}

		[Fact]
		public async Task ClaimNext_TakesTheOldestDue_SkippingDeadDeliveredAndWaitingForARetry()
		{
			var now = DateTime.UtcNow;

			var dead = New(1999, 1, 1);
			for (var i = 0; i < OutboxMessage.MaxAttempts; i++)
				dead.MarkFailed(now.AddMinutes(-4), "mailbox does not exist");

			var delivered = New(1999, 1, 2);
			delivered.MarkProcessed(now.AddMinutes(-4));

			var waitingForItsRetry = New(1999, 1, 3);
			waitingForItsRetry.MarkFailed(now, "SMTP down"); // next attempt in a minute

			var due = New(2000);

			await Insert(dead, delivered, waitingForItsRetry, due);
			try
			{
				var (scope, outbox, unitOfWork) = NewInstance();
				await using (scope)
				{
					await unitOfWork.BeginTransaction();
					var claimed = await outbox.ClaimNext(now);
					await unitOfWork.Rollback();

					Assert.Equal(due.Id, claimed?.Id);
				}
			}
			finally
			{
				await Delete(dead, delivered, waitingForItsRetry, due);
			}
		}

		[Fact]
		public async Task ClaimNext_ReturnsNull_WhenNothingIsDueYet()
		{
			var (scope, outbox, unitOfWork) = NewInstance();
			await using (scope)
			{
				await unitOfWork.BeginTransaction();
				// Forty years back no message had its attempt due yet, whatever the other tests left in the table.
				var claimed = await outbox.ClaimNext(DateTime.UtcNow.AddYears(-40));
				await unitOfWork.Rollback();

				Assert.Null(claimed);
			}
		}

		[Fact]
		public async Task ClaimNext_TwoInstancesAtTheSameTime_NeverTakeTheSameMessage()
		{
			var first = New(1998, 1, 1);
			var second = New(1998, 1, 2);
			await Insert(first, second);
			try
			{
				var (scopeA, outboxA, unitOfWorkA) = NewInstance();
				var (scopeB, outboxB, unitOfWorkB) = NewInstance();
				await using (scopeA)
				await using (scopeB)
				{
					await unitOfWorkA.BeginTransaction();
					var claimedByA = await outboxA.ClaimNext(DateTime.UtcNow);

					// A has not finished: its row is locked. B must skip it, not wait for it
					// (without READPAST this would block until the lock timeout, and the wait below would fail).
					await unitOfWorkB.BeginTransaction();
					var claimedByB = await outboxB.ClaimNext(DateTime.UtcNow).WaitAsync(TimeSpan.FromSeconds(10));

					await unitOfWorkA.Rollback();
					await unitOfWorkB.Rollback();

					Assert.Equal(first.Id, claimedByA?.Id);
					Assert.Equal(second.Id, claimedByB?.Id);
				}
			}
			finally
			{
				await Delete(first, second);
			}
		}

		[Fact]
		public async Task ClaimNext_ADeliveredMessage_IsNotClaimedAgain_AfterTheCommit()
		{
			var first = New(1998, 1, 1);
			var second = New(1998, 1, 2);
			await Insert(first, second);
			try
			{
				var (scope, outbox, unitOfWork) = NewInstance();
				await using (scope)
				{
					await unitOfWork.BeginTransaction();
					var claimed = await outbox.ClaimNext(DateTime.UtcNow);
					claimed!.MarkProcessed(DateTime.UtcNow);
					await unitOfWork.Commit();

					await unitOfWork.BeginTransaction();
					var next = await outbox.ClaimNext(DateTime.UtcNow);
					await unitOfWork.Rollback();

					Assert.Equal(first.Id, claimed.Id);
					Assert.Equal(second.Id, next?.Id);
				}
			}
			finally
			{
				await Delete(first, second);
			}
		}

		[Fact]
		public async Task HasDue_IsTrueWhenSomethingIsDue_AndItLocksNothing()
		{
			var due = New(1998);
			await Insert(due);

			try
			{
				var (scopeA, outboxA, unitOfWorkA) = NewInstance();
				var (scopeB, outboxB, _) = NewInstance();
				await using (scopeA)
				await using (scopeB)
				{
					await unitOfWorkA.BeginTransaction();
					await outboxA.ClaimNext(DateTime.UtcNow); // A holds the lock on the row

					// The job's cheap question must not wait for another instance that is delivering.
					var anything = await outboxB.HasDue(DateTime.UtcNow).WaitAsync(TimeSpan.FromSeconds(10));

					await unitOfWorkA.Rollback();

					Assert.True(anything);
				}
			}
			finally
			{
				await Delete(due);
			}
		}

		[Fact]
		public async Task HasDue_IsFalseWhenNothingIsDueYet()
		{
			// Ten years back, no message had its attempt due yet, whatever the other tests left in the table.
			var (scope, outbox, _) = NewInstance();
			await using (scope)
			{
				Assert.False(await outbox.HasDue(DateTime.UtcNow.AddYears(-10)));
			}
		}
	}
}
