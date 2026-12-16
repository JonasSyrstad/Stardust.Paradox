using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using Stardust.Paradox.Data.Annotations;
using Stardust.Paradox.Data.InMemory.ExecutionEngine;
using Stardust.Paradox.Data.Internals;

namespace Stardust.Paradox.Data.InMemory.Tests;

[Collection(nameof(NullPropertyUpdateCollection))]
public class NullPropertyUpdateTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task SaveChanges_RemovesPropertiesAndPreservesOtherUpdates(bool parameterized, bool edge)
    {
        using var connector = new CosmosCompatibleConnector(parameterized);
        using var context = new NullPropertyContext(connector);
        var entity = await LoadEntity(context, edge);

        SetName(entity, "updated");
        SetAccessLevel(entity, null);
        SetRank(entity, null);
        entity.SetProperty("custom", null!);
        entity.SetProperty("kept", "new value");

        await context.SaveChangesAsync();

        var command = Assert.Single(connector.Commands);
        Assert.Contains(".optional(__.properties('accessLevel').drop())", command.Query);
        Assert.Contains(".optional(__.properties('rank').drop())", command.Query);
        Assert.Contains(".optional(__.properties('custom').drop())", command.Query);
        Assert.DoesNotContain("__accessLevel", command.Bindings.Keys);
        Assert.DoesNotContain("__rank", command.Bindings.Keys);
        Assert.DoesNotContain("__custom", command.Bindings.Keys);
        Assert.All(command.Bindings.Values, value => Assert.NotNull(value));
        Assert.Contains(parameterized ? ".property('name',__name)" : ".property('name','updated')", command.Query);
        var properties = connector.GetProperties(edge);
        Assert.False(properties.ContainsKey("accessLevel"));
        Assert.False(properties.ContainsKey("rank"));
        Assert.False(properties.ContainsKey("custom"));
        Assert.Equal("updated", properties["name"]);
        Assert.Equal("new value", properties["kept"]);
        Assert.Equal("unchanged", properties["untouched"]);
        Assert.False(((IGraphEntityInternal)entity).IsDirty);

        await context.SaveChangesAsync();
        Assert.Single(connector.Commands);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    public async Task SaveChanges_AppliesOnlyFinalValue(bool parameterized, bool edge, bool restore)
    {
        using var connector = new CosmosCompatibleConnector(parameterized);
        using var context = new NullPropertyContext(connector);
        var entity = await LoadEntity(context, edge);

        SetAccessLevel(entity, "intermediate");
        SetAccessLevel(entity, null);
        SetAccessLevel(entity, "restored");
        SetAccessLevel(entity, null);
        entity.SetProperty("custom", "intermediate");
        entity.SetProperty("custom", null!);
        entity.SetProperty("custom", "restored");
        entity.SetProperty("custom", null!);
        if (restore)
        {
            SetAccessLevel(entity, "final");
            entity.SetProperty("custom", "final");
        }

        await context.SaveChangesAsync();

        var command = Assert.Single(connector.Commands);
        var properties = connector.GetProperties(edge);
        if (restore)
        {
            Assert.Equal("final", properties["accessLevel"]);
            Assert.Equal("final", properties["custom"]);
            Assert.DoesNotContain(".optional(", command.Query);
            if (parameterized)
            {
                Assert.Equal("final", command.Bindings["__accessLevel"]);
                Assert.Equal("final", command.Bindings["__custom"]);
            }
        }
        else
        {
            Assert.False(properties.ContainsKey("accessLevel"));
            Assert.False(properties.ContainsKey("custom"));
            Assert.DoesNotContain("__accessLevel", command.Bindings.Keys);
            Assert.DoesNotContain("__custom", command.Bindings.Keys);
        }
        Assert.Equal("original", properties["name"]);
        Assert.Equal(7, properties["rank"]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task SaveChanges_FailureIncludesExactStatementInExceptionAndEvent(bool edge, bool parallel)
    {
        var originalParallel = GremlinContext.ParallelSaveExecution;
        try
        {
            GremlinContext.ParallelSaveExecution = parallel;
            using var connector = new CosmosCompatibleConnector(true);
            using var context = new NullPropertyContext(connector);
            var entity = await LoadEntity(context, edge);
            SetAccessLevel(entity, null);
            SaveEventArgs? error = null;
            context.SaveChangesError += (_, args) => error = args;
            connector.Failure = new InvalidOperationException("Server rejected update");

            var exception = await Assert.ThrowsAsync<GraphExecutionException>(() => context.SaveChangesAsync());

            var command = Assert.Single(connector.Commands);
            Assert.Equal(command.Query, exception.SaveEventArgs.FailedUpdateStatement);
            Assert.Same(error, exception.SaveEventArgs);
            Assert.Same(connector.Failure, exception.InnerException);
            Assert.Same(connector.Failure, error!.Error);
            Assert.True(((IGraphEntityInternal)entity).IsDirty);
        }
        finally
        {
            GremlinContext.ParallelSaveExecution = originalParallel;
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task SaveChanges_UpdatesVerticesAndEdgesInSameSave(bool parameterized, bool parallel)
    {
        var originalParallel = GremlinContext.ParallelSaveExecution;
        try
        {
            GremlinContext.ParallelSaveExecution = parallel;
            using var connector = new CosmosCompatibleConnector(parameterized);
            using var context = new NullPropertyContext(connector);
            var vertex = await LoadEntity(context, false);
            var edge = await LoadEntity(context, true);
            SetAccessLevel(vertex, null);
            SetAccessLevel(edge, null);
            SetName(vertex, "vertex updated");
            SetName(edge, "edge updated");

            await context.SaveChangesAsync();

            Assert.Equal(2, connector.Commands.Count);
            Assert.False(connector.GetProperties(false).ContainsKey("accessLevel"));
            Assert.False(connector.GetProperties(true).ContainsKey("accessLevel"));
            Assert.Equal("vertex updated", connector.GetProperties(false)["name"]);
            Assert.Equal("edge updated", connector.GetProperties(true)["name"]);
        }
        finally
        {
            GremlinContext.ParallelSaveExecution = originalParallel;
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task SaveChanges_EmptyStringIsNotARemoval(bool parameterized, bool edge)
    {
        using var connector = new CosmosCompatibleConnector(parameterized);
        using var context = new NullPropertyContext(connector);
        var entity = await LoadEntity(context, edge);
        SetAccessLevel(entity, null);
        SetAccessLevel(entity, "");

        await context.SaveChangesAsync();

        Assert.Equal("", connector.GetProperties(edge)["accessLevel"]);
        Assert.DoesNotContain(".optional(", Assert.Single(connector.Commands).Query);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Connector_RejectsEvenUnusedNullBindings(bool parameterized)
    {
        using var connector = new CosmosCompatibleConnector(parameterized);
        await Assert.ThrowsAsync<InvalidOperationException>(() => connector.ExecuteAsync("g.V('vertex')",
            new Dictionary<string, object> { ["unused"] = null! }));
        Assert.Single(await connector.ExecuteAsync("g.V('vertex')", new Dictionary<string, object>()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Optional_RemovesMissingAndExistingPropertiesWithoutLosingTraversers(bool edge)
    {
        using var connector = new CosmosCompatibleConnector(true);
        var parser = new TinkerGraphQueryParser(connector.Inner.Database);
        var selector = edge ? "g.E('edge')" : "g.V('vertex')";

        var results = parser.ParseAndExecute(selector +
            ".optional(__.properties('missing').drop())" +
            ".optional(__.properties('accessLevel').drop()).property('name','updated')").ToList();

        Assert.Single(results);
        Assert.False(connector.GetProperties(edge).ContainsKey("accessLevel"));
        Assert.Equal("updated", connector.GetProperties(edge)["name"]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Optional_DropsPropertiesFromCorrectOwner(bool edge, bool allProperties)
    {
        using var connector = new CosmosCompatibleConnector(true);
        var database = connector.Inner.Database;
        var vertex = database.AddVertex("person", "shared_id");
        var relationship = database.AddEdge("knows", "vertex", "target", "shared_id");
        vertex.SetProperty("access_level", "vertex value");
        relationship.SetProperty("access_level", "edge value");
        var parser = new TinkerGraphQueryParser(database);
        var selector = edge ? "g.E('shared_id')" : "g.V('shared_id')";
        var properties = allProperties ? "properties()" : "properties('access_level')";

        var results = parser.ParseAndExecute(selector + ".optional(__." + properties + ".drop())").ToList();

        Assert.Single(results);
        Assert.False((edge ? relationship.Properties : vertex.Properties).ContainsKey("access_level"));
        Assert.Equal(edge ? "vertex value" : "edge value",
            (edge ? vertex.Properties : relationship.Properties)["access_level"]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task SaveChanges_RemovesDynamicPropertyContainingUnderscores(bool parameterized, bool edge)
    {
        using var connector = new CosmosCompatibleConnector(parameterized);
        connector.GetProperties(edge)["access_level"] = "admin";
        using var context = new NullPropertyContext(connector);
        var entity = await LoadEntity(context, edge);
        Assert.Equal("admin", entity.GetProperty("access_level"));
        entity.SetProperty("access_level", null!);
        SetName(entity, "updated");

        await context.SaveChangesAsync();

        Assert.False(connector.GetProperties(edge).ContainsKey("access_level"));
        Assert.Equal("updated", connector.GetProperties(edge)["name"]);
        var command = Assert.Single(connector.Commands);
        Assert.Contains(".optional(__.properties('access_level').drop())", command.Query);
        Assert.DoesNotContain("__access_level", command.Bindings.Keys);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Properties_KeepExistingResponseShapeWithoutExposingOwnerMetadata(bool edge)
    {
        using var connector = new CosmosCompatibleConnector(true);
        var parser = new TinkerGraphQueryParser(connector.Inner.Database);
        var selector = edge ? "g.E('edge')" : "g.V('vertex')";

        var result = Assert.Single(parser.ParseAndExecute(selector + ".properties('accessLevel')"));
        var property = JObject.FromObject((object)result);

        Assert.Equal(new[] { "id", "key", "label", "value" }, property.Properties().Select(p => p.Name).OrderBy(name => name));
        Assert.Equal("accessLevel", property["key"]!.Value<string>());
        Assert.Equal("accessLevel", property["label"]!.Value<string>());
        Assert.Equal("admin", property["value"]!.Value<string>());
        Assert.Equal((edge ? "edge" : "vertex") + "_accessLevel", property["id"]!.Value<string>());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task SaveChanges_NewEntityWithClearedPropertyPreservesOtherValues(bool parameterized, bool edge)
    {
        using var connector = new CosmosCompatibleConnector(parameterized);
        using var context = new NullPropertyContext(connector);
        IDynamicGraphEntity entity;
        if (edge)
        {
            var source = await context.VAsync<INullPropertyVertex>("vertex");
            var target = await context.VAsync<INullPropertyVertex>("target");
            entity = context.Relationships.Create(source, target);
        }
        else
        {
            var vertex = context.CreateEntity<INullPropertyVertex>("new-vertex", "partition");
            vertex.Pk = "partition";
            entity = vertex;
        }
        SetAccessLevel(entity, "temporary");
        SetAccessLevel(entity, null);
        SetName(entity, "created");

        await context.SaveChangesAsync();

        var id = ((IGraphEntityInternal)entity).EntityKey;
        var properties = edge ? connector.Inner.Database.GetEdge(id).Properties
            : connector.Inner.Database.GetVertex(id).Properties;
        Assert.False(properties.ContainsKey("accessLevel"));
        Assert.Equal("created", properties["name"]);
        Assert.All(Assert.Single(connector.Commands).Bindings.Values, value => Assert.NotNull(value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveChanges_FailedRemovalCanBeRetried(bool edge)
    {
        using var connector = new CosmosCompatibleConnector(true);
        using var context = new NullPropertyContext(connector);
        var entity = await LoadEntity(context, edge);
        SetAccessLevel(entity, null);
        connector.Failure = new InvalidOperationException("Transient failure");
        await Assert.ThrowsAsync<GraphExecutionException>(() => context.SaveChangesAsync());
        Assert.Equal("admin", connector.GetProperties(edge)["accessLevel"]);

        connector.Failure = null;
        await context.SaveChangesAsync();

        Assert.False(connector.GetProperties(edge).ContainsKey("accessLevel"));
        Assert.False(((IGraphEntityInternal)entity).IsDirty);
        var commands = connector.Commands.ToArray();
        Assert.Equal(2, commands.Length);
        Assert.Equal(commands[0].Query, commands[1].Query);
    }

    private static async Task<IDynamicGraphEntity> LoadEntity(NullPropertyContext context, bool edge)
    {
        if (edge) return await context.EAsync<INullPropertyEdge>("edge");
        return await context.VAsync<INullPropertyVertex>("vertex");
    }

    private static void SetAccessLevel(IDynamicGraphEntity entity, string? value)
    {
        if (entity is INullPropertyVertex vertex) vertex.AccessLevel = value;
        else ((INullPropertyEdge)entity).AccessLevel = value;
    }

    private static void SetRank(IDynamicGraphEntity entity, int? value)
    {
        if (entity is INullPropertyVertex vertex) vertex.Rank = value;
        else ((INullPropertyEdge)entity).Rank = value;
    }

    private static void SetName(IDynamicGraphEntity entity, string value)
    {
        if (entity is INullPropertyVertex vertex) vertex.Name = value;
        else ((INullPropertyEdge)entity).Name = value;
    }

    private sealed class NullPropertyContext : GraphContextBase
    {
        public NullPropertyContext(IGremlinLanguageConnector connector)
            : base(connector, CreateServiceProvider()) { }

        public IEdgeGraphSet<INullPropertyEdge> Relationships => EdgeGraphSet<INullPropertyEdge>();

        private static IServiceProvider CreateServiceProvider()
        {
            var services = new ServiceCollection();
            services.AddEntityBinding((entity, implementation) => services.AddTransient(entity, implementation));
            return services.BuildServiceProvider();
        }

        protected override bool InitializeModel(IGraphConfiguration configuration)
        {
            configuration.ConfigureCollection<INullPropertyVertex>();
            configuration.ConfigureCollection<INullPropertyEdge>();
            return true;
        }
    }

    private sealed class CosmosCompatibleConnector : IGremlinLanguageConnector, IDisposable
    {
        public InMemoryGremlinLanguageConnector Inner { get; } = InMemoryGremlinLanguageConnector.Create();
        public ConcurrentQueue<(string Query, Dictionary<string, object> Bindings)> Commands { get; } = new();
        public Exception? Failure { get; set; }
        public bool CanParameterizeQueries { get; }
        public Features Features => Inner.Features;
        public double ConsumedRU => Inner.ConsumedRU;

        public CosmosCompatibleConnector(bool parameterized)
        {
            CanParameterizeQueries = parameterized;
            var vertex = Inner.Database.AddVertex("nullPropertyVertex", "vertex");
            var target = Inner.Database.AddVertex("nullPropertyVertex", "target");
            var edge = Inner.Database.AddEdge("nullPropertyEdge", vertex.Id, target.Id, "edge");
            foreach (var pair in new Dictionary<string, object>
            {
                ["pk"] = "partition", ["accessLevel"] = "admin", ["name"] = "original",
                ["rank"] = 7, ["custom"] = "old", ["untouched"] = "unchanged"
            })
            {
                vertex.SetProperty(pair.Key, pair.Value);
                edge.SetProperty(pair.Key, pair.Value);
            }
        }

        public IDictionary<string, object> GetProperties(bool edge) => edge
            ? Inner.Database.GetEdge("edge").Properties
            : Inner.Database.GetVertex("vertex").Properties;

        public async Task<IEnumerable<dynamic>> ExecuteAsync(string query, Dictionary<string, object> parametrizedValues)
        {
            if (parametrizedValues.Values.Any(value => value == null))
                throw new InvalidOperationException("Cosmos DB does not accept null bindings, even when unused.");
            if (query.Contains(".sideEffect("))
                throw new InvalidOperationException("sideEffect is not on the Cosmos DB documented step allowlist.");
            if (query.Contains(".property(") || query.Contains(".optional("))
            {
                Commands.Enqueue((query, new Dictionary<string, object>(parametrizedValues)));
                await Task.Yield();
                if (Failure != null) throw Failure;
            }
            var results = await Inner.ExecuteAsync(query, parametrizedValues);
            // Adapt in-memory scalar vertex properties to the Cosmos GraphSON shape used by the ORM.
            return results.Select(value =>
            {
                var item = JObject.FromObject((object)value);
                if (item["type"]?.Value<string>() == "vertex" && item["properties"] is JObject properties)
                {
                    foreach (var property in properties.Properties().ToList())
                    {
                        if (property.Value is not JArray)
                            property.Value = new JArray(new JObject { ["value"] = property.Value });
                    }
                }
                return (dynamic)item;
            }).ToList();
        }

        public void Dispose() => Inner.Dispose();
    }
}

[CollectionDefinition(nameof(NullPropertyUpdateCollection), DisableParallelization = true)]
public class NullPropertyUpdateCollection { }

[VertexLabel("nullPropertyVertex")]
public interface INullPropertyVertex : IVertex, IDynamicGraphEntity
{
    string Id { get; }
    string Pk { get; set; }
    string? AccessLevel { get; set; }
    int? Rank { get; set; }
    string Name { get; set; }
}

[EdgeLabel("nullPropertyEdge")]
public interface INullPropertyEdge : IEdge<INullPropertyVertex, INullPropertyVertex>, IDynamicGraphEntity
{
    string Id { get; }
    string? AccessLevel { get; set; }
    int? Rank { get; set; }
    string Name { get; set; }
}
