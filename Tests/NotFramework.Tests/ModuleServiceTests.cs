using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.EF;
using Not.Core.Persistence;
using Not.Core.Service;
using Not.Generator;
using Not.Modules.Security;
using Not.Schema;
using Not.Sqlite.Persistence;
using Sample.Product;
using Xunit;

namespace Not.Core.Tests;

/// <summary>What layers bring along: module services in layer order, replaced by name, with settings; known objects.</summary>
public sealed class ModuleServiceTests : IAsyncLifetime
{
    private readonly SqliteMemoryDatabase _db = new();
    private readonly List<WebApplication> _apps = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var app in _apps)
            await app.DisposeAsync();
        _db.Dispose();
    }

    /// <summary>The sample's layers with <typeparamref name="TLayers"/> on top, over a new database; started.</summary>
    private async Task<WebApplication> Start<TLayers>(Dictionary<string, string?>? configuration = null) where TLayers : INotLayers
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        if (configuration != null)
            builder.Configuration.AddInMemoryCollection(configuration);
        builder.Services.AddNotFramework<ProductModel>(o => _db.Configure(o));
        builder.Services.AddSingleton<Journal>();
        builder.Services.AddNotLayers<TLayers>();
        var app = builder.Build();
        _apps.Add(app);
        using (var scope = app.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<DatabaseContext>().Database.EnsureCreated();
        await app.StartAsync();
        return app;
    }

    // ── Start, stop, and a service registered again ───────────────────────────

    public sealed class Journal
    {
        public List<string> Entries { get; } = [];
    }

    public interface IGreeter
    {
        string Greet();
    }

    public class RecordingService(Journal journal) : ModuleService
    {
        public override Task StartAsync(ISession session, CancellationToken cancellationToken)
        {
            // The known objects are there already, and the session is the system's.
            var tenant = SampleKnown.South.Get(session).Name;
            journal.Entries.Add($"start {GetType().Name} {tenant} {ReferenceEquals(session.Auth, Authorization.System)}");
            return Task.CompletedTask;
        }

        public override Task StopAsync(CancellationToken cancellationToken)
        {
            journal.Entries.Add($"stop {GetType().Name}");
            return Task.CompletedTask;
        }
    }

    public sealed class FirstService(Journal journal) : RecordingService(journal);
    public sealed class SecondService(Journal journal) : RecordingService(journal);

    public class Greeter(Journal journal) : RecordingService(journal), IGreeter
    {
        public virtual string Greet() => "hello";
    }

    public sealed class LoudGreeter(Journal journal) : Greeter(journal)
    {
        public override string Greet() => "HELLO";
    }

    /// <summary>The sample, a layer Low with two services, and a layer High that adds one and derives from the greeter.</summary>
    public sealed class TwoLayers : INotLayers
    {
        public static void Register(NotLayerBuilder layers)
        {
            ProductLayers.Register(layers);
            layers.Begin("Low").Service<FirstService>().Service<IGreeter, Greeter>();
            layers.Begin("High").Service<SecondService>().Service<LoudGreeter>();
        }

        public static IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>();
    }

    [Fact]
    public async Task Services_StartInLayerOrder_AfterTheKnownObjects_AndStopTheOtherWayRound()
    {
        var app = await Start<TwoLayers>();
        var journal = app.Services.GetRequiredService<Journal>();
        // The loud greeter replaced the greeter (by default), in its place.
        Assert.Equal(["start FirstService Süd True", "start LoudGreeter Süd True", "start SecondService Süd True"], journal.Entries);

        await app.StopAsync();
        Assert.Equal(["stop SecondService", "stop LoudGreeter", "stop FirstService"], journal.Entries.Skip(3));
    }

    [Fact]
    public async Task ADerivedService_ReplacesTheLowerOne_ByDefault_UnderEveryClassItIsFoundBy()
    {
        var app = await Start<TwoLayers>();
        var loud = app.Services.GetRequiredService<LoudGreeter>();
        Assert.Equal("HELLO", app.Services.GetRequiredService<IGreeter>().Greet());
        Assert.Same(loud, app.Services.GetRequiredService<Greeter>());
        Assert.Equal(3, app.Services.GetServices<ModuleService>().Count());
        using var session = app.Services.GetRequiredService<ISessionFactory>().Create();
        Assert.Same(loud, session.GetService<IGreeter>());
        Assert.Equal(["Low", "High"], app.Services.GetRequiredService<ModuleServices>().Of(typeof(IGreeter)).Select(r => r.Layer));
    }

    /// <summary>Reports each layer adds; how a higher layer's service merges with the lower one is its <see cref="Mode"/>.</summary>
    public class Reports : ModuleService
    {
        public List<string> All { get; } = ["contacts"];

        public virtual ModuleServiceMerge Mode => ModuleServiceMerge.Replace;

        protected override ModuleServiceMerge Merge(ModuleService lower)
        {
            var reports = (Reports)lower;
            if (Mode == ModuleServiceMerge.Merge)
                reports.All.AddRange(All.Where(r => !reports.All.Contains(r)));   // into the lower one
            else if (Mode == ModuleServiceMerge.Replace)
                All.InsertRange(0, reports.All.Where(r => !All.Contains(r)));     // taken over from it
            return Mode;
        }
    }

    public class StationReports : Reports
    {
        public StationReports() => All.Add("stations");
    }

    public sealed class RegionReports : StationReports
    {
        public RegionReports() => All.Add("regions");

        public override ModuleServiceMerge Mode => ModuleServiceMerge.Merge;
    }

    public sealed class ExtraReports : Reports
    {
        public ExtraReports() => All.Add("extra");

        public override ModuleServiceMerge Mode => ModuleServiceMerge.Parallel;
    }

    /// <summary>Over three layers: StationReports replaces Reports taking its reports, RegionReports merges into it.</summary>
    public sealed class ThreeLayers : INotLayers
    {
        public static void Register(NotLayerBuilder layers)
        {
            layers.Begin("Low").Service<Reports>();
            layers.Begin("Middle").Service<StationReports>();
            layers.Begin("High").Service<RegionReports>();
        }

        public static IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>();
    }

    [Fact]
    public void AServiceRegisteredAgain_OverSeveralLayers_ReplacesOrMergesAsItsMergeSays()
    {
        var services = new ServiceCollection().AddNotLayers<ThreeLayers>().BuildServiceProvider();
        var reports = services.GetRequiredService<Reports>();
        Assert.IsType<StationReports>(reports);                                            // replaced, then merged into
        Assert.Equal(["contacts", "stations", "regions"], reports.All);
        Assert.Same(reports, services.GetRequiredService<StationReports>());
        Assert.Single(services.GetServices<Reports>());
        Assert.Contains("merged into another one", Assert.Throws<InvalidOperationException>(() => services.GetRequiredService<RegionReports>()).Message);
    }

    public sealed class Parallel : INotLayers
    {
        public static void Register(NotLayerBuilder layers)
        {
            layers.Begin("Low").Service<Reports>();
            layers.Begin("High").Service<ExtraReports>();
        }

        public static IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>();
    }

    [Fact]
    public void AServiceRegisteredAgain_CanRunNextToTheLowerOne()
    {
        var services = new ServiceCollection().AddNotLayers<Parallel>().BuildServiceProvider();
        Assert.IsType<ExtraReports>(services.GetRequiredService<Reports>());              // asking for one: the higher
        Assert.Equal([typeof(Reports), typeof(ExtraReports)], services.GetServices<Reports>().Select(r => r.GetType()));
        Assert.Equal(2, services.GetServices<ModuleService>().Count());
    }

    public interface IReportSource;
    public interface IMailSource;
    public sealed class ReportsOnly : ModuleService, IReportSource;
    public sealed class MailOnly : ModuleService, IMailSource;
    public sealed class Both : ModuleService, IReportSource, IMailSource;
    public sealed class Ambiguous : INotLayers
    {
        public static void Register(NotLayerBuilder layers)
        {
            layers.Begin("Low").Service<IReportSource, ReportsOnly>().Service<IMailSource, MailOnly>();
            layers.Begin("High").Service<Both>();
        }

        public static IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>();
    }

    public sealed class Twice : INotLayers
    {
        public static void Register(NotLayerBuilder layers)
            => layers.Begin("Low").WorkflowStep("count", _ => 1).WorkflowStep("count", _ => 2);

        public static IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>();
    }

    public sealed class ServiceTwice : INotLayers
    {
        public static void Register(NotLayerBuilder layers) => layers.Begin("Low").Service<Reports>().Service<StationReports>();

        public static IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>();
    }

    [Fact]
    public void AServiceOfTwoFamilies_OrOneTwiceInALayer_IsRefused()
    {
        Assert.Contains("Layer 'High' registers "+typeof(Both).FullName+", which is more than one service: " + typeof(IReportSource).FullName + ", " + typeof(IMailSource).FullName, Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddNotLayers<Ambiguous>()).Message);
        Assert.Contains("Layer 'Low' registers the service 'Not.Core.Tests.ModuleServiceTests.Reports' twice", Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddNotLayers<ServiceTwice>()).Message);
        Assert.Contains("Layer 'Low' registers the workflow step 'count' twice", Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddNotLayers<Twice>()).Message);
    }

    [Theory]
    [InlineData(typeof(Reports), "Not.Core.Tests.ModuleServiceTests.Reports")]
    [InlineData(typeof(IGreeter), "Not.Core.Tests.ModuleServiceTests.IGreeter")]
    [InlineData(typeof(ModuleService), "Not.Core.Service.ModuleService")]
    public void TheSettingsOfAService_AreUnderItsFullName(Type type, string name) => Assert.Equal(name, ModuleServices.NameOf(type));

    public sealed class StepsOverLayers : INotLayers
    {
        public static void Register(NotLayerBuilder layers)
        {
            layers.Begin("Low").WorkflowStep("count", _ => 1).LookupFilter<Station>("Some", q => q.Take(1));
            layers.Begin("High").WorkflowStep("count", _ => 2);
        }

        public static IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>();
    }

    [Fact]
    public async Task WorkflowStepsAndLookupFilters_OfAllLayersAreThere_AHigherOneInThePlaceOfTheLower()
    {
        var services = new ServiceCollection().AddNotLayers<StepsOverLayers>().BuildServiceProvider();
        Assert.Equal(2, await services.GetRequiredService<WorkflowSteps>().Find("count")!(null!));
        Assert.NotNull(services.GetRequiredService<LookupFilters>().Find(typeof(Station), "Some"));
    }

    // ── Known objects ─────────────────────────────────────────────────────────

    public sealed class SameKnown : INotLayers
    {
        public static readonly Known<Role> Lower = new("Test.Role", r => r.Name = "Lower");
        public static readonly Known<Role> Higher = new("Test.Role", r => r.Name = "Higher");

        public static void Register(NotLayerBuilder layers)
        {
            ProductLayers.Register(layers);
            layers.Begin("Low").Known(Lower);
            layers.Begin("High").Known(Higher);
        }

        public static IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>();
    }

    [Fact]
    public async Task KnownObjects_OfAllLayersAreCreated_OneOfTheSameKeyByTheLowerLayer_AndBothFindIt()
    {
        var app = await Start<SameKnown>();
        using var session = app.Services.GetRequiredService<ISessionFactory>().Create();
        Assert.Equal("System administrator", session.Query<Role>().Single(r => r.ShortName == "Not.SystemAdministrator").Name);   // Security's
        Assert.Equal(["Manage users, roles and tenants", "Reload the UI files"],
            session.Query<Permission>().Where(p => p.ShortName!.StartsWith("Not.")).OrderBy(p => p.ShortName).Select(p => p.Name).ToList());
        Assert.Equal("Dispatcher", SampleKnown.Dispatcher.Get(session).Name);                                                  // the sample's
        Assert.Equal("Lower", SameKnown.Higher.Get(session).Name);
        Assert.Same(SameKnown.Lower.Get(session), SameKnown.Higher.Get(session));
    }

    // ── Settings ──────────────────────────────────────────────────────────────

    public sealed class MailSettings
    {
        public string Sender { get; set; } = "default@example.com";
        public int Retries { get; set; } = 1;
        public string? Server { get; set; }
    }

    public sealed class MailService : ModuleService<MailSettings>;

    public sealed class Mail : INotLayers
    {
        public static void Register(NotLayerBuilder layers)
        {
            ProductLayers.Register(layers);
            layers.Begin("Low").Service<MailService>().Service<FirstService>();
        }

        public static IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>
        {
            ["Not.Core.Tests.ModuleServiceTests.MailService:Sender"] = "layer@example.com",
            ["Not.Core.Tests.ModuleServiceTests.MailService:Retries"] = "2",
        };
    }

    [Fact]
    public async Task Settings_AreTheDefaults_OverlaidByTheLayers_ThenByTheConfiguration()
    {
        var app = await Start<Mail>(new() { ["Not:Services:Not.Core.Tests.ModuleServiceTests.MailService:Retries"] = "5", ["Not:Services:Not.Core.Tests.ModuleServiceTests.MailService:Server"] = "smtp.local" });
        var mail = app.Services.GetRequiredService<MailService>();
        Assert.Equal(("layer@example.com", 5, "smtp.local"), (mail.Settings.Sender, mail.Settings.Retries, mail.Settings.Server));
    }

    [Theory]
    [InlineData("Not:Services:Not.Core.Tests.ModuleServiceTests.MailService:Sendr", "Sendr")]
    [InlineData("Not:Services:Post:Sender", "the service 'Post', which no layer registers")]
    [InlineData("Not:Services:Not.Core.Tests.ModuleServiceTests.FirstService:Sender", "the service 'Not.Core.Tests.ModuleServiceTests.FirstService', which has none")]
    public async Task Settings_ThatFitNoService_StopTheStart(string key, string error)
    {
        var e = await Assert.ThrowsAnyAsync<Exception>(() => Start<Mail>(new() { [key] = "x" }));
        Assert.Contains(error, e.Message);
    }

    [Fact]
    public void LayerSettings_OverlayValueByValue_AListAsAWhole()
    {
        var settings = LayerSettings.MergeTexts([
            ("low", "Mail:\n  Sender: low@example.com\n  Retries: 1\n  Hosts: [a, b, c]\n  Tls: { Enabled: true, Port: 465 }\n"),
            ("high", "mail:\n  retries: 3\n  hosts: [x]\n  tls: { port: 587 }\nPost:\n  Box: ~\n"),
        ]);
        Assert.Equal(new Dictionary<string, string?>
        {
            ["Mail:Sender"] = "low@example.com", ["Mail:Retries"] = "3", ["Mail:Hosts:0"] = "x",
            ["Mail:Tls:Enabled"] = "true", ["Mail:Tls:Port"] = "587", ["Post:Box"] = null,
        }, settings.ToDictionary(StringComparer.OrdinalIgnoreCase));
        Assert.Contains("must map service names", Assert.Throws<ModelDefinitionException>(() => LayerSettings.MergeTexts([("bad", "- a")])).Message);
        Assert.Contains("service 'Mail'", Assert.Throws<ModelDefinitionException>(() => LayerSettings.MergeTexts([("bad", "Mail: 3")])).Message);
    }

    // ── Generated code ────────────────────────────────────────────────────────

    [Fact]
    public async Task TheGeneratedLayers_CallEachLayersRegister_InLayerOrder_WithTheMergedSettings()
    {
        var model = ModelMerger.Merge([
            LayerLoader.Parse("name: Low\nnamespace: Demo.Low\n"),
            LayerLoader.Parse("name: High\nnamespace: Demo.High\ndependsOn: [Low]\n"),
        ], "High");
        var code = CSharpGenerator.Generate(model, settings: new Dictionary<string, string?> { ["Mail:Sender"] = "a\"b" }) + """

            namespace Demo.Low
            {
                static partial class LowLayer
                {
                    static partial void Register(global::Not.Core.Service.NotLayerBuilder layer) => layer.WorkflowStep("who", _ => "low").WorkflowStep("low", _ => layer.Layer);
                }
            }
            namespace Demo.High
            {
                static partial class HighLayer
                {
                    static partial void Register(global::Not.Core.Service.NotLayerBuilder layer) => layer.WorkflowStep("who", _ => "high");
                }
            }
            """;
        var layers = GeneratorTests.Compile(code).GetType("Demo.High.HighLayers", throwOnError: true)!;
        var services = new ServiceCollection();
        typeof(NotLayerExtensions).GetMethod(nameof(NotLayerExtensions.AddNotLayers))!.MakeGenericMethod(layers).Invoke(null, [services]);
        var steps = services.BuildServiceProvider().GetRequiredService<WorkflowSteps>();
        Assert.Equal("high", await steps.Find("who")!(null!));
        Assert.Equal("High", await steps.Find("low")!(null!));   // the builder is at the last layer by then
        var settings = (IReadOnlyDictionary<string, string?>)layers.GetProperty(nameof(INotLayers.Settings))!.GetValue(null)!;
        Assert.Equal("a\"b", settings["mail:sender"]);
    }
}
