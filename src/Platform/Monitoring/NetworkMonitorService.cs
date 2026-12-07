using System;
using System.Net.NetworkInformation;
using DeskDot.Core.Engine;

namespace DeskDot.Platform.Monitoring;

public sealed class NetworkMonitorService : IDisposable
{
    private bool _disposed;
    private volatile bool _isOnline;

    public NetworkMonitorService()
    {
        _isOnline = NetworkInterface.GetIsNetworkAvailable();
        NetworkChange.NetworkAvailabilityChanged += OnAvailabilityChanged;
        NetworkChange.NetworkAddressChanged += OnAddressChanged;
    }

    public event EventHandler<NetworkAvailabilityEvent>? NetworkChanged;

    public bool IsOnline => _isOnline;

    private void OnAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _isOnline = e.IsAvailable;
        NetworkChanged?.Invoke(this, new NetworkAvailabilityEvent(e.IsAvailable, DateTimeOffset.UtcNow));
    }

    private void OnAddressChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        bool available = NetworkInterface.GetIsNetworkAvailable();
        _isOnline = available;
        NetworkChanged?.Invoke(this, new NetworkAvailabilityEvent(available, DateTimeOffset.UtcNow));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        NetworkChange.NetworkAvailabilityChanged -= OnAvailabilityChanged;
        NetworkChange.NetworkAddressChanged -= OnAddressChanged;
    }
}
