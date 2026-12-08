using AppuntaMed.Domain.Enums;
using AppuntaMed.Persistence.Seeding;
using AppuntaMed.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Json;

namespace AppuntaMed.Tests.Integration
{
	/// <summary>The Idempotency-Key header on POST /api/appointments: a retry gets the original appointment instead of an error or a second one.</summary>
	[Collection(ApiCollection.Name)]
	[Trait("Category", "Integration")]
	public sealed class IdempotencyApiTests(ApiFactory factory) : IntegrationTestBase(factory)
	{
		private const HttpStatusCode Unprocessable = (HttpStatusCode)422;

		private Task<HttpResponseMessage> BookWithKeyAsync(TestUser user, string? key, Guid patientId, Guid doctorId, Guid roomId,
			DateTime start, DateTime end)
		{
			var request = new HttpRequestMessage(HttpMethod.Post, "/api/appointments")
			{
				Content = JsonContent.Create(new { patientId, doctorId, consultingRoomId = roomId, start, end }, options: Json)
			};

			if (key is not null)
				request.Headers.TryAddWithoutValidation("Idempotency-Key", key);

			return ClientFor(user).SendAsync(request);
		}

		private static string NewKey() => Guid.NewGuid().ToString();

		private async Task<Guid> IdOf(HttpResponseMessage response)
		{
			Assert.Equal(HttpStatusCode.Created, response.StatusCode);
			return (await JsonOf(response)).GetProperty("id").GetGuid();
		}

		private Task<int> ScheduledAt(Guid doctorId, DateTime start) =>
			InDb(db => db.Appointments.CountAsync(a =>
				a.DoctorId == doctorId && a.TimeInterval.Start == start && a.Status == AppointmentStatus.Scheduled));

		private Task<int> ConfirmationsOf(Guid appointmentId) =>
			InDb(db => db.OutboxMessages.CountAsync(m => m.Payload.Contains(appointmentId.ToString())));

		[Fact]
		public async Task SameKeyTwice_ReturnsTheSameAppointment_AndCreatesOnlyOne()
		{
			var slot = TestSlots.Next();
			var key = NewKey();

			var first = await BookWithKeyAsync(TestUser.Ana, key, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot.Start, slot.End);
			var second = await BookWithKeyAsync(TestUser.Ana, key, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot.Start, slot.End);

			var id = await IdOf(first);
			Assert.Equal(id, await IdOf(second));
			Assert.EndsWith($"/api/appointments/{id}", second.Headers.Location!.AbsolutePath, StringComparison.OrdinalIgnoreCase);
			Assert.Equal(1, await ScheduledAt(DemoData.DrCarlosId, slot.Start));
			Assert.Equal(1, await ConfirmationsOf(id)); // the retry does not queue a second email
		}

		[Fact]
		public async Task WithoutAKey_TheSameRequestTwice_IsAClash()
		{
			var slot = TestSlots.Next();

			await IdOf(await BookWithKeyAsync(TestUser.Ana, null, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot.Start, slot.End));
			var second = await BookWithKeyAsync(TestUser.Ana, null, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot.Start, slot.End);

			await AssertProblem(second, HttpStatusCode.BadRequest);
		}

		[Fact]
		public async Task SameKeyWithAnotherRequest_Returns422_AndCreatesNothing()
		{
			var slot = TestSlots.Next();
			var other = TestSlots.Next();
			var key = NewKey();
			await IdOf(await BookWithKeyAsync(TestUser.Ana, key, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot.Start, slot.End));

			var response = await BookWithKeyAsync(TestUser.Ana, key, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, other.Start, other.End);

			await AssertProblem(response, Unprocessable);
			Assert.Equal(0, await ScheduledAt(DemoData.DrCarlosId, other.Start));
		}

		[Fact]
		public async Task SameKeyFromAnotherUser_IsIndependent()
		{
			var slot = TestSlots.Next();
			var other = TestSlots.Next();
			var key = NewKey();

			var ana = await IdOf(await BookWithKeyAsync(TestUser.Ana, key, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot.Start, slot.End));
			var admin = await IdOf(await BookWithKeyAsync(TestUser.Admin, key, DemoData.BetoPatientId, DemoData.DrLauraId, DemoData.Room101Id, other.Start, other.End));

			Assert.NotEqual(ana, admin);
		}

		[Fact]
		public async Task FiveRequestsWithTheSameKeyAtTheSameTime_AllGetTheSameAppointment()
		{
			var slot = TestSlots.Next();
			var key = NewKey();

			var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
				BookWithKeyAsync(TestUser.Ana, key, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot.Start, slot.End)));

			var ids = new List<Guid>();
			foreach (var response in responses)
				ids.Add(await IdOf(response));

			Assert.Single(ids.Distinct());
			Assert.Equal(1, await ScheduledAt(DemoData.DrCarlosId, slot.Start));
			Assert.Equal(1, await ConfirmationsOf(ids[0]));
		}

		[Fact]
		public async Task AFailedRequest_DoesNotConsumeTheKey_SoTheRetryCanSucceed()
		{
			var slot = TestSlots.Next();
			var key = NewKey();
			var blocker = await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot);

			var clash = await BookWithKeyAsync(TestUser.Admin, key, DemoData.BetoPatientId, DemoData.DrCarlosId, DemoData.Room101Id, slot.Start, slot.End);
			await AssertProblem(clash, HttpStatusCode.BadRequest);

			Assert.Equal(HttpStatusCode.OK, (await ClientFor(TestUser.Ana).PostAsync($"/api/appointments/{blocker}/cancel", null)).StatusCode);
			var retry = await BookWithKeyAsync(TestUser.Admin, key, DemoData.BetoPatientId, DemoData.DrCarlosId, DemoData.Room101Id, slot.Start, slot.End);

			await IdOf(retry);
		}

		[Fact]
		public async Task AKeyLongerThanTheMaximum_Returns400()
		{
			var slot = TestSlots.Next();

			var response = await BookWithKeyAsync(TestUser.Ana, new string('k', 101), DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot.Start, slot.End);

			await AssertProblem(response, HttpStatusCode.BadRequest);
			Assert.Equal(0, await ScheduledAt(DemoData.DrCarlosId, slot.Start));
		}
	}
}
