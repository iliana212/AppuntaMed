using AppuntaMed.Application.Outbox;
using AppuntaMed.Domain.Enums;
using AppuntaMed.Persistence.Seeding;
using AppuntaMed.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text;

namespace AppuntaMed.Tests.Integration
{
	/// <summary>
	/// What a booking checks before saving (the three things exist, no clashes), what happens when several people
	/// book at the same time, the confirmation email through the outbox, and the UTC dates.
	/// Each test uses its own slot (TestSlots), like the rest of the integration tests.
	/// </summary>
	[Collection(ApiCollection.Name)]
	[Trait("Category", "Integration")]
	public sealed class AppointmentBookingRulesTests(ApiFactory factory) : IntegrationTestBase(factory)
	{
		private Task<int> ScheduledAt(Guid doctorId, DateTime start) =>
			InDb(db => db.Appointments.CountAsync(a =>
				a.DoctorId == doctorId && a.TimeInterval.Start == start && a.Status == AppointmentStatus.Scheduled));

		private Task<OutboxMessage> OutboxOf(Guid appointmentId) =>
			InDb(db => db.OutboxMessages.Where(m => m.Payload.Contains(appointmentId.ToString())).SingleAsync());

		// ------------------------------------------------------------ doctor, patient and room must exist

		[Fact]
		public async Task Create_UnknownDoctor_Returns404_AndStoresNothing()
		{
			var slot = TestSlots.Next();

			var response = await BookAsync(TestUser.Admin, DemoData.AnaPatientId, Guid.NewGuid(), DemoData.Room102Id, slot.Start, slot.End);

			var problem = await AssertProblem(response, HttpStatusCode.NotFound);
			Assert.Contains("Doctor", problem.GetProperty("detail").GetString());
		}

		[Fact]
		public async Task Create_UnknownPatient_Returns404_AndStoresNothing()
		{
			var slot = TestSlots.Next();

			var response = await BookAsync(TestUser.Admin, Guid.NewGuid(), DemoData.DrCarlosId, DemoData.Room102Id, slot.Start, slot.End);

			var problem = await AssertProblem(response, HttpStatusCode.NotFound);
			Assert.Contains("Patient", problem.GetProperty("detail").GetString());
			Assert.Null(await AppointmentIdAt(DemoData.DrCarlosId, slot.Start));
		}

		[Fact]
		public async Task Create_UnknownConsultingRoom_Returns404_AndStoresNothing()
		{
			var slot = TestSlots.Next();

			var response = await BookAsync(TestUser.Admin, DemoData.AnaPatientId, DemoData.DrCarlosId, Guid.NewGuid(), slot.Start, slot.End);

			var problem = await AssertProblem(response, HttpStatusCode.NotFound);
			Assert.Contains("Consulting room", problem.GetProperty("detail").GetString());
			Assert.Null(await AppointmentIdAt(DemoData.DrCarlosId, slot.Start));
		}

		// ------------------------------------------------------------ clashes

		[Fact]
		public async Task Create_ConsultingRoomAlreadyBooked_ByAnotherDoctorAndPatient_Returns400()
		{
			var slot = TestSlots.Next(minutes: 60);
			await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot);

			var response = await BookAsync(TestUser.Admin, DemoData.BetoPatientId, DemoData.DrLauraId, DemoData.Room102Id,
				slot.Start.AddMinutes(30), slot.End.AddMinutes(30));

			var problem = await AssertProblem(response, HttpStatusCode.BadRequest);
			Assert.Contains(ErrorsOf(problem), e => e.Contains("consulting room"));
			Assert.Null(await AppointmentIdAt(DemoData.DrLauraId, slot.Start.AddMinutes(30)));
		}

		[Fact]
		public async Task Create_PatientAlreadyHasAnAppointmentAtThatTime_WithAnotherDoctorAndRoom_Returns400()
		{
			var slot = TestSlots.Next(minutes: 60);
			await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot);

			var response = await BookAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrLauraId, DemoData.DentalOfficeAId,
				slot.Start.AddMinutes(30), slot.End.AddMinutes(30));

			var problem = await AssertProblem(response, HttpStatusCode.BadRequest);
			Assert.Contains(ErrorsOf(problem), e => e.Contains("patient"));
			Assert.Null(await AppointmentIdAt(DemoData.DrLauraId, slot.Start.AddMinutes(30)));
		}

		[Fact]
		public async Task Create_SameRoomRightAfterTheOtherAppointmentEnds_IsAllowed()
		{
			var slot = TestSlots.Next(minutes: 60);
			await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot);

			var response = await BookAsync(TestUser.Admin, DemoData.BetoPatientId, DemoData.DrLauraId, DemoData.Room102Id,
				slot.End, slot.End.AddMinutes(30));

			Assert.Equal(HttpStatusCode.Created, response.StatusCode);
		}

		[Fact]
		public async Task Create_ARoomAndAPatientFreedByACancellation_CanBeBookedAgain()
		{
			var slot = TestSlots.Next();
			var id = await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot);
			Assert.Equal(HttpStatusCode.OK, (await ClientFor(TestUser.Ana).PostAsync($"/api/appointments/{id}/cancel", null)).StatusCode);

			var response = await BookAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrLauraId, DemoData.Room102Id, slot.Start, slot.End);

			Assert.Equal(HttpStatusCode.Created, response.StatusCode);
		}

		// ------------------------------------------------------------ the same slot booked at the same time

		/// <summary>Sends all the bookings at once and returns the responses.</summary>
		private async Task<HttpResponseMessage[]> BookAtTheSameTime((DateTime Start, DateTime End) slot,
			params (Guid Patient, Guid Doctor, Guid Room)[] attempts)
		{
			return await Task.WhenAll(attempts.Select(a =>
				BookAsync(TestUser.Admin, a.Patient, a.Doctor, a.Room, slot.Start, slot.End)));
		}

		private static void AssertOnlyOneWon(HttpResponseMessage[] responses)
		{
			Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
			Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created),
				r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
		}

		[Fact]
		public async Task Create_FiveAtTheSameTime_ForTheSameDoctor_OnlyOneIsSaved()
		{
			var slot = TestSlots.Next();

			var responses = await BookAtTheSameTime(slot,
				(DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room101Id),
				(DemoData.BetoPatientId, DemoData.DrCarlosId, DemoData.Room102Id),
				(DemoData.CarmenPatientId, DemoData.DrCarlosId, DemoData.DentalOfficeAId),
				(DemoData.DiegoPatientId, DemoData.DrCarlosId, DemoData.Room101Id),
				(DemoData.ElenaPatientId, DemoData.DrCarlosId, DemoData.Room102Id));

			AssertOnlyOneWon(responses);
			Assert.Equal(1, await ScheduledAt(DemoData.DrCarlosId, slot.Start));
		}

		[Fact]
		public async Task Create_FiveAtTheSameTime_ForTheSameRoom_OnlyOneIsSaved()
		{
			var slot = TestSlots.Next();

			var responses = await BookAtTheSameTime(slot,
				(DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room101Id),
				(DemoData.BetoPatientId, DemoData.DrLauraId, DemoData.Room101Id),
				(DemoData.CarmenPatientId, DemoData.DrMiguelId, DemoData.Room101Id),
				(DemoData.DiegoPatientId, DemoData.DrPatriciaId, DemoData.Room101Id),
				(DemoData.ElenaPatientId, DemoData.DrJorgeId, DemoData.Room101Id));

			AssertOnlyOneWon(responses);

			var saved = await InDb(db => db.Appointments.CountAsync(a =>
				a.ConsultingRoomId == DemoData.Room101Id && a.TimeInterval.Start == slot.Start && a.Status == AppointmentStatus.Scheduled));
			Assert.Equal(1, saved);
		}

		[Fact]
		public async Task Create_ThreeAtTheSameTime_ForTheSamePatient_OnlyOneIsSaved()
		{
			var slot = TestSlots.Next();

			var responses = await BookAtTheSameTime(slot,
				(DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room101Id),
				(DemoData.AnaPatientId, DemoData.DrLauraId, DemoData.Room102Id),
				(DemoData.AnaPatientId, DemoData.DrMiguelId, DemoData.DentalOfficeAId));

			AssertOnlyOneWon(responses);

			var saved = await InDb(db => db.Appointments.CountAsync(a =>
				a.PatientId == DemoData.AnaPatientId && a.TimeInterval.Start == slot.Start && a.Status == AppointmentStatus.Scheduled));
			Assert.Equal(1, saved);
		}

		[Fact]
		public async Task Create_AtTheSameTime_ButWithNothingInCommon_AllAreSaved()
		{
			var slot = TestSlots.Next();

			var responses = await BookAtTheSameTime(slot,
				(DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room101Id),
				(DemoData.BetoPatientId, DemoData.DrLauraId, DemoData.Room102Id),
				(DemoData.CarmenPatientId, DemoData.DrMiguelId, DemoData.DentalOfficeAId));

			Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
		}

		// ------------------------------------------------------------ the confirmation email goes through the outbox

		[Fact]
		public async Task Create_SavesTheConfirmationInTheOutbox_AndDoesNotSendItDuringTheRequest()
		{
			var slot = TestSlots.Next();

			var id = await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot);

			var message = await OutboxOf(id);
			Assert.Equal(OutboxMessageTypes.AppointmentConfirmation, message.Type);
			Assert.Null(message.ProcessedAtUtc);
			Assert.DoesNotContain(Factory.Notifications.Confirmations, c => c.AppoitmentDate == slot.Start);

			await Factory.ProcessOutboxAsync();

			Assert.Single(Factory.Notifications.Confirmations, c => c.AppoitmentDate == slot.Start);
			Assert.NotNull((await OutboxOf(id)).ProcessedAtUtc);
		}

		[Fact]
		public async Task Create_WhenTheEmailCannotBeSent_StillReturns201_AndTheEmailIsRetriedLater()
		{
			var slot = TestSlots.Next();
			Guid id;

			Factory.Notifications.FailConfirmations = true;
			try
			{
				id = await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot);
				await Factory.ProcessOutboxAsync();
			}
			finally
			{
				Factory.Notifications.FailConfirmations = false;
			}

			// The appointment exists even though the email failed, and the failure is recorded.
			Assert.Equal(AppointmentStatus.Scheduled, await StatusOf(id));
			Assert.DoesNotContain(Factory.Notifications.Confirmations, c => c.AppoitmentDate == slot.Start);

			var failed = await OutboxOf(id);
			Assert.Null(failed.ProcessedAtUtc);
			Assert.Equal(1, failed.Attempts);
			Assert.Contains("SMTP", failed.LastError);
			Assert.True(failed.NextAttemptAtUtc > DateTime.UtcNow);

			// The SMTP server is back and the time of the retry arrives.
			var past = DateTime.UtcNow.AddMinutes(-1);
			await InDb(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE OutboxMessages SET NextAttemptAtUtc = {past} WHERE ProcessedAtUtc IS NULL"));
			await Factory.ProcessOutboxAsync();

			Assert.Single(Factory.Notifications.Confirmations, c => c.AppoitmentDate == slot.Start);
			Assert.NotNull((await OutboxOf(id)).ProcessedAtUtc);
		}

		[Fact]
		public async Task Create_ThatFails_LeavesNothingInTheOutbox()
		{
			var slot = TestSlots.Next(minutes: 60);
			await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot);
			var before = await InDb(db => db.OutboxMessages.CountAsync());

			var response = await BookAsync(TestUser.Admin, DemoData.BetoPatientId, DemoData.DrCarlosId, DemoData.Room101Id,
				slot.Start.AddMinutes(30), slot.End.AddMinutes(30));

			await AssertProblem(response, HttpStatusCode.BadRequest);
			Assert.Equal(before, await InDb(db => db.OutboxMessages.CountAsync()));
		}

		// ------------------------------------------------------------ dates are UTC

		[Fact]
		public async Task Create_TheStoredDatesComeBackMarkedAsUtc()
		{
			var slot = TestSlots.Next();
			var id = await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot);

			var stored = await InDb(db => db.Appointments.AsNoTracking().SingleAsync(a => a.Id == id));

			Assert.Equal(DateTimeKind.Utc, stored.TimeInterval.Start.Kind);
			Assert.Equal(DateTimeKind.Utc, stored.TimeInterval.End.Kind);
			Assert.Equal(slot.Start, stored.TimeInterval.Start);
			Assert.Equal(slot.End, stored.TimeInterval.End);
		}

		[Fact]
		public async Task Create_DatesSentWithoutZ_AreStoredAsTheSameUtcInstant()
		{
			var slot = TestSlots.Next();

			var response = await BookAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id,
				DateTime.SpecifyKind(slot.Start, DateTimeKind.Unspecified), DateTime.SpecifyKind(slot.End, DateTimeKind.Unspecified));

			Assert.Equal(HttpStatusCode.Created, response.StatusCode);
			var stored = await InDb(db => db.Appointments.AsNoTracking().SingleAsync(a => a.DoctorId == DemoData.DrCarlosId && a.TimeInterval.Start == slot.Start));
			Assert.Equal(DateTimeKind.Utc, stored.TimeInterval.Start.Kind);
		}

		[Fact]
		public async Task Create_DatesSentWithAnOffset_AreStoredAsTheEquivalentUtcInstant()
		{
			var slot = TestSlots.Next();
			var body = $$"""
				{"patientId":"{{DemoData.AnaPatientId}}","doctorId":"{{DemoData.DrCarlosId}}","consultingRoomId":"{{DemoData.Room102Id}}",
				 "start":"{{TestSlots.Query(slot.Start.AddHours(2))}}+02:00","end":"{{TestSlots.Query(slot.End.AddHours(2))}}+02:00"}
				""";

			var response = await ClientFor(TestUser.Ana).PostAsync("/api/appointments", new StringContent(body, Encoding.UTF8, "application/json"));

			Assert.Equal(HttpStatusCode.Created, response.StatusCode);
			var stored = await InDb(db => db.Appointments.AsNoTracking().SingleAsync(a => a.DoctorId == DemoData.DrCarlosId && a.TimeInterval.Start == slot.Start));
			Assert.Equal(slot.End, stored.TimeInterval.End);
			Assert.Equal(DateTimeKind.Utc, stored.TimeInterval.Start.Kind);			
		}
	}
}
