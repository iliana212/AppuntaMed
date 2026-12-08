using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Notifications;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Application.UseCases.Outbox.ProcessOutbox;
using AppuntaMed.Tests.Utilities;
using NSubstitute;
using System.Text.Json;

namespace AppuntaMed.Tests.Application.UseCases.Outbox
{
	public class ProcessOutboxHandlerTests
	{
		private readonly IOutboxRepository _outbox = Substitute.For<IOutboxRepository>();
		private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
		private readonly INotificationService _notifications = Substitute.For<INotificationService>();
		private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero));

		private ProcessOutboxHandler Handler() => new(_outbox, _unitOfWork, _notifications, _clock);

		private OutboxMessage Confirmation(string patient)
		{
			var dto = new ConfirmedAppointmentDTO(Guid.NewGuid(), patient, "p@example.com", "Carlos Pérez", "Room A", _clock.GetUtcNow().UtcDateTime.AddDays(1));

			return new OutboxMessage(OutboxMessageTypes.AppointmentConfirmation, JsonSerializer.Serialize(dto), _clock.GetUtcNow().UtcDateTime);
		}

		private void Due(params OutboxMessage[] messages) =>
			_outbox.GetDue(Arg.Any<DateTime>(), Arg.Any<int>()).Returns(Task.FromResult<IReadOnlyList<OutboxMessage>>(messages));

		[Fact]
		public async Task Handle_NothingDue_SendsNothing()
		{
			Due();

			await Handler().Handle(new ProcessOutboxCommand());

			await _notifications.DidNotReceive().SendConfirmationAppointment(Arg.Any<ConfirmedAppointmentDTO>());
			await _unitOfWork.DidNotReceive().Commit();
		}

		[Fact]
		public async Task Handle_SendsTheConfirmation_AndMarksTheMessageAsProcessed()
		{
			var message = Confirmation("Ana López");
			Due(message);

			await Handler().Handle(new ProcessOutboxCommand());

			await _notifications.Received(1).SendConfirmationAppointment(Arg.Is<ConfirmedAppointmentDTO>(d =>
				d.Patient == "Ana López" && d.Patient_Email == "p@example.com" && d.Doctor == "Carlos Pérez"));
			Assert.Equal(_clock.GetUtcNow().UtcDateTime, message.ProcessedAtUtc);
			await _unitOfWork.Received(1).Commit();
		}

		[Fact]
		public async Task Handle_TheEmailFails_KeepsTheMessageForALaterRetry_AndDoesNotThrow()
		{
			var message = Confirmation("Ana López");
			Due(message);
			_notifications.SendConfirmationAppointment(Arg.Any<ConfirmedAppointmentDTO>())
				.Returns(Task.FromException(new InvalidOperationException("SMTP down")));

			await Handler().Handle(new ProcessOutboxCommand());

			Assert.Null(message.ProcessedAtUtc);
			Assert.Equal(1, message.Attempts);
			Assert.Equal("SMTP down", message.LastError);
			Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddMinutes(1), message.NextAttemptAtUtc);
			await _unitOfWork.Received(1).Commit();
		}

		[Fact]
		public async Task Handle_OneMessageFails_TheOthersAreStillDelivered_EachSavedOnItsOwn()
		{
			var failing = Confirmation("Fails");
			var working = Confirmation("Works");
			Due(failing, working);
			_notifications.SendConfirmationAppointment(Arg.Is<ConfirmedAppointmentDTO>(d => d.Patient == "Fails"))
				.Returns(Task.FromException(new InvalidOperationException("SMTP down")));

			await Handler().Handle(new ProcessOutboxCommand());

			Assert.Null(failing.ProcessedAtUtc);
			Assert.NotNull(working.ProcessedAtUtc);
			await _unitOfWork.Received(2).Commit();
		}

		[Fact]
		public async Task Handle_UnknownMessageType_IsMarkedAsFailed()
		{
			var message = new OutboxMessage("SomethingElse", "{}", _clock.GetUtcNow().UtcDateTime);
			Due(message);

			await Handler().Handle(new ProcessOutboxCommand());

			Assert.Null(message.ProcessedAtUtc);
			Assert.Contains("SomethingElse", message.LastError);
		}

		[Fact]
		public async Task Handle_AskForAtMostOneBatch_OfDueMessages()
		{
			Due();

			await Handler().Handle(new ProcessOutboxCommand());

			await _outbox.Received(1).GetDue(_clock.GetUtcNow().UtcDateTime, ProcessOutboxHandler.BatchSize);
		}
	}
}
