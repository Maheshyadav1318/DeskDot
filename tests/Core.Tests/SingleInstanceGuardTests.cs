using System;
using System.Threading;
using DeskDot.Platform.Startup;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class SingleInstanceGuardTests
{
    [Fact]
    public void TryAcquire_SameMutexNameTwice_RejectsSecondInstanceUntilReleased()
    {
        string mutexName = $@"Local\DeskDot.Test.{Guid.NewGuid():N}";

        using SingleInstanceGuard first = new();
        Assert.True(first.TryAcquire(mutexName));
        Assert.True(first.HasOwnership);

        using SingleInstanceGuard second = new();
        Assert.False(second.TryAcquire(mutexName));
        Assert.False(second.HasOwnership);

        first.Dispose();

        using SingleInstanceGuard third = new();
        Assert.True(third.TryAcquire(mutexName));
    }

    [Fact]
    public void ActivationListener_ReceivesShowOverlayAndOpenSettingsSignals()
    {
        string id = Guid.NewGuid().ToString("N");
        string mutexName = $@"Local\DeskDot.Test.{id}";
        string showEventName = $@"Local\DeskDot.Test.Show.{id}";
        string settingsEventName = $@"Local\DeskDot.Test.Settings.{id}";
        string shutdownEventName = $@"Local\DeskDot.Test.Shutdown.{id}";

        using ManualResetEventSlim showCalled = new(false);
        using ManualResetEventSlim settingsCalled = new(false);
        using ManualResetEventSlim shutdownCalled = new(false);

        using SingleInstanceGuard owner = new();
        Assert.True(owner.TryAcquire(mutexName));
        owner.StartActivationListener(
            onShowOverlay: () => showCalled.Set(),
            onOpenSettings: () => settingsCalled.Set(),
            onShutdownRequested: () => shutdownCalled.Set(),
            showOverlayEventName: showEventName,
            openSettingsEventName: settingsEventName,
            shutdownEventName: shutdownEventName);

        Assert.True(SingleInstanceGuard.SignalExistingInstance(
            openSettings: false,
            showOverlayEventName: showEventName,
            openSettingsEventName: settingsEventName));
        Assert.True(showCalled.Wait(TimeSpan.FromSeconds(2)));

        Assert.True(SingleInstanceGuard.SignalExistingInstance(
            openSettings: true,
            showOverlayEventName: showEventName,
            openSettingsEventName: settingsEventName));
        Assert.True(settingsCalled.Wait(TimeSpan.FromSeconds(2)));

        using EventWaitHandle shutdownHandle = EventWaitHandle.OpenExisting(shutdownEventName);
        shutdownHandle.Set();
        Assert.True(shutdownCalled.Wait(TimeSpan.FromSeconds(2)));
    }
}
