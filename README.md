# BankTransactions

BankTransactions is an ASP.NET Core MVC web application for keeping a simple bank transaction passbook. It lets users list, add, edit, and delete transaction records stored in SQL Server.

## Prerequisites

- .NET 8 SDK
- SQL Server, such as SQL Server Express with the default `SQLEXPRESS` instance used by the development connection string
- A SQL Server login or Windows account with permission to create and access the application database

## Setup

1. Clone the repository and open a terminal at the repository root.
2. Configure SQL Server. By default, the application connects to `(local)\SQLEXPRESS` and uses a database named `TransactionDb`.
3. Restore and build the solution:

   ```powershell
   dotnet restore .\BankTransactions.sln
   dotnet build .\BankTransactions.sln
   ```

4. Reconcile the migration/schema mismatch described below before initializing a fresh database. If `dotnet ef` is not installed, install the EF Core 8 CLI tool once:

   ```powershell
   dotnet tool install --global dotnet-ef --version 8.0.2
   dotnet ef database update --project .\BankTransactions\BankTransactions.csproj --startup-project .\BankTransactions\BankTransactions.csproj
   ```

   **Migration note:** The checked-in initial migration and model snapshot use the column names `BeneficiaryNumber` and `Ammount`, while the current `Transaction` model uses `BeneficiaryName` and `Amount`. A database created from that migration will not match the application model, so the command above does not produce a working fresh database until the schema is reconciled. An already-applied migration may require a follow-up migration.

## Configuration

The connection string is named `DevConnection` in `BankTransactions\appsettings.json`. Change its server, database, and authentication settings to match your SQL Server instance. For example, to override it through the standard .NET configuration environment variable:

```powershell
$env:ConnectionStrings__DevConnection = "Server=localhost;Database=TransactionDb;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True;"
```

Do not commit credentials or other secrets in configuration files. Use a secret store or environment variables for credentials.

## Run

From the repository root:

```powershell
dotnet run --project .\BankTransactions\BankTransactions.csproj
```

The included `http` launch profile uses `http://localhost:5064` and sets the Development environment. The root route opens the transaction list.

## Usage

In the browser, use **New** to add a transaction, select the edit button on a row to update it, or select the delete button and confirm to remove it. The form collects an account number, beneficiary name, bank name, SWIFT code, and amount; the application assigns the current date when a transaction is created.

## Project structure

| Path | Purpose |
| --- | --- |
| `BankTransactions\Program.cs` | Application startup, SQL Server context registration, and MVC routing |
| `BankTransactions\Controllers\` | Home and transaction request handlers |
| `BankTransactions\Models\` | Transaction entity and Entity Framework database context |
| `BankTransactions\Views\` | Razor MVC pages, including transaction list and add/edit forms |
| `BankTransactions\Migrations\` | Entity Framework Core database migrations and model snapshot |
| `BankTransactions\wwwroot\` | Static CSS, JavaScript, and vendored client libraries |
| `BankTransactions\appsettings*.json` | Application logging and connection-string configuration |
| `BankTransactions.sln` | Visual Studio solution |

## Tests

No automated test project is included in the solution.
