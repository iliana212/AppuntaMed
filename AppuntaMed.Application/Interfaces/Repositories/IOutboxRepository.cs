using AppuntaMed.Application.Outbox;

namespace AppuntaMed.Application.Interfaces.Repositories
{
	public interface IOutboxRepository
	{
		Task Add(OutboxMessage message);

		/// <summary>Messages not processed yet, not dead, and whose next attempt is due, oldest first.</summary>
		Task<IReadOnlyList<OutboxMessage>> GetDue(DateTime nowUtc, int batchSize);
	
		/// <summary>
		/// Deletes the messages that were delivered before the cutoff, right away (it does not wait for Commit). Returns how many.
		/// Messages that are pending, or dead (failed too many times), are never deleted: someone has to look at them.
		/// </summary>
		Task<int> DeleteProcessedBefore(DateTime cutoffUtc);
	
		/// <summary>Counts of pending, stuck (due for longer than stuckAfter) and dead messages.</summary>
		Task<OutboxStats> GetStats(DateTime nowUtc, TimeSpan stuckAfter);
	}
}
