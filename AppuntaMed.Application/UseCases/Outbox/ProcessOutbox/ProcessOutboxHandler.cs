using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Notifications;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Application.Utilities.Mediator;
using System.Text.Json;

namespace AppuntaMed.Application.UseCases.Outbox.ProcessOutbox
{
	public class ProcessOutboxHandler(IOutboxRepository outbox, IUnitOfWork unitOfWork, INotificationService notifications,
		TimeProvider timeProvider) : IRequestHandler<ProcessOutboxCommand, ProcessOutboxResult>
	{
		public const int BatchSize = 20;

		public async Task<ProcessOutboxResult> Handle(ProcessOutboxCommand request)
		{
			var result = new ProcessOutboxResult();
			var due = await outbox.GetDue(Now(), BatchSize);

			foreach (var message in due)
			{
				try
				{
					await Deliver(message);
					message.MarkProcessed(Now());
					result.Delivered++;
				}
				catch (Exception ex)
				{
					message.MarkFailed(Now(), ex.Message);
					result.Failures.Add(new OutboxFailure(message.Id, message.Type, message.Attempts, message.IsDead, ex.Message));
				}

				await unitOfWork.Commit();
            }

			return result;
		}

		private Task Deliver(OutboxMessage message)
        {
			return message.Type switch
	        {
				OutboxMessageTypes.AppointmentConfirmation => SendConfirmation(message),
				_ => throw new InvalidOperationException($"Unknown outbox message type '{message.Type}'")
            };
        }

        private async Task SendConfirmation(OutboxMessage message)
        {
			var dto = JsonSerializer.Deserialize<ConfirmedAppointmentDTO>(message.Payload)
	            ?? throw new InvalidOperationException("The outbox payload is empty");
	
			await notifications.SendConfirmationAppointment(dto);
	    }

        private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;
    }
}
