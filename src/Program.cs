// Copyright (c) Cingulara LLC 2025 and Tutela LLC 2025. All rights reserved.
// Licensed under the GNU GENERAL PUBLIC LICENSE Version 3, 29 June 2007 license. See LICENSE file in the project root for full license information.
using System;
using System.Collections.Generic;
using NATS.Client.Core;
using NATS.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NLog.Config;
using openrmf_msg_system.Models;
using openrmf_msg_system.Data;
using MongoDB.Bson;
using openrmf_msg_system.Classes;
using Newtonsoft.Json;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;

namespace openrmf_msg_system
{
    class Program
    {
        static async Task Main(string[] args)
        {
            // Configure MongoDB GUID serialization for legacy compatibility
            BsonSerializer.RegisterSerializer(new GuidSerializer(GuidRepresentation.CSharpLegacy));
            LogManager.Configuration = new XmlLoggingConfiguration($"{AppContext.BaseDirectory}nlog.config");

            var logger = LogManager.GetLogger("openrmf_msg_system");
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LOGLEVEL"))) // default
                LogManager.Configuration.Variables["logLevel"] = "Warn";
            else if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LOGLEVEL"))) {
                switch (Environment.GetEnvironmentVariable("LOGLEVEL"))
                {
                    case "5":
                        LogManager.Configuration.Variables["logLevel"] = "Critical";
                        break;
                    case "4":
                        LogManager.Configuration.Variables["logLevel"] = "Error";
                        break;
                    case "3":
                        LogManager.Configuration.Variables["logLevel"] = "Warn";
                        break;
                    case "2":
                        LogManager.Configuration.Variables["logLevel"] = "Info";
                        break;
                    case "1":
                        LogManager.Configuration.Variables["logLevel"] = "Debug";
                        break;
                    case "0":
                        LogManager.Configuration.Variables["logLevel"] = "Trace";
                        break;
                    default:
                        LogManager.Configuration.Variables["logLevel"] = "Warn";
                        break;
                }
            }
            LogManager.ReconfigExistingLoggers();
            
            await using NatsClient c = RecordGenerator.GetNATSClient();
            await c.ConnectAsync();

            // update all artifact records w/ the new title of the system
            // we save the title here for quicker data display when pulling a checklist record and metadata
            // openrmf.system.update.{systemGroupId} -- update the title in the body for the Artifacts (used for quicker reading)
            Func<NatsMsg<byte[]>, Task> updateSystemChecklistTitles = async message =>
            {
                try {
                    // print the message
                    logger.Info("NATS Msg Checklists: {0}", message.Subject);
                    logger.Info("NATS Msg system data: {0}",GetMessageData(message));
                    
                    SystemGroup sg;
                    // setup the MondoDB connection
                    Settings s = new Settings();
                    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBTYPE")) || Environment.GetEnvironmentVariable("DBTYPE").ToLower() == "mongo") {
                        s.ConnectionString = Environment.GetEnvironmentVariable("DBCONNECTION");
                        s.Database = Environment.GetEnvironmentVariable("DB");
                    }
                    // setup the database repo for systems
                    SystemGroupRepository _systemGroupRepo = new SystemGroupRepository(s);
                    // setup the database repo for the Artifacts to cycle through
                    ArtifactRepository _artifactRepo = new ArtifactRepository(s);
                    string systemGroupId = message.Subject.Replace("openrmf.system.update.","");
                    string systemTitle = GetMessageData(message);
                    bool artifactUpdate;
                    if (!string.IsNullOrEmpty(systemGroupId) && !string.IsNullOrEmpty(systemTitle)) {
                        sg = await _systemGroupRepo.GetSystemGroup(systemGroupId);
                        if (sg != null) {
                            IEnumerable<Artifact> arts;
                            arts = await _artifactRepo.GetSystemArtifacts(systemGroupId);
                            foreach (Artifact a in arts) {
                                // pull each record, update the systemTitle, save the artifact
                                a.systemTitle = systemTitle;
                                artifactUpdate = await _artifactRepo.UpdateArtifact(a.InternalId.ToString(),a);
                                if (!artifactUpdate) {
                                    logger.Warn("Warning: did not update the system title in Artifacts {0}: {1}", a.InternalId.ToString(), systemTitle);        
                                }
                            }
                        } 
                        else {
                            logger.Warn("Warning: Invalid System Group ID when updating the system title in artifacts {0}", message.Subject);
                        }
                    }
                    else {
                        logger.Warn("Warning: No System Group ID or Title when updating the system title in system {0} title {1}", message.Subject, GetMessageData(message));
                    }
                    _systemGroupRepo = null; // clean up the system group repository instance
                    _artifactRepo = null; // clean up the artifact repository instance
                    sg = null;
                    s = null;
                }
                catch (Exception ex) {
                    // log it here
                    logger.Error(ex, "Error retrieving system group record for system group id {0}", message.Subject);
                }
            };

            // update the # of checklists up or down based on the add or delete
            // openrmf.system.count.add -- increment the # of checklists in a system
            // openrmf.system.count.delete -- does a total document count to be safe in case of bulk delete operations
            Func<NatsMsg<byte[]>, Task> updateSystemChecklistCount = async message =>
            {
                try {
                    // print the message
                    logger.Info("NATS Msg Checklists: {0}", message.Subject);
                    logger.Info("NATS Msg system data: {0}",GetMessageData(message));
                    
                    // setup the MondoDB connection
                    Settings s = new Settings();
                    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBTYPE")) || Environment.GetEnvironmentVariable("DBTYPE").ToLower() == "mongo") {
                        s.ConnectionString = Environment.GetEnvironmentVariable("DBCONNECTION");
                        s.Database = Environment.GetEnvironmentVariable("DB");
                    }
                    // setup the database repo
                    SystemGroupRepository _systemGroupRepo = new SystemGroupRepository(s);
                    await UpdateSystemChecklistCount(message, _systemGroupRepo, () => new ArtifactRepository(s), logger);
                    _systemGroupRepo = null; // clean up the system group repository instance
                    s = null; // clean up the settings instance
                }
                catch (Exception ex) {
                    // log it here
                    logger.Error(ex, "Error retrieving system group record for system group id {0}", GetMessageData(message));
                }
            };
            
            // update the date for the last system compliance ran
            Func<NatsMsg<byte[]>, Task> updateSystemComplianceDate = async message =>
            {
                try {
                    // print the message
                    logger.Info("NATS Msg Checklists: {0}", message.Subject);
                    logger.Info("NATS Msg system data: {0}",GetMessageData(message));
                    
                    SystemGroup sg;
                    // setup the MondoDB connection
                    Settings s = new Settings();
                    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBTYPE")) || Environment.GetEnvironmentVariable("DBTYPE").ToLower() == "mongo") {
                        s.ConnectionString = Environment.GetEnvironmentVariable("DBCONNECTION");
                        s.Database = Environment.GetEnvironmentVariable("DB");
                    }
                    // setup the database repo
                    SystemGroupRepository _systemGroupRepo = new SystemGroupRepository(s);
                    sg = await _systemGroupRepo.GetSystemGroup(GetMessageData(message));
                    if (sg != null) {
                        sg.lastComplianceCheck = DateTime.Now;
                        // update the date and get back to work!
                        var result = await _systemGroupRepo.UpdateSystemGroup(GetMessageData(message),sg);
                        sg = null; // clean up the system group instance
                    } 
                    else {
                        logger.Warn("Warning: bad System Group ID when updating the system group for Compliance Generation date {0}", GetMessageData(message));
                    }
                    _systemGroupRepo = null; // clean up the system group repository instance
                    s = null; // clean up the settings instance
                }
                catch (Exception ex) {
                    // log it here
                    logger.Error(ex, "Error updating the system group record for the Compliance Generation date {0}", GetMessageData(message));
                }
            };
            // openrmf.system.compliance 

            Func<NatsMsg<byte[]>, Task> getSystemGroupRecord = async message =>
            {
                try {
                    // print the message
                    logger.Info("NATS Msg Checklists: {0}", message.Subject);
                    logger.Info("NATS Msg system data: {0}",GetMessageData(message));
                    
                    SystemGroup sg;
                    // setup the MondoDB connection
                    Settings s = new Settings();
                    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBTYPE")) || Environment.GetEnvironmentVariable("DBTYPE").ToLower() == "mongo") {
                        s.ConnectionString = Environment.GetEnvironmentVariable("DBCONNECTION");
                        s.Database = Environment.GetEnvironmentVariable("DB");
                    }
                    // setup the database repo
                    SystemGroupRepository _systemGroupRepo = new SystemGroupRepository(s);
                    sg = await _systemGroupRepo.GetSystemGroup(GetMessageData(message));
                    if (sg != null) {
                        sg.rawNessusFile = "";
                        string msg = JsonConvert.SerializeObject(sg);
                        // publish back out on the reply line to the calling publisher
                        logger.Info("Sending back compressed System Group Record");
                        await c.PublishAsync(message.ReplyTo, Encoding.UTF8.GetBytes(Compression.CompressString(msg)));
                        await c.PingAsync(); // flush the line
                    } 
                    else {
                        logger.Warn("Warning: bad System Group ID when requesting a System Group record {0}", GetMessageData(message));
                        await c.PublishAsync(message.ReplyTo, Encoding.UTF8.GetBytes(Compression.CompressString(JsonConvert.SerializeObject(new SystemGroup()))));
                        await c.PingAsync(); // flush the line
                    }
                    _systemGroupRepo = null; // clean up the system group repository instance
                    sg = null; // clean up the system group instance
                    s = null; // clean up the settings instance
                }
                catch (Exception ex) {
                    // log it here
                    logger.Error(ex, "Error updating the system group record for the Compliance Generation date {0}", GetMessageData(message));
                }
            };


            // send back a checklist based on an individual ID
            Func<NatsMsg<byte[]>, Task> readChecklist = async message =>
            {
                try {
                    // print the message
                    logger.Info("New NATS subject: {0}", message.Subject);
                    logger.Info("New NATS data: {0}",GetMessageData(message));
                    
                    Artifact art = new Artifact();
                    // setup the MongoDB connection
                    Settings s = new Settings();
                    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBTYPE")) || Environment.GetEnvironmentVariable("DBTYPE").ToLower() == "mongo") {
                        s.ConnectionString = Environment.GetEnvironmentVariable("DBCONNECTION");
                        s.Database = Environment.GetEnvironmentVariable("DB");
                    }
                    // setup the MongoDB repo connection
                    ArtifactRepository _artifactRepo = new ArtifactRepository(s);
                    art = await _artifactRepo.GetArtifact(GetMessageData(message));
                    // when you serialize the \\ slash JSON chokes, so replace and regular \\ with 4 \\\\
                    art.rawChecklist = art.rawChecklist.Replace("\\","\\\\");
                    // now serialize the class into a string to compress and send
                    string msg = JsonConvert.SerializeObject(art);
                    // publish back out on the reply line to the calling publisher
                    logger.Info("Sending back compressed Checklist Data");
                    await c.PublishAsync(message.ReplyTo, Encoding.UTF8.GetBytes(Compression.CompressString(msg)));
                    await c.PingAsync(); // flush the line
                    _artifactRepo = null; // clean up the artifact repository instance
                    art = null; // clean up the artifact instance
                    s = null; // clean up the settings instance
                }
                catch (Exception ex) {
                    // log it here
                    logger.Error(ex, "Error retrieving checklist record for artifactId {0}", GetMessageData(message));
                }
            };

            // send back a checklist listing based on the system ID
            Func<NatsMsg<byte[]>, Task> readSystemChecklists = async message =>
            {
                try {
                    // print the message
                    logger.Info("NATS Msg Checklists: {0}", message.Subject);
                    logger.Info("NATS Msg system data: {0}",GetMessageData(message));
                    
                    IEnumerable<Artifact> arts;
                    // setup the MondoDB connection
                    Settings s = new Settings();
                    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBTYPE")) || Environment.GetEnvironmentVariable("DBTYPE").ToLower() == "mongo") {
                        s.ConnectionString = Environment.GetEnvironmentVariable("DBCONNECTION");
                        s.Database = Environment.GetEnvironmentVariable("DB");
                    }
                    // setup the database repo
                    ArtifactRepository _artifactRepo = new ArtifactRepository(s);
                    arts = await _artifactRepo.GetSystemArtifacts(GetMessageData(message));
                    // remove the rawChecklist as we do not need all that data, just the main metadata for listing
                    foreach(Artifact a in arts) {
                        a.rawChecklist = "";
                    }
                    // now publish it back out w/ the reply subject
                    string msg = JsonConvert.SerializeObject(arts);
                    // publish back out on the reply line to the calling publisher
                    logger.Info("Sending back compressed Checklist Data");
                    await c.PublishAsync(message.ReplyTo, Encoding.UTF8.GetBytes(Compression.CompressString(msg)));
                    await c.PingAsync(); // flush the line
                    
                    _artifactRepo = null; // clean up the artifact repository instance
                    s = null; // clean up the settings instance
                    arts = null; // clean up the artifacts collection instance
                }
                catch (Exception ex) {
                    // log it here
                    logger.Error(ex, "Error retrieving checklist record for artifactId {0}", GetMessageData(message));
                }
            };
            
            using var shutdown = new CancellationTokenSource();
            ConsoleCancelEventHandler cancelHandler = (sender, eventArgs) =>
            {
                eventArgs.Cancel = true;
                shutdown.Cancel();
            };
            Console.CancelKeyPress += cancelHandler;
            try
            {
                Task[] subscriptions = {
                    SubscribeAsync(c, "openrmf.system.update.>", updateSystemChecklistTitles, shutdown.Token),
                    SubscribeAsync(c, "openrmf.system.count.>", updateSystemChecklistCount, shutdown.Token),
                    SubscribeAsync(c, "openrmf.system.compliance", updateSystemComplianceDate, shutdown.Token),
                    SubscribeAsync(c, "openrmf.system", getSystemGroupRecord, shutdown.Token),
                    SubscribeAsync(c, "openrmf.checklist.read", readChecklist, shutdown.Token),
                    SubscribeAsync(c, "openrmf.system.checklists.read", readSystemChecklists, shutdown.Token)
                };
                await Task.WhenAny(subscriptions);
                shutdown.Cancel();
                await Task.WhenAll(subscriptions);
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
            {
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
            }
        }

        private static async Task UpdateSystemChecklistCount(
            NatsMsg<byte[]> message, ISystemGroupRepository systemGroupRepo,
            Func<IArtifactRepository> createArtifactRepo, Logger logger)
        {
            var systemGroupId = GetMessageData(message);
            var sg = await systemGroupRepo.GetSystemGroup(systemGroupId);
            if (sg == null) {
                logger.Warn("Warning: bad System Group ID when updating the checklist count {0}", systemGroupId);
            }
            else if (message.Subject.EndsWith(".add")) {
                await systemGroupRepo.IncreaseSystemGroupCount(sg.InternalId.ToString());
            }
            else if (message.Subject.EndsWith(".delete")) {
                long totalCount = await createArtifactRepo().CountArtifacts(sg.InternalId.ToString());
                sg.numberOfChecklists = Convert.ToInt32(totalCount);
                await systemGroupRepo.UpdateSystemGroup(systemGroupId, sg);
            }
        }

        private static async Task SubscribeAsync(INatsClient client, string subject, Func<NatsMsg<byte[]>, Task> handler, CancellationToken cancellationToken)
        {
            LogManager.GetLogger("openrmf_msg_system").Info("Setting up NATS subscription: {0}", subject);
            await foreach (var message in client.SubscribeAsync<byte[]>(subject, cancellationToken: cancellationToken))
            {
                await handler(message);
            }

            if (!cancellationToken.IsCancellationRequested)
                throw new InvalidOperationException($"NATS subscription ended unexpectedly: {subject}");
        }

        private static string GetMessageData(NatsMsg<byte[]> message)
        {
            return Encoding.UTF8.GetString(message.Data ?? Array.Empty<byte>());
        }
    }
}
