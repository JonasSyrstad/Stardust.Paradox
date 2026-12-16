using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Stardust.Paradox.Data;
using Stardust.Paradox.Data.Annotations;
using Xunit;

namespace Stardust.Paradox.CosmosDbTest
{
    [Collection(CosmosTestCollection.Name)]
    public class NullPropertyUpdateTests
    {
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        [InlineData(false, true)]
        public async Task ClearProperties_PreservesMixedUpdatesWithoutNullBindings(bool parameterized, bool edge)
        {
            var connector = new RecordingConnector(parameterized);
            var ids = await SeedAsync(connector);
            using (var context = new TestContext(connector))
            {
                var entity = await LoadAsync(context, ids, edge);
                SetClearedProperty(entity, null);
                entity.SetProperty("access_level", null);
                entity.SetProperty("kept", "updated");
                await context.SaveChangesAsync();
            }

            var selector = Selector(ids, edge);
            var property = edge ? "manager" : "lastName";
            Assert.All(connector.Commands, command =>
                Assert.All(command.Bindings.Values, value => Assert.NotNull(value)));
            Assert.Contains(connector.Commands, command => command.Query.Contains(".optional(__.properties('" + property + "').drop())"));
            Assert.Equal(0L, (long)(await connector.ExecuteAsync(selector + ".properties('" + property + "','access_level').count()",
                new Dictionary<string, object>())).Single());
            Assert.Equal("updated", (string)(await connector.ExecuteAsync(selector + ".values('kept')",
                new Dictionary<string, object>())).Single());
            using (var context = new TestContext(connector))
            {
                var entity = await LoadAsync(context, ids, edge);
                Assert.Null(GetClearedProperty(entity));
                Assert.Null(entity.GetProperty("access_level"));
                Assert.Equal("updated", entity.GetProperty("kept"));
            }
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
        public async Task RepeatedChanges_SaveOnlyTheFinalValue(bool parameterized, bool edge, bool restore)
        {
            var connector = new RecordingConnector(parameterized);
            var ids = await SeedAsync(connector);
            using (var context = new TestContext(connector))
            {
                var entity = await LoadAsync(context, ids, edge);
                SetClearedProperty(entity, "intermediate");
                SetClearedProperty(entity, null);
                SetClearedProperty(entity, "restored");
                SetClearedProperty(entity, null);
                entity.SetProperty("access_level", "intermediate");
                entity.SetProperty("access_level", null);
                entity.SetProperty("access_level", "restored");
                entity.SetProperty("access_level", null);
                if (restore)
                {
                    SetClearedProperty(entity, "final");
                    entity.SetProperty("access_level", "final");
                }
                await context.SaveChangesAsync();
            }

            using (var context = new TestContext(connector))
            {
                var entity = await LoadAsync(context, ids, edge);
                Assert.Equal(restore ? "final" : null, GetClearedProperty(entity));
                Assert.Equal(restore ? "final" : null, entity.GetProperty("access_level"));
                Assert.Equal("original", entity.GetProperty("kept"));
            }
        }

        private static async Task<string[]> SeedAsync(IGremlinLanguageConnector connector)
        {
            var suffix = Guid.NewGuid().ToString("N");
            var ids = new[] { "person-" + suffix, "company-" + suffix, "edge-" + suffix };
            var raw = CosmosTestSettings.Current.CreateConnector();
            await raw.ExecuteAsync("g.addV('person').property('id',personId).property('pk',personId)" +
                ".property('lastName','old').property('access_level','old').property('kept','original')",
                new Dictionary<string, object> { ["personId"] = ids[0] });
            await raw.ExecuteAsync("g.addV('company').property('id',companyId).property('pk',companyId)",
                new Dictionary<string, object> { ["companyId"] = ids[1] });
            await raw.ExecuteAsync("g.V(companyId).addE('employer').to(g.V(personId)).property('id',edgeId)" +
                ".property('manager','old').property('access_level','old').property('kept','original')",
                new Dictionary<string, object> { ["personId"] = ids[0], ["companyId"] = ids[1], ["edgeId"] = ids[2] });
            return ids;
        }

        private static string Selector(string[] ids, bool edge) =>
            edge ? "g.E('" + ids[2] + "')" : "g.V('" + ids[0] + "')";

        private static async Task<IDynamicGraphEntity> LoadAsync(TestContext context, string[] ids, bool edge)
        {
            if (edge) return await context.EAsync<IEmployment>(ids[2]);
            return await context.VAsync<IProfile>(ids[0], ids[0]);
        }

        private static void SetClearedProperty(IDynamicGraphEntity entity, string value)
        {
            if (entity is IProfile profile) profile.LastName = value;
            else ((IEmployment)entity).Manager = value;
        }

        private static string GetClearedProperty(IDynamicGraphEntity entity) =>
            entity is IProfile profile ? profile.LastName : ((IEmployment)entity).Manager;

        private sealed class RecordingConnector : IGremlinLanguageConnector
        {
            private readonly IGremlinLanguageConnector _inner = CosmosTestSettings.Current.CreateConnector();
            public List<Command> Commands { get; } = new List<Command>();
            public bool CanParameterizeQueries { get; }
            public Features Features => new Features(CanParameterizeQueries, true, true, true, true);
            public double ConsumedRU => _inner.ConsumedRU;

            public RecordingConnector(bool parameterized) { CanParameterizeQueries = parameterized; }

            public Task<IEnumerable<dynamic>> ExecuteAsync(string query, Dictionary<string, object> parametrizedValues)
            {
                Commands.Add(new Command { Query = query, Bindings = new Dictionary<string, object>(parametrizedValues) });
                return _inner.ExecuteAsync(query, parametrizedValues);
            }
        }

        private sealed class Command
        {
            public string Query { get; set; }
            public Dictionary<string, object> Bindings { get; set; }
        }
    }
}
