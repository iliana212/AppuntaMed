using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Outbox;
using Microsoft.EntityFrameworkCore;
using System.Collections;

namespace AppuntaMed.Persistence.Repositories
{
	public class OutboxRepository(AppuntaMedDbContext context) : IOutboxRepository
	{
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

		public async Task<IReadOnlyList<OutboxMessage>> GetDue(DateTime nowUtc, int batchSize)
		{
			return await context.OutboxMessages
				.Where(x => x.ProcessedAtUtc == null
					&& x.Attempts<OutboxMessage.MaxAttempts
					&& x.NextAttemptAtUtc <= nowUtc)
				.OrderBy(x => x.CreatedAtUtc)
				.Take(batchSize)
				.ToListAsync();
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
	}
}
