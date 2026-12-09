using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Idempotency;

public class StoreKeysTests
{
    [Fact]
    public void Keys_FollowTheDocumentedFormats()
    {
        StoreKeys.Attempt(ArcaEnvironment.Production, "20123456786", "inv-1").Should().Be("arca:v1:attempt:production:20123456786:inv-1");
        StoreKeys.Settled(ArcaEnvironment.Test, "20123456786", "inv-1").Should().Be("arca:v1:settled:test:20123456786:inv-1");
        StoreKeys.Sequence(ArcaEnvironment.Test, "20123456786", 3, 6).Should().Be("arca:v1:sequence:test:20123456786:3:6");
        StoreKeys.SequenceLock(ArcaEnvironment.Production, "20123456786", 3, 6).Should().Be("arca:v1:lock:sequence:production:20123456786:3:6");
    }

    [Fact]
    public void Keys_AreIsolatedByEnvironmentAndTaxId()
    {
        StoreKeys.Attempt(ArcaEnvironment.Test, "20123456786", "k").Should().NotBe(StoreKeys.Attempt(ArcaEnvironment.Production, "20123456786", "k"));
        StoreKeys.Attempt(ArcaEnvironment.Test, "20123456786", "k").Should().NotBe(StoreKeys.Attempt(ArcaEnvironment.Test, "27000000014", "k"));
    }
}
