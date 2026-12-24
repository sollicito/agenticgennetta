# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY global.json CodeGenNetta.sln appsettings.json ./
COPY .config/ .config/
COPY src/CodeGenNetta/CodeGenNetta.csproj src/CodeGenNetta/
COPY tests/CodeGenNetta.Tests/CodeGenNetta.Tests.csproj tests/CodeGenNetta.Tests/
COPY evals/CodeGenNetta.Evals/CodeGenNetta.Evals.csproj evals/CodeGenNetta.Evals/

RUN dotnet restore src/CodeGenNetta/CodeGenNetta.csproj

COPY docs/ docs/
COPY src/ src/
RUN dotnet publish src/CodeGenNetta/CodeGenNetta.csproj -c Release -o /app/publish --no-restore

# Runtime uses .NET 8 SDK because CodeGenNetta invokes `dotnet new/ef/build/test` on generated solutions
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS runtime
WORKDIR /workspace

ENV DOTNET_NOLOGO=true \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 \
    DOTNET_gcServer=0 \
    MSBUILDDISABLENODEREUSE=1 \
    PORT=8080 \
    CODEGENNETTA_CodeGenNetta__StateDirectory=/tmp/.codegennetta \
    PATH="${PATH}:/root/.dotnet/tools"

RUN dotnet tool install --global dotnet-ef --version 8.0.11 \
    && dotnet tool install --global dotnet-aspnet-codegenerator --version 8.0.7

# Pre-warm NuGet packages and templates in the read-only image layer so they do not consume Cloud Run RAM at runtime
RUN mkdir -p /tmp/warmup/App /tmp/warmup/App.Tests \
    && cd /tmp/warmup/App && dotnet new mvc -f net8.0 --force \
    && dotnet add package Microsoft.EntityFrameworkCore.SqlServer --version 8.0.11 --no-restore \
    && dotnet add package Microsoft.EntityFrameworkCore.Tools --version 8.0.11 --no-restore \
    && dotnet add package Microsoft.EntityFrameworkCore.Design --version 8.0.11 --no-restore \
    && dotnet add package Microsoft.VisualStudio.Web.CodeGeneration.Design --version 8.0.7 --no-restore \
    && dotnet add package Swashbuckle.AspNetCore --version 6.9.0 --no-restore \
    && dotnet restore --nologo \
    && cd /tmp/warmup/App.Tests && dotnet new xunit -f net8.0 --force \
    && dotnet add package Microsoft.EntityFrameworkCore.InMemory --version 8.0.11 --no-restore \
    && dotnet add package Moq --version 4.20.72 --no-restore \
    && dotnet add package FluentAssertions --version 6.12.2 --no-restore \
    && dotnet add package Microsoft.AspNetCore.Mvc.Testing --version 8.0.11 --no-restore \
    && dotnet restore --nologo \
    && rm -rf /tmp/warmup

COPY --from=build /app/publish /app

EXPOSE 8080

ENTRYPOINT ["dotnet", "/app/CodeGenNetta.dll"]
CMD ["serve"]
