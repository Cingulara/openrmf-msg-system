using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using MongoDB.Bson;
using Moq;
using NATS.Client.Core;
using openrmf_msg_system.Models;
using Xunit;

namespace openrmf_msg_system_tests;

public class ProgramTests
{
    [Fact]
    public void GetInternalId_WithValidObjectIdString_ReturnsParsedObjectId()
    {
        var objectId = ObjectId.GenerateNewId();

        var result = InvokeGetInternalId(objectId.ToString());

        Assert.Equal(objectId, result);
        Assert.NotEqual(ObjectId.Empty, result);
    }

    [Fact]
    public void GetInternalId_WithInvalidObjectIdString_ReturnsEmptyObjectId()
    {
        var result = InvokeGetInternalId("not-an-object-id");

        Assert.Equal(ObjectId.Empty, result);
        Assert.NotEqual(ObjectId.GenerateNewId(), result);
    }

    [Fact]
    public async Task Subscription_AwaitsEachHandlerAndReportsUnexpectedCompletion()
    {
        using var cancellation = new CancellationTokenSource();
        var client = CreateClient(cancellation.Token);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new List<byte>();

        Task subscription = InvokeSubscribe(client.Object, async message =>
        {
            received.Add(message.Data[0]);
            if (message.Data[0] == 1)
            {
                firstStarted.SetResult();
                await releaseFirst.Task;
            }
        }, cancellation.Token);

        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(new byte[] { 1 }, received);
        releaseFirst.SetResult();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => subscription);
        Assert.Contains("openrmf.system", error.Message);
        Assert.Equal(new byte[] { 1, 2 }, received);
    }

    [Fact]
    public async Task Subscription_StopsWhenCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        var client = CreateClient(cancellation.Token);
        var received = new List<byte>();

        Task subscription = InvokeSubscribe(client.Object, message =>
        {
            received.Add(message.Data[0]);
            cancellation.Cancel();
            return Task.CompletedTask;
        }, cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => subscription);
        Assert.Equal(new byte[] { 1 }, received);
    }

    [Fact]
    public void GetMessageData_WithEmptyNatsPayload_ReturnsEmptyString()
    {
        var programType = typeof(Artifact).Assembly.GetType("openrmf_msg_system.Program", throwOnError: true);
        var method = programType!.GetMethod("GetMessageData", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        var message = new NatsMsg<byte[]>("openrmf.system", null, 0, null, null, null, default);
        Assert.Equal(string.Empty, method!.Invoke(null, new object[] { message }));
    }

    private static Mock<INatsClient> CreateClient(CancellationToken cancellationToken)
    {
        var client = new Mock<INatsClient>();
        client.Setup(c => c.SubscribeAsync<byte[]>(
                "openrmf.system", null, null, null, cancellationToken))
            .Returns(Messages(cancellationToken));
        return client;
    }

    private static async IAsyncEnumerable<NatsMsg<byte[]>> Messages([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (byte value = 1; value <= 2; value++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return new NatsMsg<byte[]>("openrmf.system", "_INBOX.test", 1, null, new[] { value }, null, default);
        }
    }

    private static Task InvokeSubscribe(INatsClient client, Func<NatsMsg<byte[]>, Task> handler, CancellationToken cancellationToken)
    {
        var programType = typeof(Artifact).Assembly.GetType("openrmf_msg_system.Program", throwOnError: true);
        var method = programType!.GetMethod("SubscribeAsync", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        return (Task)method!.Invoke(null, new object[] { client, "openrmf.system", handler, cancellationToken })!;
    }

    private static ObjectId InvokeGetInternalId(string id)
    {
        var assembly = typeof(Artifact).Assembly;
        var programType = assembly.GetType("openrmf_msg_system.Program", throwOnError: true);
        var method = programType!.GetMethod("GetInternalId", BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(method);

        var value = method!.Invoke(obj: null, parameters: new object[] { id });
        Assert.NotNull(value);

        return (ObjectId)value!;
    }
}
