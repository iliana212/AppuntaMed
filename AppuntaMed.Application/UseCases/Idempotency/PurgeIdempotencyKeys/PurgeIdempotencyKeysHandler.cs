using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Utilities.Mediator;

namespace AppuntaMed.Application.UseCases.Idempotency.PurgeIdempotencyKeys
{
	public class PurgeIdempotencyKeysHandler(IIdempotencyRepository idempotency, TimeProvider timeProvider)
		: IRequestHandler<PurgeIdempotencyKeysCommand, int>
	{
		public async Task<int> Handle(PurgeIdempotencyKeysCommand request)
		{
			if (request.Retention <= TimeSpan.Zero)
				throw new ArgumentOutOfRangeException(nameof(request), "The retention must be greater than zero");

			var cutoff = timeProvider.GetUtcNow().UtcDateTime - request.Retention;

			return await idempotency.DeleteCreatedBefore(cutoff);
		}
    }
}
