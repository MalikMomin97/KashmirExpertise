using BizAccounts.Data;
using BizAccounts.Domain;
using BizAccounts.Mcp;
using BizAccounts.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// KashmirExpertise for AI agents (Claude Code, OpenCode, ...): an MCP server over stdio.
// Every change goes through the same services as the app's screens, so all business rules apply.
// stdout carries the MCP protocol only; anything else must go to stderr.

var home = Environment.GetEnvironmentVariable("BIZACCOUNTS_HOME") is { Length: > 0 } h ? h : Db.DefaultDataFolder;
var dbPath = Path.Combine(home, "Data", "business.db");
var problem = DbInitializer.CheckHealth(dbPath);
if (problem != null)
{
    Console.Error.WriteLine($"{AppInfo.Name}: the books cannot be opened safely. {problem} Open the {AppInfo.Name} app to recover them.");
    return 1;
}

var db = new Db(dbPath);
DbInitializer.Initialize(db, DateOnly.FromDateTime(DateTime.Today));
AuditSource.Tag = "AI agent";

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

Books.Register(builder.Services, db, new SystemClock());
Money.Symbol = new MasterDataService(db, new SystemClock()).GetProfile().CurrencySymbol;

builder.Services
    .AddMcpServer(o =>
    {
        o.ServerInfo = new() { Name = "kashmirexpertise", Title = AppInfo.Name, Version = typeof(Books).Assembly.GetName().Version?.ToString(3) ?? "" };
        o.ServerInstructions = Books.Instructions;
    })
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
return 0;
