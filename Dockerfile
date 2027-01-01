FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY .editorconfig .editorconfig
COPY BankTransactions/BankTransactions.csproj BankTransactions/
RUN dotnet restore BankTransactions/BankTransactions.csproj
COPY BankTransactions/ BankTransactions/
WORKDIR /src/BankTransactions
RUN dotnet publish BankTransactions.csproj --configuration Release --output /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "BankTransactions.dll"]
