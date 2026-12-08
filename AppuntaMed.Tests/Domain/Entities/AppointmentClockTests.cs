using AppuntaMed.Domain.Entities;
using AppuntaMed.Domain.Exceptions;
using AppuntaMed.Domain.ValueObjects;
using AppuntaMed.Tests.Utilities;

namespace AppuntaMed.Tests.Domain.Entities
{
	public class AppointmentClockTests
	{
		private static readonly DateTimeOffset Now = new(2030, 1, 15, 12, 0, 0, TimeSpan.Zero);

		private static Appointment NewAppointment(DateTime start, TimeProvider clock) =>
			new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new TimeInterval(start, start.AddHours(1)), clock);

		[Fact]
		public void Constructor_StartBeforeTheClock_ThrowsBusinessRuleException()
		{
			var clock = new FixedTimeProvider(Now);

			Assert.Throws<BusinessRuleException>(() => NewAppointment(Now.UtcDateTime.AddMinutes(-1), clock));
		}

		[Fact]
		public void Constructor_StartAfterTheClock_IsAccepted_EvenIfTheRealDateIsLater()
		{
			var clock = new FixedTimeProvider(Now);

			var appointment = NewAppointment(Now.UtcDateTime.AddMinutes(1), clock);

			Assert.Equal(Now.UtcDateTime.AddMinutes(1), appointment.TimeInterval.Start);
		}

		[Fact]
		public void Constructor_FollowsTheClockWhenItAdvances()
		{
			var clock = new FixedTimeProvider(Now);
			var start = Now.UtcDateTime.AddHours(1);
			clock.Advance(TimeSpan.FromHours(2));

			Assert.Throws<BusinessRuleException>(() => NewAppointment(start, clock));
		}
	}
}
