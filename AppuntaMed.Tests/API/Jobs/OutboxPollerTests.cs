using AppuntaMed.API.Jobs;
using AppuntaMed.API.Observability;
using AppuntaMed.Application.Interfaces.Repositories;
using AppuntaMed.Application.UseCases.Outbox.ProcessOutbox;
using AppuntaMed.Application.Utilities.Mediator;
using AppuntaMed.Tests.Utilities;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenTelemetry;
using System.Diagnostics;

namespace AppuntaMed.Tests.API.Jobs
{
	public class OutboxPollerTests
	{
		private const string RunSpan = "appuntamed.outbox.run";

		private readonly IOutboxRepository _outbox = Substitute.For<IOutboxRepository>();
		private readonly IMediator _mediator = Substitute.For<IMediator>();
		private readonly ListLogger<OutboxPoller> _logger = new();
		private readonly FakeMeterFactory _meters = new();
		private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero));

		private OutboxPoller Poller() => new(_outbox, _mediator, new AppMetrics(_meters), _logger, _clock);

		private void NothingDue() => _outbox.HasDue(Arg.Any<DateTime>()).Returns(Task.FromResult(false));

		private void SomethingDue(ProcessOutboxResult? result = null)
		{
			_outbox.HasDue(Arg.Any<DateTime>()).Returns(Task.FromResult(true));
			_mediator.Send(Arg.Any<ProcessOutboxCommand>()).Returns(Task.FromResult(result ?? new ProcessOutboxResult()));
		}

		// ------------------------------------------------------------ nothing to do: no work, no noise

		[Fact]
		public async Task NothingDue_DoesNotProcessAnything()
		{
			NothingDue();

			await Poller().PollAsync();

			Assert.Empty(_mediator.ReceivedCalls());
		}

		[Fact]
		public async Task NothingDue_LeavesNoSpanBehind()
		{
			using var capture = new ActivityCapture();
			NothingDue();

			await Poller().PollAsync();

			Assert.DoesNotContain(capture.Stopped, a => a.OperationName == RunSpan);
		}

		[Fact]
		public async Task TheCheckRunsWithInstrumentationSuppressed_AndItIsRestoredAfterwards()
		{
			var suppressedDuringTheCheck = false;
			_outbox.HasDue(Arg.Any<DateTime>()).Returns(_ =>
			{
				suppressedDuringTheCheck = Sdk.SuppressInstrumentation;
				return Task.FromResult(false);
			});

			await Poller().PollAsync();

			Assert.True(suppressedDuringTheCheck);
			Assert.False(Sdk.SuppressInstrumentation);
		}

		[Fact]
		public async Task TheCheckUsesTheClockOfTheApplication()
		{
			NothingDue();

			await Poller().PollAsync();

			await _outbox.Received(1).HasDue(_clock.GetUtcNow().UtcDateTime);
		}

		// ------------------------------------------------------------ something to deliver

		[Fact]
		public async Task SomethingDue_ProcessesIt_InsideOneRunSpan_WithInstrumentationOn()
		{
			using var capture = new ActivityCapture();
			string? activityDuringProcessing = null;
			var suppressedDuringProcessing = true;
			_outbox.HasDue(Arg.Any<DateTime>()).Returns(Task.FromResult(true));
			_mediator.Send(Arg.Any<ProcessOutboxCommand>()).Returns(_ =>
			{
				activityDuringProcessing = Activity.Current?.OperationName;
				suppressedDuringProcessing = Sdk.SuppressInstrumentation;
				return Task.FromResult(new ProcessOutboxResult { Delivered = 2 });
			});

			await Poller().PollAsync();

			Assert.Equal(RunSpan, activityDuringProcessing);
			Assert.False(suppressedDuringProcessing);
			var span = Assert.Single(capture.Stopped, a => a.OperationName == RunSpan);
			Assert.Equal(2, span.GetTagItem("outbox.delivered"));
			Assert.Equal(0, span.GetTagItem("outbox.failed"));
		}

		[Fact]
		public async Task IfTheCheckFails_TheErrorReachesTheJob_AndNothingIsProcessed()
		{
			_outbox.HasDue(Arg.Any<DateTime>()).Throws(new InvalidOperationException("database is down"));

			await Assert.ThrowsAsync<InvalidOperationException>(() => Poller().PollAsync());

			Assert.Empty(_mediator.ReceivedCalls());
		}

		// ------------------------------------------------------------ what is reported

		[Fact]
		public async Task Delivered_AreLoggedAsInformation()
		{
			SomethingDue(new ProcessOutboxResult { Delivered = 3 });

			await Poller().PollAsync();

			var entry = Assert.Single(_logger.Entries);
			Assert.Equal(LogLevel.Information, entry.Level);
			Assert.Contains("3 message(s) delivered", entry.Message);
		}

		[Fact]
		public async Task AFailureThatWillBeRetried_IsLoggedAsAWarning_WithTheIdAndWithoutAnythingPersonal()
		{
			var failure = new OutboxFailure(Guid.NewGuid(), "AppointmentConfirmation", 2, IsDead: false, Error: "SMTP down");
			var result = new ProcessOutboxResult();
			result.Failures.Add(failure);
			SomethingDue(result);

			await Poller().PollAsync();

			var entry = Assert.Single(_logger.Entries);
			Assert.Equal(LogLevel.Warning, entry.Level);
			Assert.Contains(failure.MessageId.ToString(), entry.Message);
			Assert.Contains("attempt 2", entry.Message);
			Assert.Contains("will be retried", entry.Message);
		}

		[Fact]
		public async Task ADeadMessage_IsLoggedAsAnError()
		{
			var failure = new OutboxFailure(Guid.NewGuid(), "AppointmentConfirmation", 5, IsDead: true, Error: "mailbox does not exist");
			var result = new ProcessOutboxResult();
			result.Failures.Add(failure);
			SomethingDue(result);

			await Poller().PollAsync();

			var entry = Assert.Single(_logger.Entries);
			Assert.Equal(LogLevel.Error, entry.Level);
			Assert.Contains("dead after 5 attempts", entry.Message);
		}

		[Fact]
		public async Task NothingDue_LogsNothing()
		{
			NothingDue();

			await Poller().PollAsync();

			Assert.Empty(_logger.Entries);
		}
	}
}
