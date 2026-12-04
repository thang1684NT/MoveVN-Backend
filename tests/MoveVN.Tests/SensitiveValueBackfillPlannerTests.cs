using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class SensitiveValueBackfillPlannerTests
{
    private static AesEncryptionService Encryption(bool enabled, string key = "test-key") => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ENCRYPTION_KEY"] = key,
            ["ENCRYPTION_WRITE_GCM"] = enabled ? "true" : "false"
        }).Build());

    [Fact]
    public void CandidateRoundTripsAndRepeatedPlanningDoesNotChangeIt()
    {
        var encryption = Encryption(true);
        var planner = new SensitiveValueBackfillPlanner(encryption);
        var prepared = planner.Prepare("Giấy tờ ví dụ");
        Assert.Equal(BackfillValueStatus.Ready, prepared.Status);
        Assert.Equal("Giấy tờ ví dụ", encryption.Decrypt(prepared.Candidate));
        Assert.Equal(new BackfillValueResult(BackfillValueStatus.Skipped, prepared.Candidate), planner.Prepare(prepared.Candidate));
        Assert.Equal(BackfillValueStatus.Skipped, planner.Prepare(JsonSerializer.Serialize(prepared.Candidate)).Status);
        Assert.Equal(BackfillValueStatus.Skipped, planner.Prepare(null).Status);
        Assert.Equal(BackfillValueStatus.Skipped, planner.Prepare("").Status);
    }

    [Fact]
    public void DisabledWriterAndWrongKeyNeverProduceACandidate()
    {
        Assert.Equal(BackfillValueStatus.Failed, new SensitiveValueBackfillPlanner(Encryption(false)).Prepare("private").Status);
        var ciphertext = Encryption(true).Encrypt("private");
        var result = new SensitiveValueBackfillPlanner(Encryption(true, "different-key")).Prepare(ciphertext);
        Assert.Equal(BackfillValueStatus.Failed, result.Status);
        Assert.Null(result.Candidate);
    }

    [Fact]
    public void LegacyCiphertextIsNotRewrittenAndCannotBeAuthenticated()
    {
        var legacy = Encryption(false).Encrypt("private")!;
        var result = new SensitiveValueBackfillPlanner(Encryption(true)).Prepare(legacy);
        Assert.Equal(BackfillValueStatus.UnverifiedLegacy, result.Status);
        Assert.Equal(legacy, result.Candidate);
    }
}
