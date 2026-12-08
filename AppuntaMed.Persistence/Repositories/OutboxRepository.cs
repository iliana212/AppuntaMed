using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Outbox;
using Microsoft.EntityFrameworkCore;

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
    }
}
