using AppuntaMed.Persistence.Seeding;
using AppuntaMed.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Json;

namespace AppuntaMed.Tests.Integration
{
	/// <summary>Every POST that creates something answers 201 Created, with the new id in the body and its URL in Location.</summary>
	[Collection(ApiCollection.Name)]
	[Trait("Category", "Integration")]
	public sealed class CreatedResponsesTests(ApiFactory factory) : IntegrationTestBase(factory)
	{
		/// <summary>201, an id in the body, a Location that ends with that id, and that Location can really be read.</summary>
		private async Task AssertCreatedAndReadable(HttpResponseMessage response, string collection)
		{
			Assert.Equal(HttpStatusCode.Created, response.StatusCode);

			var id = (await JsonOf(response)).GetProperty("id").GetGuid();
			Assert.NotEqual(Guid.Empty, id);

			var location = response.Headers.Location;
			Assert.NotNull(location);
			Assert.Equal($"/api/{collection}/{id}", location.AbsolutePath, ignoreCase: true);

			var read = await ClientFor(TestUser.Admin).GetAsync(location);
			Assert.Equal(HttpStatusCode.OK, read.StatusCode);
		}

		[Fact]
		public async Task PostPatient_Returns201_WithTheIdAndTheLocation()
		{
			var token = Guid.NewGuid().ToString("N")[..8];

			var response = await ClientFor(TestUser.NewPatient()).PostAsJsonAsync("/api/patients", new
			{
				firstName = $"Loc{token}",
				lastName = "Patient",
				dateOfBirth = new DateTime(1992, 3, 4),
				email = $"loc.{token}@appuntamed.test",
				phoneNumber = "5551234"
			}, Json);

			await AssertCreatedAndReadable(response, "patients");
		}

		[Fact]
		public async Task PostDoctor_Returns201_WithTheIdAndTheLocation()
		{
			var token = Guid.NewGuid().ToString("N")[..8];

			var response = await ClientFor(TestUser.NewDoctor()).PostAsJsonAsync("/api/doctors", new
			{
				firstName = $"Loc{token}",
				lastName = "Doctor",
				professionId = CatalogData.PsychologistId,
				email = $"loc.{token}@appuntamed.test",
				phoneNumber = "5559876"
			}, Json);

			await AssertCreatedAndReadable(response, "doctors");
		}

		[Fact]
		public async Task PostConsultingRoom_Returns201_WithTheIdAndTheLocation()
		{
			var response = await ClientFor(TestUser.Admin).PostAsJsonAsync("/api/consultingrooms",
				new { name = $"Room {Guid.NewGuid():N}"[..20] }, Json);

			await AssertCreatedAndReadable(response, "consultingrooms");
		}

		[Fact]
		public async Task PostAppointment_Returns201_WithTheIdAndTheLocation()
		{
			var slot = TestSlots.Next();

			var response = await BookAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot.Start, slot.End);

			await AssertCreatedAndReadable(response, "appointments");
		}

		[Fact]
		public async Task PostThatFails_DoesNotReturnALocation()
		{
			var slot = TestSlots.Next();

			var response = await BookAsync(TestUser.Ana, DemoData.AnaPatientId, DemoData.DrCarlosId, DemoData.Room102Id, slot.End, slot.Start);

			Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
			Assert.Null(response.Headers.Location);
		}
	}
}
