using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using HidLibrary;
namespace RazerBatteryTaskbarCS;
public class RazerUsbManager
{
    private static readonly SemaphoreSlim usbLock = new SemaphoreSlim(1, 1);
    private const int RazerVendorId = 0x1532;
    private static readonly int[] SupportedProducts = { 0x007C, 0x007D };
    private volatile List<(string DevicePath, int ProductId)>? _devicePathCache = null;
    public void InvalidateDeviceCache()
    {
        _devicePathCache = null;
    }
    private List<(string DevicePath, int ProductId)> GetOrEnumerateDevices()
    {
        if (_devicePathCache != null) return _devicePathCache;
        var result = new List<(string DevicePath, int ProductId)>();
        var allRazerDevices = HidDevices.Enumerate(RazerVendorId).ToList();
        foreach (var d in allRazerDevices)
        {
            if (SupportedProducts.Contains(d.Attributes.ProductId))
            {
                result.Add((d.DevicePath, d.Attributes.ProductId));
            }
            if (d is IDisposable disposable) disposable.Dispose();
        }
        result.Sort((a, b) => a.ProductId.CompareTo(b.ProductId));
        _devicePathCache = result;
        return result;
    }
    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_SetFeature(IntPtr hidDeviceObject, byte[] buffer, int bufferLength);
    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetFeature(IntPtr hidDeviceObject, byte[] buffer, int bufferLength);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private static readonly IntPtr INVALID_HANDLE = new IntPtr(-1);
    public class BatteryData
    {
        public int Level { get; set; }
        public bool IsWired { get; set; }
        public bool IsHardwareCharging { get; set; }
        public bool DonglePresent { get; set; } = true;
    }
    private byte[] CreateBatteryReport(byte command)
    {
        byte[] msg = new byte[91];
        msg[0] = 0x00;
        msg[1] = 0x00;
        msg[2] = 0x3f;
        msg[6] = 0x02;
        msg[7] = 0x07;
        msg[8] = command;
        byte crc = 0;
        for (int i = 3; i < 9; i++) crc ^= msg[i];
        msg[89] = crc;
        return msg;
    }
    private byte[] CreateReport(byte commandClass, byte commandId, byte dataSize, byte[]? arguments, byte transactionId = 0x3F)
    {
        byte[] msg = new byte[91];
        msg[0] = 0x00;
        msg[1] = 0x00;
        msg[2] = transactionId;
        msg[6] = dataSize;
        msg[7] = commandClass;
        msg[8] = commandId;
        if (arguments != null)
        {
            for (int i = 0; i < arguments.Length && i < 80; i++)
                msg[9 + i] = arguments[i];
        }
        byte crc = 0;
        for (int i = 3; i < 89; i++) crc ^= msg[i];
        msg[89] = crc;
        return msg;
    }
    private static bool VerifyResponseCrc(byte[] response)
    {
        if (response.Length < 91) return false;
        byte crc = 0;
        for (int i = 3; i < 89; i++) crc ^= response[i];
        return response[89] == crc;
    }
    private bool SendBatteryReport(IntPtr handle, byte command, out byte[] response)
    {
        response = new byte[91];
        const int MAX_RETRIES = 3;
        const int RETRY_DELAY_MS = 100;
        try
        {
            byte[] request = CreateBatteryReport(command);
            for (int attempt = 0; attempt < MAX_RETRIES; attempt++)
            {
                if (!HidD_SetFeature(handle, request, request.Length)) return false;
                Thread.Sleep(90);
                if (!HidD_GetFeature(handle, response, response.Length)) return false;
                if (!VerifyResponseCrc(response)) return false;
                if (response[1] == 0x01)
                {
                    Thread.Sleep(RETRY_DELAY_MS);
                    continue;
                }
                return true;
            }
            return false;
        }
        catch { return false; }
    }
    private bool SendReport(IntPtr handle, byte commandClass, byte commandId, byte dataSize, byte[]? arguments, byte transactionId, out byte[] response)
    {
        response = new byte[91];
        const int MAX_RETRIES = 3;
        const int RETRY_DELAY_MS = 100;
        try
        {
            byte[] request = CreateReport(commandClass, commandId, dataSize, arguments, transactionId);
            for (int attempt = 0; attempt < MAX_RETRIES; attempt++)
            {
                if (!HidD_SetFeature(handle, request, request.Length)) return false;
                Thread.Sleep(90);
                if (!HidD_GetFeature(handle, response, response.Length)) return false;
                if (!VerifyResponseCrc(response)) return false;
                if (response[1] == 0x01)
                {
                    Thread.Sleep(RETRY_DELAY_MS);
                    continue;
                }
                return true;
            }
            return false;
        }
        catch { return false; }
    }
    public async Task<BatteryData?> GetBatteryAsync()
    {
        await usbLock.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                try
                {
                    var devices = GetOrEnumerateDevices();
                    if (devices.Count == 0) return new BatteryData { DonglePresent = false };
                bool anyHandleOpened = false;
                foreach (var (devicePath, productId) in devices)
                {
                    IntPtr handle = CreateFile(devicePath, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                    if (handle == INVALID_HANDLE) continue;
                    anyHandleOpened = true;
                    try
                    {
                        if (!SendBatteryReport(handle, 0x80, out byte[] replyBat)) continue;
                        if (replyBat.Length < 11 || replyBat[1] != 0x02 || replyBat[7] != 0x07 || replyBat[8] != 0x80) continue;
                        int level = (int)Math.Round((replyBat[10] / 255.0) * 100.0);
                        bool isHardwareCharging = false;
                        if (SendBatteryReport(handle, 0x84, out byte[] replyChg))
                        {
                            if (replyChg.Length >= 11 && replyChg[1] == 0x02 && replyChg[7] == 0x07 && replyChg[8] == 0x84 && replyChg[10] == 0x01)
                                isHardwareCharging = true;
                        }
                        return new BatteryData
                        {
                            Level = level,
                            IsWired = productId == 0x007C,
                            IsHardwareCharging = isHardwareCharging
                        };
                    }
                    finally
                    {
                        CloseHandle(handle);
                    }
                }
                    if (!anyHandleOpened) _devicePathCache = null;
                    return null;
                }
                catch
                {
                    return null;
                }
            });
        }
        finally
        {
            usbLock.Release();
        }
    }
    public async Task<bool> SetLightingAsync(byte commandClass, byte commandId, byte dataSize, byte[] arguments, byte transactionId = 0x3F)
    {
        await usbLock.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                try
                {
                    var devices = GetOrEnumerateDevices();
                    if (devices.Count == 0) return false;
                bool anyHandleOpened = false;
                bool success = false;
                foreach (var (devicePath, productId) in devices)
                {
                    IntPtr handle = CreateFile(devicePath, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                    if (handle == INVALID_HANDLE) continue;
                    anyHandleOpened = true;
                    try
                    {
                        if (SendReport(handle, commandClass, commandId, dataSize, arguments, transactionId, out byte[] response))
                        {
                            if (response[1] == 0x02)
                            {
                                success = true;
                                break;
                            }
                        }
                    }
                    catch { /* Try next device */ }
                    finally
                    {
                        CloseHandle(handle);
                    }
                }
                    if (!anyHandleOpened) _devicePathCache = null;
                    return success;
                }
                catch
                {
                    return false;
                }
            });
        }
        finally
        {
            usbLock.Release();
        }
    }
    public async Task SetDeviceIdleTimeAsync(int seconds)
    {
        seconds = Math.Max(60, Math.Min(seconds, 900));
        byte highByte = (byte)((seconds >> 8) & 0xFF);
        byte lowByte  = (byte)(seconds & 0xFF);
        await SetLightingAsync(0x07, 0x03, 0x02, new byte[] { highByte, lowByte }, transactionId: 0xFF);
    }
    public async Task<bool> SetDpiAsync(int dpi)
    {
        byte[] args = new byte[]
        {
            0x00,
            (byte)(dpi >> 8), (byte)(dpi & 0xFF),
            (byte)(dpi >> 8), (byte)(dpi & 0xFF),
            0x00, 0x00
        };
        return await SetLightingAsync(0x04, 0x05, 0x07, args);
    }
    public async Task SetPollingRateAsync(int rateHz)
    {
        byte rateByte = rateHz switch
        {
            1000 => 0x01,
            500  => 0x02,
            125  => 0x08,
            _    => 0x01
        };
        await SetLightingAsync(0x00, 0x05, 0x01, new byte[] { rateByte });
    }
    public async Task<byte[]?> GetFeatureAsync(byte commandClass, byte commandId, byte dataSize, byte[]? arguments = null, byte transactionId = 0x3F)
    {
        await usbLock.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                try
                {
                    var devices = GetOrEnumerateDevices();
                    if (devices.Count == 0) return null;
                    bool anyHandleOpened = false;
                    foreach (var (devicePath, productId) in devices)
                    {
                        IntPtr handle = CreateFile(devicePath, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                        if (handle == INVALID_HANDLE) continue;
                        anyHandleOpened = true;
                        try
                        {
                            if (SendReport(handle, commandClass, commandId, dataSize, arguments, transactionId, out byte[] response))
                            {
                                if (response.Length >= 9 && response[1] == 0x02 && response[7] == commandClass && response[8] == commandId)
                                {
                                    return response;
                                }
                            }
                        }
                        catch { /* Try next device */ }
                        finally
                        {
                            CloseHandle(handle);
                        }
                    }
                    if (!anyHandleOpened) _devicePathCache = null;
                    return null;
                }
                catch
                {
                    return null;
                }
            });
        }
        finally
        {
            usbLock.Release();
        }
    }
    public async Task<int?> GetPollingRateAsync()
    {
        byte[]? response = await GetFeatureAsync(0x00, 0x86, 0x01, null, 0x3F);
        if (response != null && response[1] == 0x02 && response[7] == 0x00 && response[8] == 0x86)
        {
            byte val = response[9];
            return val switch
            {
                0x01 => 1000,
                0x02 => 500,
                0x08 => 125,
                _ => null
            };
        }
        return null;
    }
    public async Task<int?> GetDpiAsync()
    {
        byte[]? response = await GetFeatureAsync(0x04, 0x85, 0x07, new byte[] { 0x00 }, 0x3F);
        if (response != null && response[1] == 0x02 && response[7] == 0x04 && response[8] == 0x85)
        {
            int dpiX = (response[10] << 8) | response[11];
            return dpiX;
        }
        return null;
    }
    public async Task<int?> GetDeviceIdleTimeAsync()
    {
        byte[]? response = await GetFeatureAsync(0x07, 0x83, 0x02, null, 0xFF);
        if (response != null && response[1] == 0x02 && response[7] == 0x07 && response[8] == 0x83)
        {
            int seconds = (response[9] << 8) | response[10];
            return seconds;
        }
        return null;
    }
    public async Task<int?> GetLedBrightnessAsync()
    {
        byte[]? response = await GetFeatureAsync(0x0F, 0x84, 0x03, new byte[] { 0x01, 0x04 }, 0x3F);
        if (response != null && response[1] == 0x02 && response[7] == 0x0F && response[8] == 0x84)
        {
            return response[11];
        }
        return null;
    }
}

