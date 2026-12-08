using AppuntaMed.Domain.Exceptions;
using AppuntaMed.Domain.ValueObjects;
using Docker.DotNet.Models;

namespace AppuntaMed.Tests.Domain.ValueObjects
{
	public class TimeIntervalTest
	{
		[Fact]
		public void StartDateGreaterThanEndDate_ThrowsException()
		{
			Assert.Throws<BusinessRuleException>(() =>
			{
				new TimeInterval(DateTime.UtcNow, DateTime.UtcNow.AddDays(-1));
			});
		}

		[Fact]
		public void StartDateEqualToEndDate_ThrowsException()
		{
			var moment = new DateTime(2030, 1, 15, 10, 0, 0, DateTimeKind.Utc);

			Assert.Throws<BusinessRuleException>(() => new TimeInterval(moment, moment));
		}

		[Fact]
		public void StartDate_EndDate_Valid()
		{
			var start = DateTime.UtcNow;
			var end = DateTime.UtcNow.AddDays(1);

			var ex = Record.Exception(() => new TimeInterval(start, end));

			Assert.Null(ex);
		}

		[Fact]
		public void UnspecifiedDates_AreTakenAsUtc()
		{
			var start = new DateTime(2030, 1, 15, 10, 0, 0, DateTimeKind.Unspecified);
			var end = new DateTime(2030, 1, 15, 11, 0, 0, DateTimeKind.Unspecified);

			var interval = new TimeInterval(start, end);

			Assert.Equal(DateTimeKind.Utc, interval.Start.Kind);
			Assert.Equal(DateTimeKind.Utc, interval.End.Kind);
			Assert.Equal(start.Ticks, interval.Start.Ticks);
			Assert.Equal(end.Ticks, interval.End.Ticks);
		}

		[Fact]
		public void LocalDates_AreConvertedToUtc()
		{
			var start = new DateTime(2030, 1, 15, 10, 0, 0, DateTimeKind.Local);

			var interval = new TimeInterval(start, start.AddHours(1));

			Assert.Equal(DateTimeKind.Utc, interval.Start.Kind);
			Assert.Equal(start.ToUniversalTime(), interval.Start);
			Assert.Equal(start.AddHours(1).ToUniversalTime(), interval.End);
		}

		[Fact]
		public void UtcDates_AreKeptAsTheyAre()
		{
			var start = new DateTime(2030, 1, 15, 10, 0, 0, DateTimeKind.Utc);

			var interval = new TimeInterval(start, start.AddHours(1));

			Assert.Equal(start, interval.Start);
			Assert.Equal(DateTimeKind.Utc, interval.Start.Kind);
		}
	}
}
