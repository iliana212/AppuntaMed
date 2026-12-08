using AppuntaMed.Application.Utilities.Mediator;

namespace AppuntaMed.Application.UseCases.Outbox.PurgeOutbox
{
	public class PurgeOutboxCommand : IRequest<int>
	{
		public TimeSpan Retention { get; set; }
	}
}
