using System.Runtime.InteropServices;
using CommandCenter.Core.Protocol;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace CommandCenter.Agent.Host.Desktop;

public interface IBluetooth
{
    Task<BluetoothState> StatusAsync();
    Task<BluetoothState> SetAsync(bool on);
}

/// <summary>PC'nin Bluetooth'u: Windows Ayarlar'daki açma/kapama düğmesinin aynısı ve bağlı aygıtların adları.</summary>
public sealed class BluetoothControl : IBluetooth
{
    private static async Task<Radio?> RadioAsync() => (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);

    public async Task<BluetoothState> StatusAsync()
    {
        try
        {
            if (await RadioAsync() is not { } radio) return new(false, false, [], "Bu PC'de Bluetooth yok.");
            return radio.State switch
            {
                RadioState.On => new(true, true, await ConnectedAsync()),
                RadioState.Disabled => new(false, false, [], "Bluetooth, Aygıt Yöneticisi'nde ya da BIOS'ta kapatılmış."),
                _ => new(true, false, []),
            };
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { return new(false, false, [], "Windows Bluetooth durumunu vermedi."); }
    }

    public async Task<BluetoothState> SetAsync(bool on)
    {
        if (await RadioAsync() is not { } radio) throw new ProtocolException(ErrorCodes.Unavailable, "bu PC'de Bluetooth yok");
        if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed || await radio.SetStateAsync(on ? RadioState.On : RadioState.Off) != RadioAccessStatus.Allowed)
            throw new ProtocolException(ErrorCodes.Unavailable, "Windows, Bluetooth'u değiştirmeye izin vermedi (Ayarlar → Gizlilik ve güvenlik → Radyolar)");
        // Durum hemen değişmeyebilir: telefona eski hâli dönmesin.
        for (var i = 0; i < 20 && radio.State != (on ? RadioState.On : RadioState.Off); i++) await Task.Delay(100);
        return await StatusAsync();
    }

    private static async Task<IReadOnlyList<string>> ConnectedAsync()
    {
        try
        {
            var classic = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
            var le = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
            return [.. classic.Concat(le).Select(d => d.Name.Trim()).Where(n => n.Length > 0).Distinct().Order()];
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { return []; }
    }
}
