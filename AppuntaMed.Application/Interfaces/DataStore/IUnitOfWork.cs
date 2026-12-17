namespace AppuntaMed.Application.Interfaces.DataStore
{
	public interface IUnitOfWork
	{
		/// <summary>
		/// Starts a transaction and takes an exclusive lock for each resource key until Commit or Rollback.
		/// Two requests that ask for the same key are executed one after the other, so a "check, then insert"
		/// done after this call can not be interleaved with another request's.
		/// Throws ConflictException if a lock can not be obtained in a reasonable time.
		/// </summary>
		Task BeginExclusive(IEnumerable<string> resourceKeys);

		/// <summary>
		/// Starts a plain transaction (no application locks) that lasts until Commit or Rollback. For work that locks
		/// the rows it reads itself, like claiming an outbox message.
		/// </summary>
		Task BeginTransaction();

		Task Commit();
		Task Rollback();
	}
}
