using AppuntaMed.Application.Utilities.Mediator;

namespace AppuntaMed.Application.UseCases.Idempotency.PurgeIdempotencyKeys
{
	public class PurgeIdempotencyKeysCommand : IRequest<int>
	{
		public TimeSpan Retention { get; set; }
	}
}
