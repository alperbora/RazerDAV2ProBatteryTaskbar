using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RazerBatteryTaskbarCS
{
    internal class PowerMessageWindow : NativeWindow, IDisposable
    {
        private IntPtr powerNotifyHandle;
        public Action<bool>? DisplayStateChanged;
        public Action? DeviceChanged;


        public PowerMessageWindow()
        {
            this.CreateHandle(new CreateParams());
            Guid monitorOnGuid = NativeMethods.GUID_MONITOR_POWER_ON;
            powerNotifyHandle = NativeMethods.RegisterPowerSettingNotification(this.Handle, ref monitorOnGuid, 0);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_DEVICECHANGE)
            {
                DeviceChanged?.Invoke();
            }
            if (m.Msg == NativeMethods.WM_POWERBROADCAST && m.WParam.ToInt32() == NativeMethods.PBT_POWERSETTINGCHANGE)
            {
                var setting = (NativeMethods.POWERBROADCAST_SETTING)Marshal.PtrToStructure(m.LParam, typeof(NativeMethods.POWERBROADCAST_SETTING))!;
                if (setting.PowerSetting == NativeMethods.GUID_MONITOR_POWER_ON)
                {
                    bool isDisplayOn = setting.Data != 0;
                    DisplayStateChanged?.Invoke(!isDisplayOn);
                }
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (powerNotifyHandle != IntPtr.Zero)
            {
                NativeMethods.UnregisterPowerSettingNotification(powerNotifyHandle);
                powerNotifyHandle = IntPtr.Zero;
            }
            if (this.Handle != IntPtr.Zero)
            {
                this.DestroyHandle();
            }
            // Madde #12: GC'nin bu nesneyi finalizer queue'ya eklemesini engelle
            GC.SuppressFinalize(this);
        }
    }
}
