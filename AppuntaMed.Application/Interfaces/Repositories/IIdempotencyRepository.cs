using AppuntaMed.Application.Idempotency;

namespace AppuntaMed.Application.Interfaces.Repositories
{
	public interface IIdempotencyRepository
	{
		Task<IdempotencyRecord?> Find(string userId, string operation, string idempotencyKey);

		Task Add(IdempotencyRecord record);

		Task<int> DeleteCreatedBefore(DateTime cutoffUtc);
	}
}
