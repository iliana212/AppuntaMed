using AppuntaMed.Application.Interfaces.DataStore;
using AppuntaMed.Application.Interfaces.Notifications;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.Outbox;
using AppuntaMed.Application.UseCases.Outbox.ProcessOutbox;
using AppuntaMed.Tests.Utilities;
using NSubstitute;
using System.Diagnostics;
using System.Text.Json;

namespace AppuntaMed.Tests.Application.UseCases.Outbox
{
	public class OutboxTelemetryTests
	{
		private readonly IOutboxRepository _outbox = Substitute.For<IOutboxRepository>();
		private readonly INotificationService _notifications = Substitute.For<INotificationService>();
		private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero));

		private OutboxMessage Confirmation(string patient)
		{
			var dto = new ConfirmedAppointmentDTO(Guid.NewGuid(), patient, "p@example.com", "Carlos Pérez", "Room A", _clock.GetUtcNow().UtcDateTime.AddDays(1));
			return new OutboxMessage(OutboxMessageTypes.AppointmentConfirmation, JsonSerializer.Serialize(dto), _clock.GetUtcNow().UtcDateTime);
		}

		private Task Run(params OutboxMessage[] due)
		{
			_outbox.WillClaim(due);
			return new ProcessOutboxHandler(_outbox, Substitute.For<IUnitOfWork>(), _notifications, _clock).Handle(new ProcessOutboxCommand());
		}

		private static Activity SpanOf(ActivityCapture capture, OutboxMessage message) =>
			Assert.Single(capture.Stopped, a => a.GetTagItem("outbox.message_id") is Guid id && id == message.Id);

		[Fact]
		public async Task ADeliveredMessage_HasItsOwnSpan_WithoutAnError()
		{
			using var capture = new ActivityCapture();
			var message = Confirmation("Works");

			await Run(message);

			var span = SpanOf(capture, message);
			Assert.Equal("appuntamed.outbox.deliver", span.OperationName);
			Assert.Equal(OutboxMessageTypes.AppointmentConfirmation, span.GetTagItem("outbox.type"));
			Assert.Equal(1, span.GetTagItem("outbox.attempt"));
			Assert.Equal(ActivityStatusCode.Unset, span.Status);
		}

		[Fact]
		public async Task AFailedMessage_HasASpanWithAnError_AndTheExceptionTypeButNotItsText()
		{
			using var capture = new ActivityCapture();
			var message = Confirmation("Fails");
			_notifications.SendConfirmationAppointment(Arg.Any<ConfirmedAppointmentDTO>())
				.Returns(Task.FromException(new InvalidOperationException("550 mailbox ana@example.com does not exist")));

			await Run(message);

			var span = SpanOf(capture, message);
			Assert.Equal(ActivityStatusCode.Error, span.Status);
			Assert.Equal(typeof(InvalidOperationException).FullName, span.GetTagItem("exception.type"));
			Assert.Equal(false, span.GetTagItem("outbox.dead"));
			Assert.DoesNotContain(span.Tags, t => (t.Value ?? "").Contains("ana@example.com"));
			Assert.True(string.IsNullOrEmpty(span.StatusDescription));
		}

		[Fact]
		public async Task EachMessageGetsItsOwnSpan()
		{
			using var capture = new ActivityCapture();
			var first = Confirmation("A");
			var second = Confirmation("B");

			await Run(first, second);

			Assert.NotEqual(SpanOf(capture, first).SpanId, SpanOf(capture, second).SpanId);
		}

		[Fact]
		public async Task TheLastAttempt_IsMarkedAsDeadInItsSpan()
		{
			using var capture = new ActivityCapture();
			var message = Confirmation("Fails");

			for (var i = 0; i < OutboxMessage.MaxAttempts - 1; i++)
				message.MarkFailed(_clock.GetUtcNow().UtcDateTime, "earlier failure");
			
			_notifications.SendConfirmationAppointment(Arg.Any<ConfirmedAppointmentDTO>())
				.Returns(Task.FromException(new InvalidOperationException("nope")));

			await Run(message);

			Assert.Equal(true, SpanOf(capture, message).GetTagItem("outbox.dead"));
		}
	}
}
