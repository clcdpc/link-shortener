using System;
using System.IO;
using System.Linq;
using Clc.Authentication;
using Clc.Cloudflare.AspNetCore;
using Clc.Configuration;
using Clc.Deployment.AspNetCore;
using Clc.LinkShortener.Data;
using Clc.LinkShortener.Notes;
using Clc.Logging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web.UI;
using NLog.Filters;

namespace Clc.LinkShortener;

public static class Program
{
    internal static readonly ClcApplication Application = ClcApplication.Standard("link-shortener");

    public static int Main(string[] args)
    {
        if (ClcConfigurationCommandLine.TryHandle(args, Application, out var exitCode) ||
            ClcDeploymentValidator.TryRun(args, ValidateDeployment, Console.Out, out exitCode))
        {
            return exitCode;
        }

        ClcLogging logging = null;
        try
        {
            var builder = WebApplication.CreateBuilder(args);
            builder.AddClcConfiguration(Application);
            if (ValidateSettings(builder.Configuration) is { } diagnostic)
            {
                Console.Error.WriteLine($"{diagnostic}. Check '{builder.GetClcApplicationPaths().ConfigurationFilePath}'.");
                return 1;
            }

            logging = ClcLogging.Create(builder.GetClcApplicationPaths(), ConfigureLogging);
            AddServices(builder, logging);
            using var app = BuildApplication(builder);
            app.Run();
            return 0;
        }
        catch (ClcConfigurationException error)
        {
            Console.Error.WriteLine(error.Message); // The package redacts operational values.
        }
        catch (Exception error)
        {
            ReportStartupFailure(logging, error);
        }
        finally
        {
            logging?.Dispose();
        }
        return 1;
    }

    private static string ValidateDeployment(DeploymentValidationRequest request)
    {
        try
        {
            var paths = ClcApplicationPaths.Resolve(Application);
            if (!string.Equals(request.ConfigurationPath, paths.ConfigurationFilePath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                return "Configuration.PathMismatch";
            }

            var configuration = ClcConfigurationReader.LoadFromFile(Application.Id, request.ConfigurationPath);
            if (ValidateSettings(configuration) is { } diagnostic)
            {
                return diagnostic;
            }

            // Evaluate only the package's options validators. No host, authentication, keys or network activity.
            using var services = new ServiceCollection().AddClcCloudflare(configuration).BuildServiceProvider();
            _ = services.GetRequiredService<IOptions<CloudflareOptions>>().Value;
            return null;
        }
        catch (ClcConfigurationException error)
        {
            return $"Configuration.{error.Reason}";
        }
        catch (Exception error) when (error is OptionsValidationException or InvalidOperationException)
        {
            return "Cloudflare.InvalidSettings";
        }
    }

    internal static string ValidateSettings(IConfiguration configuration)
    {
        if (configuration.AsEnumerable().Any(pair => pair.Key.Contains("REPLACE_ME") || pair.Value?.Contains("REPLACE_ME") == true))
        {
            return "Configuration.UnreplacedPlaceholder";
        }

        if (string.IsNullOrWhiteSpace(DatabaseServer(configuration)))
        {
            return "Clc.DatabaseServer.Required";
        }

        if (string.IsNullOrWhiteSpace(configuration["Clc:ApplicationName"]))
        {
            return "Clc.ApplicationName.Required";
        }

        return string.IsNullOrWhiteSpace(configuration["AzureAd:ClientId"]) ? "AzureAd.ClientId.Required" : null;
    }

    private static string DatabaseServer(IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration["Clc:DatabaseServer"]) ? configuration["Clc:Database:Hostname"] : configuration["Clc:DatabaseServer"];

    internal static void ReportStartupFailure(ClcLogging logging, Exception error)
    {
        // Both package handlers render the exception, including any inner exceptions.
        var diagnostic = new Exception($"Link Shortener stopped ({error.GetType().Name}). Check application.json, directory permissions and the application log.");
        if (logging == null)
        {
            ClcLogging.WriteStartupFailure(diagnostic);
        }
        else
        {
            logging.LogFatal(diagnostic);
        }
    }

    internal static void ConfigureLogging(ClcLoggingOptions options)
    {
        // Warning and error messages can also contain share URLs, claims, cookies or SQL values.
        // Only ReportStartupFailure passes a sanitized exception to the startup logger.
        options.Layout = NLog.Layouts.Layout.FromMethod(entry =>
        {
            entry.Properties.TryGetValue("EventId", out var id);
            var message = entry.LoggerName switch
            {
                "Clc.Logging.Startup" when entry.Level == NLog.LogLevel.Fatal => entry.Exception?.Message,
                "Clc.LinkShortener" => entry.FormattedMessage,
                _ => $"Event {id ?? 0} {entry.Exception?.GetType().Name}"
            };
            return $"{entry.TimeStamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{entry.Level.Name.ToUpperInvariant()}] {entry.LoggerName} - {message}";
        });
        options.ConfigureNLog = logging =>
        {
            // Both hosts log the raw startup exception before it reaches Main's fatal handler.
            foreach (var rule in logging.LoggingRules)
            {
                rule.Filters.Add(new WhenMethodFilter(entry =>
                {
                    entry.Properties.TryGetValue("EventId", out var eventId);
                    return (entry.LoggerName, eventId) switch
                    {
                        ("Microsoft.AspNetCore.Hosting.Diagnostics", 6) => FilterResult.Ignore,
                        ("Microsoft.Extensions.Hosting.Internal.Host", 11) => FilterResult.Ignore,
                        _ => FilterResult.Log
                    };
                }));
            }

            // MVC trace can include bound arguments, and request diagnostics can include note URLs.
            logging.LoggingRules.Insert(0, new NLog.Config.LoggingRule
            {
                LoggerNamePattern = "Microsoft.AspNetCore.*",
                FinalMinLevel = NLog.LogLevel.Warn
            });
        };
    }

    internal static void AddServices(WebApplicationBuilder builder, ClcLogging logging = null)
    {
        builder.Logging.ClearProviders();
        if (logging == null)
        {
            builder.AddClcLogging(ConfigureLogging);
        }
        else
        {
            builder.AddClcLogging(logging);
        }

        var config = builder.Configuration;
        var databaseServer = DatabaseServer(config);
        config["Clc:DatabaseServer"] = databaseServer;

        var services = builder.Services;
        services.AddClcDeployment();
        services.AddClcAzureAdAuth(config);
        services.AddControllersWithViews(options =>
        {
            var policy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            options.Filters.Add(new AuthorizeFilter(policy));
        });
        services.AddRazorPages().AddMicrosoftIdentityUI();
        services.AddAuthorization(options =>
        {
            options.AddPolicy("IsClcUser", policy => policy.Requirements.Add(new IsClcUserRequirement()));
            options.DefaultPolicy = options.GetPolicy("IsClcUser");
        });

        services.AddSingleton(NoteWords.Load());
        services.AddClcCloudflare(config);
        services.AddRateLimiter(NoteRequests.ConfigureLimits);
        services.AddScoped(_ => new LinkShortenerDb(databaseServer));

        var keys = new DirectoryInfo(builder.GetClcApplicationPaths().KeysDirectory);
        var protection = services.AddDataProtection()
            .SetApplicationName("clc-link-shortener")
            .PersistKeysToFileSystem(keys);
        if (OperatingSystem.IsWindows())
        {
            protection.ProtectKeysWithDpapi(protectToLocalMachine: false);
        }
    }

    internal static WebApplication BuildApplication(WebApplicationBuilder builder)
    {
        var app = builder.Build();
        app.UseClcDeploymentReadiness();
        app.UseClcCloudflare();

        if (app.Environment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }
        else
        {
            app.UseExceptionHandler("/Home/Error");
            app.UseHsts();
        }
        app.UseWhen(context => NoteRequests.IsNotePath(context.Request.Path), notes =>
        {
            notes.Use(NoteRequests.SetPrivacyHeaders);
            notes.UseExceptionHandler(errors => errors.Run(context =>
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                context.Response.ContentType = "text/plain; charset=utf-8";
                return context.Response.WriteAsync("The note request could not be completed.");
            }));
        });

        app.UseHttpsRedirection();
        app.UseStaticFiles();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapControllerRoute("default", "{controller=Link}/{action=Index}/{id?}");
        app.MapControllerRoute("Follow ShortUrl", "{shortUrl}", new { controller = "Link", action = "Follow" });
        app.MapControllerRoute("View Note Warning", "note/{noteId}", new { controller = "Note", action = "Warning" });
        app.MapRazorPages();
        app.Lifetime.ApplicationStarted.Register(() => app.Logger.LogInformation("Link Shortener started."));
        app.MarkClcDeploymentReady();
        return app;
    }
}
