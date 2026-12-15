using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using WindowSlu.Models;

namespace WindowSlu.Services
{
    /// <summary>
    /// Real display settings through Win32:
    /// resolution and refresh rate with ChangeDisplaySettingsEx (documented),
    /// HDR with DisplayConfigSetDeviceInfo (documented; the Windows 11 24H2 HDR state first, then the older advanced colour state),
    /// scale with the DisplayConfig DPI requests that Settings itself uses (undocumented, so failures are reported and other settings continue).
    /// Everything runs for the current user; no elevation is needed.
    /// </summary>
    public sealed class WindowsDisplayPlatform : IDisplayPlatform
    {
        /// <summary>Scale steps Windows offers, in the order the relative DPI index counts them.</summary>
        public static readonly int[] ScaleSteps = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };

        public IReadOnlyList<DisplayInfo> GetDisplays()
        {
            var result = new List<DisplayInfo>();
            foreach (var path in QueryActivePaths())
            {
                string deviceName = GetSourceName(path.sourceInfo.adapterId, path.sourceInfo.id) ?? string.Empty;
                var (friendly, devicePath) = GetTargetName(path.targetInfo.adapterId, path.targetInfo.id);
                var current = CurrentMode(deviceName);
                var (hdrSupported, hdrEnabled, _) = ReadHdr(path.targetInfo.adapterId, path.targetInfo.id);
                var (scale, scales) = ReadScale(path.sourceInfo.adapterId, path.sourceInfo.id);
                result.Add(new DisplayInfo
                {
                    DeviceName = deviceName,
                    DevicePath = devicePath ?? string.Empty,
                    FriendlyName = friendly ?? string.Empty,
                    IsPrimary = current.HasValue && current.Value.dmPositionX == 0 && current.Value.dmPositionY == 0,
                    Width = (int)(current?.dmPelsWidth ?? 0),
                    Height = (int)(current?.dmPelsHeight ?? 0),
                    RefreshHz = (int)(current?.dmDisplayFrequency ?? 0),
                    HdrSupported = hdrSupported,
                    HdrEnabled = hdrEnabled,
                    ScalePercent = scale,
                    SupportedScales = scales,
                    Modes = EnumerateModes(deviceName)
                });
            }
            // Primary first, then Windows' own order.
            return result.OrderByDescending(d => d.IsPrimary).ToList();
        }

        public bool SetMode(DisplayInfo display, DisplayMode mode, out string? error)
        {
            error = null;
            var current = CurrentMode(display.DeviceName);
            if (current == null) { error = $"Windows did not report the current mode of {display.DeviceName}."; return false; }
            var devMode = current.Value;
            devMode.dmPelsWidth = (uint)mode.Width;
            devMode.dmPelsHeight = (uint)mode.Height;
            devMode.dmDisplayFrequency = (uint)mode.RefreshHz;
            devMode.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
            if (devMode.dmBitsPerPel != 0) devMode.dmFields |= DM_BITSPERPEL;

            int test = ChangeDisplaySettingsEx(display.DeviceName, ref devMode, IntPtr.Zero, CDS_TEST, IntPtr.Zero);
            if (test != DISP_CHANGE_SUCCESSFUL) { error = $"Windows refused {mode}: {DescribeChange(test)}"; return false; }
            int applied = ChangeDisplaySettingsEx(display.DeviceName, ref devMode, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
            if (applied == DISP_CHANGE_SUCCESSFUL) return true;
            error = $"Windows did not apply {mode}: {DescribeChange(applied)}";
            return false;
        }

        public bool SetHdr(DisplayInfo display, bool enabled, out string? error)
        {
            error = null;
            var path = Resolve(display);
            if (path == null) { error = "The display is no longer connected."; return false; }
            var target = path.Value.targetInfo;
            var (_, _, hasHdrState) = ReadHdr(target.adapterId, target.id);
            int status;
            if (hasHdrState)
            {
                // Windows 11 24H2+: switches "Use HDR" itself (the advanced colour request would only change ACM there).
                var request = new DISPLAYCONFIG_SET_HDR_STATE
                {
                    header = Header(DISPLAYCONFIG_DEVICE_INFO_SET_HDR_STATE, Marshal.SizeOf<DISPLAYCONFIG_SET_HDR_STATE>(), target.adapterId, target.id),
                    value = enabled ? 1u : 0u
                };
                status = DisplayConfigSetDeviceInfo(ref request);
            }
            else
            {
                var request = new DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE
                {
                    header = Header(DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE, Marshal.SizeOf<DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE>(), target.adapterId, target.id),
                    value = enabled ? 1u : 0u
                };
                status = DisplayConfigSetDeviceInfo(ref request);
            }
            if (status == 0) return true;
            error = $"Windows refused to turn HDR {(enabled ? "on" : "off")} (Win32 {status}).";
            return false;
        }

        public bool SetScale(DisplayInfo display, int percent, out string? error)
        {
            error = null;
            var path = Resolve(display);
            if (path == null) { error = "The display is no longer connected."; return false; }
            var source = path.Value.sourceInfo;
            var get = new DISPLAYCONFIG_SOURCE_DPI_SCALE_GET
            {
                header = Header(DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE, Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_GET>(), source.adapterId, source.id)
            };
            int status = DisplayConfigGetDeviceInfo(ref get);
            if (status != 0) { error = $"This Windows version does not report the display scale (Win32 {status})."; return false; }
            int recommended = Math.Abs(get.minScaleRel);
            int index = Array.IndexOf(ScaleSteps, percent);
            if (index < 0) { error = $"{percent}% is not a Windows scale step."; return false; }
            int relative = index - recommended;
            if (relative < get.minScaleRel || relative > get.maxScaleRel)
            { error = $"{percent}% is not offered at the current resolution."; return false; }
            var set = new DISPLAYCONFIG_SOURCE_DPI_SCALE_SET
            {
                header = Header(DISPLAYCONFIG_DEVICE_INFO_SET_DPI_SCALE, Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_SET>(), source.adapterId, source.id),
                scaleRel = relative
            };
            status = DisplayConfigSetDeviceInfo(ref set);
            if (status == 0) return true;
            error = $"Windows refused scale {percent}% (Win32 {status}).";
            return false;
        }

        // ---- Reading ----

        private static List<DISPLAYCONFIG_PATH_INFO> QueryActivePaths()
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) != 0) break;
                var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                int status = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (status == ERROR_INSUFFICIENT_BUFFER) continue; // the configuration changed between the two calls
                if (status != 0) break;
                return paths.Take((int)pathCount).ToList();
            }
            LoggingService.LogError("QueryDisplayConfig failed; no displays are listed.");
            return new List<DISPLAYCONFIG_PATH_INFO>();
        }

        private DISPLAYCONFIG_PATH_INFO? Resolve(DisplayInfo display)
        {
            foreach (var path in QueryActivePaths())
            {
                if (!string.IsNullOrEmpty(display.DevicePath)
                    && string.Equals(GetTargetName(path.targetInfo.adapterId, path.targetInfo.id).devicePath, display.DevicePath, StringComparison.OrdinalIgnoreCase))
                    return path;
                if (string.IsNullOrEmpty(display.DevicePath)
                    && string.Equals(GetSourceName(path.sourceInfo.adapterId, path.sourceInfo.id), display.DeviceName, StringComparison.OrdinalIgnoreCase))
                    return path;
            }
            return null;
        }

        private static string? GetSourceName(LUID adapter, uint id)
        {
            var request = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
            {
                header = Header(DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME, Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(), adapter, id)
            };
            return DisplayConfigGetDeviceInfo(ref request) == 0 ? request.viewGdiDeviceName : null;
        }

        private static (string? friendly, string? devicePath) GetTargetName(LUID adapter, uint id)
        {
            var request = new DISPLAYCONFIG_TARGET_DEVICE_NAME
            {
                header = Header(DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME, Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(), adapter, id)
            };
            return DisplayConfigGetDeviceInfo(ref request) == 0 ? (request.monitorFriendlyDeviceName, request.monitorDevicePath) : (null, null);
        }

        /// <returns>HDR support and state; <c>hasHdrState</c> is true when the Windows 11 24H2 HDR request is available.</returns>
        private static (bool supported, bool enabled, bool hasHdrState) ReadHdr(LUID adapter, uint id)
        {
            var info2 = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2
            {
                header = Header(DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2, Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2>(), adapter, id)
            };
            if (DisplayConfigGetDeviceInfo(ref info2) == 0)
                return ((info2.value & 0x10) != 0, (info2.value & 0x20) != 0, true); // highDynamicRangeSupported, highDynamicRangeUserEnabled

            var info = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
            {
                header = Header(DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO, Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>(), adapter, id)
            };
            if (DisplayConfigGetDeviceInfo(ref info) != 0) return (false, false, false);
            return ((info.value & 0x1) != 0, (info.value & 0x2) != 0, false); // advancedColorSupported, advancedColorEnabled
        }

        private static (int? current, IReadOnlyList<int> supported) ReadScale(LUID adapter, uint sourceId)
        {
            var request = new DISPLAYCONFIG_SOURCE_DPI_SCALE_GET
            {
                header = Header(DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE, Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_GET>(), adapter, sourceId)
            };
            if (DisplayConfigGetDeviceInfo(ref request) != 0) return (null, Array.Empty<int>());
            int recommended = Math.Abs(request.minScaleRel);
            int? StepAt(int relative)
            {
                int index = recommended + relative;
                return index >= 0 && index < ScaleSteps.Length ? ScaleSteps[index] : null;
            }
            var supported = Enumerable.Range(request.minScaleRel, Math.Max(0, request.maxScaleRel - request.minScaleRel + 1))
                .Select(StepAt).Where(v => v.HasValue).Select(v => v!.Value).ToList();
            return (StepAt(request.curScaleRel), supported);
        }

        private static DEVMODE? CurrentMode(string deviceName)
        {
            if (string.IsNullOrEmpty(deviceName)) return null;
            var mode = NewDevMode();
            return EnumDisplaySettingsEx(deviceName, ENUM_CURRENT_SETTINGS, ref mode, 0) ? mode : null;
        }

        private static IReadOnlyList<DisplayMode> EnumerateModes(string deviceName)
        {
            var modes = new HashSet<DisplayMode>();
            if (string.IsNullOrEmpty(deviceName)) return Array.Empty<DisplayMode>();
            var mode = NewDevMode();
            for (int i = 0; EnumDisplaySettingsEx(deviceName, i, ref mode, 0); i++)
            {
                if (mode.dmBitsPerPel is not (0 or 32)) continue;
                if ((mode.dmDisplayFlags & DM_INTERLACED) != 0) continue;
                if (mode.dmPelsWidth == 0 || mode.dmPelsHeight == 0) continue;
                modes.Add(new DisplayMode((int)mode.dmPelsWidth, (int)mode.dmPelsHeight, (int)mode.dmDisplayFrequency));
            }
            return modes.OrderByDescending(m => m.Width * m.Height).ThenByDescending(m => m.Width).ThenByDescending(m => m.RefreshHz).ToList();
        }

        private static DEVMODE NewDevMode() => new() { dmSize = (ushort)Marshal.SizeOf<DEVMODE>(), dmDeviceName = string.Empty, dmFormName = string.Empty };

        private static DISPLAYCONFIG_DEVICE_INFO_HEADER Header(int type, int size, LUID adapter, uint id) =>
            new() { type = type, size = (uint)size, adapterId = adapter, id = id };

        public static string DescribeChange(int code) => code switch
        {
            DISP_CHANGE_SUCCESSFUL => "done",
            DISP_CHANGE_RESTART => "a restart is required",
            DISP_CHANGE_BADMODE => "the mode is not supported",
            DISP_CHANGE_NOTUPDATED => "the registry could not be updated",
            DISP_CHANGE_BADFLAGS => "invalid flags",
            DISP_CHANGE_BADPARAM => "invalid parameter",
            DISP_CHANGE_BADDUALVIEW => "DualView prevents the change",
            _ => $"the change failed (code {code})"
        };

        // ---- Win32 ----

        private const uint QDC_ONLY_ACTIVE_PATHS = 0x2;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;
        private const int ENUM_CURRENT_SETTINGS = -1;
        private const uint CDS_UPDATEREGISTRY = 0x1, CDS_TEST = 0x2;
        private const uint DM_BITSPERPEL = 0x40000, DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_DISPLAYFREQUENCY = 0x400000;
        private const uint DM_INTERLACED = 0x2;
        private const int DISP_CHANGE_SUCCESSFUL = 0, DISP_CHANGE_RESTART = 1, DISP_CHANGE_BADMODE = -2, DISP_CHANGE_NOTUPDATED = -3,
            DISP_CHANGE_BADFLAGS = -4, DISP_CHANGE_BADPARAM = -5, DISP_CHANGE_BADDUALVIEW = -6;

        private const int DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
        private const int DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;
        private const int DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO = 9;
        private const int DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE = 10;
        private const int DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2 = 15;
        private const int DISPLAYCONFIG_DEVICE_INFO_SET_HDR_STATE = 16;
        // Undocumented requests used by the Settings app for "Scale".
        private const int DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE = -3;
        private const int DISPLAYCONFIG_DEVICE_INFO_SET_DPI_SCALE = -4;

        [StructLayout(LayoutKind.Sequential)] private struct LUID { public uint LowPart; public int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }

        [StructLayout(LayoutKind.Sequential)] private struct DISPLAYCONFIG_RATIONAL { public uint Numerator; public uint Denominator; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId; public uint id; public uint modeInfoIdx; public uint outputTechnology; public uint rotation;
            public uint scaling; public DISPLAYCONFIG_RATIONAL refreshRate; public uint scanLineOrdering; public int targetAvailable; public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO { public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo; public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo; public uint flags; }

        /// <summary>64 bytes; only allocated for QueryDisplayConfig, never read.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_MODE_INFO { public uint infoType; public uint id; public LUID adapterId; public ulong u0, u1, u2, u3, u4, u5; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_DEVICE_INFO_HEADER { public int type; public uint size; public LUID adapterId; public uint id; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint flags; public uint outputTechnology; public ushort edidManufactureId; public ushort edidProductCodeId; public uint connectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public uint value; public uint colorEncoding; public uint bitsPerColorChannel;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public uint value; public uint colorEncoding; public uint bitsPerColorChannel; public uint activeColorMode;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE { public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public uint value; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_SET_HDR_STATE { public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public uint value; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_SOURCE_DPI_SCALE_GET { public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public int minScaleRel; public int curScaleRel; public int maxScaleRel; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_SOURCE_DPI_SCALE_SET { public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public int scaleRel; }

        /// <summary>DEVMODEW (220 bytes), display branch of the unions.</summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public uint dmFields;
            public int dmPositionX, dmPositionY;
            public uint dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);
        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
            ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, IntPtr currentTopologyId);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME request);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME request);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO request);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 request);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DPI_SCALE_GET request);
        [DllImport("user32.dll")] private static extern int DisplayConfigSetDeviceInfo(ref DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE request);
        [DllImport("user32.dll")] private static extern int DisplayConfigSetDeviceInfo(ref DISPLAYCONFIG_SET_HDR_STATE request);
        [DllImport("user32.dll")] private static extern int DisplayConfigSetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DPI_SCALE_SET request);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettingsEx(string deviceName, int modeNum, ref DEVMODE devMode, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsEx(string deviceName, ref DEVMODE devMode, IntPtr hwnd, uint flags, IntPtr lParam);

        /// <summary>Struct sizes the Win32 API checks; a native test compares them with the documented sizes.</summary>
        public static IReadOnlyDictionary<string, int> NativeSizes => new Dictionary<string, int>
        {
            ["DISPLAYCONFIG_PATH_INFO"] = Marshal.SizeOf<DISPLAYCONFIG_PATH_INFO>(),
            ["DISPLAYCONFIG_MODE_INFO"] = Marshal.SizeOf<DISPLAYCONFIG_MODE_INFO>(),
            ["DISPLAYCONFIG_SOURCE_DEVICE_NAME"] = Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
            ["DISPLAYCONFIG_TARGET_DEVICE_NAME"] = Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
            ["DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO"] = Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>(),
            ["DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE"] = Marshal.SizeOf<DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE>(),
            ["DEVMODE"] = Marshal.SizeOf<DEVMODE>()
        };
    }
}
