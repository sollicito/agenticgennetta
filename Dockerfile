# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY global.json CodeGenNetta.sln appsettings.json ./
COPY .config/ .config/
COPY src/CodeGenNetta/CodeGenNetta.csproj src/CodeGenNetta/
COPY tests/CodeGenNetta.Tests/CodeGenNetta.Tests.csproj tests/CodeGenNetta.Tests/
COPY evals/CodeGenNetta.Evals/CodeGenNetta.Evals.csproj evals/CodeGenNetta.Evals/

RUN dotnet restore src/CodeGenNetta/CodeGenNetta.csproj

COPY src/ src/
RUN dotnet publish src/CodeGenNetta/CodeGenNetta.csproj -c Release -o /app/publish --no-restore

# Runtime uses .NET 8 SDK because CodeGenNetta invokes `dotnet new/ef/build/test` on generated solutions
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS runtime
WORKDIR /workspace

ENV DOTNET_NOLOGO=true \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    PORT=8080 \
    CODEGENNETTA_CodeGenNetta__StateDirectory=/tmp/.codegennetta \
    PATH="${PATH}:/root/.dotnet/tools"

RUN dotnet tool install --global dotnet-ef --version 8.0.11 \
    && dotnet tool install --global dotnet-aspnet-codegenerator --version 8.0.7

COPY --from=build /app/publish /app

EXPOSE 8080

ENTRYPOINT ["dotnet", "/app/CodeGenNetta.dll"]
CMD ["serve"]
