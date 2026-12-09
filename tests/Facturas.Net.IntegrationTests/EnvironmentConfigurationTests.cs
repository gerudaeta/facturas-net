namespace Facturas.Net.IntegrationTests;

public class EnvironmentConfigurationTests
{
    [Fact]
    public void FromEnvironment_WithRealVariables_Succeeds()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("ARCA_INTEGRATION") == "1",
            "Set ARCA_INTEGRATION=1 and the ARCA_* variables to run.");

        var options = ArcaOptions.FromEnvironment();

        Assert.NotNull(options.Environment);
    }
}
