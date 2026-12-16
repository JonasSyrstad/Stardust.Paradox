using Gremlin.Net.Driver;
using Gremlin.Net.Driver.Exceptions;
using Gremlin.Net.Structure.IO.GraphSON;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Stardust.Paradox.Data.Internals;
using Stardust.Particles;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Threading.Tasks;

namespace Stardust.Paradox.Data.Providers.Gremlin
{
    public class GremlinNetLanguageConnector : LanguageConnectorBase, IGremlinLanguageConnector//, IDisposable
    {
        public static ConnectionPoolSettings ConnectionPoolSettings { get; set; }
        public static Action<ClientWebSocketOptions> WebSocketConfiguration { get; set; }

        public static bool IsAspNetCore { get; set; }
        private GremlinClient _client;
        private static readonly object lockObject = new object();
        private static readonly ConcurrentDictionary<string, GremlinClient> gremlinClients = new ConcurrentDictionary<string, GremlinClient>();
        private readonly string _key;
        private GremlinServer _server;


        /// <summary>
        /// Connecting to Cosmos DB
        /// </summary>
        /// <param name="gremlinHostname">DBAccountName.gremlin.cosmosdb.azure.com</param>
        /// <param name="databaseName"></param>
        /// <param name="graphName"></param>
        /// <param name="accessKey"></param>
        public GremlinNetLanguageConnector(string gremlinHostname, string databaseName, string graphName, string accessKey, ILogging logger = null) : base(logger)
        {
            _key = $"{gremlinHostname.ToLower()}.{databaseName.ToLower()}.{graphName.ToLower()}";
            _server = new GremlinServer(gremlinHostname, 443, true, $"/dbs/{databaseName}/colls/{graphName}", accessKey);
            InitializeClient();
        }

        private void InitializeClient()
        {
            if (gremlinClients.TryGetValue(_key, out _client)) return;
            lock (lockObject)
            {
                if (gremlinClients.TryGetValue(_key, out _client)) return;
                _client = new GremlinClient(_server, new GraphSON2Reader(),
                    new GraphSON2Writer(), GremlinClient.GraphSON2MimeType, ConnectionPoolSettings = ConnectionPoolSettings, WebSocketConfiguration= WebSocketConfiguration);
                gremlinClients.TryAdd(_key, _client);
            }
        }

        public GremlinNetLanguageConnector(string gremlinHostname, string username, string password, int port = 8182, bool enableSsl = true, ILogging logger = null) : base(logger)
        {
            _key = $"{gremlinHostname.ToLower()}.{username.ToLower()}.{port}";
            _server = new GremlinServer(gremlinHostname, port, enableSsl, username, password);
            InitializeClient();

        }

        public virtual async Task<IEnumerable<dynamic>> ExecuteAsync(string compileQuery, Dictionary<string, object> parametrizedValues)
        {
            var executeQuery = true;
            var retry = 0;
            const int maxRetries = 5;

            while (executeQuery && retry <= maxRetries)
            {
                try
                {
                    var resp = await _client.SubmitAsync<dynamic>(compileQuery, parametrizedValues)
                        .ConfigureAwait(false);
                    if (resp.StatusAttributes.TryGetValue("x-ms-total-request-charge", out var ru))
                    {
                        Log($"gremlin: {compileQuery}{Environment.NewLine}{JsonConvert.SerializeObject(parametrizedValues, Formatting.Indented)} (ru cost: {ru})");
                        ConsumedRU += (double)ru;
                    }
                    else
                        Log($"gremlin: {compileQuery}");

                    return resp.Select(item => item is IDictionary<string, object> map
                        ? (dynamic)JObject.FromObject(map)
                        : item).ToList();
                }
                catch (AggregateException aggregateException)
                {
                    if (aggregateException.InnerException is IOException || aggregateException.InnerException is ServerUnavailableException || aggregateException.InnerException is NoConnectionAvailableException)
                    {
                        await HandleConnectionException(aggregateException.InnerException);
                        retry++;
                        if (retry > maxRetries)
                        {
                            Log($"Maximum retry attempts ({maxRetries}) exceeded for connection exception: {aggregateException.InnerException.Message}");
                            throw;
                        }
                    }
                    if (aggregateException.InnerException is ResponseException rex)
                    {
                        await HandleResponseException($"{compileQuery}", rex, retry, parametrizedValues);
                        retry++;
                        if (retry > maxRetries)
                        {
                            Log($"Maximum retry attempts ({maxRetries}) exceeded for response exception: {rex.Message}");
                            throw;
                        }
                    }
                }
                catch (IOException ioException)
                {
                    await HandleConnectionException(ioException);
                    retry++;
                    if (retry > maxRetries)
                    {
                        Log($"Maximum retry attempts ({maxRetries}) exceeded for IO exception: {ioException.Message}");
                        throw;
                    }
                }
                catch (NoConnectionAvailableException ioException)
                {
                    await HandleConnectionException(ioException);
                    retry++;
                    if (retry > maxRetries)
                    {
                        Log($"Maximum retry attempts ({maxRetries}) exceeded for no connection available exception: {ioException.Message}");
                        throw;
                    }
                }
                catch (ResponseException responseException)
                {
                    await HandleResponseException($"{compileQuery}", responseException, retry, parametrizedValues);
                    retry++;
                    if (retry > maxRetries)
                    {
                        Log($"Maximum retry attempts ({maxRetries}) exceeded for response exception: {responseException.Message}");
                        throw;
                    }
                }
                catch (Exception ex) when (Log($"{compileQuery}", ex, parametrizedValues))
                {
                    //await HandleResponseException($"{compileQuery} ({JsonConvert.SerializeObject(parametrizedValues)})", ex, retry);
                    throw;
                }
            }
            throw new Exception($"Maximum retry attempts ({maxRetries}) exceeded");
        }

        private async Task HandleConnectionException(Exception ioException)
        {
            Log($"A connection error has occured, trying to reset the GremlinClient: {ioException.Message}");
            Log(ioException);
            lock (lockObject)
            {
                if (gremlinClients.TryRemove(_key, out var c))
                {
                    c?.Dispose();
                }
            }
            //Waiting a bit to let the connection close and release resources.
            await Task.Delay(10);
            InitializeClient();
        }

        private async Task HandleResponseException(string compileQuery, ResponseException responseException, int retry, object properties)
        {
            if (responseException.StatusAttributes.TryGetValue("x-ms-status-code", out var s))
            {
                if ((long)s == 429)
                {
                    var waitTime = responseException.StatusAttributes["x-ms-retry-after-ms"] as long? ?? 200;
                    await Task.Delay((int)waitTime);
                    if (retry > 5)
                    {
                        Log(compileQuery, responseException, properties);
                        throw responseException;
                    }

                }
                else
                {
                    Log(compileQuery, responseException, properties);
                    throw responseException;
                }
            }
            else
            {
                Log(compileQuery, responseException, properties);
                throw responseException;
            }

        }

        public bool CanParameterizeQueries => true;
		public Features Features => new Features(
			canParameterizeQueries: CanParameterizeQueries,
			supportsServerSideProjection: true,
			supportsDedup: true,
			supportsOrdering: true,
			supportsPaging: true);
        public double ConsumedRU { get; private set; }

        //protected virtual void Dispose(bool disposing)
        //{
        //	if (disposing)
        //	{
        //		try
        //		{
        //			_client?.Dispose();
        //		}
        //		catch (Exception ex)
        //		{
        //			Log(ex);
        //		}

        //	}
        //}

        //public void Dispose()
        //{
        //	Dispose(true);
        //	GC.SuppressFinalize(this);
        //}
    }
}
