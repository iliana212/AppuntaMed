using AppuntaMed.Application.UseCases.Appointments.Commands.CreateAppointment;
using AppuntaMed.Tests.Utilities;

namespace AppuntaMed.Tests.Application.UseCases.Appointments
{
	public class CreateAppointmentValidatorTests
	{
		private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero));

		private CreateAppointmentCommand Command(DateTime start, DateTime end) => new()
		{
			PatientId = Guid.NewGuid(),
			DoctorId = Guid.NewGuid(),
			ConsultingRoomId = Guid.NewGuid(),
			Start = start,
			End = end
		};

		private DateTime Now => _clock.GetUtcNow().UtcDateTime;

		private CreateAppointmentCommand WithKey(string? key)
		{
			var command = Command(Now.AddHours(1), Now.AddHours(2));
			command.IdempotencyKey = key;
			return command;
		}

		[Fact]
		public void Validate_WithoutAKey_IsValid()
		{
			Assert.True(new CreateAppointmentValidator(_clock).Validate(WithKey(null)).IsValid);
		}

		[Fact]
		public void Validate_WithAReasonableKey_IsValid()
		{
			Assert.True(new CreateAppointmentValidator(_clock).Validate(WithKey(Guid.NewGuid().ToString())).IsValid);
		}

		[Theory]
		[InlineData("")]
		[InlineData("   ")]
		public void Validate_AnEmptyKey_IsInvalid(string key)
		{
			var result = new CreateAppointmentValidator(_clock).Validate(WithKey(key));

			Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("Idempotency-Key"));
		}

		[Fact]
		public void Validate_AKeyOfExactlyTheMaximumLength_IsValid()
		{
			Assert.True(new CreateAppointmentValidator(_clock).Validate(WithKey(new string('k', 100))).IsValid);
		}

		[Fact]
		public void Validate_AKeyLongerThanTheMaximum_IsInvalid()
		{
			var result = new CreateAppointmentValidator(_clock).Validate(WithKey(new string('k', 101)));

			Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("longer than"));
		}

		[Fact]
		public void Validate_FutureAppointment_IsValid()
		{
			var result = new CreateAppointmentValidator(_clock).Validate(Command(Now.AddHours(1), Now.AddHours(2)));

			Assert.True(result.IsValid);
		}

		[Fact]
		public void Validate_StartInThePast_IsInvalid()
		{
			var result = new CreateAppointmentValidator(_clock).Validate(Command(Now.AddHours(-1), Now.AddHours(1)));

			Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("past"));
		}

		[Fact]
		public void Validate_StartEqualToEnd_IsInvalid()
		{
			var start = Now.AddHours(1);

			var result = new CreateAppointmentValidator(_clock).Validate(Command(start, start));

			Assert.False(result.IsValid);
		}

		[Fact]
		public void Validate_EndBeforeStart_IsInvalid()
		{
			var result = new CreateAppointmentValidator(_clock).Validate(Command(Now.AddHours(2), Now.AddHours(1)));

			Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("greater than End"));
		}

		[Fact]
		public void Validate_UsesTheClockAtTheMomentOfValidating()
		{
			var validator = new CreateAppointmentValidator(_clock);
			var command = Command(Now.AddHours(1), Now.AddHours(2));
			Assert.True(validator.Validate(command).IsValid);

			_clock.Advance(TimeSpan.FromHours(3));

			Assert.False(validator.Validate(command).IsValid);
		}

		[Fact]
		public void Validate_DatesWithoutKind_AreComparedAsUtc()
		{
			var start = DateTime.SpecifyKind(Now.AddHours(1), DateTimeKind.Unspecified);
			var end = DateTime.SpecifyKind(Now.AddHours(2), DateTimeKind.Unspecified);

			var result = new CreateAppointmentValidator(_clock).Validate(Command(start, end));

			Assert.True(result.IsValid);
		}
	}
}
