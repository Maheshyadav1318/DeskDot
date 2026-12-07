using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using DeskDot.Core.Engine;
using Windows.Devices.Enumeration;

namespace DeskDot.Platform.Devices;

public sealed class DeviceMonitorService : IDisposable
{
    private const string BluetoothBatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string AepConnectedKey = "System.Devices.Aep.IsConnected";

    private const string BluetoothSelector =
        "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR " +
        "System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\")";

    private const string UsbSelector =
        "System.Devices.InterfaceClassGuid:=\"{A5DCBF10-6530-11D2-901F-00C04FB951ED}\" AND " +
        "System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True";

    private readonly ConcurrentDictionary<string, bool> _bluetoothConnected = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _bluetoothNames = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _usbNames = new(StringComparer.Ordinal);

    private DeviceWatcher? _btWatcher;
    private DeviceWatcher? _usbWatcher;
    private volatile bool _btEnumerated;
    private volatile bool _usbEnumerated;
    private volatile bool _isPaused;
    private bool _disposed;

    public event EventHandler<DeviceConnectionEvent>? DeviceConnectionChanged;

    public bool IsPaused
    {
        get => _isPaused;
        set => _isPaused = value;
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_btWatcher is not null)
        {
            return;
        }

        string[] btProps = [AepConnectedKey, BluetoothBatteryKey];
        _btWatcher = DeviceInformation.CreateWatcher(BluetoothSelector, btProps, DeviceInformationKind.AssociationEndpoint);
        _btWatcher.Added += OnBluetoothAdded;
        _btWatcher.Updated += OnBluetoothUpdated;
        _btWatcher.Removed += OnBluetoothRemoved;
        _btWatcher.EnumerationCompleted += (_, _) => _btEnumerated = true;
        _btWatcher.Start();

        string[] usbProps = ["System.ItemNameDisplay"];
        _usbWatcher = DeviceInformation.CreateWatcher(UsbSelector, usbProps, DeviceInformationKind.DeviceInterface);
        _usbWatcher.Added += OnUsbAdded;
        _usbWatcher.Removed += OnUsbRemoved;
        _usbWatcher.EnumerationCompleted += (_, _) => _usbEnumerated = true;
        _usbWatcher.Start();
    }

    private void OnBluetoothAdded(DeviceWatcher sender, DeviceInformation info)
    {
        bool connected = IsDeviceConnected(info.Properties);
        _bluetoothConnected[info.Id] = connected;
        string name = string.IsNullOrWhiteSpace(info.Name) ? "Bluetooth Device" : info.Name;
        _bluetoothNames[info.Id] = name;

        if (_btEnumerated && connected && !_isPaused && !_disposed)
        {
            int? battery = ReadBatteryPercent(info.Properties);
            DeviceConnectionChanged?.Invoke(this, new DeviceConnectionEvent(
                info.Id,
                name,
                "Bluetooth",
                battery,
                IsConnected: true,
                DateTimeOffset.UtcNow));
        }
    }

    private void OnBluetoothUpdated(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        bool wasConnected = _bluetoothConnected.TryGetValue(update.Id, out bool prev) && prev;
        if (!update.Properties.TryGetValue(AepConnectedKey, out object? rawConnected) || rawConnected is not bool isConnected)
        {
            return;
        }

        _bluetoothConnected[update.Id] = isConnected;
        if (_btEnumerated && !wasConnected && isConnected && !_isPaused && !_disposed)
        {
            string name = _bluetoothNames.TryGetValue(update.Id, out string? cachedName)
                ? cachedName
                : "Bluetooth Device";
            int? battery = ReadBatteryPercent(update.Properties);
            DeviceConnectionChanged?.Invoke(this, new DeviceConnectionEvent(
                update.Id,
                name,
                "Bluetooth",
                battery,
                IsConnected: true,
                DateTimeOffset.UtcNow));
        }
        else if (_btEnumerated && wasConnected && !isConnected && !_isPaused && !_disposed)
        {
            string name = _bluetoothNames.TryGetValue(update.Id, out string? cachedName)
                ? cachedName
                : "Bluetooth Device";
            DeviceConnectionChanged?.Invoke(this, new DeviceConnectionEvent(
                update.Id,
                name,
                "Bluetooth",
                BatteryPercent: null,
                IsConnected: false,
                DateTimeOffset.UtcNow));
        }
    }

    private void OnBluetoothRemoved(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        bool wasConnected = _bluetoothConnected.TryRemove(update.Id, out bool prev) && prev;
        _bluetoothNames.TryRemove(update.Id, out string? name);
        if (_btEnumerated && wasConnected && !_isPaused && !_disposed)
        {
            DeviceConnectionChanged?.Invoke(this, new DeviceConnectionEvent(
                update.Id,
                name ?? "Bluetooth Device",
                "Bluetooth",
                BatteryPercent: null,
                IsConnected: false,
                DateTimeOffset.UtcNow));
        }
    }

    private void OnUsbAdded(DeviceWatcher sender, DeviceInformation info)
    {
        string name = string.IsNullOrWhiteSpace(info.Name) ? "USB Device" : info.Name;
        _usbNames[info.Id] = name;

        if (_usbEnumerated && !_isPaused && !_disposed)
        {
            DeviceConnectionChanged?.Invoke(this, new DeviceConnectionEvent(
                info.Id,
                name,
                "USB",
                BatteryPercent: null,
                IsConnected: true,
                DateTimeOffset.UtcNow));
        }
    }

    private void OnUsbRemoved(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        _usbNames.TryRemove(update.Id, out string? name);
        if (_usbEnumerated && !_isPaused && !_disposed)
        {
            DeviceConnectionChanged?.Invoke(this, new DeviceConnectionEvent(
                update.Id,
                name ?? "USB Device",
                "USB",
                BatteryPercent: null,
                IsConnected: false,
                DateTimeOffset.UtcNow));
        }
    }

    private static bool IsDeviceConnected(IReadOnlyDictionary<string, object> properties) =>
        properties.TryGetValue(AepConnectedKey, out object? value) && value is true;

    private static int? ReadBatteryPercent(IReadOnlyDictionary<string, object> properties)
    {
        if (!properties.TryGetValue(BluetoothBatteryKey, out object? raw) || raw is null)
        {
            return null;
        }

        int? parsed = raw switch
        {
            byte b => b,
            sbyte sb => sb,
            short s => s,
            ushort us => us,
            int i => i,
            uint ui => ui <= int.MaxValue ? (int)ui : null,
            _ => null,
        };

        return parsed is >= 0 and <= 100 ? parsed : null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        StopWatcher(_btWatcher);
        _btWatcher = null;

        StopWatcher(_usbWatcher);
        _usbWatcher = null;
    }

    private static void StopWatcher(DeviceWatcher? watcher)
    {
        if (watcher is null)
        {
            return;
        }

        if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
        {
            watcher.Stop();
        }
    }
}
