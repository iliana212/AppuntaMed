using AppuntaMed.Application.UseCases.Appointments.Queries.GetAppointmentsList;

namespace AppuntaMed.Tests.Application.UseCases.Appointments
{
	public class GetAppointmentsListValidatorTests
	{
		private static GetAppointmentsListQuery Query(int page = 1, int pageSize = 10) => new()
		{
			Start = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc),
			End = new DateTime(2030, 2, 1, 0, 0, 0, DateTimeKind.Utc),
			Page = page,
			PageSize = pageSize
		};

		private static readonly GetAppointmentsListValidator Validator = new();

		[Fact]
		public void Validate_TheDefaultsAreValid()
		{
			var query = new GetAppointmentsListQuery
			{
				Start = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc),
				End = new DateTime(2030, 2, 1, 0, 0, 0, DateTimeKind.Utc)
			};

			Assert.True(Validator.Validate(query).IsValid);
		}

		[Theory]
		[InlineData(1, 1)]
		[InlineData(1, 100)]
		[InlineData(50, 10)]
		public void Validate_PagesInsideTheLimits_AreValid(int page, int pageSize)
		{
			Assert.True(Validator.Validate(Query(page, pageSize)).IsValid);
		}

		[Theory]
		[InlineData(0)]
		[InlineData(-1)]
		public void Validate_APageBelowOne_IsInvalid(int page)
		{
			var result = Validator.Validate(Query(page: page));

			Assert.Contains(result.Errors, e => e.PropertyName == nameof(GetAppointmentsListQuery.Page));
		}

		[Theory]
		[InlineData(0)]
		[InlineData(-5)]
		[InlineData(101)]
		public void Validate_APageSizeOutsideOneToOneHundred_IsInvalid(int pageSize)
		{
			var result = Validator.Validate(Query(pageSize: pageSize));

			Assert.Contains(result.Errors, e => e.PropertyName == nameof(GetAppointmentsListQuery.PageSize));
		}
	}
}