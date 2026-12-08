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
