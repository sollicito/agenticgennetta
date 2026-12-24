using CodeGenNetta.Security;
using FluentAssertions;

namespace CodeGenNetta.Tests;

public sealed class SecurityTests
{
    [Fact]
    public void SecretRedactor_RedactsConnectionStringSecrets_AndApiKeys()
    {
        string raw = "Server=db.local;Database=Shop;User ID=sa;Password=SuperSecret!123;Trusted_Connection=False; Authorization: Bearer sk-proj-1234567890abcdef123456";
        string clean = SecretRedactor.Redact(raw);

        clean.Should().NotContain("SuperSecret!123");
        clean.Should().NotContain("=sa;");
        clean.Should().NotContain("sk-proj-");
        clean.Should().Contain("Server=db.local");
        clean.Should().Contain("Database=Shop");
        clean.Should().Contain(SecretRedactor.Redacted);
    }

    [Fact]
    public void SecretRedactor_RedactArguments_QuotesSpacesAndHidesPasswords()
    {
        string cmd = SecretRedactor.RedactArguments("dotnet", ["ef", "dbcontext", "scaffold", "Server=.;Pwd=TopSecret;Database=My Db"]);
        cmd.Should().StartWith("dotnet ef dbcontext scaffold ");
        cmd.Should().NotContain("TopSecret");
        cmd.Should().Contain("Pwd=***REDACTED***");
        cmd.Should().Contain("\"");
    }

    [Theory]
    [InlineData("MyApp")]
    [InlineData("Contoso.Shop_Web")]
    [InlineData("_Internal2")]
    public void InputValidator_AcceptsValidSolutionNames(string name)
    {
        Action act = () => InputValidator.ValidateSolutionName(name);
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("")]
    [InlineData("123App")]
    [InlineData("My App")]
    [InlineData("App;rm -rf /")]
    [InlineData("../Evil")]
    [InlineData("class")]
    [InlineData("My.namespace.App")]
    public void InputValidator_RejectsInvalidSolutionNames(string name)
    {
        Action act = () => InputValidator.ValidateSolutionName(name);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void InputValidator_NormalizesConnectionString_AndExtractsDatabase()
    {
        string normalized = InputValidator.NormalizeConnectionString("  Server=HOST\\\\SQLEXPRESS;Initial Catalog=OrdersDb;Trusted_Connection=True;  ");
        normalized.Should().Be("Server=HOST\\SQLEXPRESS;Initial Catalog=OrdersDb;Trusted_Connection=True;");
        InputValidator.ExtractServerName(normalized).Should().Be("HOST\\SQLEXPRESS");
        InputValidator.ExtractDatabaseName(normalized).Should().Be("OrdersDb");
    }

    [Fact]
    public void InputValidator_ExtractsServerAndDatabase_IgnoringQuotedPasswordSemicolons()
    {
        string conn = """Server=my.sql.local,1433;User ID=sa;Password="p;Database=Fake;Server=Evil";Database="RealDb";""";
        string normalized = InputValidator.NormalizeConnectionString(conn);

        InputValidator.ExtractServerName(normalized).Should().Be("my.sql.local,1433");
        InputValidator.ExtractDatabaseName(normalized).Should().Be("RealDb");
    }

    [Fact]
    public void InputValidator_RejectsDuplicateDatabaseOrServerEntries()
    {
        Action dupDb = () => InputValidator.NormalizeConnectionString("Server=HostA;Database=OldDb;Database=NewDb;");
        dupDb.Should().Throw<ArgumentException>().WithMessage("*multiple Database entries*");

        Action dupServer = () => InputValidator.NormalizeConnectionString("Server=HostA;Data Source=HostB;Database=NewDb;");
        dupServer.Should().Throw<ArgumentException>().WithMessage("*multiple Server entries*");
    }

    [Fact]
    public void InputValidator_SuggestSolutionName_DerivesValidIdentifiers()
    {
        InputValidator.SuggestSolutionName("ProductsDB").Should().Be("ProductsDBApp");
        InputValidator.SuggestSolutionName("my-orders.db").Should().Be("MyOrdersDbApp");
        InputValidator.SuggestSolutionName("123shop").Should().Be("Db123shopApp");
        InputValidator.SuggestSolutionName("ShopApp").Should().Be("ShopApp");
        InputValidator.SuggestSolutionName("unknown").Should().Be("GeneratedApp");
        InputValidator.SuggestSolutionName("   ").Should().Be("GeneratedApp");
    }

    [Fact]
    public void InputValidator_RejectsNewlineInConnectionString()
    {
        Action act = () => InputValidator.NormalizeConnectionString("Server=.;\nDatabase=Bad");
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void PathGuard_AllowsChildAndBlocksTraversal()
    {
        string root = Path.Combine(Path.GetTempPath(), $"cgn_guard_{Guid.NewGuid():N}");
        var guard = new PathGuard(root);

        string safe = guard.ResolveSafePath("Models/Product.cs");
        safe.Should().StartWith(guard.RootPath);

        Action escape = () => guard.ResolveSafePath("../../outside.txt");
        escape.Should().Throw<UnauthorizedAccessException>();

        // Sibling directory with matching prefix must also be rejected
        string sibling = guard.RootPath + "_other/secret.txt";
        Action siblingEscape = () => guard.ResolveSafePath(sibling);
        siblingEscape.Should().Throw<UnauthorizedAccessException>();
    }
}
