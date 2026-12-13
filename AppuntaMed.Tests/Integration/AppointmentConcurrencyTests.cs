using AppuntaMed.Application.Exceptions;
using AppuntaMed.Domain.Enums;
using AppuntaMed.Persistence;
using AppuntaMed.Persistence.Seeding;
using AppuntaMed.Persistence.UnitOfWork;
using AppuntaMed.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;

namespace AppuntaMed.Tests.Integration
{
	/// <summary>Two people change the same appointment at the same time: only one change is saved, the other gets a clear answer.</summary>
	[Collection(ApiCollection.Name)]
	[Trait("Category", "Integration")]
	public sealed class AppointmentConcurrencyTests(ApiFactory factory) : IntegrationTestBase(factory)
	{
		[Fact]
		public async Task Commit_WhenTheAppointmentWasChangedAfterItWasRead_ThrowsConflict_AndDoesNotOverwrite()
		{
			var slot = TestSlots.Next();
			var id = await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot);

			// Two separate requests (two scopes, two contexts) read the appointment while it is still scheduled.
			await using var scopeA = Factory.Services.CreateAsyncScope();
			await using var scopeB = Factory.Services.CreateAsyncScope();
			var dbA = scopeA.ServiceProvider.GetRequiredService<AppuntaMedDbContext>();
			var dbB = scopeB.ServiceProvider.GetRequiredService<AppuntaMedDbContext>();
			var seenByA = await dbA.Appointments.SingleAsync(a => a.Id == id);
			var seenByB = await dbB.Appointments.SingleAsync(a => a.Id == id);

			seenByA.CancelAppointment();
			await new UnitOfWorkEFCore(dbA).Commit();

			seenByB.CompleteAppointment();
			var ex = await Assert.ThrowsAsync<ConflictException>(() => new UnitOfWorkEFCore(dbB).Commit());

			Assert.Contains("modified by someone else", ex.Message);
			Assert.Equal(AppointmentStatus.Cancelled, await StatusOf(id));
		}

		[Fact]
		public async Task EverySavedChange_ChangesTheRowVersion()
		{
			var slot = TestSlots.Next();
			var id = await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot);

			var before = await InDb(db => db.Appointments.AsNoTracking().Where(a => a.Id == id).Select(a => a.RowVersion).SingleAsync());
			await ClientFor(TestUser.Ana).PostAsync($"/api/appointments/{id}/cancel", null);
			var after = await InDb(db => db.Appointments.AsNoTracking().Where(a => a.Id == id).Select(a => a.RowVersion).SingleAsync());

			Assert.NotEmpty(before);
			Assert.NotEqual(before, after);
		}

		[Fact]
		public async Task CancelAndCompleteAtTheSameTime_OnlyOneWins()
		{
			// Several appointments, so the race is likely to be hit at least once if the check is missing.
			var ids = new List<Guid>();
			for (var i = 0; i < 5; i++)
				ids.Add(await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, TestSlots.Next()));

			foreach (var id in ids)
			{
				var cancel = ClientFor(TestUser.Ana).PostAsync($"/api/appointments/{id}/cancel", null);
				var complete = ClientFor(TestUser.DrCarlos).PostAsync($"/api/appointments/{id}/complete", null);
				var responses = await Task.WhenAll(cancel, complete);

				// One succeeds. The other arrives after it (400, the state is no longer "scheduled") or while it
				// was being saved (409): never a second 200.
				Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
				Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK),
					r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.Conflict }));

				// And the saved state is the one of the winner.
				var winnerWasCancel = responses[0].StatusCode == HttpStatusCode.OK;
				Assert.Equal(winnerWasCancel ? AppointmentStatus.Cancelled : AppointmentStatus.Completed, await StatusOf(id));
			}
		}
	}
}
