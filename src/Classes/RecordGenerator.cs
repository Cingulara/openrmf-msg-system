using System;
using System.Collections.Generic;
using MongoDB.Driver;
using NATS.Net;
using NATS.Client.Core;
using System.Threading.Tasks;
using System.Threading;
using MongoDB.Bson;
 
namespace openrmf_msg_system.Classes
{
    public static class RecordGenerator
    {
        #region MongoDB Setup
        public static MongoClientSettings GetMongoDBSettings(string dbConnectionString)
        {
            MongoClientSettings mongoSettings = MongoClientSettings.FromConnectionString(dbConnectionString);
            mongoSettings.MinConnectionPoolSize = 10;
            mongoSettings.MaxConnectionPoolSize = 50;
            mongoSettings.ConnectTimeout = TimeSpan.FromSeconds(10);
            mongoSettings.ServerSelectionTimeout = TimeSpan.FromSeconds(30);
            mongoSettings.SocketTimeout = TimeSpan.FromSeconds(60);
            mongoSettings.MaxConnectionIdleTime = TimeSpan.FromMinutes(10);
            mongoSettings.MaxConnectionLifeTime = TimeSpan.FromMinutes(30);
            mongoSettings.WaitQueueTimeout = TimeSpan.FromSeconds(30);
            mongoSettings.ApplicationName = "openrmf-msg-report";
            return mongoSettings;
        }
        #endregion

        #region NATS Setup
        // add the options for the server, reconnecting, and the handler events
        public static NatsOpts GetNATSOptions()
        {
            var opts = new NatsOpts
            {
                Url = Environment.GetEnvironmentVariable("NATSSERVERURL") ?? NatsOpts.Default.Url,
                // Keep trying to reconnect forever
                MaxReconnectRetry = -1,
                // Wait 2 seconds between reconnect attempts
                ReconnectWaitMin = TimeSpan.FromSeconds(2),
                ReconnectWaitMax = TimeSpan.FromSeconds(2),
                Name = "openrmf-msg-system"
            };

            return opts;
        }

        public static NatsClient GetNATSClient() {
            NatsClient natsClient = new NatsClient(GetNATSOptions());
            var connection = natsClient.Connection;
            var hasConnected = 0;

            connection.ServerError += async (sender, args) =>
            {
                Console.WriteLine($"NATS server error: {args.Error}");
                await Task.CompletedTask;
            };

            connection.ConnectionOpened += async (sender, args) =>
            {
                var eventName = Interlocked.Exchange(ref hasConnected, 1) == 0
                    ? "Connection opened"
                    : "Connection reconnected";
                Console.WriteLine($"NATS {eventName}: {args}");
                await Task.CompletedTask;
            };

            connection.ConnectionDisconnected += async (sender, args) =>
            {
                Console.WriteLine($"NATS connection disconnected: {args}");
                await Task.CompletedTask;
            };

            connection.ReconnectFailed += async (sender, args) =>
            {
                Console.WriteLine($"NATS reconnect attempt failed: {args}");
                await Task.CompletedTask;
            };

            connection.MessageDropped += async (sender, args) =>
            {
                Console.WriteLine($"NATS message dropped: {args}");
                await Task.CompletedTask;
            };
            return natsClient;
        }
        #endregion

        #region Utility Functions
        public static string GetDictionaryValue(Dictionary<string, string> valuePairs, string key, string defaultValue = "") {
            if (valuePairs.ContainsKey(key) && !string.IsNullOrEmpty(valuePairs[key]))
                return valuePairs[key];
            else 
                return defaultValue;
        }


        public static ObjectId GetInternalId(string id)
        {
            ObjectId internalId;
            if (!ObjectId.TryParse(id, out internalId))
                internalId = ObjectId.Empty;

            return internalId;
        }
        #endregion
    }
}