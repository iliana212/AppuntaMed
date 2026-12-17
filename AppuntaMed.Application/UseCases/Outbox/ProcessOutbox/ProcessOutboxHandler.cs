using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Notifications;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Application.Telemetry;
using AppuntaMed.Application.Utilities.Mediator;
using System.Diagnostics;
using System.Text.Json;

namespace AppuntaMed.Application.UseCases.Outbox.ProcessOutbox
{
	/// <summary>
	/// Delivers the pending outbox messages, one at a time. Each message is claimed (locked) in its own transaction,
	/// delivered and saved: several instances of the API can run this at the same time without sending the same email twice,
	/// and a failing email neither blocks the others nor is lost: it is retried later with backoff (see OutboxMessage).
	/// Delivery is still at-least-once: if the process dies after sending and before the commit, the message is sent again.
	/// </summary>
	public class ProcessOutboxHandler(IOutboxRepository outbox, IUnitOfWork unitOfWork, INotificationService notifications,
		TimeProvider timeProvider) : IRequestHandler<ProcessOutboxCommand, ProcessOutboxResult>
	{
		/// <summary>The most messages one run delivers; the next run (a few seconds later) takes the rest.</summary>
		public const int BatchSize = 20;

		public async Task<ProcessOutboxResult> Handle(ProcessOutboxCommand request)
		{
			var result = new ProcessOutboxResult();

			for (var taken = 0; taken < BatchSize; taken++)
			{
				// The row stays locked while the email is sent: a long transaction, but only for this one message.
				await unitOfWork.BeginTransaction();

				try
				{
					var message = await outbox.ClaimNext(Now());

					if (message is null)
					{
						// Nothing (else) to deliver, or the rest is being delivered by another instance.
						await unitOfWork.Rollback();
						break;
					}

					// One span per message: how long each delivery takes, and which ones fail.
					using var activity = AppTelemetry.Source.StartActivity("appuntamed.outbox.deliver");
					activity?.SetTag("outbox.message_id", message.Id);
					activity?.SetTag("outbox.type", message.Type);
					activity?.SetTag("outbox.attempt", message.Attempts + 1);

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

						// The type only: the message of an SMTP error can contain an address.
						activity?.SetStatus(ActivityStatusCode.Error);
						activity?.SetTag("exception.type", ex.GetType().FullName);
						activity?.SetTag("outbox.dead", message.IsDead);
					}

					await unitOfWork.Commit();
				}
				catch (Exception)
				{
					await unitOfWork.Rollback();
					throw;
				}				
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
