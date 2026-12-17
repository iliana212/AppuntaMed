using AppuntaMed.Application.Exceptions;
using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Telemetry;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;
using System.Diagnostics;

namespace AppuntaMed.Persistence.UnitOfWork
{
	public class UnitOfWorkEFCore(AppuntaMedDbContext context) : IUnitOfWork
	{
		private const int LockTimeoutMilliseconds = 10_000;

		private IDbContextTransaction? _transaction;

		public async Task BeginExclusive(IEnumerable<string> resourceKeys)
		{
			if (_transaction is not null)
				throw new InvalidOperationException("A transaction is already in progress");

			// How long this request waited for its locks: the part of a booking that grows when there is contention.
			using var activity = AppTelemetry.Source.StartActivity("appuntamed.locks.acquire");
			
			// Always in the same (alphabetical) order: two requests that need the same resources
			// can not end up waiting for each other (deadlock).
			var keys = resourceKeys.Distinct().Order(StringComparer.Ordinal).ToList();
			activity?.SetTag("locks.count", keys.Count);

			_transaction = await context.Database.BeginTransactionAsync();

			try
			{
				// Always in the same (alphabetical) order: two requests that need the same resources
				// can not end up waiting for each other (deadlock).
				foreach (var key in keys)
					await AcquireLock(key);
			}
			catch (Exception ex)
			{
				activity?.SetStatus(ActivityStatusCode.Error);
				activity?.SetTag("locks.timeout", ex is ConflictException);

				await Rollback();
				throw;
			}
        }

		public async Task BeginTransaction()
		{
			if (_transaction is not null)
				throw new InvalidOperationException("A transaction is already in progress");
			
			_transaction = await context.Database.BeginTransactionAsync();
		}

		public async Task Commit()
		{
			try
            {
				await context.SaveChangesAsync();
			}
			catch (DbUpdateConcurrencyException)
            {
				// Someone else changed (or deleted) the same row after this request read it.
				// The caller rolls back; the client gets a 409 and can reload and try again.
				throw new ConflictException("The record was modified by someone else. Reload it and try again.");
			}

			if (_transaction is not null)
			{
				await _transaction.CommitAsync();
				await DisposeTransaction();
			}
		}

		public async Task Rollback()
		{
			if (_transaction is not null)
			{
				await _transaction.RollbackAsync();
				await DisposeTransaction();
			}
		}

		private async Task AcquireLock(string key)
		{
			var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
			var resource = new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = key };
			var timeout = new SqlParameter("@timeout", SqlDbType.Int) { Value = LockTimeoutMilliseconds };

			await context.Database.ExecuteSqlRawAsync(
				"EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = @timeout;",
				result, resource, timeout);

			// 0 and 1: granted. Negative: timeout (-1), cancelled (-2), deadlock victim (-3) or error (-999).
			if ((int) result.Value< 0)
				throw new ConflictException("The schedule is busy right now. Please try again.");
		}

		private async Task DisposeTransaction()
		{
			if (_transaction is not null)
			{
				await _transaction.DisposeAsync();
				_transaction = null;
			}
		}
	}
}
