# Ledgerly — bank transaction tracker

An ASP.NET Core MVC app targeting .NET 8 with two separate ways to manage transactions:

- **Offline/file mode:** no account or database. Import an `.xlsx` or `.json` file, add/edit/delete rows, search, review income/expense totals, and export updated JSON or Excel. The current list exists only in the open page; export it before reloading or closing the page.
- **Online mode:** Supabase Auth accounts and a Supabase Postgres table. The app uses the user's access token with Supabase REST; row-level security (RLS) restricts each user to their own records.

The file mode does not save uploads or transactions in the database or browser storage. Excel/JSON imports and Excel exports are handled transiently by the web app, so this mode still needs the app endpoint reachable; the website is not an installable, disconnected offline app.

## Run locally

Requirements: .NET 8 SDK.

```powershell
$env:Supabase__Url = "https://YOUR_PROJECT_REF.supabase.co"
$env:Supabase__AnonKey = "YOUR_SUPABASE_ANON_OR_PUBLISHABLE_KEY"
dotnet run --project .\BankTransactions\BankTransactions.csproj
```

For a file-only local run, the Supabase variables can be omitted. Online mode will show that it is not configured; offline mode remains available.

Never put a Supabase service-role key in this app, its configuration files, source control, or a browser. The anon/publishable key is intended for client-facing use; database RLS is the security boundary.

## Configure Supabase

1. Create a Supabase project and open its SQL Editor.
2. Run [`supabase/schema.sql`](supabase/schema.sql) to create the `transactions` table, index, grants, and per-user RLS policies.
3. In the project API settings, copy the project URL and anon/publishable key. Set them as `Supabase__Url` and `Supabase__AnonKey` environment variables on the app host. Do not configure a service-role key.
4. In Supabase Auth settings, set the Site URL to the deployed app URL. Configure email confirmation and SMTP according to your needs; the Supabase free tier and its email limits/behavior may change.
5. Run the app and use **Sign in or create account**. If email confirmation is enabled, confirm the message before signing in.

Supabase validates the user's bearer token and applies RLS for every read/write. The MVC app stores access/refresh tokens only in its protected, HTTP-only authentication cookie. HTTPS is required outside development. The cookie uses ASP.NET Core Data Protection; hosts with ephemeral storage may invalidate sign-in cookies after a restart, so users may need to sign in again.

## Free-tier deployment

The repository includes a Dockerfile and a Render Blueprint for a free web service. Free instance availability, quotas, sleep/cold-start behavior, account requirements, and provider terms can change; zero cost is not guaranteed indefinitely.

1. Push this repository to a Git host and create a Render web service from the repository using the included `render.yaml` (or deploy the Dockerfile to another .NET-capable host).
2. Add `Supabase__Url` and `Supabase__AnonKey` in the host's secret/environment settings. Do not add the service-role key.
3. Set Supabase Auth's Site URL to the live HTTPS URL; then test account confirmation, sign-in, and transaction CRUD with two separate users to verify isolation.
4. Review the provider's current free plan, usage quotas, data retention, and privacy terms before storing real financial information. Keep database backups/exports that suit your needs.

This repository does not create cloud services, configure live accounts, or deploy anything.

## Data model and legacy migration

Online transactions are stored in Postgres with a numeric amount, date, income/expense kind, optional category/notes, and the original account, beneficiary, bank, and SWIFT fields. `user_id` is assigned by the app from the authenticated Supabase identity and independently enforced by RLS.

The original SQL Server EF migration is retained as historical source, not used by the current app. It defines `BeneficiaryNumber` and `Ammount`, while the original C# model used `BeneficiaryName` and `Amount`. Do **not** apply that migration or run EF migrations against Supabase; the SQL script above is the schema for this version. Existing data in any old SQL Server database is not migrated by this app.

## Verify

```powershell
dotnet test .\BankTransactions.sln
```
