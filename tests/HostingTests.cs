using System.Text.Json.Nodes;
using System.Xml.Linq;
using Clc.Configuration;
using Clc.Deployment.AspNetCore;
using Clc.LinkShortener;
using Clc.LinkShortener.Data;
using Clc.Logging;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace LinkShortener.Tests;

public class HostingTests
{
    [Fact]
    public async Task ReadinessReportsOnlyTheCompiledIdentityBeforeRedirectsAuthenticationAndDataAccess()
    {
        using var directory = new TestApplicationDirectory { EnvironmentName = Environments.Production };
        var builder = directory.CreateBuilder();
        Program.AddServices(builder);
        builder.Services.AddHttpsRedirection(options => options.HttpsPort = 443);
        builder.Services.AddScoped<IAuthenticationService>(_ => throw new InvalidOperationException("Unexpected authentication."));
        builder.Services.AddScoped<LinkShortenerDb>(_ => throw new InvalidOperationException("Unexpected data access."));
        await using var app = Program.BuildApplication(builder);
        await app.StartAsync();
        using var client = app.GetTestClient();
        var identity = ClcApplicationIdentity.ReadFromAssembly(typeof(Program).Assembly, "link-shortener");

        foreach (var scheme in new[] { "http", "https" })
        {
            using var response = await client.GetAsync($"{scheme}://localhost/health/ready");
            Assert.Equal(identity.IsRelease ? 200 : 503, (int)response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.False(response.Headers.Contains("Set-Cookie"));
            Assert.Null(response.Headers.Location);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            var body = JsonNode.Parse(await response.Content.ReadAsStringAsync());
            Assert.True(JsonNode.DeepEquals(new JsonObject
            {
                ["readinessContractVersion"] = 2,
                ["status"] = identity.IsRelease ? "ready" : "unavailable",
                ["applicationId"] = "link-shortener",
                ["releaseId"] = identity.ReleaseId,
                ["sourceCommit"] = identity.SourceCommit,
                ["runtimeEnvironment"] = "Production"
            }, body));
        }

        app.Services.GetRequiredService<DeploymentReadinessGate>().MarkUnavailable();
        using var unavailable = await client.GetAsync("https://localhost/health/ready");
        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
    }

    [Fact]
    public async Task AnonymousManagementStillChallengesThroughOpenIdConnect()
    {
        using var directory = new TestApplicationDirectory();
        var builder = directory.CreateBuilder();
        Program.AddServices(builder);
        // Keep the real challenge handler, with discovery confined to this test.
        builder.Services.ConfigureAll<OpenIdConnectOptions>(options =>
            options.Configuration = new OpenIdConnectConfiguration { AuthorizationEndpoint = "https://login.invalid/authorize" });
        await using var app = Program.BuildApplication(builder);
        await app.StartAsync();
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("https://localhost/Link/List");
        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("login.invalid", response.Headers.Location?.Host);
    }

    [Fact]
    public async Task FatalDiagnosticSurvivesHostDisposalWithoutLoggingExceptionContents()
    {
        using var directory = new TestApplicationDirectory();
        var builder = directory.CreateBuilder();
        using (var logging = ClcLogging.Create(directory.Paths, Program.ConfigureLogging))
        {
            Program.AddServices(builder, logging);
            InvalidOperationException error;
            await using (var app = Program.BuildApplication(builder))
            {
                app.Use(_ => throw new InvalidOperationException("synthetic-credential", new Exception("synthetic-note")));
                error = await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync());
            }
            Program.ReportStartupFailure(logging, error);
        }

        var logs = directory.Paths.LogsDirectory;
        var log = File.ReadAllText(Assert.Single(Directory.GetFiles(logs, "????-??-??.log")));
        Assert.Contains("[FATAL]", log);
        Assert.Contains("Link Shortener stopped (InvalidOperationException)", log);
        Assert.DoesNotContain("synthetic-credential", log);
        Assert.DoesNotContain("synthetic-note", log);
    }

    [Fact]
    public void MissingConfigurationRequiresExplicitProvisioningAndTheExampleCannotStartTheApp()
    {
        using var directory = new TestApplicationDirectory();
        var path = directory.Paths.ConfigurationFilePath;
        File.Delete(path);
        var error = Assert.Throws<ClcConfigurationException>(() => directory.CreateBuilder());
        Assert.Equal(ClcConfigurationErrorReason.MissingFile, error.Reason);
        Assert.False(File.Exists(path));

        File.Copy(Path.Combine(AppContext.BaseDirectory, "config", "example.json"), path);
        Assert.Equal("Configuration.UnreplacedPlaceholder", Program.ValidateSettings(directory.CreateBuilder().Configuration));
        Assert.False(Directory.Exists(directory.Paths.LogsDirectory));
        Assert.False(Directory.Exists(directory.Paths.KeysDirectory));
    }

    [Fact]
    public void PreflightRequiresTheEffectiveDatabaseServerAndEntraMembershipIdentifiers()
    {
        using var directory = new TestApplicationDirectory();
        var builder = directory.CreateBuilder();
        Assert.Equal("link-shortener", builder.GetClcApplicationPaths().ApplicationId);
        Assert.EndsWith(Path.Combine("clc", "link-shortener"), directory.Paths.ApplicationDataDirectory);
        var config = builder.Configuration;
        Assert.Null(Program.ValidateSettings(config));
        config["Clc:DatabaseServer"] = " ";
        Assert.Equal("Clc.DatabaseServer.Required", Program.ValidateSettings(config));
        config["Clc:Database:Hostname"] = "legacy.test";
        Assert.Null(Program.ValidateSettings(config));
        config["Clc:ApplicationName"] = "";
        Assert.Equal("Clc.ApplicationName.Required", Program.ValidateSettings(config));
        config["Clc:ApplicationName"] = "link-shortener";
        config["AzureAd:ClientId"] = " ";
        Assert.Equal("AzureAd.ClientId.Required", Program.ValidateSettings(config));
    }

    [Fact]
    public void InvalidConfigurationStopsStartupWithARedactedDiagnostic()
    {
        using var directory = new TestApplicationDirectory();
        File.WriteAllText(directory.Paths.ConfigurationFilePath, """{"AzureAd":{"ClientSecret":"synthetic-marker"}""");
        var error = Assert.Throws<ClcConfigurationException>(() => directory.CreateBuilder());
        Assert.Equal(ClcConfigurationErrorReason.MalformedJson, error.Reason);
        Assert.DoesNotContain("synthetic-marker", error.ToString());
    }

    [Fact]
    public async Task AuthoritativeSettingsReachTheHostAndLegacyDatabaseHostnameIsSupported()
    {
        using var directory = new TestApplicationDirectory();
        var file = directory.Paths.ConfigurationFilePath;
        var config = JsonNode.Parse(File.ReadAllText(file));
        config["Clc"]["DatabaseServer"] = " ";
        config["Clc"]["Database"] = new JsonObject { ["Hostname"] = "legacy.test" };
        File.WriteAllText(file, config.ToJsonString());
        var builder = directory.CreateBuilder("--Clc:ApplicationName=ignored", "--urls=https://localhost:8001");
        Program.AddServices(builder);
        await using var app = Program.BuildApplication(builder);
        await app.StartAsync();
        Assert.Equal("link-shortener", app.Configuration["Clc:ApplicationName"]);
        Assert.Equal("legacy.test", app.Configuration["Clc:DatabaseServer"]);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LinkShortenerDb>();
        Assert.Equal("legacy.test", new SqlConnectionStringBuilder(db.ConnectionString).DataSource);
        Assert.Equal("/signin-oidc", app.Configuration["AzureAd:CallbackPath"]);
        Assert.Equal("localhost", app.Configuration["AllowedHosts"]);
        Assert.Equal("https://localhost:8001", app.Configuration["urls"]);
        var links = app.Services.GetRequiredService<LinkGenerator>();
        Assert.Equal("/MicrosoftIdentity/Account/SignedOut",
            links.GetPathByPage("/Account/SignedOut", values: new { area = "MicrosoftIdentity" }));
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://excluded.invalid/note/AbC12");
        using var response = await client.SendAsync(request);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ForwardingRequiresExplicitConfiguration()
    {
        using var directory = new TestApplicationDirectory();
        var file = directory.Paths.ConfigurationFilePath;
        var config = JsonNode.Parse(File.ReadAllText(file)).AsObject();
        config.Remove("Cloudflare");
        File.WriteAllText(file, config.ToJsonString());
        var builder = directory.CreateBuilder();
        Program.AddServices(builder);
        await using var app = Program.BuildApplication(builder);
        await app.StartAsync();
        var result = await app.GetTestServer().SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            context.Request.Scheme = "https";
            context.Request.Host = new HostString("localhost");
            context.Request.Path = "/note/AbC12";
            context.Request.Headers["CF-Connecting-IP"] = "198.51.100.9";
        });
        Assert.Equal(StatusCodes.Status200OK, result.Response.StatusCode);
        Assert.Equal("127.0.0.1", result.GetClientIp());
    }

    [Fact]
    public async Task ExistingFlatKeyRingStillProtectsAndUnprotectsAfterCutover()
    {
        using var directory = new TestApplicationDirectory();
        var original = Directory.CreateTempSubdirectory();
        try
        {
            var oldProvider = DataProtectionProvider.Create(original, builder =>
            {
                builder.SetApplicationName("clc-link-shortener");
                if (OperatingSystem.IsWindows())
                {
                    builder.ProtectKeysWithDpapi(protectToLocalMachine: false);
                }
            });
            var before = oldProvider.CreateProtector("cutover-test");
            var payload = before.Protect("before");
            Directory.CreateDirectory(directory.Paths.KeysDirectory);
            foreach (var file in original.GetFiles("key-*.xml"))
            {
                file.CopyTo(Path.Combine(directory.Paths.KeysDirectory, file.Name));
            }

            var builder = directory.CreateBuilder();
            Program.AddServices(builder);
            await using var app = Program.BuildApplication(builder);
            await app.StartAsync();
            var after = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("cutover-test");
            Assert.Equal("before", after.Unprotect(payload));
            Assert.Equal("after", before.Unprotect(after.Protect("after")));
        }
        finally
        {
            original.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RestartReusesTheProtectedKeyRingAndWritesPrivateNoteRequestsSafely()
    {
        using var directory = new TestApplicationDirectory();
        string protectedValue;
        var file = directory.Paths.ConfigurationFilePath;
        var config = JsonNode.Parse(File.ReadAllText(file));
        config["Logging"] = new JsonObject { ["LogLevel"] = new JsonObject { ["Microsoft.AspNetCore"] = "Trace" } };
        File.WriteAllText(file, config.ToJsonString());
        var builder = directory.CreateBuilder();
        Program.AddServices(builder);
        await using (var first = Program.BuildApplication(builder))
        {
            await first.StartAsync();
            var options = first.Services.GetRequiredService<IOptions<DataProtectionOptions>>();
            Assert.Equal("clc-link-shortener", options.Value.ApplicationDiscriminator);
            protectedValue = first.Services.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("restart-test").Protect("test payload");
            using var client = first.GetTestClient();
            using var response = await client.GetAsync("https://localhost/note/private-path-sentinel");
            response.EnsureSuccessStatusCode();
            first.Logger.LogInformation("Synthetic restart check");
            first.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware")
                .LogError(new EventId(88), new Exception("private-note-content"), "GET /note/private-path-sentinel?key=private-credential");
        }

        var keys = directory.Paths.KeysDirectory;
        var key = XDocument.Load(Assert.Single(Directory.GetFiles(keys, "key-*.xml")));
        if (OperatingSystem.IsWindows())
        {
            var encrypted = Assert.Single(key.Descendants(), element => element.Name.LocalName == "encryptedSecret");
            Assert.Contains("DpapiXmlDecryptor", (string)encrypted.Attribute("decryptorType"));
            Assert.Empty(key.Descendants("masterKey"));
        }
        var logs = Directory.GetFiles(directory.Paths.LogsDirectory, "*.log");
        var log = string.Join("\n", logs.Select(File.ReadAllText));
        Assert.Contains("Synthetic restart check", log);
        Assert.Contains("Event 88 Exception", log);
        Assert.DoesNotContain("private-", log);

        builder = directory.CreateBuilder();
        Program.AddServices(builder);
        await using var second = Program.BuildApplication(builder);
        await second.StartAsync();
        Assert.Equal("test payload", second.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("restart-test").Unprotect(protectedValue));
    }
}
