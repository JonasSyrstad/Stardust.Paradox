using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading.Tasks;
using Microsoft.Azure.Documents;
using Microsoft.Azure.Documents.Client;
using Microsoft.Extensions.Configuration;
using Stardust.Paradox.Data.Providers.Gremlin;
using Stardust.Nucleus;
using Stardust.Particles;
using Xunit;

namespace Stardust.Paradox.CosmosDbTest
{
    [CollectionDefinition(Name, DisableParallelization = true)]
    public class CosmosTestCollection : ICollectionFixture<CosmosTestFixture>
    {
        public const string Name = "Live Cosmos DB";
    }

    public sealed class CosmosTestFixture : IAsyncLifetime
    {
        private DocumentClient _client;
        private bool _created;

        public async Task InitializeAsync()
        {
            ConfigurationManagerHelper.SetManager(new NullManager());
            Resolver.LoadModuleConfiguration<TestBp>();
            var settings = CosmosTestSettings.Current;
            _client = new DocumentClient(settings.Endpoint, settings.Key);
            await _client.CreateDatabaseIfNotExistsAsync(new Database { Id = settings.Database });
            var collection = new DocumentCollection { Id = settings.Collection };
            collection.PartitionKey.Paths.Add("/pk");
            await _client.CreateDocumentCollectionAsync(
                UriFactory.CreateDatabaseUri(settings.Database), collection);
            _created = true;
            var connector = settings.CreateConnector();
            await connector.ExecuteAsync("g.V().count()", new Dictionary<string, object>());
        }

        public async Task DisposeAsync()
        {
            try
            {
                if (_created)
                {
                    var settings = CosmosTestSettings.Current;
                    await _client.DeleteDocumentCollectionAsync(
                        UriFactory.CreateDocumentCollectionUri(settings.Database, settings.Collection));
                }
            }
            finally
            {
                _client?.Dispose();
            }
        }
    }

    internal sealed class CosmosTestSettings
    {
        internal static CosmosTestSettings Current { get; } = Load();
        internal Uri Endpoint { get; private set; }
        internal string Host { get; private set; }
        internal string Key { get; private set; }
        internal string Database { get; private set; }
        internal string Collection { get; } = "live-tests-" + Guid.NewGuid().ToString("N");

        internal GremlinNetLanguageConnector CreateConnector() =>
            new GremlinNetLanguageConnector(Host, Database, Collection, Key);

        private static CosmosTestSettings Load()
        {
            var configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("cosmos.connection.local.json", optional: false, reloadOnChange: false)
                .Build();
            var connectionString = configuration["CosmosDb:ConnectionString"];
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("Set CosmosDb:ConnectionString in cosmos.connection.local.json.");
            var values = new DbConnectionStringBuilder { ConnectionString = connectionString };
            if (!values.TryGetValue("AccountEndpoint", out var endpointValue) ||
                !Uri.TryCreate(endpointValue.ToString(), UriKind.Absolute, out var endpoint) ||
                endpoint.Scheme != Uri.UriSchemeHttps ||
                !endpoint.Host.EndsWith(".documents.azure.com", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The live tests require an HTTPS Cosmos DB AccountEndpoint.");
            if (!values.TryGetValue("AccountKey", out var keyValue) || string.IsNullOrWhiteSpace(keyValue.ToString()))
                throw new InvalidOperationException("The live test connection string requires AccountKey.");
            if (!values.TryGetValue("ApiKind", out var apiKind) ||
                !string.Equals(apiKind.ToString(), "Gremlin", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The live test connection string requires ApiKind=Gremlin.");
            var database = configuration["CosmosDb:Database"];
            if (string.IsNullOrWhiteSpace(database))
                throw new InvalidOperationException("Set CosmosDb:Database to a dedicated integration-test database.");
            return new CosmosTestSettings
            {
                Endpoint = endpoint,
                Host = endpoint.Host.Replace(".documents.azure.com", ".gremlin.cosmos.azure.com"),
                Key = keyValue.ToString(),
                Database = database
            };
        }
    }
}
