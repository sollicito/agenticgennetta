using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Humanizer;

namespace CodeGenNetta.Generation;

public static class Templates
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    public static string PatchProgramCs(
        string existingContent,
        string solutionName,
        string contextName,
        int compatibilityLevel,
        bool enableSwagger)
    {
        string content = existingContent;

        string efUsing = "using Microsoft.EntityFrameworkCore;";
        string modelsUsing = $"using {solutionName}.Models;";

        var prefix = new StringBuilder();
        if (!content.Contains(efUsing, StringComparison.Ordinal))
        {
            prefix.AppendLine(efUsing);
        }
        if (!content.Contains(modelsUsing, StringComparison.Ordinal))
        {
            prefix.AppendLine(modelsUsing);
        }
        if (prefix.Length > 0)
        {
            content = prefix + content;
        }

        const string servicesHook = "builder.Services.AddControllersWithViews();";
        if (content.Contains(servicesHook, StringComparison.Ordinal) &&
            !content.Contains($"AddDbContext<{contextName}>", StringComparison.Ordinal))
        {
            var injection = new StringBuilder();
            injection.AppendLine(servicesHook);
            injection.AppendLine();
            injection.AppendLine("var connectionString = builder.Configuration.GetConnectionString(\"DefaultConnection\")");
            injection.AppendLine("    ?? throw new InvalidOperationException(\"Connection string 'DefaultConnection' was not found. Configure it via appsettings.Development.json, user-secrets, or ConnectionStrings__DefaultConnection.\");");
            injection.AppendLine();
            injection.AppendLine($"builder.Services.AddDbContext<{contextName}>(options =>");
            injection.AppendLine("    options.UseSqlServer(connectionString,");
            injection.Append($"        sqlOptions => sqlOptions.UseCompatibilityLevel({compatibilityLevel})));");

            if (enableSwagger && !content.Contains("AddSwaggerGen", StringComparison.Ordinal))
            {
                injection.AppendLine();
                injection.AppendLine("builder.Services.AddEndpointsApiExplorer();");
                injection.Append("builder.Services.AddSwaggerGen();");
            }

            content = content.Replace(servicesHook, injection.ToString(), StringComparison.Ordinal);
        }
        else if (enableSwagger &&
                 content.Contains(servicesHook, StringComparison.Ordinal) &&
                 !content.Contains("AddSwaggerGen", StringComparison.Ordinal))
        {
            content = content.Replace(
                servicesHook,
                $"{servicesHook}{Environment.NewLine}builder.Services.AddEndpointsApiExplorer();{Environment.NewLine}builder.Services.AddSwaggerGen();",
                StringComparison.Ordinal);
        }

        const string appHook = "var app = builder.Build();";
        if (enableSwagger &&
            content.Contains(appHook, StringComparison.Ordinal) &&
            !content.Contains("UseSwaggerUI", StringComparison.Ordinal))
        {
            string swaggerPipeline = $$"""
                {{appHook}}

                if (app.Environment.IsDevelopment())
                {
                    app.UseSwagger();
                    app.UseSwaggerUI();
                }
                """;
            content = content.Replace(appHook, swaggerPipeline, StringComparison.Ordinal);
        }

        return content;
    }

    public static string MergeConnectionStringIntoJson(string? existingJson, string connectionStringValue)
    {
        JsonObject root = string.IsNullOrWhiteSpace(existingJson)
            ? new JsonObject()
            : JsonNode.Parse(existingJson)?.AsObject() ?? new JsonObject();

        JsonObject connStrings = root["ConnectionStrings"]?.AsObject() ?? new JsonObject();
        connStrings["DefaultConnection"] = connectionStringValue;
        root["ConnectionStrings"] = connStrings;
        return root.ToJsonString(PrettyJson) + Environment.NewLine;
    }

    public static string BuildLayoutHtml(string solutionName, IReadOnlyList<string> models, int year, bool includeSwaggerLink)
    {
        var sidebarItems = new StringBuilder();
        foreach (string model in models.OrderBy(m => m, StringComparer.OrdinalIgnoreCase))
        {
            string label = model.Pluralize().Humanize(LetterCasing.Title);
            sidebarItems.AppendLine($"                        <li class=\"nav-item\"><a class=\"nav-link text-dark\" asp-area=\"\" asp-controller=\"{model}\" asp-action=\"Index\">{label}</a></li>");
        }

        string swaggerNav = includeSwaggerLink
            ? "                        <li class=\"nav-item\"><a class=\"nav-link text-dark\" href=\"/swagger\">API Docs (Swagger)</a></li>\n"
            : string.Empty;

        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                <title>@ViewData["Title"] - {{solutionName}}</title>
                <link rel="stylesheet" href="~/lib/bootstrap/dist/css/bootstrap.min.css" />
                <link rel="stylesheet" href="~/css/site.css" asp-append-version="true" />
                <link rel="stylesheet" href="~/{{solutionName}}.styles.css" asp-append-version="true" />
                <style>
                    .sidebar { min-height: calc(100vh - 56px); border-right: 1px solid #dee2e6; }
                </style>
            </head>
            <body>
                <header>
                    <nav class="navbar navbar-expand-md navbar-light bg-white border-bottom box-shadow mb-3">
                        <div class="container-fluid">
                            <a class="navbar-brand" asp-area="" asp-controller="Home" asp-action="Index">{{solutionName}}</a>
                            <button class="navbar-toggler" type="button" data-bs-toggle="collapse" data-bs-target="#mobileEntityNav"
                                    aria-controls="mobileEntityNav" aria-expanded="false" aria-label="Toggle navigation">
                                <span class="navbar-toggler-icon"></span>
                            </button>
                            <div class="collapse navbar-collapse d-md-none" id="mobileEntityNav">
                                <ul class="navbar-nav me-auto mb-2 mb-md-0">
                                    <li class="nav-item"><a class="nav-link text-dark" asp-controller="Home" asp-action="Index">Home</a></li>
            {{swaggerNav}}{{sidebarItems}}                    </ul>
                            </div>
                        </div>
                    </nav>
                </header>
                <div class="container-fluid">
                    <div class="row">
                        <nav class="col-md-2 bg-light d-none d-md-block sidebar" aria-label="Entity navigation">
                            <div class="position-sticky pt-3">
                                <h6 class="sidebar-heading px-3 mt-2 mb-1 text-muted text-uppercase small">Navigation</h6>
                                <ul class="nav flex-column">
                                    <li class="nav-item"><a class="nav-link text-dark" asp-area="" asp-controller="Home" asp-action="Index">Home</a></li>
                                    <li class="nav-item"><a class="nav-link text-dark" asp-area="" asp-controller="Home" asp-action="Privacy">Privacy</a></li>
            {{swaggerNav}}                    </ul>
                                <h6 class="sidebar-heading px-3 mt-4 mb-1 text-muted text-uppercase small">Entities</h6>
                                <ul class="nav flex-column mb-2">
            {{sidebarItems}}                    </ul>
                            </div>
                        </nav>
                        <main role="main" class="col-md-10 ms-sm-auto px-4 pb-4">
                            @RenderBody()
                        </main>
                    </div>
                </div>
                <footer class="border-top footer text-muted mt-4 py-3">
                    <div class="container-fluid">
                        &copy; {{year}} - {{solutionName}} - <a asp-area="" asp-controller="Home" asp-action="Privacy">Privacy</a>
                    </div>
                </footer>
                <script src="~/lib/jquery/dist/jquery.min.js"></script>
                <script src="~/lib/bootstrap/dist/js/bootstrap.bundle.min.js"></script>
                <script src="~/js/site.js" asp-append-version="true"></script>
                @await RenderSectionAsync("Scripts", required: false)
            </body>
            </html>
            """;
    }

    public static string BuildControllerTest(string solutionName, string contextName, string modelName) => $$"""
        using FluentAssertions;
        using Microsoft.AspNetCore.Mvc;
        using Microsoft.EntityFrameworkCore;
        using {{solutionName}}.Controllers;
        using {{solutionName}}.Models;
        using Xunit;

        namespace {{solutionName}}.Tests;

        public sealed class {{modelName}}ControllerTests
        {
            private static {{contextName}} CreateInMemoryContext()
            {
                var options = new DbContextOptionsBuilder<{{contextName}}>()
                    .UseInMemoryDatabase(databaseName: $"{{modelName}}_{Guid.NewGuid():N}")
                    .Options;
                return new {{contextName}}(options);
            }

            [Fact]
            public async Task Index_ReturnsViewResult_WhenDatabaseIsEmpty()
            {
                await using var context = CreateInMemoryContext();
                var controller = new {{modelName}}Controller(context);

                var result = await controller.Index();

                result.Should().BeOfType<ViewResult>();
            }
        }
        """;

    public static string BuildGeneratedGitIgnore() => """
        [Bb]in/
        [Oo]bj/
        .vs/
        .vscode/*
        !.vscode/extensions.json
        TestResults/
        appsettings.Development.json
        appsettings.Local.json
        .env
        .env.*
        *.user
        *.suo
        """;

    public static string BuildGeneratedReadme(
        string solutionName,
        string contextName,
        int compatibilityLevel,
        bool includeApi,
        bool includeTests,
        bool useDataAnnotations,
        bool useDatabaseNames,
        IReadOnlyList<string> tables,
        string connectionPlaceholder,
        bool writeDevConnectionString = false)
    {
        var scaffoldFlags = new List<string>
        {
            "--output-dir Models",
            $"--context {contextName}",
            "--force",
            "--no-onconfiguring"
        };
        if (useDataAnnotations) scaffoldFlags.Add("--data-annotations");
        if (useDatabaseNames) scaffoldFlags.Add("--use-database-names");
        foreach (string table in tables)
        {
            scaffoldFlags.Add($"--table \"{table}\"");
        }

        string apiNote = includeApi
            ? "- **Swagger / OpenAPI UI** (Development): `/swagger`\n"
            : string.Empty;
        string testNote = includeTests
            ? $"\n## Run Tests\n\n```bash\ndotnet test {solutionName}.sln\n```\n"
            : string.Empty;

        string configSection = writeDevConnectionString
            ? $"""
                ## 1. Connection String (Pre-Configured for Local Development)

                `{solutionName}/appsettings.Development.json` is already pre-configured with the connection string used during generation (and is listed in `.gitignore` so credentials are not committed). When you run `dotnet run` or launch from Visual Studio in `Development` mode, it is loaded automatically.

                `{solutionName}/appsettings.json` intentionally contains a placeholder with no password so it remains safe to commit. For Production (`dotnet {solutionName}.dll`) or to point at a different database, set the `ConnectionStrings__DefaultConnection` environment variable or use the .NET Secret Manager:

                ```bash
                cd {solutionName}
                dotnet user-secrets init
                dotnet user-secrets set "ConnectionStrings:DefaultConnection" "{connectionPlaceholder}"
                ```
                """
            : $"""
                ## 1. Configure Your Connection String (No Secrets Committed)

                `appsettings.json` intentionally contains a placeholder. Set `ConnectionStrings:DefaultConnection` using the .NET Secret Manager (recommended for local development):

                ```bash
                cd {solutionName}
                dotnet user-secrets init
                dotnet user-secrets set "ConnectionStrings:DefaultConnection" "{connectionPlaceholder}"
                ```

                Or set an environment variable (`ConnectionStrings__DefaultConnection`) for deployment.
                """;

        return $"""
            # {solutionName}

            Generated by **CodeGenNetta** (.NET 8 ASP.NET Core MVC{(includeApi ? " + REST API" : string.Empty)}).
            Configured with `UseCompatibilityLevel({compatibilityLevel})` in `{solutionName}/Program.cs` for SQL Server compatibility (prevents EF Core 8 `OPENJSON` syntax errors on SQL Server 2014 / level 120).

            {configSection}

            ## 2. Run the Application

            ```bash
            dotnet run --project {solutionName}
            ```

            {apiNote}- Use the left sidebar to browse scaffolded CRUD pages for each table.
            {testNote}
            ## Re-Scaffolding After Database Schema Changes

            `[Display]` labels are stored in `Models/*.Display.partial.cs` so re-scaffolding never overwrites them. Place any custom logic or validation in your own `Models/<Entity>.partial.cs` file, then re-run:

            ```bash
            cd {solutionName}
            dotnet ef dbcontext scaffold "{connectionPlaceholder}" Microsoft.EntityFrameworkCore.SqlServer {string.Join(' ', scaffoldFlags)}
            ```
            """;
    }
}
