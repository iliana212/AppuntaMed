using AppuntaMed.Application.UseCases.Appointments.Queries.GetAppointmentsList;
using AppuntaMed.Application.Utilities.Shared;
using AppuntaMed.Persistence.Seeding;
using AppuntaMed.Tests.Integration.Infrastructure;
using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace AppuntaMed.Tests.Integration
{
	[Collection(ApiCollection.Name)]
	[Trait("Category", "Integration")]
	public sealed class AppointmentsPagingTests(ApiFactory factory) : IntegrationTestBase(factory)
	{
		/// <summary>Books three appointments of Dr. Carlos in consecutive slots and returns their ids in start order, and the range that covers only them.</summary>
		private async Task<(List<Guid> Ids, string Range)> ThreeConsecutiveAppointments()
		{
			var first = TestSlots.Next();
			var second = TestSlots.Next();
			var third = TestSlots.Next();

			var ids = new List<Guid>
			{
				await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, first),
				await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, second),
				await BookOkAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, third)
			};

			var range = $"doctorId={DemoData.DrCarlosId}&start={TestSlots.Query(first.Start)}&end={TestSlots.Query(third.End)}";
			return (ids, range);
		}

		private async Task<PaginationDTO<AppointmentsListDTO>> Page(string range, int page, int pageSize)
		{
			var response = await ClientFor(TestUser.DrCarlos).GetAsync($"/api/appointments?{range}&page={page}&pageSize={pageSize}");
			Assert.Equal(HttpStatusCode.OK, response.StatusCode);
			return await ReadAs<PaginationDTO<AppointmentsListDTO>>(response);
		}

		[Fact]
		public async Task List_ReturnsOnePageAtATime_WithTheTotalOfAllOfThem()
		{
			var (ids, range) = await ThreeConsecutiveAppointments();

			var firstPage = await Page(range, page: 1, pageSize: 2);
			var secondPage = await Page(range, page: 2, pageSize: 2);

			Assert.Equal(3, firstPage.Total);
			Assert.Equal(3, secondPage.Total);
			Assert.Equal(ids.Take(2), firstPage.Items.Select(a => a.Id));
			Assert.Equal(ids.Skip(2), secondPage.Items.Select(a => a.Id));
		}

		[Fact]
		public async Task List_APageBeyondTheLastOne_IsEmpty_ButKeepsTheTotal()
		{
			var (_, range) = await ThreeConsecutiveAppointments();

			var page = await Page(range, page: 5, pageSize: 2);

			Assert.Empty(page.Items);
			Assert.Equal(3, page.Total);
		}

		[Fact]
		public async Task List_WithoutPagingParameters_ReturnsTheFirstPageOfTen()
		{
			var (ids, range) = await ThreeConsecutiveAppointments();

			var response = await ClientFor(TestUser.DrCarlos).GetAsync($"/api/appointments?{range}");

			Assert.Equal(HttpStatusCode.OK, response.StatusCode);
			var page = await ReadAs<PaginationDTO<AppointmentsListDTO>>(response);
			Assert.Equal(ids, page.Items.Select(a => a.Id));
		}

		[Theory]
		[InlineData("pageSize=101")]
		[InlineData("pageSize=0")]
		[InlineData("page=0")]
		public async Task List_InvalidPaging_Returns400(string paging)
		{
			var slot = TestSlots.Next();

			var response = await ClientFor(TestUser.DrCarlos).GetAsync(
				$"/api/appointments?doctorId={DemoData.DrCarlosId}&start={TestSlots.Query(slot.Start)}&end={TestSlots.Query(slot.End)}&{paging}");

			await AssertProblem(response, HttpStatusCode.BadRequest);
		}
	}
}
