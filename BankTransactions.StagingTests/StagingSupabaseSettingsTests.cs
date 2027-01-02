namespace BankTransactions.StagingTests;

public sealed class StagingSupabaseSettingsTests
{
    [Fact]
    public void LoadAcceptsTheExplicitStagingProjectAndDistinctTestUsers()
    {
        var environment = EnvironmentFor(
            ("STAGING_SUPABASE_URL", "https://stageproject123.supabase.co"),
            ("STAGING_SUPABASE_PROJECT_REF", "stageproject123"));
        var settings = StagingSupabaseSettings.Load(environment.GetValueOrDefault);

        Assert.Equal("stageproject123", settings.ProjectRef);
        Assert.Equal("https://stageproject123.supabase.co", settings.Url);
        Assert.Equal("user-a@example.invalid", settings.UserAEmail);
        Assert.Equal("user-b@example.invalid", settings.UserBEmail);
    }

    [Fact]
    public void LoadRejectsUrlThatDoesNotMatchTheStagingProjectAllowlist()
    {
        var environment = EnvironmentFor(("STAGING_SUPABASE_URL", "https://differentproject.supabase.co"));

        var exception = Assert.Throws<InvalidOperationException>(() =>
            StagingSupabaseSettings.Load(environment.GetValueOrDefault));

        Assert.Contains("must be HTTPS and match", exception.Message);
        Assert.DoesNotContain("differentproject", exception.Message);
    }

    [Fact]
    public void LoadRejectsServiceRoleKeysWithoutEchoingTheKey()
    {
        const string serviceRoleKey = "sb_secret_test-only-value";
        var environment = EnvironmentFor(("STAGING_SUPABASE_ANON_KEY", serviceRoleKey));

        var exception = Assert.Throws<InvalidOperationException>(() =>
            StagingSupabaseSettings.Load(environment.GetValueOrDefault));

        Assert.Contains("Service-role keys are forbidden", exception.Message);
        Assert.DoesNotContain(serviceRoleKey, exception.Message);
    }

    [Fact]
    public void MissingConfigurationErrorDoesNotIncludeSecretValues()
    {
        var environment = new Dictionary<string, string?>
        {
            ["STAGING_USER_A_PASSWORD"] = "do-not-echo-this-password"
        };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            StagingSupabaseSettings.Load(environment.GetValueOrDefault));

        Assert.Contains("supabase-staging", exception.Message);
        Assert.DoesNotContain("do-not-echo-this-password", exception.Message);
    }

    private static Dictionary<string, string?> EnvironmentFor(params (string Name, string Value)[] overrides)
    {
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["STAGING_SUPABASE_URL"] = "https://stageproject123.supabase.co",
            ["STAGING_SUPABASE_PROJECT_REF"] = "stageproject123",
            ["STAGING_SUPABASE_ANON_KEY"] = "public-test-anon-key",
            ["STAGING_TARGET_CONFIRMATION"] = StagingSupabaseSettings.TargetConfirmation,
            ["STAGING_USER_A_EMAIL"] = "user-a@example.invalid",
            ["STAGING_USER_A_PASSWORD"] = "shared-staging-test-password",
            ["STAGING_USER_B_EMAIL"] = "user-b@example.invalid",
            ["STAGING_USER_B_PASSWORD"] = "shared-staging-test-password"
        };

        foreach (var (name, value) in overrides)
            environment[name] = value;

        return environment;
    }
}
