using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

// Minimal controller for the Parsec Virtual Display Driver (VDD) already
// installed on this machine. Protocol reference:
// https://github.com/nomi-san/parsec-vdd (core/parsec-vdd.h, BSD-2-Clause).
// The keeper process must stay alive: it pings the driver every 50 ms,
// otherwise the virtual monitor is removed by the driver.
internal static class Program
{
    private static readonly Guid VDD_ADAPTER_GUID =
        new Guid("00b41627-04c4-429e-a26e-0265cf50c8fa");

    private const uint DIGCF_PRESENT = 0x02;
    private const uint DIGCF_DEVICEINTERFACE = 0x10;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x01;
    private const uint FILE_SHARE_WRITE = 0x02;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    private const uint ERROR_NO_MORE_ITEMS = 259;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

    private const uint VDD_IOCTL_ADD = 0x0022e004;
    private const uint VDD_IOCTL_REMOVE = 0x0022a008;
    private const uint VDD_IOCTL_UPDATE = 0x0022a00c;
    private const uint VDD_IOCTL_VERSION = 0x0022e010;

    private const int ENUM_CURRENT_SETTINGS = -1;
    private const int DM_BITSPERPEL = 0x00040000;
    private const int DM_PELSWIDTH = 0x00080000;
    private const int DM_PELSHEIGHT = 0x00100000;
    private const int DM_DISPLAYFREQUENCY = 0x00400000;
    private const int DISPLAY_DEVICE_ACTIVE = 0x00000001;
    private const uint CDS_UPDATEREGISTRY = 0x00000001;

    private static string _currentMode = "unknown";
    private static string _targetMode = "3200x1800@144";
    private static volatile bool _lidStateKnown = false;
    private static volatile bool _lidOpen = true;
    private static IntPtr _lidRegistration = IntPtr.Zero;
    private static DeviceNotifyCallback _lidCallbackDelegate;
    private static DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS _lidSubscribeParameters;
    private static readonly Guid GUID_LIDSWITCH_STATE_CHANGE =
        new Guid("ba3e0f4d-b817-4094-a2d1-d56379e6a0f3");
    private const uint DEVICE_NOTIFY_CALLBACK = 0x00000002;
    private const uint PBT_POWERSETTINGCHANGE = 0x8013;
    private const uint SC_MANAGER_CONNECT = 0x0001;
    private const uint SERVICE_QUERY_STATUS = 0x0004;
    private static string _serviceState = "n/a";

    private delegate uint DeviceNotifyCallback(IntPtr context, uint type, IntPtr setting);

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
    {
        public IntPtr Callback;
        public IntPtr Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(
        ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
        uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
        IntPtr deviceInterfaceDetailData, int deviceInterfaceDetailDataSize,
        out int requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        IntPtr device, uint ioControlCode, byte[] inBuffer, int inBufferSize,
        byte[] outBuffer, int outBufferSize, out int bytesReturned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumDisplayDevicesW(
        string device, uint deviceIndex, ref DISPLAY_DEVICE displayDevice, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumDisplaySettingsExW(
        string deviceName, int modeIndex, ref DEVMODE devMode, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int ChangeDisplaySettingsExW(
        string deviceName, ref DEVMODE devMode, IntPtr hwnd, uint flags, IntPtr lParam);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerSettingRegisterNotification(
        ref Guid settingGuid, uint flags,
        ref DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS recipient, out IntPtr registrationHandle);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerSettingUnregisterNotification(IntPtr registrationHandle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(
        string machineName, string databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(
        IntPtr serviceManager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr service, ref SERVICE_STATUS status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    private static IntPtr OpenVdd()
    {
        Guid guid = VDD_ADAPTER_GUID;
        IntPtr set = SetupDiGetClassDevsW(
            ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == IntPtr.Zero || set == INVALID_HANDLE_VALUE)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "SetupDiGetClassDevsW failed");
        }

        int lastError = 0;
        try
        {
            for (uint index = 0; ; index++)
            {
                SP_DEVICE_INTERFACE_DATA data = new SP_DEVICE_INTERFACE_DATA();
                data.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref data))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == ERROR_NO_MORE_ITEMS)
                    {
                        break;
                    }
                    throw new Win32Exception(error, "SetupDiEnumDeviceInterfaces failed");
                }

                int required = 0;
                SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out required, IntPtr.Zero);
                if (required <= 0)
                {
                    continue;
                }

                IntPtr buffer = Marshal.AllocHGlobal(required);
                try
                {
                    // sizeof(SP_DEVICE_INTERFACE_DETAIL_DATA_W): 8 on x64, 6 on x86.
                    Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, buffer, required, out required, IntPtr.Zero))
                    {
                        continue;
                    }

                    string path = Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
                    IntPtr handle = CreateFileW(
                        path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                        IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
                    if (handle != INVALID_HANDLE_VALUE && handle != IntPtr.Zero)
                    {
                        return handle;
                    }
                    lastError = Marshal.GetLastWin32Error();
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        if (lastError == 0)
        {
            lastError = 2; // ERROR_FILE_NOT_FOUND
        }
        throw new Win32Exception(lastError, "Parsec VDD device interface not found or cannot be opened");
    }

    private static int Ioctl(IntPtr handle, uint code, byte[] data)
    {
        byte[] inBuffer = new byte[32];
        if (data != null)
        {
            Array.Copy(data, inBuffer, Math.Min(data.Length, inBuffer.Length));
        }
        byte[] outBuffer = new byte[4];
        int returned = 0;
        bool ok = DeviceIoControl(
            handle, code, inBuffer, inBuffer.Length, outBuffer, outBuffer.Length, out returned, IntPtr.Zero);
        if (!ok)
        {
            int error = Marshal.GetLastWin32Error();
            if (code == VDD_IOCTL_ADD && (error == 1 || error == 31 || error == 1450))
            {
                // A temporarily unavailable display engine is not fatal in the keeper loop.
            }
            throw new Win32Exception(error, "DeviceIoControl 0x" + code.ToString("X8") + " failed");
        }
        return BitConverter.ToInt32(outBuffer, 0);
    }

    private static int AddDisplay(IntPtr handle)
    {
        int index = Ioctl(handle, VDD_IOCTL_ADD, null);
        if (index < 0 || index > 15)
        {
            throw new Exception("VDD did not return a valid display index: " + index);
        }
        Ioctl(handle, VDD_IOCTL_UPDATE, null);
        return index;
    }

    private static void RemoveDisplay(IntPtr handle, int index)
    {
        // The driver expects a 16-bit big-endian index.
        byte[] data = new byte[] { (byte)((index >> 8) & 0xFF), (byte)(index & 0xFF) };
        Ioctl(handle, VDD_IOCTL_REMOVE, data);
        Ioctl(handle, VDD_IOCTL_UPDATE, null);
    }

    private static bool IsParsecDisplayName(string value)
    {
        if (String.IsNullOrEmpty(value))
        {
            return false;
        }
        return value.IndexOf("Parsec", StringComparison.OrdinalIgnoreCase) >= 0
            || value.IndexOf("PSCCDD0", StringComparison.OrdinalIgnoreCase) >= 0
            || value.IndexOf("PSC_CDD0", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static uint OnLidNotification(IntPtr context, uint type, IntPtr setting)
    {
        try
        {
            if (type == PBT_POWERSETTINGCHANGE && setting != IntPtr.Zero)
            {
                Guid settingGuid = (Guid)Marshal.PtrToStructure(setting, typeof(Guid));
                if (settingGuid == GUID_LIDSWITCH_STATE_CHANGE)
                {
                    int dataLength = Marshal.ReadInt32(setting, 16);
                    if (dataLength >= 4)
                    {
                        int state = Marshal.ReadInt32(setting, 20);
                        _lidOpen = state != 0;
                        _lidStateKnown = true;
                    }
                }
            }
        }
        catch
        {
            // Never let an exception escape into the power notifier thread.
        }
        return 0;
    }

    private static bool RegisterLidNotification()
    {
        try
        {
            _lidCallbackDelegate = new DeviceNotifyCallback(OnLidNotification);
            _lidSubscribeParameters = new DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS();
            _lidSubscribeParameters.Callback = Marshal.GetFunctionPointerForDelegate(_lidCallbackDelegate);
            _lidSubscribeParameters.Context = IntPtr.Zero;
            Guid settingGuid = GUID_LIDSWITCH_STATE_CHANGE;
            IntPtr handle;
            uint error = PowerSettingRegisterNotification(
                ref settingGuid, DEVICE_NOTIFY_CALLBACK, ref _lidSubscribeParameters, out handle);
            if (error == 0)
            {
                _lidRegistration = handle;
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static void UnregisterLidNotification()
    {
        if (_lidRegistration != IntPtr.Zero)
        {
            try
            {
                PowerSettingUnregisterNotification(_lidRegistration);
            }
            catch
            {
            }
            _lidRegistration = IntPtr.Zero;
        }
    }

    private static bool IsInternalMonitorPresent()
    {
        for (uint adapterIndex = 0; ; adapterIndex++)
        {
            DISPLAY_DEVICE adapter = new DISPLAY_DEVICE();
            adapter.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            if (!EnumDisplayDevicesW(null, adapterIndex, ref adapter, 0))
            {
                break;
            }
            if ((adapter.StateFlags & DISPLAY_DEVICE_ACTIVE) == 0)
            {
                continue;
            }
            for (uint monitorIndex = 0; ; monitorIndex++)
            {
                DISPLAY_DEVICE monitor = new DISPLAY_DEVICE();
                monitor.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                if (!EnumDisplayDevicesW(adapter.DeviceName, monitorIndex, ref monitor, 0))
                {
                    break;
                }
                if ((monitor.StateFlags & DISPLAY_DEVICE_ACTIVE) == 0)
                {
                    continue;
                }
                if (!String.IsNullOrEmpty(monitor.DeviceID)
                    && monitor.DeviceID.IndexOf("AUOD2A2", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static string GetServiceState(string serviceName)
    {
        if (String.IsNullOrEmpty(serviceName))
        {
            return "n/a";
        }
        IntPtr manager = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (manager == IntPtr.Zero)
        {
            return "unknown";
        }
        try
        {
            IntPtr service = OpenServiceW(manager, serviceName, SERVICE_QUERY_STATUS);
            if (service == IntPtr.Zero)
            {
                return "notfound";
            }
            try
            {
                SERVICE_STATUS status = new SERVICE_STATUS();
                if (!QueryServiceStatus(service, ref status))
                {
                    return "unknown";
                }
                switch (status.dwCurrentState)
                {
                    case 1: return "stopped";
                    case 2: return "start-pending";
                    case 3: return "stop-pending";
                    case 4: return "running";
                    case 5: return "continue-pending";
                    case 6: return "pause-pending";
                    case 7: return "paused";
                    default: return "state-" + status.dwCurrentState;
                }
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    private static string FindParsecDisplay()
    {
        for (uint adapterIndex = 0; ; adapterIndex++)
        {
            DISPLAY_DEVICE adapter = new DISPLAY_DEVICE();
            adapter.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            if (!EnumDisplayDevicesW(null, adapterIndex, ref adapter, 0))
            {
                break;
            }
            if ((adapter.StateFlags & DISPLAY_DEVICE_ACTIVE) == 0)
            {
                continue;
            }

            bool adapterMatch = IsParsecDisplayName(adapter.DeviceString)
                || IsParsecDisplayName(adapter.DeviceID);
            for (uint monitorIndex = 0; ; monitorIndex++)
            {
                DISPLAY_DEVICE monitor = new DISPLAY_DEVICE();
                monitor.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                if (!EnumDisplayDevicesW(adapter.DeviceName, monitorIndex, ref monitor, 0))
                {
                    break;
                }
                if (IsParsecDisplayName(monitor.DeviceString) || IsParsecDisplayName(monitor.DeviceID))
                {
                    return adapter.DeviceName;
                }
            }
            if (adapterMatch)
            {
                return adapter.DeviceName;
            }
        }
        return null;
    }

    private static bool TryGetCurrentMode(string deviceName, out int width, out int height, out int hertz, out int bitsPerPel)
    {
        width = 0;
        height = 0;
        hertz = 0;
        bitsPerPel = 0;
        DEVMODE mode = new DEVMODE();
        mode.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
        if (!EnumDisplaySettingsExW(deviceName, ENUM_CURRENT_SETTINGS, ref mode, 0))
        {
            return false;
        }
        width = mode.dmPelsWidth;
        height = mode.dmPelsHeight;
        hertz = mode.dmDisplayFrequency;
        bitsPerPel = mode.dmBitsPerPel;
        return true;
    }

    private static bool SetDisplayMode(string deviceName, int width, int height, int targetHertz)
    {
        int currentWidth;
        int currentHeight;
        int currentHertz;
        int currentBits;
        if (TryGetCurrentMode(deviceName, out currentWidth, out currentHeight, out currentHertz, out currentBits)
            && currentWidth == width
            && currentHeight == height
            && Math.Abs(currentHertz - targetHertz) <= 2)
        {
            return true;
        }

        DEVMODE target = new DEVMODE();
        bool haveTarget = false;
        int bestDelta = Int32.MaxValue;
        for (int modeIndex = 0; ; modeIndex++)
        {
            DEVMODE candidate = new DEVMODE();
            candidate.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            if (!EnumDisplaySettingsExW(deviceName, modeIndex, ref candidate, 0))
            {
                break;
            }
            if (candidate.dmPelsWidth != width || candidate.dmPelsHeight != height)
            {
                continue;
            }
            int delta = Math.Abs(candidate.dmDisplayFrequency - targetHertz);
            if (delta > 2)
            {
                continue;
            }
            bool candidateIs32Bit = candidate.dmBitsPerPel == 32;
            bool targetIs32Bit = haveTarget && target.dmBitsPerPel == 32;
            if (!haveTarget
                || (candidateIs32Bit && !targetIs32Bit)
                || (candidateIs32Bit == targetIs32Bit && delta < bestDelta))
            {
                target = candidate;
                haveTarget = true;
                bestDelta = delta;
                if (candidateIs32Bit && delta == 0)
                {
                    break;
                }
            }
        }

        if (!haveTarget)
        {
            return false;
        }

        target.dmFields = target.dmFields | DM_BITSPERPEL | DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
        int result = ChangeDisplaySettingsExW(deviceName, ref target, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
        if (result != 0)
        {
            result = ChangeDisplaySettingsExW(deviceName, ref target, IntPtr.Zero, 0, IntPtr.Zero);
        }
        if (result != 0)
        {
            return false;
        }

        Thread.Sleep(300);
        int actualWidth;
        int actualHeight;
        int actualHertz;
        int actualBits;
        if (!TryGetCurrentMode(deviceName, out actualWidth, out actualHeight, out actualHertz, out actualBits))
        {
            return false;
        }
        return actualWidth == width && actualHeight == height && Math.Abs(actualHertz - targetHertz) <= 2;
    }

    private static string WaitAndSetVddMode(IntPtr handle, int width, int height, int hertz, int timeoutMs)
    {
        DateTime deadline = DateTime.Now.AddMilliseconds(timeoutMs);
        bool applied = false;
        while (DateTime.Now < deadline)
        {
            // Keep the virtual display alive while Windows is registering it.
            Ioctl(handle, VDD_IOCTL_UPDATE, null);
            string deviceName = FindParsecDisplay();
            if (deviceName != null)
            {
                if (!applied)
                {
                    applied = SetDisplayMode(deviceName, width, height, hertz);
                }
                int actualWidth;
                int actualHeight;
                int actualHertz;
                int actualBits;
                if (TryGetCurrentMode(deviceName, out actualWidth, out actualHeight, out actualHertz, out actualBits))
                {
                    string modeString = actualWidth + "x" + actualHeight + "@" + actualHertz;
                    if (applied && actualWidth == width && actualHeight == height && Math.Abs(actualHertz - hertz) <= 2)
                    {
                        return modeString;
                    }
                    if (!applied)
                    {
                        // Remember the current mode while waiting for another attempt.
                        _currentMode = modeString;
                    }
                }
            }
            Thread.Sleep(100);
        }

        string fallbackDevice = FindParsecDisplay();
        if (fallbackDevice != null)
        {
            int actualWidth;
            int actualHeight;
            int actualHertz;
            int actualBits;
            if (TryGetCurrentMode(fallbackDevice, out actualWidth, out actualHeight, out actualHertz, out actualBits))
            {
                return actualWidth + "x" + actualHeight + "@" + actualHertz;
            }
        }
        return "unavailable";
    }

    private static string ReadTextFile(string path)
    {
        try
        {
            if (String.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }
            return File.ReadAllText(path);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParseMode(string text, out int width, out int height, out int hertz)
    {
        width = 0;
        height = 0;
        hertz = 0;
        if (String.IsNullOrEmpty(text))
        {
            return false;
        }
        string[] parts = text.Trim().Split(
            new char[] { ' ', '\t', '\r', '\n', ',', 'x', 'X', '@' },
            StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
        {
            return false;
        }
        if (!Int32.TryParse(parts[0], out width)
            || !Int32.TryParse(parts[1], out height)
            || !Int32.TryParse(parts[2], out hertz))
        {
            return false;
        }
        return width > 0 && height > 0 && hertz > 0;
    }

    private static void WriteStatus(string statusFile, int index, string state, DateTime started)
    {
        if (String.IsNullOrEmpty(statusFile))
        {
            return;
        }
        try
        {
            File.WriteAllText(
                statusFile,
                "pid=" + Process.GetCurrentProcess().Id + Environment.NewLine +
                "index=" + index + Environment.NewLine +
                "state=" + state + Environment.NewLine +
                "mode=" + _currentMode + Environment.NewLine +
                "target=" + _targetMode + Environment.NewLine +
                "service=" + _serviceState + Environment.NewLine +
                "lid=" + (_lidStateKnown ? (_lidOpen ? "open" : "closed") : "unknown") + Environment.NewLine +
                "internal=" + (IsInternalMonitorPresent() ? "present" : "absent") + Environment.NewLine +
                "started=" + started.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine +
                "heartbeat=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + Environment.NewLine);
        }
        catch
        {
            // A transient status-file failure must never take the display down.
        }
    }

    private static int Serve(string stopFile, string statusFile, string serviceName, int width, int height, int hertz)
    {
        DateTime started = DateTime.Now;
        bool createdNew;
        using (Mutex mutex = new Mutex(true, "Local\\SunshineVddKeeper", out createdNew))
        {
            if (!createdNew)
            {
                Console.WriteLine("Another VDD keeper is already running in this session.");
                return 0;
            }

            if (!String.IsNullOrEmpty(stopFile) && File.Exists(stopFile))
            {
                _currentMode = "n/a";
                WriteStatus(statusFile, -1, "stopped", started);
                return 0;
            }

            _serviceState = GetServiceState(serviceName);
            string modeFile = null;
            string lastModeText = null;
            try
            {
                if (!String.IsNullOrEmpty(statusFile))
                {
                    string statusDir = Path.GetDirectoryName(statusFile);
                    if (!String.IsNullOrEmpty(statusDir))
                    {
                        modeFile = Path.Combine(statusDir, "mode.txt");
                        lastModeText = ReadTextFile(modeFile);
                        int fileWidth;
                        int fileHeight;
                        int fileHertz;
                        if (TryParseMode(lastModeText, out fileWidth, out fileHeight, out fileHertz))
                        {
                            width = fileWidth;
                            height = fileHeight;
                            hertz = fileHertz;
                        }
                    }
                }
            }
            catch
            {
            }
            _targetMode = width + "x" + height + "@" + hertz;
            RegisterLidNotification();
            IntPtr handle = OpenVdd();
            int index = -1;
            bool vddActive = false;
            _currentMode = "n/a";
            DateTime nextFallbackCheck = DateTime.MinValue;
            DateTime nextServiceCheck = DateTime.MinValue;
            DateTime nextModeCheck = DateTime.MinValue;
            bool internalPresent = false;
            int ticks = 0;
            try
            {
                while (true)
                {
                    if (!String.IsNullOrEmpty(stopFile) && File.Exists(stopFile))
                    {
                        break;
                    }

                    if (modeFile != null && DateTime.Now >= nextModeCheck)
                    {
                        nextModeCheck = DateTime.Now.AddMilliseconds(500);
                        string modeText = ReadTextFile(modeFile);
                        if (!String.IsNullOrEmpty(modeText) && modeText != lastModeText)
                        {
                            lastModeText = modeText;
                            int newWidth;
                            int newHeight;
                            int newHertz;
                            if (TryParseMode(modeText, out newWidth, out newHeight, out newHertz)
                                && (newWidth != width || newHeight != height || newHertz != hertz))
                            {
                                bool newModeOk = true;
                                if (vddActive)
                                {
                                    string vddDisplay = FindParsecDisplay();
                                    newModeOk = vddDisplay != null && SetDisplayMode(vddDisplay, newWidth, newHeight, newHertz);
                                }
                                if (newModeOk)
                                {
                                    width = newWidth;
                                    height = newHeight;
                                    hertz = newHertz;
                                    _targetMode = newWidth + "x" + newHeight + "@" + newHertz;
                                    if (vddActive)
                                    {
                                        int actualWidth;
                                        int actualHeight;
                                        int actualHertz;
                                        int actualBits;
                                        string vddDisplay = FindParsecDisplay();
                                        if (vddDisplay != null
                                            && TryGetCurrentMode(vddDisplay, out actualWidth, out actualHeight, out actualHertz, out actualBits))
                                        {
                                            _currentMode = actualWidth + "x" + actualHeight + "@" + actualHertz;
                                        }
                                        else
                                        {
                                            _currentMode = _targetMode;
                                        }
                                    }
                                    WriteStatus(statusFile, vddActive ? index : -1, vddActive ? "running" : "idle", started);
                                }
                                else
                                {
                                    // Keep the last working mode if the requested mode is rejected.
                                    try
                                    {
                                        string restored = width + " " + height + " " + hertz + Environment.NewLine;
                                        File.WriteAllText(modeFile, restored);
                                        lastModeText = restored;
                                    }
                                    catch
                                    {
                                    }
                                }
                            }
                        }
                    }

                    bool lidOpen;
                    if (_lidStateKnown)
                    {
                        lidOpen = _lidOpen;
                    }
                    else
                    {
                        if (DateTime.Now >= nextFallbackCheck)
                        {
                            internalPresent = IsInternalMonitorPresent();
                            nextFallbackCheck = DateTime.Now.AddMilliseconds(300);
                        }
                        lidOpen = internalPresent;
                    }

                    if (DateTime.Now >= nextServiceCheck)
                    {
                        _serviceState = GetServiceState(serviceName);
                        nextServiceCheck = DateTime.Now.AddMilliseconds(500);
                    }
                    bool serviceRunning = String.IsNullOrEmpty(serviceName) || _serviceState == "running";
                    bool wantVdd = serviceRunning && !lidOpen;
                    if (wantVdd && !vddActive)
                    {
                        index = AddDisplay(handle);
                        vddActive = true;
                        _currentMode = "pending";
                        WriteStatus(statusFile, index, "running", started);
                        _currentMode = WaitAndSetVddMode(handle, width, height, hertz, 12000);
                        Console.WriteLine("Virtual display mode: " + _currentMode);
                        WriteStatus(statusFile, index, "running", started);
                    }
                    else if (!wantVdd && vddActive)
                    {
                        try
                        {
                            RemoveDisplay(handle, index);
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine("Remove failed: " + ex.Message);
                        }
                        vddActive = false;
                        index = -1;
                        _currentMode = "n/a";
                        WriteStatus(statusFile, -1, "idle", started);
                    }

                    if (vddActive)
                    {
                        Ioctl(handle, VDD_IOCTL_UPDATE, null);
                    }

                    ticks++;
                    if (ticks >= 20)
                    {
                        ticks = 0;
                        WriteStatus(statusFile, vddActive ? index : -1, vddActive ? "running" : "idle", started);
                    }
                    Thread.Sleep(50);
                }
            }
            finally
            {
                if (vddActive && index >= 0)
                {
                    try
                    {
                        RemoveDisplay(handle, index);
                        Console.WriteLine("Removed Parsec virtual display index " + index);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("Remove failed: " + ex.Message);
                    }
                }
                CloseHandle(handle);
                UnregisterLidNotification();
                _currentMode = "n/a";
                WriteStatus(statusFile, -1, "stopped", started);
            }
            return 0;
        }
    }

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                Usage();
                return 2;
            }
            string command = args[0].ToLowerInvariant();
            if (command == "version")
            {
                IntPtr handle = OpenVdd();
                try
                {
                    int minor = Ioctl(handle, VDD_IOCTL_VERSION, null);
                    Console.WriteLine("Parsec Virtual Display Adapter reachable, driver version 0." + minor);
                    return 0;
                }
                finally
                {
                    CloseHandle(handle);
                }
            }
            if (command == "serve")
            {
                string stopFile = args.Length > 1 ? args[1] : null;
                string statusFile = args.Length > 2 ? args[2] : null;
                string serviceName = args.Length > 3 ? args[3] : null;
                int width = args.Length > 4 ? Int32.Parse(args[4]) : 3200;
                int height = args.Length > 5 ? Int32.Parse(args[5]) : 1800;
                int hertz = args.Length > 6 ? Int32.Parse(args[6]) : 144;
                return Serve(stopFile, statusFile, serviceName, width, height, hertz);
            }
            if (command == "mode")
            {
                string deviceName = FindParsecDisplay();
                if (deviceName == null)
                {
                    Console.Error.WriteLine("Parsec virtual display is not active.");
                    return 1;
                }
                int width;
                int height;
                int hertz;
                int bitsPerPel;
                if (!TryGetCurrentMode(deviceName, out width, out height, out hertz, out bitsPerPel))
                {
                    Console.Error.WriteLine("Could not query the mode of " + deviceName + ".");
                    return 1;
                }
                Console.WriteLine(deviceName + " current mode: " + width + "x" + height + "@" + hertz + " " + bitsPerPel + "bpp");
                return 0;
            }
            if (command == "lid")
            {
                bool registered = RegisterLidNotification();
                Thread.Sleep(1500);
                Console.WriteLine(
                    "notify=" + (registered ? "registered" : "failed")
                    + " lid=" + (_lidStateKnown ? (_lidOpen ? "open" : "closed") : "unknown")
                    + " internal=" + (IsInternalMonitorPresent() ? "present" : "absent"));
                UnregisterLidNotification();
                return 0;
            }
            if (command == "service")
            {
                string serviceName = args.Length > 1 ? args[1] : "SunshineService";
                Console.WriteLine(serviceName + " service=" + GetServiceState(serviceName));
                return 0;
            }
            if (command == "list")
            {
                for (uint adapterIndex = 0; ; adapterIndex++)
                {
                    DISPLAY_DEVICE adapter = new DISPLAY_DEVICE();
                    adapter.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                    if (!EnumDisplayDevicesW(null, adapterIndex, ref adapter, 0))
                    {
                        break;
                    }
                    Console.WriteLine("ADAPTER " + adapter.DeviceName + " | " + adapter.DeviceString + " | " + adapter.DeviceID + " | flags=0x" + adapter.StateFlags.ToString("X"));
                    if ((adapter.StateFlags & DISPLAY_DEVICE_ACTIVE) == 0)
                    {
                        continue;
                    }
                    for (uint monitorIndex = 0; ; monitorIndex++)
                    {
                        DISPLAY_DEVICE monitor = new DISPLAY_DEVICE();
                        monitor.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                        if (!EnumDisplayDevicesW(adapter.DeviceName, monitorIndex, ref monitor, 0))
                        {
                            break;
                        }
                        Console.WriteLine("  MONITOR " + monitor.DeviceName + " | " + monitor.DeviceString + " | " + monitor.DeviceID + " | flags=0x" + monitor.StateFlags.ToString("X"));
                    }
                }
                return 0;
            }
            if (command == "setmode")
            {
                int width = args.Length > 1 ? Int32.Parse(args[1]) : 3200;
                int height = args.Length > 2 ? Int32.Parse(args[2]) : 1800;
                int hertz = args.Length > 3 ? Int32.Parse(args[3]) : 144;
                string deviceName = FindParsecDisplay();
                if (deviceName == null)
                {
                    Console.Error.WriteLine("Parsec virtual display is not active.");
                    return 1;
                }
                if (!SetDisplayMode(deviceName, width, height, hertz))
                {
                    int actualWidth;
                    int actualHeight;
                    int actualHertz;
                    int actualBits;
                    TryGetCurrentMode(deviceName, out actualWidth, out actualHeight, out actualHertz, out actualBits);
                    Console.Error.WriteLine("Failed to set " + width + "x" + height + "@" + hertz + "; current is " + actualWidth + "x" + actualHeight + "@" + actualHertz + ".");
                    return 1;
                }
                int finalWidth;
                int finalHeight;
                int finalHertz;
                int finalBits;
                TryGetCurrentMode(deviceName, out finalWidth, out finalHeight, out finalHertz, out finalBits);
                Console.WriteLine(deviceName + " set to " + finalWidth + "x" + finalHeight + "@" + finalHertz + " " + finalBits + "bpp");
                return 0;
            }
            if (command == "remove")
            {
                if (args.Length < 2)
                {
                    Usage();
                    return 2;
                }
                int index = Int32.Parse(args[1]);
                IntPtr handle = OpenVdd();
                try
                {
                    RemoveDisplay(handle, index);
                    Console.WriteLine("Removed Parsec virtual display index " + index);
                    return 0;
                }
                finally
                {
                    CloseHandle(handle);
                }
            }
            Usage();
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }

    private static void Usage()
    {
        Console.WriteLine("ParsecVddCtl version");
        Console.WriteLine("ParsecVddCtl serve <stop-file> <status-file> [required-service [width height hertz]]");
        Console.WriteLine("ParsecVddCtl mode");
        Console.WriteLine("ParsecVddCtl lid");
        Console.WriteLine("ParsecVddCtl service [name]");
        Console.WriteLine("ParsecVddCtl list");
        Console.WriteLine("ParsecVddCtl setmode [width height hertz]  (default 3200 1800 144)");
        Console.WriteLine("ParsecVddCtl remove <index>");
    }
}
