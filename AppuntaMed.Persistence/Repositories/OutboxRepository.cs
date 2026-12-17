using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Outbox;
using Microsoft.EntityFrameworkCore;

namespace AppuntaMed.Persistence.Repositories
{
	public class OutboxRepository(AppuntaMedDbContext context) : IOutboxRepository
	{
		/// <summary>How many due messages ClaimNext looks at before giving up: enough to skip those other instances hold.</summary>
		private const int Candidates = 20;

		public Task Add(OutboxMessage message)
		{
			context.OutboxMessages.Add(message);
			return Task.CompletedTask;
		}

		public Task<int> DeleteProcessedBefore(DateTime cutoffUtc)
		{
			return context.OutboxMessages
				.Where(x => x.ProcessedAtUtc != null && x.ProcessedAtUtc < cutoffUtc)
                .ExecuteDeleteAsync();
		}

		public Task<bool> HasDue(DateTime nowUtc) => Due(nowUtc).AnyAsync();

		/// <summary>Not delivered, not dead, and its next attempt has arrived.</summary>
		private IQueryable<OutboxMessage> Due(DateTime nowUtc)
		{
			return context.OutboxMessages
				.Where(x => x.ProcessedAtUtc == null
					&& x.Attempts<OutboxMessage.MaxAttempts
					&& x.NextAttemptAtUtc <= nowUtc);
		}

		public async Task<OutboxStats> GetStats(DateTime nowUtc, TimeSpan stuckAfter)
		{
			var stuckBefore = nowUtc - stuckAfter;
			var pending = context.OutboxMessages.Where(x => x.ProcessedAtUtc == null && x.Attempts < OutboxMessage.MaxAttempts);
			
			return new OutboxStats(
				Pending: await pending.CountAsync(),
			    Stuck: await pending.CountAsync(x => x.NextAttemptAtUtc < stuckBefore),
			    Dead: await context.OutboxMessages.CountAsync(x => x.ProcessedAtUtc == null && x.Attempts >= OutboxMessage.MaxAttempts)
			);
		}

		public async Task<OutboxMessage?> ClaimNext(DateTime nowUtc)
		{
			// Step 1, no locks: which messages are due, oldest first. Only the ids.
			// (A single "SELECT TOP (1) ... ORDER BY ... WITH (UPDLOCK)" is not enough: with no index that gives the rows
			// in that order, SQL Server reads and locks EVERY due row and only then sorts and keeps the first one, so a
			// second instance would find all of them locked and get nothing.)
			var candidates = await Due(nowUtc)
				.OrderBy(x => x.CreatedAtUtc)
				.Select(x => x.Id)
				.Take(Candidates)
				.ToListAsync();

			// Step 2: try to lock them one by one, by primary key, so each attempt touches that single row.
			// UPDLOCK keeps the row locked until the transaction ends; READPAST makes an instance skip a row another
			// one has locked instead of waiting for it (what "FOR UPDATE SKIP LOCKED" does elsewhere).
			foreach (var id in candidates)
			{
				// The conditions are checked again: between step 1 and the lock, another instance may have delivered it.
				var claimed = await context.OutboxMessages
					.FromSqlInterpolated($"""
						SELECT *
						FROM OutboxMessages WITH (UPDLOCK, READPAST, ROWLOCK)
						WHERE Id = {id}
							AND ProcessedAtUtc IS NULL
							AND Attempts < {OutboxMessage.MaxAttempts}
							AND NextAttemptAtUtc <= {nowUtc}
						""")
					.ToListAsync();

				if (claimed.Count == 1)
					return claimed[0];
			}

			// Nothing due, or every candidate is being delivered by another instance right now.
			return null;
		}
	}
}
