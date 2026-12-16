using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Stardust.Nucleus;
using Stardust.Paradox.Data;
using Stardust.Paradox.Data.Annotations;
using Stardust.Paradox.Data.Annotations.DataTypes;
using Stardust.Paradox.Data.Internals;
using Stardust.Paradox.Data.Providers.Gremlin;
using Stardust.Paradox.Data.Traversals;
using Stardust.Paradox.Data.Traversals.Helpers;
using Stardust.Particles;
using Stardust.Particles.Collection.Arrays;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection.Metadata.Ecma335;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;
using static Stardust.Paradox.Data.Traversals.GremlinFactory;

namespace Stardust.Paradox.CosmosDbTest
{
    /// <summary>
    /// Test to capture the exact format of tree step output from CosmosDB
    /// This will be used as reference for InMemory implementation
    /// </summary>
    [Collection(CosmosTestCollection.Name)]
    public class TreeStepFormatTest : IDisposable
    {
        private readonly ITestOutputHelper _output;
        private IDependencyResolver _scope;

        public TreeStepFormatTest(ITestOutputHelper output)
        {
            _output = output;
            _scope = Resolver.CreateScopedResolver();
        }

        [Fact]
        public async Task CaptureTreeStepFormat()
        {
            // Clear any existing data
            await G.V().Drop().ExecuteAsync();
            
            using (var tc = TestContext())
            {
                // Create a simple tree structure for testing
                var root = CreateItem(tc, "root", "Root Node", true);
                var child1 = CreateItem(tc, "child1", "Child 1", true);
                var child2 = CreateItem(tc, "child2", "Child 2", true);
                var grandchild1 = CreateItem(tc, "grandchild1", "Grandchild 1", true);
                var grandchild2 = CreateItem(tc, "grandchild2", "Grandchild 2", true);

                await tc.SaveChangesAsync();

                // Create parent-child relationships
                root.Children.Add(child1);
                root.Children.Add(child2);
                child1.Children.Add(grandchild1);
                child1.Children.Add(grandchild2);

                await tc.SaveChangesAsync();

                // Test different tree queries to capture the format
                await TestBasicTreeQuery();
                await TestTreeWithRepeat();
                await TestTreeWithUntil();
            }
        }

        private Task TestBasicTreeQuery() =>
            AssertTreeAsync(G.V("root").Out("parent").Tree(), false);

        private Task TestTreeWithRepeat() =>
            AssertTreeAsync(G.V("root").Repeat(p => p.Out("parent"))
                .Until(p => p.OutE("parent").Count().Is(0)).Tree(), true);

        private Task TestTreeWithUntil() =>
            AssertTreeAsync(G.V("root").Until(p => p.OutE("parent").Count().Is(0))
                .Repeat(p => p.Out("parent")).Tree(), true);

        private async Task AssertTreeAsync(GremlinQuery query, bool includesGrandchildren)
        {
            var result = await query.ExecuteAsync();
            var json = JsonConvert.SerializeObject(result, Formatting.Indented);
            _output.WriteLine($"Query: {query}");
            _output.WriteLine(json);
            var data = JsonConvert.DeserializeObject<List<Dictionary<string, Vertex>>>(json);
            var root = Assert.Single(data)["root"];
            Assert.Equal("root", root.key.id);
            Assert.Equal(new[] { "child1", "child2" }, root.value.Keys.OrderBy(id => id).ToArray());
            if (includesGrandchildren)
                Assert.Equal(new[] { "grandchild1", "grandchild2" },
                    root.value["child1"].value.Keys.OrderBy(id => id).ToArray());
        }

        private TestContext TestContext()
        {
            JsonConvert.DefaultSettings = () =>
            {
                return new JsonSerializerSettings
                {
                    Formatting = Formatting.Indented,
                    Error = (sender, args) =>
                    {
                        Logging.DebugMessage("");
                    },

                }.RegisterGraphSerializer();
            };
            
            var tc = new TestContext(CosmosTestSettings.Current.CreateConnector());
            tc.OnDisposing = c =>
            {
                c.SaveChangesError -= OnTcOnSaveChangesError;
                c.SavingChanges -= OnTcOnSavingChanges;
                c.ChangesSaved -= OnTcOnChangesSaved;
            };
            tc.Disposing += Tc_Disposing;
            tc.SavingChanges += OnTcOnSavingChanges;
            tc.ChangesSaved += OnTcOnChangesSaved;
            tc.SaveChangesError += OnTcOnSaveChangesError;
            return tc;
        }

        private void Tc_Disposing(GraphContextBase sender)
        {
            _output.WriteLine($"Total RU Consumption {sender.ConsumedRU}");
        }

        private void OnTcOnSavingChanges(object sender, SaveEventArgs args)
        {
            _output.WriteLine($"saving changes with {args.TrackedItems.Count()} tracked items");
        }

        private void OnTcOnChangesSaved(object sender, SaveEventArgs args)
        {
            _output.WriteLine($"saved changes with {args.TrackedItems.Count()} tracked items");
        }

        private void OnTcOnSaveChangesError(object sender, SaveEventArgs args)
        {
            _output.WriteLine($"failed statement: {args.FailedUpdateStatement}");
            _output.WriteLine($"saving changes failed with message: {args.Error.Message}");
            _output.WriteLine(args.Error.StackTrace);
        }

        private static IProfile CreateItem(TestContext tc, string id, string occupation = null, bool isAdult = false)
        {
            var item = tc.CreateEntity<IProfile>(id);
            item.Name = id;
            item.Pk = id;
            item.FirstName = id;
            item.Ocupation = occupation;
            item.Adult = isAdult;
            return item;
        }

        public void Dispose()
        {
            _scope.TryDispose();
        }
    }
    public class Key
    {
        public string id { get; set; }
        public string label { get; set; }
        public string type { get; set; }
        public Properties properties { get; set; }
    }
    public class Vertex
    {
        public Key key { get; set; }
        public Dictionary<string, Vertex> value { get; set; }
    }




    public class StringValue
    {
        public string id { get; set; }
        public string value { get; set; }


    }

    public class LongValue
    {
        public string id { get; set; }
        public long value { get; set; }


    }

    public class BoolValue
    {
        public string id { get; set; }
        public object value { get; set; }
    }
    public class BoolValueList : List<BoolValue>
    {
        public static implicit operator BoolValueList(string d) => new BoolValueList { new BoolValue { value = d } };

        public static implicit operator BoolValueList(bool d) => new BoolValueList { new BoolValue { value = d } };

        public string GetValue()
        {
            return this.FirstOrDefault()?.value?.ToString();
        }
    }
    public class StringValueList : List<StringValue>
    {
        public static implicit operator StringValueList(string d) => new StringValueList { new StringValue { value = d } };

        public string GetValue()
        {
            return this.FirstOrDefault()?.value;
        }
    }

    public class LongValueList : List<LongValue>
    {
        public static implicit operator LongValueList(long d) => new LongValueList { new LongValue { value = d } };

        public long? GetValue()
        {
            return this.FirstOrDefault()?.value;
        }
    }

    public class Properties
    {
        public StringValueList production;
        public StringValueList autoAssignSubscription;
        public LongValueList modifiedDateTime;
        public StringValueList assetExternalId;
        public StringValueList prefix { get; set; }
        public StringValueList pk { get; set; }
        public StringValueList entityType { get; set; }
        public LongValueList createDateTime { get; set; }
        public StringValueList createdBy { get; set; }
        public StringValueList serviceId { get; set; }

        public string ServiceId() => serviceId?.GetValue();

        public StringValueList name { get; set; }

        public string Name() => name?.GetValue() ?? ServiceId();
        public StringValueList modifiedBy { get; set; }
        public StringValueList email { get; set; }
        public string Email() => email.GetValue();
        public StringValueList principalId { get; set; }
        public string PrincipalId() => principalId.GetValue();

        public BoolValueList isServicePrincipal { get; set; }

        public StringValueList vtm_locked { get; set; }

        public StringValueList accessLevel { get; set; }

        public StringValueList subscriptionState { get; set; }

        public ReadOnlySpan<char> Pk() => pk.GetValue();
    }
}