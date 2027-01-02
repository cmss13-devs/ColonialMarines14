using Content.Client.Administration.Managers;
using Content.Client.CMU14.Diagnostics.Performance;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.IntegrationTests.CMU14.Diagnostics;

public sealed class CMUClientPerformanceAccessTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task OrdinaryPlayerCanRunLocalCaptureButNotServerDiagnostics()
    {
        // The integration client normally connects as host, bypassing the local permission check.
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().DeAdmin(ServerSession!));
        await Pair.RunTicksSync(10);
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var permissions = Client.ResolveDependency<IClientAdminManager>();
            Assert.That(permissions.HasFlag(AdminFlags.Debug), Is.False);
            Assert.That(permissions.HasFlag(AdminFlags.Host), Is.False);
            Assert.That(permissions.CanCommand("cmu_client_perf"), Is.True);
            Assert.That(permissions.CanCommand("cmuperf"), Is.False);

            var console = Client.ResolveDependency<IConsoleHost>();
            var capture = Client.System<CMUClientPerformanceSystem>();
            console.ExecuteCommand("cmu_client_perf start");
            Assert.That(capture.Capturing, Is.True);
            console.ExecuteCommand("cmu_client_perf stop");
            Assert.That(capture.Capturing, Is.False);
        });
    }
}
