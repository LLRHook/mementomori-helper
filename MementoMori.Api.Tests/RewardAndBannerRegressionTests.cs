using System.Reflection;
using MementoMori.Api.Handlers;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface;
using MementoMori.Ortega.Share.Data.ApiInterface.Ranking;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using MessagePack;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Theory]
    [InlineData(ErrorCode.RankingAlreadyReceivedRankingReward, 2)]
    [InlineData(ErrorCode.CommonNoSession, 1)]
    [InlineData(ErrorCode.CommonLoggedInAnotherDevice, 1)]
    [InlineData(ErrorCode.UncaughtException, 1)]
    public async Task Ranking_NullReceivedListContinuesOnlyWithAUsableSession(ErrorCode firstError, int expectedAttempts)
    {
        Masters.AchieveRankingRewardTable.Load(MessagePackSerializer.Serialize(
            new long[] {1, 2, 3}.Select(id => new AchieveRankingRewardMB(id, null, "", "", RankingDataType.PlayerRank, id, [])).ToArray()));
        var attempts = new List<long>();
        using var network = OfflineNetwork((path, body) =>
        {
            if (path == "/ranking/getPlayerRanking")
                return Reply(new GetPlayerRankingResponse
                {
                    UserSyncData = new UserSyncData {ReceivableAchieveRankingRewardIdMap = new() {{RankingDataType.PlayerRank, 2}}}
                });

            Assert.Equal("/ranking/receiveAchieveRankingReward", path);
            var id = MessagePackSerializer.Deserialize<ReceiveAchieveRankingRewardRequest>(body).AchieveRankingRewardMBId;
            attempts.Add(id);
            return id == 1 ? Error(firstError) : Reply(new ReceiveAchieveRankingRewardResponse
            {
                UserSyncData = new UserSyncData {ReceivedAchieveRankingRewardIdList = [id]}
            });
        });
        using var services = LogServices();
        var handler = new AchievementRewardHandler(NullLogger<AchievementRewardHandler>.Instance, JobLog(services));
        var context = Context(network);

        await handler.ExecuteAsync(context);

        Assert.Equal(new long[] {1, 2}.Take(expectedAttempts), attempts);
        if (expectedAttempts == 2)
        {
            await handler.ExecuteAsync(context);
            Assert.Equal(new long[] {1, 2, 1}, attempts);
        }
    }

    private static AccountContext Context(NetworkManager network) =>
        new() {NetworkManager = network, AccountInfo = new AccountDto {UserId = 1, IsLoggedIn = true}};

    private static ServiceProvider LogServices(HubLifetimeManager<JobHub>? log = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        if (log != null) services.AddSingleton(log);
        return services.BuildServiceProvider();
    }

    private static JobLogger JobLog(IServiceProvider services) => new(services.GetRequiredService<IHubContext<JobHub>>());

    private static NetworkManager OfflineNetwork(Func<string, byte[], HttpResponseMessage> respond) =>
        OfflineNetwork((path, body) => Task.FromResult(respond(path, body)));

    private static NetworkManager OfflineNetwork(Func<string, byte[], Task<HttpResponseMessage>> respond)
    {
        var config = new ConfigurationBuilder().Build();
        var version = new VersionService(NullLogger<VersionService>.Instance, config);
        var network = new NetworkManager(NullLogger<NetworkManager>.Instance, config, version);
        network.SetGameApiHost("https://example.invalid/");
        // Replace the HTTP transport in tests while keeping real serialization, sync merging and exception handling.
        var field = typeof(NetworkManager).GetField("_httpClient", BindingFlags.NonPublic | BindingFlags.Instance)!;
        ((HttpClient)field.GetValue(network)!).Dispose();
        field.SetValue(network, new HttpClient(new StubTransport(respond)));
        return network;
    }

    private static HttpResponseMessage Reply<T>(T payload) =>
        new() {Content = new ByteArrayContent(MessagePackSerializer.Serialize(payload))};

    private static HttpResponseMessage Error(ErrorCode code)
    {
        var response = Reply(new ApiErrorResponse {ErrorCode = code});
        response.Headers.Add("ortegastatuscode", "1");
        return response;
    }

    private sealed class StubTransport(Func<string, byte[], Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            await respond(request.RequestUri!.AbsolutePath, await request.Content!.ReadAsByteArrayAsync(cancellationToken));
    }
}
