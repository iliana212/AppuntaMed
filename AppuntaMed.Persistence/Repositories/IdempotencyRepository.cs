using AppuntaMed.Application.Idempotency;
using AppuntaMed.Application.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace AppuntaMed.Persistence.Repositories
{
	public class IdempotencyRepository(AppuntaMedDbContext context) : IIdempotencyRepository
	{
		public Task<IdempotencyRecord?> Find(string userId, string operation, string idempotencyKey)
		{
			return context.IdempotencyRecords.FirstOrDefaultAsync(x => x.UserId == userId 
			&& x.Operation == operation && x.IdempotencyKey == idempotencyKey);
		}

		public Task Add(IdempotencyRecord record)
		{
			context.IdempotencyRecords.Add(record);
			return Task.CompletedTask;
		}

        public Task<int> DeleteCreatedBefore(DateTime cutoffUtc)
        {
			return context.IdempotencyRecords
				.Where(x => x.CreatedAtUtc < cutoffUtc)
	            .ExecuteDeleteAsync();
	    }
    }
}
