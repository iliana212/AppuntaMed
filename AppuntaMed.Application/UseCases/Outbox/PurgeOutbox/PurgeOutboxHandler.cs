using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Utilities.Mediator;

namespace AppuntaMed.Application.UseCases.Outbox.PurgeOutbox
{
	public class PurgeOutboxHandler(IOutboxRepository outbox, TimeProvider timeProvider) : IRequestHandler<PurgeOutboxCommand, int>
	{
		public async Task<int> Handle(PurgeOutboxCommand request)
		{
			if (request.Retention <= TimeSpan.Zero)
				throw new ArgumentOutOfRangeException(nameof(request), "The retention must be greater than zero");

			var cutoff = timeProvider.GetUtcNow().UtcDateTime - request.Retention;

			return await outbox.DeleteProcessedBefore(cutoff);
		}
	}
}
