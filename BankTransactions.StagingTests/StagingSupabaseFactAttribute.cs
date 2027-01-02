using Xunit;

namespace BankTransactions.StagingTests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class StagingSupabaseFactAttribute : FactAttribute
{
    public StagingSupabaseFactAttribute()
    {
        if (!StagingSupabaseSettings.HasCompleteEnvironment(Environment.GetEnvironmentVariable))
            Skip = "Staging integration skipped: configure all required secrets in the supabase-staging GitHub environment.";
    }
}
