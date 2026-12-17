using AppuntaMed.Application.Outbox;

namespace AppuntaMed.Application.Interfaces.Repositories
{
	public interface IOutboxRepository
	{
		Task Add(OutboxMessage message);

		/// <summary>
		/// Takes the oldest message that is due (pending, not dead, next attempt arrived) and locks it until the current
		/// transaction ends. Messages that another instance has already locked are skipped, not waited for: two instances
		/// of the API never get the same message. Null when there is nothing (else) to take.
		/// Call it inside a transaction (IUnitOfWork.BeginTransaction): outside one the lock is released at once.
		/// </summary>
		Task<OutboxMessage?> ClaimNext(DateTime nowUtc);

		/// <summary>Is there anything ClaimNext could take? One cheap query that locks nothing, for the job that asks every few seconds.</summary>
		Task<bool> HasDue(DateTime nowUtc);

		/// <summary>
		/// Deletes the messages that were delivered before the cutoff, right away (it does not wait for Commit). Returns how many.
		/// Messages that are pending, or dead (failed too many times), are never deleted: someone has to look at them.
		/// </summary>
		Task<int> DeleteProcessedBefore(DateTime cutoffUtc);
	
		/// <summary>Counts of pending, stuck (due for longer than stuckAfter) and dead messages.</summary>
		Task<OutboxStats> GetStats(DateTime nowUtc, TimeSpan stuckAfter);
	}
}
