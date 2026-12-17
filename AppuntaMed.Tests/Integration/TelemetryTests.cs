using AppuntaMed.Persistence.Seeding;
using AppuntaMed.Tests.Integration.Infrastructure;
using AppuntaMed.Tests.Utilities;

namespace AppuntaMed.Tests.Integration
{
	/// <summary>The spans of a real booking: the wait for the locks is a child of the booking, in the same trace.</summary>
	[Collection(ApiCollection.Name)]
	[Trait("Category", "Integration")]
	public sealed class TelemetryTests(ApiFactory factory) : IntegrationTestBase(factory)
	{
		[Fact]
		public async Task ABooking_ProducesABookingSpan_WithTheLockWaitInsideIt()
		{
			using var capture = new ActivityCapture();
			var slot = TestSlots.Next();

			var id = await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot);

			var booking = Assert.Single(capture.Stopped, a => a.GetTagItem("appointment.id") is Guid g && g == id);
			Assert.Equal("appuntamed.appointments.create", booking.OperationName);

			var locks = Assert.Single(capture.Stopped, a =>
				a.OperationName == "appuntamed.locks.acquire" && a.ParentSpanId == booking.SpanId);
			Assert.Equal(booking.TraceId, locks.TraceId);
			Assert.Equal(3, locks.GetTagItem("locks.count")); // doctor, room and patient
		}
	}
}
