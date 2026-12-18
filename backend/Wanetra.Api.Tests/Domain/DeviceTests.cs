using Wanetra.Domain;

namespace Wanetra.Api.Tests.Domain;

public class DeviceTests
{
    private static readonly DateTime Now = new(2026, 10, 18, 12, 0, 0, DateTimeKind.Utc);

    private static Device Device(bool online = false) => new()
    {
        Mac = "aa:bb:cc:dd:ee:ff",
        Online = online,
        MissedScans = 2,
        LastSeenAt = Now.AddMinutes(-5),
        LastStateChangeAt = Now.AddMinutes(-5),
    };

    [Fact]
    public void Seeing_an_offline_device_brings_it_online_and_resets_missed_scans()
    {
        var device = Device();

        var cameOnline = device.MarkSeen(Now);

        Assert.True(cameOnline);
        Assert.True(device.Online);
        Assert.Equal(0, device.MissedScans);
        Assert.Equal(Now, device.LastSeenAt);
        Assert.Equal(Now, device.LastStateChangeAt);
    }

    [Fact]
    public void Seeing_an_online_device_keeps_its_state_change_time()
    {
        var device = Device(online: true);

        var cameOnline = device.MarkSeen(Now);

        Assert.False(cameOnline);
        Assert.True(device.Online);
        Assert.Equal(0, device.MissedScans);
        Assert.Equal(Now, device.LastSeenAt);
        Assert.Equal(Now.AddMinutes(-5), device.LastStateChangeAt);
    }

    [Fact]
    public void A_missed_scan_below_the_threshold_keeps_the_device_online()
    {
        var device = Device(online: true);
        device.MissedScans = 0;

        var wentOffline = device.RecordMissedScan(offlineAfterScans: 3, Now);

        Assert.False(wentOffline);
        Assert.True(device.Online);
        Assert.Equal(1, device.MissedScans);
        Assert.Equal(Now.AddMinutes(-5), device.LastStateChangeAt);
    }

    [Fact]
    public void The_last_missed_scan_takes_the_device_offline()
    {
        var device = Device(online: true);

        var wentOffline = device.RecordMissedScan(offlineAfterScans: 3, Now);

        Assert.True(wentOffline);
        Assert.False(device.Online);
        Assert.Equal(3, device.MissedScans);
        Assert.Equal(Now, device.LastStateChangeAt);
    }

    [Fact]
    public void An_offline_device_ignores_further_missed_scans()
    {
        var device = Device();

        var wentOffline = device.RecordMissedScan(offlineAfterScans: 3, Now);

        Assert.False(wentOffline);
        Assert.False(device.Online);
        Assert.Equal(2, device.MissedScans);
        Assert.Equal(Now.AddMinutes(-5), device.LastStateChangeAt);
    }
}
