using AppuntaMed.Application.Outbox;

namespace AppuntaMed.Application.Interfaces.Repositories
{
	public interface IOutboxRepository
	{
		Task Add(OutboxMessage message);

		/// <summary>Messages not processed yet, not dead, and whose next attempt is due, oldest first.</summary>
		Task<IReadOnlyList<OutboxMessage>> GetDue(DateTime nowUtc, int batchSize);
	}
}
