namespace AppuntaMed.Tests.Utilities
{
	/// <summary>The optional observability stack (docker-compose.observability.yml) keeps the same care as the main one.</summary>
	public class ObservabilityStackTests
	{
		private static readonly string Compose = RepoFiles.Read("docker-compose.observability.yml");

		[Fact]
		public void TheDashboardIsOnlyReachableFromThisMachine()
		{
			// It runs without a login (a local demo): every published port must be bound to 127.0.0.1.
			var ports = System.Text.RegularExpressions.Regex.Matches(Compose, @"(?m)^\s*-\s*""([^""]+)""").Select(m => m.Groups[1].Value).ToList();

			Assert.NotEmpty(ports);
			Assert.All(ports, p => Assert.StartsWith("127.0.0.1:", p));
		}

		[Fact]
		public void TheImageIsPinned_NotLatest()
		{
			Assert.Matches(@"image:\s*mcr\.microsoft\.com/dotnet/aspire-dashboard:\d", Compose);
			Assert.DoesNotContain(":latest", Compose);
		}

		[Fact]
		public void TheApiSendsItsTelemetryToTheDashboard_InsideTheDockerNetwork()
		{
			Assert.Contains("OTEL_EXPORTER_OTLP_ENDPOINT: http://aspire-dashboard:18889", Compose);
		}

		[Fact]
		public void TheMainStackStaysFreeOfTelemetry_SoTheDefaultSetupNeedsNoCollector()
		{
			var main = RepoFiles.Read("docker-compose.yml");

			Assert.DoesNotContain("OTEL_", main);
			Assert.DoesNotContain("aspire-dashboard", main);
		}
	}
}
