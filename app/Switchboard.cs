// Switchboard (first called K10Tray): tray tool for a Keychron K10 HE running the custom "host status" firmware.
// - Switches mode when a configured game starts or exits. A mode sets the keyboard's HE profile
//   and the mouse's onboard profile slot together.
// - Shows the active mode and battery levels in the tray, and a brief overlay on a switch.
// - Warns when the battery is low.
// - The mouse is a Logitech one with the HID++ unified battery and onboard profiles features.
// - Also shows the battery of a SteelSeries Arctis Nova 7 Gen 2 headset (read-only).
// - And of AirPods, from their Bluetooth advertisements (read-only): each bud, the case, and which buds are in an ear.
// Build: build.cmd (uses the C# compiler that ships with Windows; no dependencies).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid guid; public int flags; public IntPtr reserved; }

    [StructLayout(LayoutKind.Sequential)]
    public struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort a, b, c, d, e, f, g, h, i, j;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct PROCESSENTRY32
    {
        public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID; public int pcPriClassBase; public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("hid.dll")] public static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] public static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] public static extern int HidP_GetCaps(IntPtr p, out HIDP_CAPS caps);
    [DllImport("setupapi.dll", CharSet = CharSet.Auto)] public static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int flags);
    [DllImport("setupapi.dll")] public static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int idx, ref SP_DEVICE_INTERFACE_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)] public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr devInfo);
    [DllImport("setupapi.dll")] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)] public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Auto)] public static extern bool Process32First(IntPtr snap, ref PROCESSENTRY32 pe);
    [DllImport("kernel32.dll", CharSet = CharSet.Auto)] public static extern bool Process32Next(IntPtr snap, ref PROCESSENTRY32 pe);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);

    public static List<string> HidPaths()
    {
        var list = new List<string>();
        Guid g; HidD_GetHidGuid(out g);
        IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
        var data = new SP_DEVICE_INTERFACE_DATA(); data.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
        for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref data); i++)
        {
            int need; SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out need, IntPtr.Zero);
            IntPtr buf = Marshal.AllocHGlobal(need);
            Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
            if (SetupDiGetDeviceInterfaceDetail(set, ref data, buf, need, out need, IntPtr.Zero))
                list.Add(Marshal.PtrToStringAuto(new IntPtr(buf.ToInt64() + 4)));
            Marshal.FreeHGlobal(buf);
        }
        SetupDiDestroyDeviceInfoList(set);
        return list;
    }

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    // Program names of processes that currently own a visible, titled window.
    public static List<string> WindowedExeNames()
    {
        var byPid = new Dictionary<uint, string>();
        IntPtr snap = CreateToolhelp32Snapshot(2, 0);
        if (snap != new IntPtr(-1))
        {
            var pe = new PROCESSENTRY32(); pe.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32));
            if (Process32First(snap, ref pe))
                do { byPid[pe.th32ProcessID] = pe.szExeFile; } while (Process32Next(snap, ref pe));
            CloseHandle(snap);
        }
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            if (IsWindowVisible(h) && GetWindowTextLength(h) > 0)
            {
                uint pid; GetWindowThreadProcessId(h, out pid);
                string n; if (byPid.TryGetValue(pid, out n)) names.Add(n);
            }
            return true;
        }, IntPtr.Zero);
        return new List<string>(names);
    }

    public static HashSet<string> RunningExeNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IntPtr snap = CreateToolhelp32Snapshot(2, 0);
        if (snap == new IntPtr(-1)) return names;
        var pe = new PROCESSENTRY32(); pe.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32));
        if (Process32First(snap, ref pe))
            do { names.Add(pe.szExeFile); } while (Process32Next(snap, ref pe));
        CloseHandle(snap);
        return names;
    }
}

// One open raw-HID interface (the 2.4 GHz receiver, or the keyboard itself on a cable).
class Link
{
    public string Path;
    public bool Dead;
    public bool IsCable;                      // the keyboard itself on USB, as opposed to the 2.4 GHz receiver
    public bool Hidpp;                        // a Logitech HID++ long-report interface: reports keep their id byte
    public byte Dev, Feat, ProfFeat;          // HID++ device index, battery and onboard-profiles feature indexes, once found (0 = not yet)
    public byte RateFeat; public bool RateExt; // report-rate feature index, and whether it is the extended one (0x8061, rates above 1000 Hz)
    public DateTime ProbeAt = DateTime.MinValue, LastStatus = DateTime.MinValue, LastVia = DateTime.MinValue;
    FileStream fs;
    int inLen, outLen;
    Action<Link, byte[]> onPacket;

    public static Link TryOpen(string path, Action<Link, byte[]> onPacket, bool hidpp = false, int usagePage = 0xFF60, int usage = 0x61)
    {
        var caps = new Native.HIDP_CAPS();
        using (SafeFileHandle h0 = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (h0.IsInvalid) return null;
            IntPtr pp; if (!Native.HidD_GetPreparsedData(h0, out pp)) return null;
            Native.HidP_GetCaps(pp, out caps); Native.HidD_FreePreparsedData(pp);
        }
        if (hidpp) { if (caps.UsagePage < 0xFF00 || caps.InputReportByteLength != 20 || caps.OutputReportByteLength != 20) return null; }
        else if (caps.UsagePage != usagePage || caps.Usage != usage || caps.InputReportByteLength < 33 || caps.OutputReportByteLength < 33) return null;
        SafeFileHandle h = Native.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        if (h.IsInvalid) return null;
        var l = new Link();
        l.Path = path; l.Hidpp = hidpp; l.IsCable = path.IndexOf("pid_d030", StringComparison.OrdinalIgnoreCase) < 0; l.inLen = caps.InputReportByteLength; l.outLen = caps.OutputReportByteLength; l.onPacket = onPacket;
        l.fs = new FileStream(h, FileAccess.ReadWrite, l.inLen, true);
        l.BeginRead();
        return l;
    }

    void BeginRead()
    {
        byte[] buf = new byte[inLen];
        try
        {
            fs.BeginRead(buf, 0, buf.Length, delegate(IAsyncResult ar)
            {
                try
                {
                    int n = fs.EndRead(ar);
                    if (n <= 1) { Dead = true; return; }
                    int skip = Hidpp ? 0 : 1;            // drop the report id (HID++ packets keep it)
                    byte[] pkt = new byte[n - skip];
                    Array.Copy(buf, skip, pkt, 0, n - skip);
                    onPacket(this, pkt);
                    BeginRead();
                }
                catch { Dead = true; }
            }, null);
        }
        catch { Dead = true; }
    }

    public void Send(params byte[] cmd)
    {
        if (Dead) return;
        byte[] o = new byte[outLen];
        Array.Copy(cmd, 0, o, Hidpp ? 0 : 1, cmd.Length);
        try { fs.Write(o, 0, o.Length); fs.Flush(); } catch { Dead = true; }
    }

    public void Close() { Dead = true; try { fs.Dispose(); } catch { } }
}

// SteelSeries Sonar's mixer, through the web interface that SteelSeries GG serves on this computer while it runs (its window need not
// be open). GG's address is in a file it writes when it starts; Sonar's own, which changes with every start, is asked from GG.
// Not for the interface thread: a call waits up to a second or two.
class Sonar
{
    public static readonly string[] Keys = { "master", "game", "chatRender", "chatCapture", "media", "aux" };
    public static readonly string[] Names = { "Master", "Game", "Chat", "Mic", "Media", "Aux", "Volume" };   // the last is not Sonar's: Windows' own volume, level 6 wherever levels are numbered
    string root;   // "http://127.0.0.1:port", null until found

    static string Http(string method, string url)
    {
        var rq = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
        rq.Method = method; rq.Timeout = 1500; rq.ReadWriteTimeout = 1500; rq.Proxy = null;
        if (method != "GET") rq.ContentLength = 0;
        if (url.StartsWith("https://127.0.0.1:")) rq.ServerCertificateValidationCallback = delegate { return true; };   // GG signs its own certificate
        using (var rs = rq.GetResponse()) using (var rd = new StreamReader(rs.GetResponseStream())) return rd.ReadToEnd();
    }

    bool Find()
    {
        root = null;
        try
        {
            string props = File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"SteelSeries\GG\coreProps.json"));
            var m = System.Text.RegularExpressions.Regex.Match(props, "\"ggEncryptedAddress\"\\s*:\\s*\"(127\\.0\\.0\\.1:\\d+)\"");
            if (!m.Success) return false;
            string apps = Http("GET", "https://" + m.Groups[1].Value + "/subApps");
            m = System.Text.RegularExpressions.Regex.Match(apps, "\"sonar\"\\s*:\\s*\\{.*?\"webServerAddress\"\\s*:\\s*\"(http://(?:127\\.0\\.0\\.1|localhost):\\d+)\"", System.Text.RegularExpressions.RegexOptions.Singleline);
            if (m.Success) root = m.Groups[1].Value;
        }
        catch { }
        return root != null;
    }

    // Asks Sonar, looking its address up again once if the one in hand no longer answers (GG was restarted). Null when it cannot be reached.
    string Call(string method, string path)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (root == null && !Find()) return null;
            try { return Http(method, root + path); } catch { root = null; }
        }
        return null;
    }

    // Each channel's level in percent (-1 = not given) and whether it is muted. False when Sonar cannot be reached.
    public bool Read(int[] pct, bool[] muted)
    {
        string json = Call("GET", "/volumeSettings/classic");
        if (json == null) return false;
        for (int i = 0; i < Keys.Length; i++)
        {
            var m = System.Text.RegularExpressions.Regex.Match(json, "\"" + (i == 0 ? "masters" : Keys[i]) + "\"\\s*:\\s*\\{.*?\"classic\"\\s*:\\s*\\{\\s*\"volume\"\\s*:\\s*([-0-9.eE]+)\\s*,\\s*\"muted\"\\s*:\\s*(true|false)", System.Text.RegularExpressions.RegexOptions.Singleline);
            double v;
            pct[i] = m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? (int)Math.Round(v * 100) : -1;
            muted[i] = m.Success && m.Groups[2].Value == "true";
        }
        return true;
    }

    public void SetVolume(int ch, int pct) { Call("PUT", "/volumeSettings/classic/" + Keys[ch] + "/Volume/" + (pct / 100.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)); }
    public void SetMuted(int ch, bool muted) { Call("PUT", "/volumeSettings/classic/" + Keys[ch] + "/Mute/" + (muted ? "true" : "false")); }
}

// Windows' sound output: the devices there are, which of them is the default one, and that one's volume.
static class AudioOut
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfig { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IDevices list);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice dev);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice dev);
        [PreserveSig] int RegisterEndpointNotificationCallback(IClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IClient client);
    }
    // What Windows calls when devices come, go or change, and when the default one changes.
    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropKey key);
    }
    // And when a device's volume or mute changes.
    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolumeCallback { [PreserveSig] int OnNotify(IntPtr data); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IDevice dev); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int access, out IStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStore { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetAt(int i, out PropKey k); [PreserveSig] int GetValue(ref PropKey k, out PropVariant v); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IVolumeCallback n);
        [PreserveSig] int UnregisterControlChangeNotify(IVolumeCallback n);
        [PreserveSig] int GetChannelCount(out int n);
        [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float v, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
        [PreserveSig] int SetChannelVolumeLevel(int ch, float db, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(int ch, float v, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(int ch, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(int ch, out float v);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
    // The interface Windows' own sound settings use to change the default device. The ten methods before the one wanted are never called.
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicy
    {
        [PreserveSig] int M0(); [PreserveSig] int M1(); [PreserveSig] int M2(); [PreserveSig] int M3(); [PreserveSig] int M4();
        [PreserveSig] int M5(); [PreserveSig] int M6(); [PreserveSig] int M7(); [PreserveSig] int M8(); [PreserveSig] int M9();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
    [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid Id; public int Pid; }
    [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort Vt, R1, R2, R3; public IntPtr P, P2; }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);

    static void Free(params object[] them) { foreach (object o in them) if (o != null) try { Marshal.ReleaseComObject(o); } catch { } }

    // A device's name as Windows lists it, such as "Speakers (Realtek(R) Audio)".
    static string Name(IDevice dev)
    {
        IStore store = null;
        try
        {
            if (dev.OpenPropertyStore(0, out store) != 0) return null;
            var key = new PropKey(); key.Id = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"); key.Pid = 14;   // the friendly name
            PropVariant v;
            if (store.GetValue(ref key, out v) != 0) return null;
            string name = v.Vt == 31 ? Marshal.PtrToStringUni(v.P) : null;
            PropVariantClear(ref v);
            return name;
        }
        finally { Free(store); }
    }

    // The default output device: its id and name. False when there is none or it cannot be read.
    public static bool Default(out string id, out string name)
    {
        id = name = null; object en = null; IDevice dev = null;
        try
        {
            en = new Enumerator();
            if (((IEnumerator)en).GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev.GetId(out id) != 0) return false;
            name = Name(dev);
            return name != null;
        }
        catch { return false; }
        finally { Free(dev, en); }
    }

    // The output devices that are plugged in and switched on: id and name.
    public static List<KeyValuePair<string, string>> Devices()
    {
        var list = new List<KeyValuePair<string, string>>(); object en = null; IDevices all = null;
        try
        {
            en = new Enumerator(); int n;
            if (((IEnumerator)en).EnumAudioEndpoints(0, 1, out all) != 0 || all.GetCount(out n) != 0) return list;
            for (int i = 0; i < n; i++)
            {
                IDevice dev = null;
                try { string id, name; if (all.Item(i, out dev) == 0 && dev.GetId(out id) == 0 && (name = Name(dev)) != null) list.Add(new KeyValuePair<string, string>(id, name)); }
                finally { Free(dev); }
            }
        }
        catch { }
        finally { Free(all, en); }
        return list;
    }

    // Makes a device the default one for sound in general (not for calls, which Windows keeps apart).
    public static bool SetDefault(string id)
    {
        object pc = null;
        try { pc = new PolicyConfig(); var p = (IPolicy)pc; int a = p.SetDefaultEndpoint(id, 0), b = p.SetDefaultEndpoint(id, 1); return a == 0 && b == 0; }
        catch { return false; }
        finally { Free(pc); }
    }

    // Calls onChange (on a thread of Windows' own) when the output devices or the default one change (true), and when the default
    // one's volume or mute does (false). After a change of device, HookVolume moves the volume watch to the new default one.
    class Client : IClient, IVolumeCallback
    {
        public int OnDeviceStateChanged(string id, int state) { Tell(true); return 0; }
        public int OnDeviceAdded(string id) { Tell(true); return 0; }
        public int OnDeviceRemoved(string id) { Tell(true); return 0; }
        public int OnDefaultDeviceChanged(int flow, int role, string id) { if (flow == 0) Tell(true); return 0; }
        public int OnPropertyValueChanged(string id, PropKey key) { return 0; }
        public int OnNotify(IntPtr data) { Tell(false); return 0; }
    }
    static Action<bool> changed; static Client client; static object watchEnum; static IVolume watched;
    static void Tell(bool device) { Action<bool> c = changed; if (c != null) try { c(device); } catch { } }
    public static bool Watch(Action<bool> onChange)
    {
        try
        {
            var c = new Client(); object en = new Enumerator();
            if (((IEnumerator)en).RegisterEndpointNotificationCallback(c) != 0) return false;
            changed = onChange; client = c; watchEnum = en;
        }
        catch { return false; }
        HookVolume();
        return true;
    }
    public static void HookVolume()
    {
        if (client == null) return;
        try { if (watched != null) { watched.UnregisterControlChangeNotify(client); Marshal.ReleaseComObject(watched); } } catch { }
        watched = null;
        IDevice dev = null;
        try
        {
            Guid iid = typeof(IVolume).GUID; object vol;
            if (((IEnumerator)watchEnum).GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev.Activate(ref iid, 23, IntPtr.Zero, out vol) != 0) return;
            watched = (IVolume)vol; watched.RegisterControlChangeNotify(client);
        }
        catch { }
        finally { Free(dev); }
    }

    delegate bool Use(IVolume v);
    static bool WithVolume(Use use)
    {
        object en = null, vol = null; IDevice dev = null;
        try
        {
            en = new Enumerator(); Guid iid = typeof(IVolume).GUID;
            if (((IEnumerator)en).GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev.Activate(ref iid, 23, IntPtr.Zero, out vol) != 0) return false;
            return use((IVolume)vol);
        }
        catch { return false; }
        finally { Free(vol, dev, en); }
    }

    // The default device's volume in percent and whether it is muted.
    public static bool GetVolume(out int pct, out bool muted)
    {
        int p = -1; bool m = false;
        bool ok = WithVolume(delegate(IVolume v) { float f; if (v.GetMasterVolumeLevelScalar(out f) != 0 || v.GetMute(out m) != 0) return false; p = (int)Math.Round(f * 100); return true; });
        pct = ok ? p : -1; muted = ok && m;
        return ok;
    }
    public static void SetVolume(int pct) { WithVolume(delegate(IVolume v) { Guid none = Guid.Empty; return v.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(100, pct)) / 100f, ref none) == 0; }); }
    public static void SetMuted(bool muted) { WithVolume(delegate(IVolume v) { Guid none = Guid.Empty; return v.SetMute(muted, ref none) == 0; }); }
}

// A named set of settings switched together: keyboard HE profile 1-3 and mouse onboard slot 1-5 (0 = leave that device alone),
// and the keyboard backlight: -1 = leave it alone, 0 = off, 1-100 = on at that brightness in percent.
// Output: the output device to make Windows' default one, by its name in Windows; "" = leave it as it is.
class Mode { public string Name; public int Kb, Mouse, Light = -1; public string Output = ""; }

class Config
{
    public int DefaultMode = -1;                         // index into Modes; -1 = leave the devices alone when no game runs
    public double OverlaySeconds = 2.5;
    public string OverlayPosition = "bottom-right";      // corner of the screen for the on-screen note
    public double KeepAwakeMinutes = 20;                 // 0 = off
    public bool ChargedNotice = true;
    public int ChargedLevel = 100;                       // percent at which a charging device counts as charged
    public double CableReminderHours = 1;                // remind once when a charged device is still on the cable this long after; 0 = never
    public double ChargePulseSeconds = 3;               // 0 = a steady charging cap
    public int WinLockMask = 0;                          // bit n = lock the Windows key while keyboard profile n+1 is active
    // The status widget: a small always-on-top pane. Shown or hidden from the tray panel; the rest is on the Settings page.
    public bool Widget, WidgetMode = true, WidgetHideInGames;
    public bool NoteGg = true, NoteGhub = true;          // say when SteelSeries GG is not running, and when Logitech G HUB is
    public bool WidgetOnTop = true;                      // it stays above other windows
    public bool WidgetLock, WidgetSnap = true;           // lock: it cannot be dragged; snap: a drag catches on screen and window edges
    public string WidgetLayout = "card";                 // "card" (a row per device) or "rings" (a ring tile per device)
    public bool AirPodsOutput;                           // make the AirPods Windows' output device when they connect
    public bool AirPodsPause;                            // pause what is playing when a bud is taken out, and resume when it is back
    public int WidgetDevices = 7;                        // bit 0 keyboard, 1 mouse, 2 headset
    public int WidgetDetails = 7;                        // bit 0 profile or slot, 1 state, 2 time left
    public int WidgetOpacity = 100;                      // percent, 30-100
    public int WidgetAudio = 141;                        // bit 0 the headset's ChatMix dial, then Sonar's channels: 1 master, 2 game, 3 chat, 4 mic, 5 media, 6 aux; bit 7 the output device, 8 Windows' volume; 9 which of the AirPods' buds are in an ear
    // The order of the widget's rows: devices (0 keyboard, 1 mouse, 2 headset) and audio (bits of WidgetAudio, the output device's apart,
    // which is always in the heading). Whatever is switched on and not listed follows in the usual order.
    public List<int> WidgetDeviceOrder = new List<int>(), WidgetAudioOrder = new List<int>();
    // The audio to show while a given output device is in use, for the devices given a list of their own: the device's name in Windows,
    // then which bits of WidgetAudio are on (the output device's bit apart) and their order. Every other device gets WidgetAudio.
    public Dictionary<string, KeyValuePair<int, List<int>>> AudioBy = new Dictionary<string, KeyValuePair<int, List<int>>>(DeviceNames);
    public int AudioMaskFor(string device) { KeyValuePair<int, List<int>> own; return device != null && AudioBy.TryGetValue(device, out own) ? own.Key : WidgetAudio; }
    public List<int> AudioOrderFor(string device)
    {
        KeyValuePair<int, List<int>> own;
        return device != null && AudioBy.TryGetValue(device, out own) ? Ordered(own.Value, own.Key, new int[] { 0, 8, 1, 2, 3, 4, 5, 6, 9 }) : AudioOrder();
    }
    // "chatmix, game, chat" as the bits that are on and their order (the output device's bit is not part of the order).
    public static int ParseAudio(string val, List<int> order)
    {
        int mask = 0;
        foreach (string part in val.ToLowerInvariant().Split(',')) { int at = Array.IndexOf(WidgetAudioNames, part.Trim()); if (at >= 0) { mask |= 1 << at; if (at != 7 && !order.Contains(at)) order.Add(at); } }
        return mask;
    }
    static List<int> Ordered(List<int> order, int mask, int[] usual)
    {
        var list = new List<int>();
        foreach (int i in order) if ((mask >> i & 1) != 0 && !list.Contains(i)) list.Add(i);
        foreach (int i in usual) if ((mask >> i & 1) != 0 && !list.Contains(i)) list.Add(i);
        return list;
    }
    public List<int> DeviceOrder() { return Ordered(WidgetDeviceOrder, WidgetDevices, new int[] { 0, 1, 2 }); }
    public List<int> AudioOrder() { return Ordered(WidgetAudioOrder, WidgetAudio, new int[] { 0, 8, 1, 2, 3, 4, 5, 6, 9 }); }
    // Whether any of Sonar's levels is shown for any output device: if so, it is worth saying when GG is not running.
    public bool UsesSonar() { int all = WidgetAudio; foreach (KeyValuePair<int, List<int>> own in AudioBy.Values) all |= own.Key; return (all & 0x7E) != 0; }
    public Config Copy() { return (Config)MemberwiseClone(); }   // shallow: for trying settings out, with its lists replaced, not changed
    // The order to list output devices in (Windows' own order changes): their names in Windows. Devices not named come after, as Windows has them.
    public List<string> OutputOrder = new List<string>();
    public List<string> OutputHidden = new List<string>();   // output devices left out of the lists to choose from, by their names in Windows
    public bool IsHidden(string device) { return OutputHidden.Exists(delegate(string h) { return SameOut(h, device); }); }
    // An output device's name as it is written in the settings file, where ; and = separate things: those two are replaced. Names are
    // compared in that form, so that a device whose name has one of them is still found by what was saved for it.
    public static string CleanName(string name) { return name.Replace(";", ",").Replace("=", "-"); }
    public static bool SameOut(string a, string b) { return string.Equals(CleanName(a), CleanName(b), StringComparison.OrdinalIgnoreCase); }
    public class NameComparer : IEqualityComparer<string>
    {
        public bool Equals(string a, string b) { return SameOut(a, b); }
        public int GetHashCode(string s) { return CleanName(s).ToUpperInvariant().GetHashCode(); }
    }
    public static readonly NameComparer DeviceNames = new NameComparer();
    // The saved order brought up to date with the devices on screen, in the order they were put there. Those devices share out the places
    // they had between them, so a device that is not there just now (its program closed, or unplugged) keeps its place among the others
    // instead of dropping to the end. Devices that had no place yet follow.
    public static List<string> MergeOrder(List<string> saved, List<string> shown)
    {
        var result = new List<string>(); int next = 0;
        foreach (string s in saved)
        {
            if (shown.Exists(delegate(string q) { return SameOut(q, s); })) { if (next < shown.Count) result.Add(CleanName(shown[next++])); }
            else if (!result.Exists(delegate(string r) { return SameOut(r, s); })) result.Add(s);
        }
        while (next < shown.Count) result.Add(CleanName(shown[next++]));
        return result;
    }
    public void SortOutputs(List<KeyValuePair<string, string>> devices)   // id and name
    {
        var sorted = new List<KeyValuePair<string, string>>();
        foreach (string name in OutputOrder) foreach (KeyValuePair<string, string> d in devices) if (SameOut(d.Value, name) && !sorted.Contains(d)) sorted.Add(d);
        foreach (KeyValuePair<string, string> d in devices) if (!sorted.Contains(d)) sorted.Add(d);
        devices.Clear(); devices.AddRange(sorted);
    }
    public List<KeyValuePair<string, string>> OutputNames = new List<KeyValuePair<string, string>>();   // an output device's name in Windows, and what to call it instead
    public int WidgetX = int.MinValue, WidgetY;          // where it was last dragged to; MinValue = not placed yet
    public List<Mode> Modes = new List<Mode>();
    public string[] KbNames = new string[] { "Profile 1", "Profile 2", "Profile 3" };   // the keyboard's own profiles, as named in Keychron Launcher
    public List<int> LowBattery = new List<int>();
    public List<KeyValuePair<string, int>> Games = new List<KeyValuePair<string, int>>();   // program name, mode number (1 = first mode)
    // Games whose mode name matches no mode (a typo, or a mode renamed by hand). Kept and written back, so the line is not lost; they switch nothing.
    public List<KeyValuePair<string, string>> LostGames = new List<KeyValuePair<string, string>>();

    public static readonly string[] WidgetDeviceNames = { "keyboard", "mouse", "headset" }, WidgetDetailNames = { "profile", "state", "time left" };
    public static readonly string[] WidgetAudioNames = { "chatmix", "master", "game", "chat", "mic", "media", "aux", "output", "volume", "airpods in ear" };
    public static int AudioBit(int level) { return level < 6 ? level + 1 : 8; }   // the bit of WidgetAudio for a level: Sonar's six, then Windows' volume
    // A bit mask as the names it stands for, as written in the settings file.
    // Whether two output device names are the same device's: a name in a mode's line has lost any comma or equals sign.
    public static bool SameDevice(string a, string b)
    {
        return string.Equals(a.Replace(",", " ").Replace("=", " "), b.Replace(",", " ").Replace("=", " "), StringComparison.OrdinalIgnoreCase);
    }
    public static string ShortOutput(string name)
    {
        int cut = name.IndexOf(" (");
        if (cut > 0) name = name.Substring(0, cut);
        return name.StartsWith("SteelSeries Sonar - ") ? "Sonar " + name.Substring(20) : name;
    }
    public static string MaskText(int mask, string[] names)
    {
        var on = new List<string>();
        for (int i = 0; i < names.Length; i++) if ((mask >> i & 1) != 0) on.Add(names[i]);
        return string.Join(", ", on.ToArray());
    }

    // By name, or by number (1 = the first mode listed). -1 if there is no such mode.
    public int ModeIndex(string s)
    {
        int at = Modes.FindIndex(delegate(Mode m) { return string.Equals(m.Name, s, StringComparison.OrdinalIgnoreCase); });
        int n;
        if (at < 0 && int.TryParse(s, out n) && n >= 1 && n <= Modes.Count) at = n - 1;
        return at;
    }

    // The first mode that uses this keyboard profile (1-3), or -1.
    public int ModeForKeyboard(int kb) { return Modes.FindIndex(delegate(Mode m) { return m.Kb == kb; }); }

    // Name of keyboard profile 1-3.
    public string KbName(int kb) { return kb >= 1 && kb <= 3 ? KbNames[kb - 1] : "Profile " + kb; }

    public const string Template =
@"# Switchboard settings. After editing by hand, choose 'Reload from file' on the Settings page.

# Mode to return to when no listed game is running: a name from [modes] below.
# Leave empty to leave the keyboard and mouse as they are.
default = Desktop

# Battery percentages that trigger a low-battery notification (while not charging).
low_battery = 20, 10

# How long the on-screen note stays visible after a mode switch, in seconds. 0 turns it off (battery notes still show).
overlay_seconds = 2.5

# Where on the screen notes appear: top-left, top-center, top-right, bottom-left, bottom-center or bottom-right.
overlay_position = bottom-right

# While a listed game is running, stop the keyboard from going to sleep by sending it
# a small message this often, in minutes (it sleeps after the Auto-Sleep Timeout set in Keychron Launcher). 0 turns this off.
keep_awake_minutes = 20

# Notify when a charging keyboard, mouse or headset is charged (on or off).
charged_notice = on

# The battery percentage that counts as charged, for unplugging early to spare the battery (for example 90).
# At 100 the keyboard and mouse notify when they report that charging has finished.
# The keyboard's reading is approximate while charging, and it has none in cable mode, where it notifies when charging finishes.
charged_level = 100

# Remind once when a device is still on the cable this many hours after it was charged (to charged_level, or full):
# a battery that sits full for long wears faster. 0 turns this off.
cable_reminder_hours = 1

# The white cap on a charging battery's gauge fades in and out; one full cycle takes this many seconds. 0 keeps it steady.
charge_pulse_seconds = 3

# AirPods connected to this PC: pause what is playing when a bud is taken out of the ear, and resume when it is put back (on or off).
# Only while Windows is playing through the AirPods.
airpods_auto_pause = off
# And make them Windows' output device when they connect to this PC (on or off). A mode that sets an output device still does so afterwards.
airpods_auto_output = off

# Keyboard profiles (1, 2, 3) on which the Windows key is disabled, separated by commas. Leave empty for none.
# Also on the Settings page. Needs custom firmware v5 or later.
win_lock =

# The status widget: a small always-on-top pane with the mode and each device's battery. Show or hide it from the tray panel.
widget = off
# Its layout: card (a row per device) or rings (a ring per device).
widget_layout = card
# Show the mode line (on or off), and which devices, in the order to show them: keyboard, mouse, headset.
widget_mode = on
widget_devices = keyboard, mouse, headset
# What follows each device: profile (keyboard profile or mouse slot), state (charging, asleep and so on), time left.
widget_details = profile, state, time left
# Audio shown beside the devices, in the order to show it: chatmix (the headset's ChatMix dial), output (Windows' default output device; click it to change it),
# volume (Windows' volume), and SteelSeries Sonar's levels master, game, chat, mic, media, aux (those need SteelSeries GG running). Click a level in the widget, then turn the mouse wheel, to change it.
widget_audio = chatmix, game, chat, output
# Another choice of audio while a given output device is in use, by the device's name in Windows: name -> chatmix, game; name -> volume; ...
# (none for nothing at all). Devices not named here get widget_audio.
widget_audio_by_device =
# What to call output devices, in place of their names in Windows: name in Windows -> name here; ... (no = sign in either)
output_names =
# The order to list output devices in, by their names in Windows: name; name; ...
output_order =
# Output devices to leave out of the widget's menu, by their names in Windows: name; name; ...
output_hidden =
# How solid it is, in percent (30-100), and whether it hides while a listed game is running (on or off).
widget_opacity = 100
widget_hide_in_games = off
# Lock it where it is, so that it cannot be dragged (on or off), and catch on the edges of the screen and of other windows while dragging (on or off).
widget_lock = off
widget_snap = on
# Keep it above other windows (on or off).
widget_on_top = on

# Reminders (on or off): say in the widget and the tray panel when SteelSeries GG is not running (Sonar's levels need it), and when
# Logitech G HUB is running (the mouse does not switch slots while it is).
note_gg = on
note_ghub = on

# Names of the keyboard's three profiles, as shown in the tray. Use the names from Keychron Launcher.
name1 = Profile 1
name2 = Profile 2
name3 = Profile 3

[modes]
# One line per mode:  name = keyboard <profile 1-3>, mouse <onboard slot 1-5>, light <off, or brightness 20-100>, output <output device's name in Windows>
# A mode sets these together. Leave one out to leave it alone. The light needs custom firmware v6 or later.
# The mouse slots are profiles stored on the mouse itself (set up in G HUB under Settings, Onboard Mode);
# G HUB must not be running in software mode.
# Switching the keyboard profile with its Fn keys selects the first mode listed that uses that profile.
Desktop = keyboard 1
Gaming = keyboard 2
Gamepad = keyboard 3

[games]
# One line per game:  program name = mode name
# The program name is what Task Manager shows on its Details tab.
# If several listed games are running, the one listed first wins.
# example.exe = Gaming
";

    // Rewrites the [games] section with the current list, keeping everything else (comments included).
    public void SaveGames(string path)
    {
        var gameLines = new List<string>();
        foreach (KeyValuePair<string, int> g in Games) gameLines.Add(g.Key + " = " + Modes[g.Value - 1].Name);
        foreach (KeyValuePair<string, string> g in LostGames) gameLines.Add(g.Key + " = " + g.Value);
        SaveSection(path, "games", gameLines);
    }

    // Rewrites the [modes] section with the current list, keeping everything else (comments included).
    public void SaveModes(string path)
    {
        var modeLines = new List<string>();
        foreach (Mode m in Modes)
        {
            var parts = new List<string>();
            if (m.Kb > 0) parts.Add("keyboard " + m.Kb);
            if (m.Mouse > 0) parts.Add("mouse " + m.Mouse);
            if (m.Light >= 0) parts.Add(m.Light == 0 ? "light off" : "light " + m.Light);
            if (m.Output.Length > 0) parts.Add("output " + m.Output.Replace(",", " ").Replace("=", " "));
            modeLines.Add(m.Name + " = " + string.Join(", ", parts.ToArray()));
        }
        SaveSection(path, "modes", modeLines);
    }

    // Replaces the entry lines of one [section] with entries, keeping its comments and the rest of the file. Adds the section if missing.
    static void SaveSection(string path, string name, List<string> entries)
    {
        var lines = new List<string>(File.Exists(path) ? File.ReadAllLines(path) : Template.Replace("\r", "").Split('\n'));
        var kept = new List<string>();
        bool inSection = false, sawSection = false;
        int insertAt = -1;
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.StartsWith("["))
            {
                if (inSection && insertAt < 0) insertAt = kept.Count;
                inSection = line.ToLowerInvariant().StartsWith("[" + name);
                if (inSection) sawSection = true;
            }
            else if (inSection && line.Length > 0 && line[0] != '#' && line[0] != ';') continue;   // old entry line
            kept.Add(raw);
        }
        if (!sawSection) { kept.Add(""); kept.Add("[" + name + "]"); }
        if (insertAt < 0)
        {
            insertAt = kept.Count;
            while (insertAt > 0 && kept[insertAt - 1].Trim().Length == 0) insertAt--;   // before trailing blank lines
        }
        else while (insertAt > 0 && kept[insertAt - 1].Trim().Length == 0) insertAt--;   // keep the blank line before the next section
        kept.InsertRange(insertAt, entries);
        File.WriteAllLines(path, kept.ToArray());
    }

    // Replaces the value of one "key = value" line in the settings part of the file, or adds it before the first section.
    public static void SaveSetting(string path, string key, string value)
    {
        var lines = new List<string>(File.ReadAllLines(path));
        int section = lines.FindIndex(delegate(string l) { return l.Trim().StartsWith("["); });
        if (section < 0) section = lines.Count;
        string text = key + " = " + value;
        for (int i = 0; i < section; i++)
        {
            string line = lines[i].Trim();
            int eq = line.IndexOf('=');
            if (eq > 0 && line[0] != '#' && line[0] != ';' && string.Equals(line.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = text;
                File.WriteAllLines(path, lines.ToArray());
                return;
            }
        }
        lines.Insert(section, text);
        lines.Insert(section + 1, "");
        File.WriteAllLines(path, lines.ToArray());
    }

    public static Config Load(string path)
    {
        var c = new Config();
        if (!File.Exists(path)) File.WriteAllText(path, Template);
        int section = 0;   // 0 = settings, 1 = [modes], 2 = [games], 3 = unknown
        string defaultName = "";
        var gameLines = new List<KeyValuePair<string, string>>();   // resolved at the end: [games] and default refer to modes by name
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
            if (line[0] == '[') { string sec = line.ToLowerInvariant(); section = sec.StartsWith("[games") ? 2 : sec.StartsWith("[modes") ? 1 : 3; continue; }
            int eq = line.LastIndexOf('=');
            if (eq <= 0) continue;
            string key = line.Substring(0, eq).Trim(), val = line.Substring(eq + 1).Trim();
            int n; double d;
            if (section == 2) { gameLines.Add(new KeyValuePair<string, string>(key, val)); continue; }
            if (section == 1)
            {
                var m = new Mode(); m.Name = key;
                foreach (string part in val.Split(','))
                {
                    string t = part.Trim().ToLowerInvariant();
                    if (t.StartsWith("output ")) m.Output = part.Trim().Substring(7).Trim();   // a name: kept as written
                    else if (t.StartsWith("keyboard") && int.TryParse(t.Substring(8).Trim(), out n) && n >= 1 && n <= 3) m.Kb = n;
                    else if (t.StartsWith("mouse") && int.TryParse(t.Substring(5).Trim(), out n) && n >= 1 && n <= 5) m.Mouse = n;
                    else if (t.StartsWith("light") && t.Substring(5).Trim() == "off") m.Light = 0;
                    else if (t.StartsWith("light") && int.TryParse(t.Substring(5).Trim(), out n) && n >= 1 && n <= 100) m.Light = n;
                }
                if (c.Modes.Count < 9 && c.ModeIndex(key) < 0) c.Modes.Add(m);   // the tray icon shows the mode number as one digit
                continue;
            }
            if (section != 0) continue;
            switch (key.ToLowerInvariant())
            {
                case "default": defaultName = val; break;
                case "keep_awake_minutes": if (double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) && d >= 0) c.KeepAwakeMinutes = d; break;
                case "win_lock":
                    foreach (string part in val.Split(',')) if (int.TryParse(part.Trim(), out n) && n >= 1 && n <= 3) c.WinLockMask |= 1 << (n - 1);
                    break;
                case "charged_notice": c.ChargedNotice = val.ToLowerInvariant() != "off" && val != "0"; break;
                case "charged_level": if (int.TryParse(val, out n) && n >= 1 && n <= 100) c.ChargedLevel = n; break;
                case "cable_reminder_hours": if (double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) && d >= 0) c.CableReminderHours = d; break;
                case "charge_pulse_seconds": if (double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) && d >= 0) c.ChargePulseSeconds = d; break;
                case "overlay_position": { string pos = val.ToLowerInvariant(); if (Array.IndexOf(new string[] { "top-left", "top-center", "top-right", "bottom-left", "bottom-center", "bottom-right" }, pos) >= 0) c.OverlayPosition = pos; break; }
                case "overlay_seconds": if (double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) c.OverlaySeconds = d; break;
                case "low_battery":
                    foreach (string part in val.Split(',')) if (int.TryParse(part.Trim(), out n) && n > 0 && n < 100) c.LowBattery.Add(n);
                    c.LowBattery.Sort(); c.LowBattery.Reverse();
                    break;
                case "widget": c.Widget = val.ToLowerInvariant() == "on"; break;
                case "widget_layout": c.WidgetLayout = val.ToLowerInvariant() == "rings" ? "rings" : "card"; break;
                case "widget_mode": c.WidgetMode = val.ToLowerInvariant() != "off"; break;
                case "airpods_auto_output": c.AirPodsOutput = val.ToLowerInvariant() == "on"; break;
                case "airpods_auto_pause": c.AirPodsPause = val.ToLowerInvariant() == "on"; break;
                case "widget_hide_in_games": c.WidgetHideInGames = val.ToLowerInvariant() == "on"; break;
                case "note_gg": c.NoteGg = val.ToLowerInvariant() != "off"; break;
                case "note_ghub": c.NoteGhub = val.ToLowerInvariant() != "off"; break;
                case "widget_on_top": c.WidgetOnTop = val.ToLowerInvariant() != "off"; break;
                case "widget_lock": c.WidgetLock = val.ToLowerInvariant() == "on"; break;
                case "widget_snap": c.WidgetSnap = val.ToLowerInvariant() != "off"; break;
                case "widget_opacity": if (int.TryParse(val, out n)) c.WidgetOpacity = Math.Max(30, Math.Min(100, n)); break;
                case "widget_devices":
                    c.WidgetDevices = 0; c.WidgetDeviceOrder.Clear();
                    foreach (string part in val.ToLowerInvariant().Split(',')) { int at = Array.IndexOf(WidgetDeviceNames, part.Trim()); if (at >= 0) { c.WidgetDevices |= 1 << at; c.WidgetDeviceOrder.Add(at); } }
                    break;
                case "widget_details":
                    c.WidgetDetails = 0;
                    foreach (string part in val.ToLowerInvariant().Split(',')) { int at = Array.IndexOf(WidgetDetailNames, part.Trim()); if (at >= 0) c.WidgetDetails |= 1 << at; }
                    break;
                case "widget_audio":
                    c.WidgetAudio = 0; c.WidgetAudioOrder.Clear();
                    foreach (string part in val.ToLowerInvariant().Split(',')) { int at = Array.IndexOf(WidgetAudioNames, part.Trim()); if (at >= 0) { c.WidgetAudio |= 1 << at; if (at != 7) c.WidgetAudioOrder.Add(at); } }
                    break;
                case "widget_audio_by_device":
                    c.AudioBy.Clear();
                    foreach (string part in val.Split(';'))
                    {
                        int arrow = part.LastIndexOf("->"); if (arrow <= 0 || part.Substring(0, arrow).Trim().Length == 0) continue;
                        var order = new List<int>(); int mask = ParseAudio(part.Substring(arrow + 2), order) & ~128;
                        c.AudioBy[part.Substring(0, arrow).Trim()] = new KeyValuePair<int, List<int>>(mask, order);
                    }
                    break;
                case "output_order": c.OutputOrder.Clear(); foreach (string part in val.Split(';')) if (part.Trim().Length > 0) c.OutputOrder.Add(part.Trim()); break;
                case "output_hidden": c.OutputHidden.Clear(); foreach (string part in val.Split(';')) if (part.Trim().Length > 0) c.OutputHidden.Add(part.Trim()); break;
                case "output_names":
                    c.OutputNames.Clear();
                    foreach (string part in val.Split(';')) { int cut = part.LastIndexOf("->"); if (cut > 0 && part.Substring(0, cut).Trim().Length > 0 && part.Substring(cut + 2).Trim().Length > 0) c.OutputNames.Add(new KeyValuePair<string, string>(part.Substring(0, cut).Trim(), part.Substring(cut + 2).Trim())); }
                    break;
                case "widget_pos": { string[] xy = val.Split(','); int y; if (xy.Length == 2 && int.TryParse(xy[0].Trim(), out n) && int.TryParse(xy[1].Trim(), out y)) { c.WidgetX = n; c.WidgetY = y; } break; }
                case "name1": if (val.Length > 0) c.KbNames[0] = val; break;
                case "name2": if (val.Length > 0) c.KbNames[1] = val; break;
                case "name3": if (val.Length > 0) c.KbNames[2] = val; break;
            }
        }
        // A settings file from before modes existed: one mode per keyboard profile, referred to by number.
        if (c.Modes.Count == 0)
            for (int i = 1; i <= 3; i++) { var m = new Mode(); m.Name = c.KbNames[i - 1]; m.Kb = i; c.Modes.Add(m); }
        c.DefaultMode = c.ModeIndex(defaultName);
        foreach (KeyValuePair<string, string> g in gameLines)
        {
            int at = c.ModeIndex(g.Value);
            if (at >= 0) c.Games.Add(new KeyValuePair<string, int>(g.Key, at + 1)); else c.LostGames.Add(g);
        }
        return c;
    }
}

// One on-screen note: a title, an optional reason after it, an optional second line, and an optional battery bar at the right.
class Note
{
    public string Title = "", Reason = "", Detail = "";
    public int Percent = -1;        // 0-100 draws a battery bar and the figure
    public bool Problem;            // title in red
    public bool IsMode;             // a mode switch: a newer one replaces it at once, where other notes wait their turn
    public double Seconds = 6;
}

// Click-through, never-focused notes at an edge of the screen: mode switches, low and charged batteries, and problems.
// They are the app's only notifications, so one that arrives while another is showing waits its turn (a mode switch replaces a mode switch).
class Overlay : Form
{
    const double FadeIn = 0.15, FadeOut = 0.4, Full = 0.94;
    static readonly Font TitleFont = new Font("Segoe UI Semibold", 11.5f);
    Note note = new Note();
    List<Note> waiting = new List<Note>();
    System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    DateTime shownAt, hideAt;
    public string Corner = "bottom-right";   // top-left, top-center, top-right, bottom-left, bottom-center or bottom-right

    public Overlay()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(24, 24, 28); DoubleBuffered = true;
        timer.Interval = 30;
        timer.Tick += delegate
        {
            double left = (hideAt - DateTime.Now).TotalSeconds, shown = (DateTime.Now - shownAt).TotalSeconds;
            if (left <= 0)
            {
                if (waiting.Count > 0) { Note next = waiting[0]; waiting.RemoveAt(0); Present(next); }
                else { timer.Stop(); Hide(); }
            }
            else Opacity = Full * Math.Min(1, Math.Min(shown / FadeIn, left / FadeOut));
        };
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x20 | 0x08000000 | 0x80 | 0x8; return cp; }  // layered, transparent, noactivate, toolwindow, topmost
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.RoundCorners(this); }

    public void Post(Note n)
    {
        if (n.Seconds <= 0) return;
        bool busy = Visible && hideAt > DateTime.Now;
        if (busy && !(note.IsMode && n.IsMode))
        {
            if (n.IsMode) waiting.RemoveAll(delegate(Note w) { return w.IsMode; });   // only the latest switch is worth showing
            waiting.Add(n);
            return;
        }
        Present(n);
    }

    void Present(Note n)
    {
        note = n;
        // Only as large as the text needs.
        Size title = TextRenderer.MeasureText(n.Title, TitleFont), reason = n.Reason.Length > 0 ? TextRenderer.MeasureText("  ·  " + n.Reason, Ui.F9) : Size.Empty;
        Size detail = n.Detail.Length > 0 ? TextRenderer.MeasureText(n.Detail, Ui.F9) : Size.Empty;
        int text = Math.Max(title.Width + reason.Width, detail.Width);
        Size = new Size(16 + text + (n.Percent >= 0 ? 18 + 44 + 8 + 34 : 0) + 16, n.Detail.Length > 0 ? 58 : 42);
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        int x = Corner.EndsWith("left") ? wa.Left + 16 : Corner.EndsWith("center") ? wa.Left + (wa.Width - Width) / 2 : wa.Right - Width - 16;
        int y = Corner.StartsWith("top") ? wa.Top + 44 : wa.Bottom - Height - 16;   // at the top, clear of a maximised window's title-bar buttons
        Location = new Point(x, y);
        shownAt = DateTime.Now; hideAt = shownAt.AddSeconds(n.Seconds);
        Opacity = 0;
        if (!Visible) Show();
        Invalidate(); timer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        bool two = note.Detail.Length > 0;
        Size title = Ui.Measure(g, note.Title, TitleFont);
        int ty = two ? 9 : (Height - title.Height) / 2;
        Ui.Text(g, note.Title, TitleFont, note.Problem ? Color.FromArgb(244, 130, 122) : Color.White, 16, ty);
        if (note.Reason.Length > 0) Ui.Text(g, "  ·  " + note.Reason, Ui.F9, Ui.Dim, 16 + title.Width, ty + title.Height - Ui.Measure(g, "x", Ui.F9).Height - 1);
        if (two) Ui.Text(g, note.Detail, Ui.F9, Ui.Dim, 16, ty + title.Height + 2);
        if (note.Percent < 0) return;
        // The same slim bar as the tray panel, in the level's colour.
        string pct = note.Percent + "%";
        Size ps = Ui.Measure(g, pct, Ui.F9);
        Color level = Hub.LevelColor(note.Percent, false);
        int right = Width - 16, mid = Height / 2;
        Ui.Text(g, pct, Ui.F9, note.Percent <= 20 ? level : Color.FromArgb(225, 225, 230), right - ps.Width, mid - ps.Height / 2);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var bar = new Rectangle(right - 42 - 44, mid - 2, 44, 4);
        using (GraphicsPath gp = Ui.RoundRect(bar, 2)) using (var track = new SolidBrush(Color.FromArgb(52, 54, 63))) g.FillPath(track, gp);
        using (GraphicsPath gp = Ui.RoundRect(new Rectangle(bar.X, bar.Y, Math.Max(4, bar.Width * note.Percent / 100), bar.Height), 2)) using (var fill = new SolidBrush(level)) g.FillPath(fill, gp);
    }
}

// Menus in the overlay's colours: set once as ToolStripManager.Renderer, so the tray menu, its submenus and the settings window's pop-up all use it.
class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    internal static readonly Color Bg = Color.FromArgb(24, 24, 28), HoverBg = Color.FromArgb(56, 58, 68), Edge = Color.FromArgb(64, 66, 76),
        Dim = Color.FromArgb(150, 150, 160);

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    class Colors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Bg; } }
        public override Color ImageMarginGradientBegin { get { return Bg; } }
        public override Color ImageMarginGradientMiddle { get { return Bg; } }
        public override Color ImageMarginGradientEnd { get { return Bg; } }
        public override Color MenuBorder { get { return Edge; } }
        public override Color MenuItemBorder { get { return HoverBg; } }
        public override Color MenuItemSelected { get { return HoverBg; } }
        public override Color MenuItemSelectedGradientBegin { get { return HoverBg; } }
        public override Color MenuItemSelectedGradientEnd { get { return HoverBg; } }
        public override Color MenuItemPressedGradientBegin { get { return HoverBg; } }
        public override Color MenuItemPressedGradientMiddle { get { return HoverBg; } }
        public override Color MenuItemPressedGradientEnd { get { return HoverBg; } }
        public override Color SeparatorDark { get { return Edge; } }
        public override Color SeparatorLight { get { return Bg; } }
        public override Color CheckBackground { get { return Bg; } }
        public override Color CheckSelectedBackground { get { return HoverBg; } }
        public override Color CheckPressedBackground { get { return HoverBg; } }
    }

    public DarkMenuRenderer() : base(new Colors()) { RoundedEdges = false; }

    // No tick or image column: a ticked item shows its tick at the right instead, so every line starts at the same left edge.
    protected override void Initialize(ToolStrip toolStrip)
    {
        base.Initialize(toolStrip);
        var menu = toolStrip as ToolStripDropDownMenu;
        if (menu != null) { menu.ShowImageMargin = false; menu.ShowCheckMargin = false; }
        // Windows 11 rounds the menu's corners and draws its border, as it does for its own menus.
        if (toolStrip is ToolStripDropDown) toolStrip.HandleCreated += delegate
        {
            int round = 2, edge = Edge.R | Edge.G << 8 | Edge.B << 16;   // DWMWCP_ROUND
            DwmSetWindowAttribute(toolStrip.Handle, 33, ref round, 4);
            DwmSetWindowAttribute(toolStrip.Handle, 34, ref edge, 4);
        };
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }   // Windows draws the rounded border

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var item = e.Item as ToolStripMenuItem; if (item == null) return;
        Graphics g = e.Graphics; var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(4, 0, item.Width - 9, item.Height - 1);   // highlight held clear of the menu's edges
        if (item.Enabled && (item.Selected || item.Pressed))
            using (GraphicsPath gp = Ui.RoundRect(r, 5)) using (var b = new SolidBrush(Color.FromArgb(46, 48, 57))) g.FillPath(b, gp);
        if (item.Checked)
        {
            float x = r.Right - 20, y = r.Height / 2f;
            using (var p = new Pen(Color.FromArgb(90, 200, 110), 1.8f))
                g.DrawLines(p, new PointF[] { new PointF(x, y), new PointF(x + 4, y + 4), new PointF(x + 11, y - 4) });
        }
        g.SmoothingMode = old;
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using (var p = new Pen(Color.FromArgb(44, 46, 54))) e.Graphics.DrawLine(p, 6, e.Item.Height / 2, e.Item.Width - 7, e.Item.Height / 2);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, e.Item.Enabled ? Color.White : Dim, e.TextFormat);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item == null || e.Item.Enabled ? Color.FromArgb(200, 200, 208) : Dim;
        base.OnRenderArrow(e);
    }
}

// Battery levels over time for each device (0 = keyboard, 1 = mouse, 2 = headset), kept in battery-history.csv beside the exe
// (all of it, from 2026-12-10; until then a month), so that the window can say roughly how long a charge lasts. A line is added only when a level or the cable state changes.
class BatteryHistory
{
    struct Sample { public DateTime T; public int Pct; public bool Plugged; }
    const string Stamp = "yyyy-MM-ddTHH:mm:ss";
    List<Sample>[] dev = { new List<Sample>(), new List<Sample>(), new List<Sample>(), new List<Sample>() };   // keyboard, mouse, headset, AirPods
    string path;

    public BatteryHistory(string path)
    {
        this.path = path;
        try
        {
            if (!File.Exists(path)) return;
            // Everything is kept (about 2 MB a year), for the history view's longer ranges and for watching the batteries age.
            foreach (string line in File.ReadAllLines(path))
            {
                string[] f = line.Split(',');
                int d, pct; DateTime t;
                if (f.Length != 4 || !int.TryParse(f[0], out d) || d < 0 || d > 3 || !int.TryParse(f[2], out pct)) continue;
                if (!DateTime.TryParseExact(f[1], Stamp, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t)) continue;
                var s = new Sample(); s.T = t; s.Pct = pct; s.Plugged = f[3] == "1";
                dev[d].Add(s);
            }
        }
        catch { }
    }

    public void Record(int d, int pct, bool plugged)
    {
        if (pct < 0 || pct > 100) return;
        Add(d, pct, plugged);
    }

    // Off the cable with the level not known (the headset unplugged while off): a line with level -1, which ends the charge.
    public void RecordUnknown(int d) { Add(d, -1, false); }

    void Add(int d, int pct, bool plugged)
    {
        List<Sample> list = dev[d];
        if (list.Count > 0 && list[list.Count - 1].Pct == pct && list[list.Count - 1].Plugged == plugged) return;
        var s = new Sample(); s.T = DateTime.Now; s.Pct = pct; s.Plugged = plugged;
        list.Add(s);
        try { File.AppendAllText(path, d + "," + s.T.ToString(Stamp) + "," + pct + "," + (plugged ? "1" : "0") + Environment.NewLine); } catch { }
    }

    // When the device last gave a level off the cable, as far as the file goes back; DateTime.MinValue if never. (For the headset, the
    // time it was last on: lines on the cable or with no level can be written while it is off.)
    public DateTime LastSample(int d) { for (int i = dev[d].Count - 1; i >= 0; i--) if (dev[d][i].Pct >= 0 && !dev[d][i].Plugged) return dev[d][i].T; return DateTime.MinValue; }
    public bool LastPlugged(int d) { return dev[d].Count > 0 && dev[d][dev[d].Count - 1].Plugged; }
    public int LastLevel(int d) { for (int i = dev[d].Count - 1; i >= 0; i--) if (dev[d][i].Pct >= 0) return dev[d][i].Pct; return -1; }

    // The last `days` days for the battery history view: the level on battery (smoothed, as the readings wobble by a point or two),
    // the charges, and the drain over each stretch on battery. Short stretches off the cable (under ten minutes) count as part of the charge.
    public BatteryReport Report(int d, int days)
    {
        var r = new BatteryReport(); DateTime now = DateTime.Now; r.End = now; r.Start = now;
        List<Sample> l = days > 0 ? dev[d].FindAll(delegate(Sample s) { return s.T >= now.AddDays(-days); }) : dev[d];   // 0 = all of it
        if (l.Count == 0) return r;
        r.Start = l[0].T;
        double binHours = Math.Max(2, (now - r.Start).TotalHours / 300);   // the smoothing: two hours, or wider over long ranges
        // Runs of readings with the same cable state: [first, last] indexes. A rise of 3 points or more on battery is a charge we did
        // not see (as DrainPerDay takes it), so it starts a new run too, and the line is not drawn across it.
        var runs = new List<int[]>();
        for (int i = 0; i < l.Count; i++)
        {
            bool unseen = i > 0 && !l[i].Plugged && !l[i - 1].Plugged && l[i - 1].Pct >= 0 && l[i].Pct >= l[i - 1].Pct + 3;
            // Counted as charging only when clearly more than the wobble, over a gap long enough to charge in.
            if (unseen && l[i].Pct >= l[i - 1].Pct + 10 && (l[i].T - l[i - 1].T).TotalMinutes >= 30) r.Unseen += l[i].Pct - l[i - 1].Pct;
            if (runs.Count > 0 && l[runs[runs.Count - 1][0]].Plugged == l[i].Plugged && !unseen) runs[runs.Count - 1][1] = i;
            else runs.Add(new int[] { i, i });
        }
        Func<int, DateTime> runEnd = delegate(int k) { return k + 1 < runs.Count ? l[runs[k + 1][0]].T : now; };
        for (int k = 1; k + 1 < runs.Count; k++)   // a blip off the cable inside a charge
            if (!l[runs[k][0]].Plugged && l[runs[k - 1][0]].Plugged && l[runs[k + 1][0]].Plugged && (runEnd(k) - l[runs[k][0]].T).TotalMinutes < 10)
            {
                runs[k - 1][1] = runs[k + 1][1]; runs.RemoveRange(k, 2); k--;
            }
        for (int k = 0; k < runs.Count; k++)
        {
            int a = runs[k][0], b = runs[k][1]; DateTime from = l[a].T, to = runEnd(k);
            if (l[a].Plugged)
            {
                var c = new BatteryReport.Charge(); c.From = from; c.To = to; c.Ongoing = k == runs.Count - 1;
                c.FromPct = a > 0 && !l[a - 1].Plugged && l[a - 1].Pct >= 0 ? l[a - 1].Pct : l[a].Pct;
                c.ToPct = -1;
                if (!c.Ongoing)   // the level a quarter of an hour after unplugging, as EndLift takes it; else the first one known after (the headset switched on later)
                {
                    int first = -1, settled = -1;
                    for (int j = runs[k + 1][0]; j <= runs[k + 1][1]; j++)
                    {
                        if (l[j].Pct < 0) continue;
                        if (first < 0) first = l[j].Pct;
                        if (l[j].T <= to.AddMinutes(15) && (l[j].T - to).TotalSeconds >= 10) settled = l[j].Pct;
                    }
                    c.ToPct = settled >= 0 ? settled : first;
                }
                r.Charges.Add(c);
                continue;
            }
            // On battery: the first ten seconds after a charge can still read high. Then the median of each two-hour bin.
            // Lines with level -1 (not known: the headset unplugged while off) only mark where the charge ended.
            var seg = new List<KeyValuePair<DateTime, int>>();
            int s0 = a; if (k > 0 && l[runs[k - 1][0]].Plugged) while (s0 < b && (l[s0].T - from).TotalSeconds < 10) s0++;
            int lastKnown = -1;
            for (int i = s0; i <= b; )
            {
                DateTime binEnd = l[i].T.AddHours(binHours); var pcts = new List<int>(); long ticks = 0; int j = i;
                for (; j <= b && l[j].T < binEnd; j++) { if (l[j].Pct < 0) continue; pcts.Add(l[j].Pct); ticks += l[j].T.Ticks / pcts.Count - ticks / pcts.Count; }
                if (pcts.Count > 0)
                {
                    pcts.Sort();
                    seg.Add(new KeyValuePair<DateTime, int>(new DateTime(ticks), pcts[pcts.Count / 2]));
                }
                i = j;
            }
            for (int i = b; i >= s0; i--) if (l[i].Pct >= 0) { lastKnown = l[i].Pct; break; }
            if (lastKnown < 0) continue;
            if (seg.Count > 0 && l[s0].Pct >= 0) seg[0] = new KeyValuePair<DateTime, int>(l[s0].T, seg[0].Value);   // the line starts at the first reading
            seg.Add(new KeyValuePair<DateTime, int>(to, lastKnown));
            r.Lines.Add(seg);
            // The drain over the stretch, from twenty minutes after a charge (as DrainPerDay counts it) to its end.
            DateTime settle = k > 0 ? from.AddMinutes(20) : from; int startPct = -1; DateTime startT = settle;
            for (int i = a; i <= b; i++) { if (l[i].Pct < 0) continue; if (l[i].T <= settle) startPct = l[i].Pct; else { if (startPct < 0) { startPct = l[i].Pct; startT = l[i].T; } break; } }
            if (startPct < 0) continue;
            var st = new BatteryReport.Stretch(); st.From = startT; st.To = to; st.FromPct = startPct; st.ToPct = lastKnown;
            double hours = (to - startT).TotalHours;
            st.PerDay = hours >= 8 && startPct >= st.ToPct ? (startPct - st.ToPct) / hours * 24 : -1;
            r.Stretches.Add(st);
        }
        return r;
    }

    // Percent per hour gained in past charges, oldest first, for estimating the level of a headset that charges while off. A charge counts
    // from the level when it was plugged in to the last reading on the cable below 95% (it was switched on while charging), or else to the
    // first level known after unplugging (switched on later), if that is below 95%: near full the charging slows, and a charge left until
    // full says nothing of when it got there. At least 5 points over at least 10 minutes.
    public List<double> ChargeRates(int d)
    {
        var rates = new List<double>(); List<Sample> l = dev[d];
        for (int a = 0; a < l.Count; a++)
        {
            if (!l[a].Plugged || (a > 0 && l[a - 1].Plugged)) continue;   // a: the first line of a charge
            int b = a; while (b + 1 < l.Count && l[b + 1].Plugged) b++;
            int from = l[a].Pct; DateTime t0 = l[a].T;
            if (from < 0) continue;
            int to = -1; DateTime t1 = t0;
            for (int j = b; j > a; j--) if (l[j].Pct > from && l[j].Pct < 95) { to = l[j].Pct; t1 = l[j].T; break; }
            if (to < 0 && b + 1 < l.Count)
            {
                for (int j = b + 1; j < l.Count && !l[j].Plugged; j++) if (l[j].Pct >= 0) { if (l[j].Pct < 95) { to = l[j].Pct; t1 = l[b + 1].T; } break; }
            }
            double hours = (t1 - t0).TotalHours;
            if (to >= from + 5 && hours >= 1 / 6.0) rates.Add((to - from) / hours);
            a = b;
        }
        return rates;
    }

    // Percent per hour gained in the charges of the last 90 days as the history view lists them (level before plugging in to the settled
    // level after, over the time on the cable), oldest first: for the keyboard and the mouse. Charges that ended at 95% or more are left
    // out, as in ChargeRates. At least 5 points over at least 10 minutes.
    public List<double> SeenChargeRates(int d)
    {
        var rates = new List<double>();
        foreach (BatteryReport.Charge c in Report(d, 90).Charges)
        {
            double hours = (c.To - c.From).TotalHours;
            if (!c.Ongoing && c.ToPct >= c.FromPct + 5 && c.ToPct < 95 && hours >= 1 / 6.0) rates.Add((c.ToPct - c.FromPct) / hours);
        }
        return rates;
    }

    // Percent lost per hour of use over the last two weeks, for the headset, which gives readings only while it is on. A line is added
    // only when the level changes, so two readings on battery up to two hours apart count as time in use, and a longer gap as time
    // switched off. Rough: the time in use after a session's last change is not counted. 0 when there is too little to go on.
    public double DrainPerHourOn(int d)
    {
        DateTime cutoff = DateTime.Now.AddDays(-14); double drop = 0, hours = 0; List<Sample> l = dev[d];
        for (int i = 1; i < l.Count; i++)
        {
            Sample a = l[i - 1], b = l[i];
            if (b.T < cutoff || a.Plugged || b.Plugged || a.Pct < 0 || b.Pct < 0) continue;
            double h = (b.T - a.T).TotalHours;
            if (h > 2 || b.Pct >= a.Pct + 3) continue;   // switched off in between, or charged without our seeing it
            drop += a.Pct - b.Pct; hours += h;
        }
        return drop >= 5 && hours >= 3 ? drop / hours : 0;
    }

    // The charge going on now: the last level read on the cable and when it got there (lines are added only on a change). That is the
    // plug-in itself for a headset plugged in while off, or its last reading if it was switched off partway through the charge.
    // False when the device is not on the cable by the history.
    public bool LastOnCable(int d, out DateTime t, out int pct)
    {
        t = DateTime.MinValue; pct = -1; List<Sample> l = dev[d];
        if (l.Count == 0 || !l[l.Count - 1].Plugged) return false;
        t = l[l.Count - 1].T; pct = l[l.Count - 1].Pct;
        return pct >= 0;
    }

    // How far the charger still lifted the reading at the end of recent charges: the last reading on the cable less the level
    // a quarter of an hour after unplugging (the first ten seconds are left out, they can still read high). Averaged over the
    // last three charges of twenty minutes or more; pct is the average last reading on the cable. False when there are none.
    public bool EndLift(int d, out double lift, out double pct)
    {
        lift = pct = 0; int n = 0;
        List<Sample> l = dev[d];
        for (int i = l.Count - 1; i > 0 && n < 3; i--)
        {
            if (!l[i - 1].Plugged || l[i].Plugged) continue;   // l[i] is the first reading off the cable
            Sample end = l[i - 1]; DateTime off = l[i].T, upTo = off.AddMinutes(15);
            int s = i - 1; while (s > 0 && l[s - 1].Plugged) s--;
            if ((end.T - l[s].T).TotalMinutes < 20 || end.Pct <= 20 || end.Pct >= 100) continue;
            int settled = -1; bool replugged = false; int j;
            for (j = i; j < l.Count && l[j].T <= upTo; j++)
            {
                if (l[j].Plugged) { replugged = true; break; }
                if ((l[j].T - off).TotalSeconds >= 10 && l[j].Pct >= 0) settled = l[j].Pct;
            }
            if (replugged || settled < 0 || (j >= l.Count && DateTime.Now < upTo)) continue;
            int lp = end.Pct - settled;
            if (lp < 3 || lp > 30) continue;   // e.g. cable mode, where the level is not measured
            lift += lp; pct += end.Pct; n++;
        }
        if (n == 0) return false;
        lift /= n; pct /= n; return true;
    }

    // Percent lost per day on battery over the last two weeks, by the clock (so nights and time switched off count too).
    // 0 when there is too little to go on. Each stretch on battery counts from start to end, so a reading that wobbles
    // by a percent is not mistaken for drain. The first twenty minutes off the cable are left out: a level read while
    // charging runs high and settles afterwards.
    public double DrainPerDay(int d, bool pluggedNow)
    {
        DateTime now = DateTime.Now, cutoff = now.AddDays(-14), settle = DateTime.MinValue;
        double drop = 0, hours = 0;
        bool open = false, wasPlugged = false; int startPct = 0, lastPct = 0, held = -1; DateTime startT = now, lastT = now;
        foreach (Sample s in dev[d])
        {
            if (s.Pct < 0) continue;   // level not known (headset unplugged while off): the next reading settles it
            if (s.Plugged || (open && s.Pct >= lastPct + 3))   // on the cable, or it rose without our seeing a cable: the stretch ends
            {
                if (open && lastT > startT && startPct >= lastPct) { drop += startPct - lastPct; hours += (lastT - startT).TotalHours; }
                open = false; held = -1;
                if (s.Plugged) { wasPlugged = true; continue; }
            }
            if (wasPlugged) { settle = s.T.AddMinutes(20); wasPlugged = false; }
            if (s.T < cutoff) continue;
            if (s.T < settle) { held = s.Pct; continue; }
            if (!open) { open = true; startPct = held >= 0 ? held : s.Pct; startT = held >= 0 ? settle : s.T; held = -1; }
            lastPct = s.Pct; lastT = s.T;
        }
        if (!pluggedNow && !wasPlugged)   // still on battery: the current stretch runs up to now
        {
            if (!open && held >= 0 && now >= settle) { open = true; startPct = lastPct = held; startT = settle; }
            if (open) lastT = now;
        }
        if (open && lastT > startT && startPct >= lastPct) { drop += startPct - lastPct; hours += (lastT - startT).TotalHours; }
        return drop >= 2 && hours >= 8 ? drop / hours * 24 : 0;
    }
}

// One device's battery history as the history view draws it (BatteryHistory.Report).
class BatteryReport
{
    public class Charge { public DateTime From, To; public int FromPct, ToPct; public bool Ongoing; }     // ToPct: settled level after unplugging, -1 while still on the cable
    public class Stretch { public DateTime From, To; public int FromPct, ToPct; public double PerDay; }    // PerDay -1: too short to say
    public DateTime Start, End;
    public List<List<KeyValuePair<DateTime, int>>> Lines = new List<List<KeyValuePair<DateTime, int>>>();   // the level on battery, one line per stretch
    public List<Charge> Charges = new List<Charge>();
    public List<Stretch> Stretches = new List<Stretch>();
    public double PerDay;            // the drain the time-left figure uses (last two weeks), 0 when not enough history
    public double PerHourOn;         // the headset: the drain per hour of use instead (BatteryHistory.DrainPerHourOn), 0 when not known
    public bool Rough;               // the headset: readings only while it is on
    public int Unseen;               // points gained on battery without a charge being seen (the headset charging while off)
    public double Cycles = -1; public DateTime CyclesSince;   // equivalent full charges over all the history, -1 when there is none

    // Every point charged (seen charges, to the level after they settled, and unseen ones) over 100.
    public double ChargedCycles()
    {
        int pts = Unseen;
        foreach (Charge c in Charges) if (c.ToPct > c.FromPct) pts += c.ToPct - c.FromPct;
        return pts / 100.0;
    }
}

// AirPods, read-only. They broadcast their state in Bluetooth Low Energy advertisements (Apple's "proximity pairing" message),
// which any program may listen for: each bud's level in steps of 10%, the case's when it has just been opened, charging, and
// whether each bud is in an ear. Nothing is sent to them. The layout is the one worked out by the AirPodsDesktop project.
class AirPodsReading
{
    public int Model;                                   // 0x2014 = AirPods Pro 2, and so on
    public int Left = -1, Right = -1, Case = -1;         // percent, -1 = not reported
    public bool LeftCharging, RightCharging, CaseCharging, LeftInEar, RightInEar, BothInCase;
    public int Rssi;
    public DateTime Seen, CaseSeen, LeftSeen, RightSeen;   // when this message came, and when each level in it was last reported

    // d is Apple's manufacturer data (company 0x004C), type and length first.
    public static AirPodsReading Parse(byte[] d, int rssi)
    {
        if (d == null || d.Length != 27 || d[0] != 0x07 || d[1] != 0x19) return null;
        var r = new AirPodsReading(); r.Rssi = rssi; r.Seen = DateTime.Now;
        r.Model = d[3] | d[4] << 8;
        // The message has no left and right, only "this bud" and "the other one", and a bit that says which bud is sending.
        bool fromLeft = (d[5] & 0x20) != 0, curEar = (d[5] & 0x02) != 0, otherEar = (d[5] & 0x08) != 0;
        int cur = d[6] & 0x0F, other = d[6] >> 4, box = d[7] & 0x0F;
        bool curCh = (d[7] & 0x10) != 0, otherCh = (d[7] & 0x20) != 0;
        r.Left = Pct(fromLeft ? cur : other); r.Right = Pct(fromLeft ? other : cur); r.Case = Pct(box);
        r.LeftCharging = fromLeft ? curCh : otherCh; r.RightCharging = fromLeft ? otherCh : curCh; r.CaseCharging = (d[7] & 0x40) != 0;
        // A charging bud can have the in-ear bit set in one of its messages; it is not in an ear.
        r.LeftInEar = !r.LeftCharging && (fromLeft ? curEar : otherEar); r.RightInEar = !r.RightCharging && (fromLeft ? otherEar : curEar);
        r.BothInCase = (d[5] & 0x04) != 0;
        if (r.Case >= 0) r.CaseSeen = r.Seen;
        if (r.Left >= 0) r.LeftSeen = r.Seen;
        if (r.Right >= 0) r.RightSeen = r.Seen;
        return r;
    }
    static int Pct(int tenths) { return tenths >= 0 && tenths <= 10 ? tenths * 10 : -1; }

    // Whether a level is one remembered from an earlier message (a bud shut in its case sends nothing), not part of the latest.
    public bool LeftOld { get { return Left >= 0 && (Seen - LeftSeen).TotalSeconds > 60; } }
    public bool RightOld { get { return Right >= 0 && (Seen - RightSeen).TotalSeconds > 60; } }

    // The levels and when each was reported, as one line, to be remembered across a restart.
    static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
    public string Line() { return string.Join(",", new string[] { Model.ToString(Inv), Left.ToString(Inv), LeftSeen.Ticks.ToString(Inv), Right.ToString(Inv), RightSeen.Ticks.ToString(Inv), Case.ToString(Inv), CaseSeen.Ticks.ToString(Inv) }); }
    public static AirPodsReading FromLine(string line)
    {
        try
        {
            string[] f = line.Trim().Split(','); if (f.Length != 7) return null;
            var r = new AirPodsReading();
            r.Model = int.Parse(f[0], Inv); r.Left = int.Parse(f[1], Inv); r.LeftSeen = new DateTime(long.Parse(f[2], Inv));
            r.Right = int.Parse(f[3], Inv); r.RightSeen = new DateTime(long.Parse(f[4], Inv)); r.Case = int.Parse(f[5], Inv); r.CaseSeen = new DateTime(long.Parse(f[6], Inv));
            r.Seen = r.LeftSeen > r.RightSeen ? r.LeftSeen : r.RightSeen;
            return r;
        }
        catch { return null; }
    }

    public static string ModelName(int model)
    {
        switch (model)
        {
            case 0x2002: return "AirPods"; case 0x200F: return "AirPods 2"; case 0x2013: return "AirPods 3";
            case 0x2019: return "AirPods 4"; case 0x201B: return "AirPods 4 (ANC)";
            case 0x200E: return "AirPods Pro"; case 0x2014: case 0x2024: return "AirPods Pro 2"; case 0x2027: return "AirPods Pro 3";
            case 0x200A: case 0x201F: case 0x202D: return "AirPods Max";
            default: return "AirPods";
        }
    }
}

// Whether a pair of AirPods is connected to this PC just now, from Windows' list of paired Bluetooth devices (by name:
// the advertisements above carry none, so the two cannot be matched up any closer than that).
static class BtPaired
{
    [StructLayout(LayoutKind.Sequential)] struct SYSTEMTIME { public ushort a, b, c, d, e, f, g, h; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct INFO
    {
        public int dwSize; public long Address; public uint ulClassofDevice;
        [MarshalAs(UnmanagedType.Bool)] public bool fConnected; [MarshalAs(UnmanagedType.Bool)] public bool fRemembered; [MarshalAs(UnmanagedType.Bool)] public bool fAuthenticated;
        public SYSTEMTIME stLastSeen, stLastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string szName;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PARAMS
    {
        public int dwSize;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnAuthenticated; [MarshalAs(UnmanagedType.Bool)] public bool fReturnRemembered; [MarshalAs(UnmanagedType.Bool)] public bool fReturnUnknown;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnConnected; [MarshalAs(UnmanagedType.Bool)] public bool fIssueInquiry;
        public byte cTimeoutMultiplier; public IntPtr hRadio;
    }
    [DllImport("bluetoothapis.dll", SetLastError = true)] static extern IntPtr BluetoothFindFirstDevice(ref PARAMS p, ref INFO i);
    [DllImport("bluetoothapis.dll", SetLastError = true)] static extern bool BluetoothFindNextDevice(IntPtr h, ref INFO i);
    [DllImport("bluetoothapis.dll")] static extern bool BluetoothFindDeviceClose(IntPtr h);

    public static bool AirPodsConnected() { return Find(true); }
    public static bool AirPodsPaired() { return Find(false); }   // whether this PC knows a pair at all

    static bool Find(bool connected)
    {
        try
        {
            var p = new PARAMS(); p.dwSize = Marshal.SizeOf(typeof(PARAMS)); p.fReturnAuthenticated = p.fReturnRemembered = p.fReturnConnected = true;
            var i = new INFO(); i.dwSize = Marshal.SizeOf(typeof(INFO));
            IntPtr h = BluetoothFindFirstDevice(ref p, ref i);
            if (h == IntPtr.Zero) return false;   // no paired devices, or no Bluetooth radio
            bool found = false;
            do { if ((i.fConnected || !connected) && i.szName != null && i.szName.IndexOf("AirPods", StringComparison.OrdinalIgnoreCase) >= 0) found = true; } while (!found && BluetoothFindNextDevice(h, ref i));
            BluetoothFindDeviceClose(h);
            return found;
        }
        catch { return false; }
    }
}

// Pausing and resuming what is playing, through Windows' media sessions (the ones the volume flyout shows). Not a media key:
// that toggles, and would start something playing when nothing was.
static class MediaControl
{
    static readonly List<string> paused = new List<string>();   // the programs this paused, by their id, to resume only those

    public static void PauseAll() { ThreadPool.QueueUserWorkItem(delegate { try { Run(true); } catch (Exception e) { Hub.Log("media: " + e.GetType().Name + " " + e.Message); } }); }
    public static void ResumePaused() { ThreadPool.QueueUserWorkItem(delegate { try { Run(false); } catch (Exception e) { Hub.Log("media: " + e.GetType().Name + " " + e.Message); } }); }

    // Waits up to three seconds for one of the Windows Runtime's asynchronous calls, on the worker thread this runs on.
    static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op)
    {
        for (int i = 0; i < 300 && op.Status == Windows.Foundation.AsyncStatus.Started; i++) Thread.Sleep(10);
        return op.Status == Windows.Foundation.AsyncStatus.Completed ? op.GetResults() : default(T);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Run(bool pause)
    {
        var mgr = Wait(Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
        if (mgr == null) return;
        lock (paused)
        {
            foreach (Windows.Media.Control.GlobalSystemMediaTransportControlsSession ses in mgr.GetSessions())
            {
                var status = ses.GetPlaybackInfo().PlaybackStatus; string id = ses.SourceAppUserModelId ?? "";
                if (pause && status == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    if (Wait(ses.TryPauseAsync()) && !paused.Contains(id)) paused.Add(id);
                    Hub.Log("media: paused " + id);
                }
                else if (!pause && paused.Contains(id) && status == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused)
                {
                    Wait(ses.TryPlayAsync());
                    Hub.Log("media: resumed " + id);
                }
            }
            if (!pause) paused.Clear();
        }
    }
}

class AirPodsWatch
{
    // dBm. A pair is taken up only on a strong signal: weaker than that is taken to be someone else's, in another room. Once one is
    // being followed, weaker messages count too: a bud in an ear is shielded by the head, and reads 20 dB or so lower than one on the desk.
    const int MinSignal = -70, MinFollowing = -88;
    readonly object gate = new object();
    AirPodsReading last;
    object watcher;              // kept alive; typed as object so that this class loads where the Windows Runtime is missing
    public bool Running;
    public Action Changed;       // called on a thread of the system's when the reading changes

    public AirPodsReading Last { get { lock (gate) return last; } }

    string keepPath;   // airpods-last.txt: the last levels, so that the case's (sent only now and then) is still known after a restart

    public void Start(string keepPath)
    {
        this.keepPath = keepPath;
        try { if (File.Exists(keepPath)) last = AirPodsReading.FromLine(File.ReadAllText(keepPath)); } catch { }
        try { StartWatcher(); Running = true; }
        catch (Exception e) { Hub.Log("AirPods: cannot listen for Bluetooth advertisements: " + e.GetType().Name + " " + e.Message); }
    }

    // In a method of its own: the Windows Runtime types are only looked for when this is first called.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void StartWatcher()
    {
        var w = new Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcher();
        w.ScanningMode = Windows.Devices.Bluetooth.Advertisement.BluetoothLEScanningMode.Passive;
        w.Received += OnReceived;
        w.Start();
        watcher = w;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void OnReceived(Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcher w, Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementReceivedEventArgs e)
    {
        try
        {
            AirPodsReading was = Last;
            bool following = was != null && (DateTime.Now - was.Seen).TotalSeconds < 120;
            if (e.RawSignalStrengthInDBm < (following ? MinFollowing : MinSignal)) return;
            foreach (Windows.Devices.Bluetooth.Advertisement.BluetoothLEManufacturerData m in e.Advertisement.ManufacturerData)
            {
                if (m.CompanyId != 0x004C || m.Data.Length != 27) continue;
                byte[] d = new byte[27];
                Windows.Storage.Streams.DataReader.FromBuffer(m.Data).ReadBytes(d);
                AirPodsReading r = AirPodsReading.Parse(d, e.RawSignalStrengthInDBm);
                if (r == null || (following && r.Model != was.Model)) continue;
                bool changed;
                lock (gate)
                {
                    AirPodsReading p = last;
                    // The case's level is only sent now and then (lid open, a bud inside): keep the last one known.
                    if (r.Case < 0 && p != null) { r.Case = p.Case; r.CaseSeen = p.CaseSeen; r.CaseCharging = false; }
                    // And a bud shut in the case says nothing: its last level stands, marked as old where it is shown.
                    if (r.Left < 0 && p != null && p.Model == r.Model) { r.Left = p.Left; r.LeftSeen = p.LeftSeen; }
                    if (r.Right < 0 && p != null && p.Model == r.Model) { r.Right = p.Right; r.RightSeen = p.RightSeen; }
                    if (p == null || p.Left != r.Left || p.Right != r.Right || p.Case != r.Case) try { File.WriteAllText(keepPath, r.Line()); } catch { }
                    changed = p == null || p.Left != r.Left || p.Right != r.Right || p.Case != r.Case || p.LeftCharging != r.LeftCharging || p.RightCharging != r.RightCharging
                           || p.LeftInEar != r.LeftInEar || p.RightInEar != r.RightInEar || p.BothInCase != r.BothInCase || p.Model != r.Model;
                    last = r;
                }
                if (changed && Changed != null) Changed();
            }
        }
        catch { }   // a malformed advertisement is not worth a word
    }
}

class Hub : Form
{
    // Run with --log to write a diagnostic log next to the exe.
    public static string LogPath;
    public static void Log(string msg)
    {
        if (LogPath == null) return;
        try { File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff ") + msg + Environment.NewLine); } catch { }
    }

    const byte CMD = 0xAF, GET = 0x01, SELECT = 0x02, SETLOCK = 0x03, GETNAME = 0x04, LIGHT = 0x05, VIA_VERSION = 0x01;
    static readonly string NL = Environment.NewLine;
    const int ScanSeconds = 3;

    string configPath;
    Config cfg;
    NotifyIcon tray = new NotifyIcon();
    Overlay overlay = new Overlay();
    List<Link> links = new List<Link>();
    System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
    System.Windows.Forms.Timer rescan = new System.Windows.Forms.Timer();

    // Keyboard state as last reported (profile is 0-based; -1 = unknown)
    int kbProfile = -1, battery = -1; bool usbPower; DateTime lastStatus = DateTime.MinValue;
    // From status protocol version 3 (custom firmware v6): the firmware build, the battery voltage before the backlight correction, and the profile names as set in Keychron Launcher.
    // From version 4 (firmware v7): the most common actuation point of the active profile's keys (0.1 mm) and how many keys use rapid trigger.
    int kbActuation, kbRapidKeys, fwBuild, rawMillivolts; string[] kbDetail = new string[] { "", "", "" };  /* per profile, as last seen active */ string[] fwNames = new string[3]; DateTime namesAsked = DateTime.MinValue;
    int fwVersion, chargeState, millivolts, kbLockMask;   // from status protocol version 2 (custom firmware v5); chargeState 1 = charging, 2 = complete
    // The keyboard's firmware works its level out from the battery voltage alone (a straight line: 3.5 V = 20%, 4.1 V = 100%, and 100%
    // for anything above), and a charger pushes that voltage up: on the cable it read 4.02 V (89%) a moment after 3.91 V (74%) on battery.
    // While it charges, the level shown is worked out here from the voltage less that lift, which is measured afresh at each plug-in.
    // Working from the voltage also carries the estimate past the point where the firmware's own figure sticks at 100.
    // kbChargeOffset is the same idea in percentage points, for firmware too old to report the voltage.
    int kbLiftMv = 110, kbChargeOffset = 15, plugBase = -1, plugBaseMv = -1; DateTime plugAt = DateTime.MinValue;
    // The lift is not constant: it shrinks as charging slows (about 20 points at plug-in, 15-16 by the end of the charges on record).
    // So the lift measured at plug-in (at raw reading startRawMv) is narrowed in a straight line to the end-of-charge lift learnt
    // from earlier unplugs (endLiftMv, at raw reading endRawMv) and held there above it. -1 = not known: the plug-in lift throughout.
    int startRawMv = -1, endLiftMv = -1, endRawMv = -1; bool liftLogged = true;

    int LiftAt(int mv)
    {
        if (startRawMv < 0 || endLiftMv < 0 || endRawMv <= startRawMv || endLiftMv >= kbLiftMv || mv <= startRawMv) return kbLiftMv;
        if (mv >= endRawMv) return endLiftMv;
        return kbLiftMv - (kbLiftMv - endLiftMv) * (mv - startRawMv) / (endRawMv - startRawMv);
    }

    static int MvFromPercent(double pct) { return (int)Math.Round(3500 + (pct - 20) * 600 / 80); }   // the firmware's line, the other way round (20-100%)

    static int PercentFromMv(int mv)
    {
        if (mv > 4100) return 100;
        if (mv > 3500) return (mv - 3500) * 80 / 600 + 20;
        return mv > 3300 ? (mv - 3300) * 20 / 200 : 0;
    }

    int KbLevel
    {
        get
        {
            if (chargeState != 1 || !usbPower || onCable || battery < 0 || battery > 100) return battery;
            int est = fwVersion >= 2 && millivolts > 0 ? PercentFromMv(millivolts - LiftAt(millivolts)) : Math.Max(0, battery - kbChargeOffset);
            if (plugBase >= 0 && plugBase <= 100) est = Math.Max(est, plugBase);   // charging does not lower it below where it was when plugged in
            return Math.Min(est, battery);                                          // nor is the estimate ever above the raw reading
        }
    }
    bool paused, stockFirmware, onCable;DateTime firstLinkAt = DateTime.MinValue, lastLockSend = DateTime.MinValue;

    // Logitech mouse over HID++ 2.0 (through its receiver, or the mouse itself on a cable): battery, and onboard profile slot.
    // G HUB uses software ids 0x05 and 0x0A (seen on the wire); a different one keeps its feature lookups apart from ours.
    const byte HPP = 0x11, SW = 0x0D, SWP = 0x0E;   // SWP marks our lookup of the onboard-profiles feature (a lookup reply does not say which feature it was for)
    const byte SWM = 0x0A;                          // marks our reads of the mouse's stored slots
    const byte SWX = 0x0C, SWR = 0x0B;              // likewise for the report-rate features: extended (0x8061) and plain (0x8060)
    int mouseRateHz;                                // polling rate of the active slot, 0 = not known
    BatteryHistory history;
    List<Link> mice = new List<Link>();
    int mouseBattery = -1, mouseCharge, mouseWarn = 101;   // mouseCharge: 0 = on battery, 1/2 = charging, 3 = charged
    DateTime lastMouse = DateTime.MinValue, lastMousePoll = DateTime.MinValue, lastMouseSet = DateTime.MinValue;
    // SteelSeries Arctis Nova 7 Gen 2 headset, through its USB dongle. Status query B0 is answered with
    // B0 <?> <battery percent> <state: 0 = headset off (battery is then the last known), 1 = charging, 3 = on>. SteelSeries GG polls the same way, and we see its replies too.
    const string HeadsetId = "vid_1038&pid_227e";
    // The headset itself shows up as this device while its USB cable is plugged into this PC, switched on or off. It does not report
    // its battery (GG shows none either), but it says when a charge starts and ends while the headset is off and the dongle cannot tell.
    const string HeadsetCableId = "vid_1038&pid_227c";
    bool hsCable;
    bool HsCharging { get { return hsState == 1 || (hsState == 0 && hsCable); } }   // on, charging; or off on the cable, where it charges without saying so

    // Off on the cable the headset cannot be read, so its level is estimated: the last level read on the cable plus the time since at the
    // median rate of its last five charges (BatteryHistory.ChargeRates), once there are two. -1 when not estimated; rates: how many there are.
    // A single rate reads a little high near full, where charging slows; past 100 it is just full.
    const int HsRatesNeeded = 2;
    int HsEstimate(out int rates)
    {
        double rate = ChargeRate(2, out rates);
        DateTime t; int pct;
        if (!(hsState == 0 && hsCable) || rate <= 0 || !history.LastOnCable(2, out t, out pct)) return -1;
        return (int)Math.Min(100, Math.Round(pct + rate * (DateTime.Now - t).TotalHours));
    }

    // Percent per hour a device charges at: the median of its last five usable charges, -1 until there are two. count: how many there are.
    double ChargeRate(int d, out int count)
    {
        List<double> r = d == 2 ? history.ChargeRates(2) : history.SeenChargeRates(d); count = r.Count;
        if (r.Count < HsRatesNeeded) return -1;
        List<double> last = r.GetRange(Math.Max(0, r.Count - 5), Math.Min(5, r.Count)); last.Sort();
        return last.Count % 2 == 1 ? last[last.Count / 2] : (last[last.Count / 2 - 1] + last[last.Count / 2]) / 2;
    }

    // "About 55 min to 90%  ·  19% an hour" for a charging device: the time to the charged level, or past it to full, at ChargeRate.
    // One flat rate, so the last stretch to full, where charging slows, comes out a little short. "" when there is no rate to go by.
    string UntilCharged(int d, int percent, bool withRate)
    {
        int n; double rate = ChargeRate(d, out n);
        if (rate <= 0 || percent < 0 || percent >= 100) return "";
        int target = percent < cfg.ChargedLevel ? cfg.ChargedLevel : 100;
        double mins = (target - percent) / rate * 60;
        if (mins >= 10) mins = Math.Round(mins / 5) * 5;
        string t = mins < 60 ? Math.Max(1, Math.Round(mins)) + " min" : (int)(mins / 60) + " h" + ((int)(mins % 60) > 0 ? " " + ((int)(mins % 60)).ToString("00") : "");
        return "About " + t + " to " + (target == 100 ? "full" : target + "%") + (withRate ? "  ·  " + Math.Round(rate) + "% an hour" : "");
    }
    int HsShown { get { int n, e = HsEstimate(out n); return e >= 0 ? e : hsBattery; } }   // the level to draw: the estimate while there is one
    bool HsFull { get { int n; return HsEstimate(out n) >= 100; } }   // off on the cable and full by the estimate: no longer shown as charging
    List<Link> headsets = new List<Link>();
    List<Link> hsEvents = new List<Link>();   // the dongle's other interface, on which it says of its own accord when the ChatMix dial is turned
    // The headset's ChatMix dial and Sonar's mixer levels, for the widget and the tray panel; only asked for while one of them shows them.
    Sonar sonar = new Sonar();
    System.Windows.Forms.Timer audioTick = new System.Windows.Forms.Timer();
    int mixGame = -1, mixChat = -1, audioTicks;   // the dial: game and chat level, each 0-100 and both 100 at its centre
    int[] snPct = { -1, -1, -1, -1, -1, -1 }, snWant = { -1, -1, -1, -1, -1, -1 }, snMuteWant = { -1, -1, -1, -1, -1, -1 };   // in Sonar.Keys order
    bool[] snMuted = new bool[6];
    bool snBusy, snFailed, snAgain;
    bool ghubOn;   // Logitech G HUB is running
    string outputWant = "";   // the output device the mode in effect asked for and that was not there: switched to when it appears
    bool ggDown;   // SteelSeries GG is not running
    string outName = "", outId = "";   // Windows' default output device, by its name there
    int winVol = -1; bool winMuted;    // and its volume
    int hsBattery = -1, hsState = -1, hsWarn = 101; DateTime lastHs = DateTime.MinValue, lastHsPoll = DateTime.MinValue;
    DateTime lastHsOn = DateTime.MinValue;   // the last report that had the headset switched on

    int mouseSlot, mouseWant, mouseTries;   // active onboard slot as last reported (0 = unknown), the slot we want (0 = none), sends since it last matched

    // What we want. ruleMode is the mode the game list last asked for (-1 = none, -2 = ask again); curMode is the mode in effect
    // (-1 = unknown), which differs after a manual switch. desired is curMode's keyboard profile, 0-based (-1 = none).
    int ruleMode = -2, curMode = -1; string modeWhy = ""; DateTime startedAt = DateTime.Now;
    int desired = -1; string reason = ""; bool pendingApply; int retries; DateTime lastSend = DateTime.MinValue;
    int ticksSinceScan; bool started;

    public Hub()
    {
        configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.ini");
        history = new BatteryHistory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "battery-history.csv"));
        Reload();
        IntPtr unused = Handle;   // create the window so device-change broadcasts arrive
        unused = overlay.Handle;

        tray.Visible = true;
        tray.MouseUp += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Right) ShowFlyout(); };
        tray.MouseDoubleClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowWindow(0); };
        UpdateTray();

        rescan.Interval = 1500; rescan.Tick += delegate { rescan.Stop(); ScanLinks(); };
        tick.Interval = ScanSeconds * 1000; tick.Tick += delegate { Tick(); };
        audioTick.Interval = 1000; audioTick.Tick += delegate { AudioTick(); }; audioTick.Start();
        LoadKbDetail();
        // Windows says so the moment the output device or its volume changes (on a thread of its own): read them again at once.
        AudioOut.Watch(delegate(bool device)
        {
            try { BeginInvoke((MethodInvoker)delegate { if (device) { AudioOut.HookVolume(); if (outputWant.Length > 0) SetOutputByName(outputWant); } audioTicks = 99; AudioTick(); }); } catch { }
        });
        airpods.Changed = delegate { try { BeginInvoke((MethodInvoker)delegate { ApEars(); UpdateTray(); }); } catch { } };
        airpods.Start(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "airpods-last.txt"));
        ScanLinks();
        Tick();
        tick.Start();
    }

    protected override void SetVisibleCore(bool value) { base.SetVisibleCore(false); }

    void Reload() { cfg = Config.Load(configPath); ApplyNames(); if (curMode >= cfg.Modes.Count) curMode = -1; overlay.Corner = cfg.OverlayPosition; }

    // "actuation 0.8 mm  .  rapid trigger on 4 keys": what the active profile's keys use. Firmware v6 reported the profile-wide actuation point instead,
    // which Launcher leaves at its default while setting every key separately, so only v7's figures are shown.
    string TravelText()
    {
        if (fwVersion < 4 || kbActuation <= 0) return "";
        return "actuation " + (kbActuation / 10.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " mm" + (kbRapidKeys > 0 ? "  ·  rapid trigger on " + kbRapidKeys + (kbRapidKeys == 1 ? " key" : " keys") : "");
    }

    // The backlight a mode asks for (see Mode.Light). The keyboard refuses a change while one of its indicators is blinking (it blinks one
    // at every profile change), so the request is repeated every two seconds, a few times at most: each packet restarts the keyboard's
    // sleep countdown, and after its low-battery blink it can go on refusing for a long while.
    int lightWant = -1, lightTries; DateTime lastLightSend = DateTime.MinValue; Link kbLink;
    // The backlight as the keyboard last reported it: -1 unknown, 0 off, 1 on; brightness in percent. It is asked for when Switchboard
    // first hears from the keyboard and whenever the window is opened, and every reply to a change carries it. A change made with the
    // Fn keys in between is not noticed, and not asked after on a timer: each packet restarts the keyboard's sleep countdown.
    int lightOn = -1, lightPercent;

    void AskLight() { if (fwVersion >= 3 && kbLink != null && !kbLink.Dead) kbLink.Send(CMD, LIGHT, 0x00); }

    void SetLight(int light) { lightWant = light; lightTries = light >= 0 ? 5 : 0; SendLight(); }

    void SendLight()
    {
        if (lightTries <= 0 || lightWant < 0 || fwVersion < 3 || kbLink == null || kbLink.Dead) return;   // not yet possible: the timer comes back to it
        lightTries--; lastLightSend = DateTime.Now;
        Log("light " + (lightWant == 0 ? "off" : lightWant + "%"));
        // AF 05 <fields: 01 on/off, 10 brightness> <on> <effect> <hue> <saturation> <brightness>
        if (lightWant == 0) kbLink.Send(CMD, LIGHT, 0x01, 0x00);
        else kbLink.Send(CMD, LIGHT, 0x11, 0x01, 0x00, 0x00, 0x00, (byte)Math.Round(lightWant * 2.55));
    }

    void ApplyNames() { for (int i = 0; i < 3; i++) if (fwNames[i] != null) cfg.KbNames[i] = fwNames[i]; }

    string ModeTitle() { return curMode >= 0 ? cfg.Modes[curMode].Name : kbProfile >= 0 ? cfg.KbName(kbProfile + 1) : "?"; }

    // Puts a mode into effect. A device the mode does not name is left alone.
    void SetMode(int m, string why)
    {
        Mode md = cfg.Modes[m];
        curMode = m; modeWhy = why;
        Log("mode " + md.Name + " (" + why + ")");
        mouseWant = md.Mouse; mouseTries = 0; ApplyMouse();
        SetLight(md.Light);   // before the profile change, whose indicator would hold the light change up
        outputWant = md.Output; if (outputWant.Length > 0) SetOutputByName(outputWant);
        desired = md.Kb - 1;
        if (desired >= 0) { pendingApply = true; retries = 3; Apply(); }
        else { pendingApply = false; NoteMode(why); }
        UpdateTray();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0219 && m.WParam.ToInt32() == 0x0007) { rescan.Stop(); rescan.Start(); }   // WM_DEVICECHANGE / DBT_DEVNODES_CHANGED
        base.WndProc(ref m);
    }

    void ScanLinks()
    {
        ticksSinceScan = 0;
        links.RemoveAll(delegate(Link l) { if (l.Dead) { l.Close(); return true; } return false; });
        bool hadMouse = mice.Exists(delegate(Link l) { return l.Feat != 0; });   // a link the mouse has answered on
        mice.RemoveAll(delegate(Link l) { if (l.Dead) { l.Close(); return true; } return false; });
        // The receiver or cable the mouse answered on is gone: its last battery level is no longer a reading, so the mouse shows as not found
        // (or as not replying, if another Logitech link remains) until it answers again.
        if (hadMouse && !mice.Exists(delegate(Link l) { return l.Feat != 0; })) { mouseBattery = -1; mouseCharge = 0; Log("mouse link gone"); }
        headsets.RemoveAll(delegate(Link l) { if (l.Dead) { l.Close(); return true; } return false; });
        hsEvents.RemoveAll(delegate(Link l) { if (l.Dead) { l.Close(); return true; } return false; });
        bool cable = false;
        foreach (string path in Native.HidPaths())
        {
            if (path.IndexOf(HeadsetCableId, StringComparison.OrdinalIgnoreCase) >= 0) { cable = true; continue; }
            if (path.IndexOf(HeadsetId, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (headsets.Exists(delegate(Link l) { return string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase); })) continue;
                if (hsEvents.Exists(delegate(Link l) { return string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase); })) continue;
                Link hs = Link.TryOpen(path, delegate(Link l, byte[] p) { try { BeginInvoke(new Action<Link, byte[]>(OnHeadsetPacket), l, p); } catch { } }, false, 0xFFC0, 0x01);
                if (hs != null) { headsets.Add(hs); Log("opened headset link " + path); lastHsPoll = DateTime.Now; hs.Send(0xB0); continue; }
                Link ev = Link.TryOpen(path, delegate(Link l, byte[] p) { try { BeginInvoke(new Action<Link, byte[]>(OnHeadsetEvent), l, p); } catch { } }, false, 0xFF00, 0x01);
                if (ev != null) { hsEvents.Add(ev); Log("opened headset event link " + path); }
                continue;
            }
            if (path.IndexOf("vid_046d", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (mice.Exists(delegate(Link l) { return string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase); })) continue;
                Link mouse = Link.TryOpen(path, delegate(Link l, byte[] p) { try { BeginInvoke(new Action<Link, byte[]>(OnMousePacket), l, p); } catch { } }, true);
                if (mouse != null) { mice.Add(mouse); mouseTries = 0; Log("opened mouse link " + path); }
                continue;
            }
            if (path.IndexOf("vid_3434", StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (links.Exists(delegate(Link l) { return string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase); })) continue;
            Link link = Link.TryOpen(path, delegate(Link l, byte[] p) { try { BeginInvoke(new Action<Link, byte[]>(OnPacket), l, p); } catch { } });
            if (link != null)
            {
                links.Add(link); Log("opened " + path);
                if (firstLinkAt == DateTime.MinValue) firstLinkAt = DateTime.Now;
                link.Send(CMD, GET);
                if (link.IsCable) Probe(link);
            }
        }
        if (cable != hsCable) { hsCable = cable; Log("headset " + (cable ? "on" : "off") + " the USB cable"); }
        // Plugging or unplugging the mouse's cable moves it between links, so ask them all again.
        lastMousePoll = DateTime.Now;
        foreach (Link l in mice) PollMouse(l);
        UpdateTray();
    }

    void PollMouse(Link l)
    {
        // Device 1 is the mouse behind the receiver, FF the mouse on a cable; ask both where a feature lives until one answers.
        if (l.Feat != 0) l.Send(HPP, l.Dev, l.Feat, 0x10 | SW);   // battery status
        else { l.Send(HPP, 0x01, 0x00, SW, 0x10, 0x04); l.Send(HPP, 0xFF, 0x00, SW, 0x10, 0x04); }      // unified battery (0x1004)
        if (l.ProfFeat != 0) l.Send(HPP, l.Dev, l.ProfFeat, 0x40 | SW);   // which onboard profile is active
        else { l.Send(HPP, 0x01, 0x00, SWP, 0x81, 0x00); l.Send(HPP, 0xFF, 0x00, SWP, 0x81, 0x00); }    // onboard profiles (0x8100)
        if (l.RateFeat != 0) AskRate(l);
        else if (l.Feat != 0) { l.Send(HPP, l.Dev, 0x00, SWX, 0x80, 0x61); l.Send(HPP, l.Dev, 0x00, SWR, 0x80, 0x60); }   // report rate: extended (0x8061), else plain (0x8060)
    }

    // Reads the polling rate in effect. It belongs to the onboard slot, so it is asked again whenever the slot changes.
    // What the mouse has stored in each onboard slot, read once when the mouse is found: 16 bytes at a time from its slot directory (sector 0)
    // and then from each slot that is switched on. Layout as seen on the PRO X3 Superstrike and checked against G HUB: byte 0 polling-rate
    // index, byte 2 the default DPI step, five-byte DPI steps from byte 4, and from byte 38 three bytes per main button (left, right):
    // actuation x 4, rapid-trigger sensitivity x 4 plus 1 when on, click haptics x 4.
    // The slot's name, as G HUB writes it, is 24 UTF-16 characters from byte 0xA0; G HUB's own placeholder there is PROFILE_NAME_DEFAULT.
    class MouseSlot { public bool Enabled, Known, Clicks; public int Hz, Dpi; public string Name = ""; public int[] Act = new int[2], Haptic = new int[2], Rapid = new int[2]; }   // Rapid: the rapid-trigger sensitivity, 0 = off
    MouseSlot[] slots = new MouseSlot[6];   // 1 to 5
    byte[][] slotRaw = new byte[6][];
    List<int> slotQueue = new List<int>();   // sector * 256 + offset still to read; the first is the one asked for
    Link slotLink; DateTime slotAsked = DateTime.MinValue;

    void ReadSlots(Link l)
    {
        slotLink = l; slotQueue.Clear(); slotQueue.Add(0); slotQueue.Add(16);
        for (int i = 1; i <= 5; i++) { slots[i] = new MouseSlot(); slotRaw[i] = new byte[0xD0]; }
        AskSlot();
    }

    void AskSlot()
    {
        if (slotQueue.Count == 0 || slotLink == null) return;
        slotAsked = DateTime.Now;
        slotLink.Send(HPP, slotLink.Dev, slotLink.ProfFeat, 0x50 | SWM, 0x00, (byte)(slotQueue[0] >> 8), 0x00, (byte)slotQueue[0]);
    }

    void OnSlotData(byte[] p)
    {
        if (slotQueue.Count == 0 || p.Length < 20) return;
        int sector = slotQueue[0] >> 8, offset = slotQueue[0] & 0xFF;
        slotQueue.RemoveAt(0);
        if (sector == 0)
        {
            // Directory entries: <sector high> <sector low> <1 = switched on> FF, ended by FF FF.
            for (int i = 0; i < 4; i++)
            {
                int hi = p[4 + i * 4], lo = p[5 + i * 4];
                if (hi != 0 || lo < 1 || lo > 5) continue;
                slots[lo].Enabled = p[6 + i * 4] == 1;
                if (slots[lo].Enabled) { slotQueue.Add(lo << 8); slotQueue.Add(lo << 8 | 16); slotQueue.Add(lo << 8 | 32); slotQueue.Add(lo << 8 | 0xA0); slotQueue.Add(lo << 8 | 0xB0); slotQueue.Add(lo << 8 | 0xC0); }
            }
        }
        else
        {
            Array.Copy(p, 4, slotRaw[sector], offset, 16);
            if (offset == 0xC0) ParseSlot(sector);
        }
        if (slotQueue.Count > 0) AskSlot(); else UpdateTray();
    }

    void ParseSlot(int n)
    {
        byte[] r = slotRaw[n]; MouseSlot s = slots[n];
        s.Hz = slotLink.RateExt ? (r[0] <= 6 ? 125 << r[0] : 0) : (r[0] >= 1 && r[0] <= 8 ? 1000 / r[0] : 0);
        int step = r[2] <= 4 ? r[2] : 0;
        s.Dpi = r[4 + step * 5] | r[5 + step * 5] << 8;
        if (s.Dpi == 0xFFFF) s.Dpi = 0;
        s.Clicks = true;
        for (int b = 0; b < 2; b++)
        {
            int act = r[38 + b * 3], rapid = r[39 + b * 3], haptic = r[40 + b * 3];
            if (act == 0 || act > 40 || act % 4 != 0 || rapid > 41 || haptic > 40 || haptic % 4 != 0) s.Clicks = false;   // not this layout: say nothing about clicks
            s.Act[b] = act / 4; s.Rapid[b] = (rapid & 1) != 0 ? rapid / 4 : 0; s.Haptic[b] = haptic / 4;
        }
        string name = System.Text.Encoding.Unicode.GetString(r, 0xA0, 48);
        int end = name.IndexOfAny(new char[] { '\0', '￿' }); if (end >= 0) name = name.Substring(0, end);
        s.Name = name == "PROFILE_NAME_DEFAULT" ? "Default" : name.Trim();
        s.Known = true;
        Log("mouse slot " + n + " (" + SlotName(n) + "): " + SlotText(n, true));
    }

    // "Actuation 2 / 3  .  rapid trigger 1 / 0  .  haptics 2 / 2" (left / right button, rapid trigger 0 = off), or "Actuation 5  .  rapid trigger off  .  haptics 3".
    // "" when the slot's click settings are not known.
    string ClickText(int n)
    {
        MouseSlot s = n >= 1 && n <= 5 ? slots[n] : null;
        if (s == null || !s.Known || !s.Clicks) return "";
        // Buttons set independently show every value as a pair; buttons set alike show each value once.
        if (s.Act[0] != s.Act[1] || s.Rapid[0] != s.Rapid[1] || s.Haptic[0] != s.Haptic[1])
            return "Actuation " + s.Act[0] + " / " + s.Act[1] + "  ·  rapid trigger " + s.Rapid[0] + " / " + s.Rapid[1] + "  ·  haptics " + s.Haptic[0] + " / " + s.Haptic[1];
        return "Actuation " + s.Act[0] + "  ·  rapid trigger " + (s.Rapid[0] > 0 ? s.Rapid[0].ToString() : "off") + "  ·  haptics " + s.Haptic[0];
    }

    // The slot's name from the mouse, or "Slot 2" when it has none or it has not been read yet.
    string SlotName(int n)
    {
        MouseSlot s = n >= 1 && n <= 5 ? slots[n] : null;
        return s != null && s.Name.Length > 0 ? s.Name : "Slot " + n;
    }

    // "2000 Hz  .  1200 DPI", with the click settings after it when asked for.
    string SlotText(int n, bool clicks)
    {
        MouseSlot s = n >= 1 && n <= 5 ? slots[n] : null;
        if (s == null) return "";
        if (!s.Known) return slotQueue.Count == 0 && slotLink != null && !s.Enabled ? "Not in use on the mouse" : "";
        string t = (s.Hz > 0 ? s.Hz + " Hz" : "") + (s.Hz > 0 && s.Dpi > 0 ? "  ·  " : "") + (s.Dpi > 0 ? s.Dpi + " DPI" : "");
        string c = clicks ? ClickText(n) : "";
        return c.Length > 0 ? t + (t.Length > 0 ? "  ·  " : "") + "a" + c.Substring(1) : t;
    }

    void AskRate(Link l) { if (l.RateFeat != 0) l.Send(HPP, l.Dev, l.RateFeat, (byte)((l.RateExt ? 0x20 : 0x10) | (l.RateExt ? SWX : SWR))); }

    // Switches the mouse to the slot we want. After three sends that did not take (the mouse is asleep, or the slot is disabled)
    // it slows to one try every thirty seconds, so a mouse that was asleep when the mode changed still gets its slot when it wakes.
    void ApplyMouse()
    {
        double since = (DateTime.Now - lastMouseSet).TotalSeconds;
        if (mouseWant <= 0 || mouseSlot <= 0 || mouseSlot == mouseWant || since < (mouseTries >= 3 ? 30 : 2)) return;
        if (mouseTries < 3) mouseTries++;
        lastMouseSet = DateTime.Now;
        Log("mouse slot " + mouseSlot + " -> " + mouseWant);
        foreach (Link l in mice) if (l.ProfFeat != 0) l.Send(HPP, l.Dev, l.ProfFeat, 0x30 | SW, 0x00, (byte)mouseWant);
    }

    void OnMousePacket(Link l, byte[] p)
    {
        if (p.Length < 8 || p[0] != HPP) return;
        if (p[2] == 0x00 && p[3] == SW)   // reply to our feature lookup; index 0 = this device has no such feature
        {
            if (p[4] != 0 && l.Feat == 0) { l.Dev = p[1]; l.Feat = p[4]; Log("mouse battery feature at index " + p[4] + " on device " + p[1].ToString("X2")); PollMouse(l); }
            return;
        }
        if (p[2] == 0x00 && p[3] == SWP)
        {
            if (p[4] != 0 && l.ProfFeat == 0) { l.Dev = p[1]; l.ProfFeat = p[4]; mouseTries = 0; Log("mouse profile feature at index " + p[4] + " on device " + p[1].ToString("X2")); l.Send(HPP, l.Dev, l.ProfFeat, 0x40 | SW); ReadSlots(l); }
            return;
        }
        if (p[2] == 0x00 && (p[3] == SWX || p[3] == SWR))   // reply to a report-rate feature lookup; the extended feature wins if both exist
        {
            bool ext = p[3] == SWX;
            if (p[4] != 0 && p[1] == l.Dev && (l.RateFeat == 0 || (ext && !l.RateExt)))
            { l.RateFeat = p[4]; l.RateExt = ext; Log("mouse report-rate feature (" + (ext ? "8061" : "8060") + ") at index " + p[4]); AskRate(l); }
            return;
        }
        if (l.RateFeat != 0 && p[1] == l.Dev && p[2] == l.RateFeat)
        {
            // Extended: a rate index, 0 = 125 Hz doubling up to 6 = 8000 Hz. Plain: the report interval in milliseconds.
            int hz = 0;
            if (l.RateExt && p[3] == (0x20 | SWX) && p[4] <= 6) hz = 125 << p[4];
            else if (!l.RateExt && p[3] == (0x10 | SWR) && p[4] >= 1 && p[4] <= 8) hz = 1000 / p[4];
            if (hz > 0 && hz != mouseRateHz) { mouseRateHz = hz; Log("mouse report rate " + hz + " Hz"); UpdateTray(); }
            return;
        }
        if (l.ProfFeat != 0 && p[1] == l.Dev && p[2] == l.ProfFeat)
        {
            if (p[3] == (0x50 | SWM)) { if (l == slotLink) OnSlotData(p); return; }
            if ((p[3] & 0xF0) == 0x40)   // the active slot: 00 <slot>
            {
                if (slotQueue.Count > 0 && l == slotLink && (DateTime.Now - slotAsked).TotalSeconds > 3) AskSlot();   // a read went unanswered: ask again
                if (p[5] != mouseSlot) mouseRateHz = 0;   // the rate goes with the slot: unknown until read again
                mouseSlot = p[5]; lastMouse = DateTime.Now;
                if (mouseSlot == mouseWant) mouseTries = 0;
                Log("mouse on slot " + mouseSlot);
                AskRate(l);
                ApplyMouse(); UpdateTray();
            }
            else if (p[3] == (0x30 | SW) || p[3] == 0x00) l.Send(HPP, l.Dev, l.ProfFeat, 0x40 | SW);   // our switch was accepted, or the mouse reports a change: read the slot back
            return;
        }
        // A status reply (to us or to G HUB), or the mouse's own unprompted battery event: <percent> <level> <charging> <external power>
        if (l.Feat == 0 || p[1] != l.Dev || p[2] != l.Feat || ((p[3] & 0xF0) != 0x10 && p[3] != 0x00)) return;
        Log("mouse " + BitConverter.ToString(p, 0, 8));
        int chargeBefore = mouseCharge;
        mouseBattery = p[4]; mouseCharge = p[6]; lastMouse = DateTime.Now;
        if (cfg.ChargedNotice && (chargeBefore == 1 || chargeBefore == 2) && mouseCharge == 3 && !levelShown[1])
            NoteCharged("Mouse", 100, false);
        CheckChargeLevel(1, "Mouse", mouseCharge != 0, mouseCharge == 1 || mouseCharge == 2, mouseBattery);
        if (cfg.LowBattery.Count > 0)
        {
            if (mouseCharge != 0 || mouseBattery > cfg.LowBattery[0] + 5) mouseWarn = 101;
            else
            {
                int hit = 101;
                foreach (int t in cfg.LowBattery) if (mouseBattery <= t) hit = t;
                if (hit < mouseWarn) { mouseWarn = hit; NoteLow("Mouse", mouseBattery); }
            }
        }
        UpdateTray();
    }

    // Whether the widget or the tray panel is on screen: only then is a change in the audio worth drawing.
    bool AudioOnScreen() { return (cfg.Widget && widget != null && !widget.IsDisposed && widget.Visible) || (flyout != null && !flyout.IsDisposed && flyout.Visible); }

    // The dongle's own word that the ChatMix dial was turned: 45 <game> <chat>, each 0-100 (seen 2026-12-05, every step of the dial,
    // with nothing asked). So the dial needs no polling.
    void OnHeadsetEvent(Link l, byte[] p)
    {
        if (p.Length < 3 || p[0] != 0x45 || p[1] > 100 || p[2] > 100) return;
        if (p[1] == mixGame && p[2] == mixChat) return;
        mixGame = p[1]; mixChat = p[2];
        if (AudioOnScreen()) UpdateTray();
    }

    void OnHeadsetPacket(Link l, byte[] p)
    {
        if (p.Length < 4 || p[0] != 0xB0) return;
        lastHs = DateTime.Now;
        if (p[3] != 0) lastHsOn = DateTime.Now;   // state 0 is the dongle answering for a headset that is off
        int mg = p.Length >= 6 && p[3] != 0 && p[4] <= 100 && p[5] <= 100 ? p[4] : -1, mc = mg >= 0 ? p[5] : -1;
        bool mixMoved = mg != mixGame || mc != mixChat;
        mixGame = mg; mixChat = mc;
        if (p[2] == hsBattery && p[3] == hsState)   // GG's polling repeats the same report every few seconds
        {
            if (mixMoved && AudioOnScreen()) UpdateTray();
            return;
        }
        Log("headset " + BitConverter.ToString(p, 0, 6));
        hsBattery = p[2]; hsState = p[3];
        CheckChargeLevel(2, "Headset", hsState == 1, hsState == 1, hsBattery);   // the headset has no "charged" state of its own that we know of
        if (cfg.LowBattery.Count > 0 && hsBattery <= 100)
        {
            if (hsState != 3 || hsBattery > cfg.LowBattery[0] + 5) { if (hsState != 0) hsWarn = 101; }   // switching the headset off does not re-arm the warning
            else
            {
                int hit = 101;
                foreach (int t in cfg.LowBattery) if (hsBattery <= t) hit = t;
                if (hit < hsWarn) { hsWarn = hit; NoteLow("Headset", hsBattery); }
            }
        }
        UpdateTray();
    }

    // Over USB, stock firmware answers the standard version query but not ours; that tells the two apart.
    void Probe(Link l) { l.ProbeAt = DateTime.Now; l.Send(VIA_VERSION); }

    void CheckProbes()
    {
        foreach (Link l in links)
        {
            if (l.ProbeAt == DateTime.MinValue || (DateTime.Now - l.ProbeAt).TotalSeconds < 3) continue;
            bool via = l.LastVia >= l.ProbeAt, ours = l.LastStatus >= l.ProbeAt;
            l.ProbeAt = DateTime.MinValue;
            if (via && !ours && !stockFirmware)
            {
                stockFirmware = true;
                Log("stock firmware detected on " + l.Path);
                NoteProblem("Keyboard is on stock firmware", "Profile switching and battery need the custom firmware flashed again");
            }
        }
    }

    void SendAll(params byte[] cmd) { Log("send " + BitConverter.ToString(cmd) + " to " + links.Count + " link(s)"); foreach (Link l in links) l.Send(cmd); lastSend = DateTime.Now; }

    void Tick()
    {
        CheckProbes();
        // Only worth asking Windows once a pair has been heard near by.
        bool apNear = airpods.Last != null && (DateTime.Now - airpods.Last.Seen).TotalMinutes < 10;
        bool apWas = apConnected;
        apConnected = apNear && BtPaired.AirPodsConnected();
        // Just connected: make them the output device, if that is wanted. Their sound device can take a moment to appear, so a few ticks are given to it.
        if (apConnected && !apWas && cfg.AirPodsOutput) apOutTries = 6;
        if (!apConnected) apOutTries = 0;
        if (apOutTries > 0)
        {
            apOutTries--;
            KeyValuePair<string, string> pods = AudioOut.Devices().Find(delegate(KeyValuePair<string, string> d) { return d.Value.IndexOf("AirPods", StringComparison.OrdinalIgnoreCase) >= 0; });
            if (pods.Key != null)
            {
                apOutTries = 0;
                if (outName.IndexOf("AirPods", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    outputWant = "";   // as when one is chosen by hand: what the mode asked for is over
                    Log("AirPods connected: output " + pods.Value + (AudioOut.SetDefault(pods.Key) ? "" : ": could not be made the default"));
                }
            }
        }
        HashSet<string> running = Native.RunningExeNames();
        // Logitech G HUB, while it runs, takes the mouse over and the onboard slots no longer switch: say so until it is closed.
        bool ghub = running.Contains("lghub_agent.exe") || running.Contains("lghub.exe");
        // And SteelSeries GG the other way round: Sonar's levels and devices are only there while it runs.
        bool gg = running.Contains("SteelSeriesGG.exe") || running.Contains("SteelSeriesSonar.exe");
        if (gg == ggDown) { ggDown = !gg; UpdateTray(); }
        if (ghub != ghubOn) { ghubOn = ghub; Log("G HUB " + (ghub ? "is running" : "closed")); UpdateTray(); }
        if (paused) { pendingApply = false; started = true; ApplyMouse(); KeepAlive(); UpdateTray(); return; }

        // Which listed game, if any, is running?
        int want = cfg.DefaultMode; string why = "";
        if (cfg.Games.Count > 0)
        {
            foreach (KeyValuePair<string, int> g in cfg.Games)
                if (running.Contains(g.Key)) { want = g.Value - 1; why = g.Key; break; }
        }

        if (want != ruleMode || why != reason)
        {
            bool idleStartup = !started && why.Length == 0;   // on startup with no game running, leave the devices as they are; the mode is read off the keyboard
            ruleMode = want; reason = why;
            Log("want mode index " + want + " reason '" + why + "' kb=" + kbProfile + " idleStartup=" + idleStartup);
            if (want < 0 || idleStartup) pendingApply = false;
            else SetMode(want, why.Length > 0 ? why : "No game running");
        }
        else if (pendingApply && retries > 0 && (DateTime.Now - lastSend).TotalSeconds >= 2) { retries--; Apply(); }
        if (lightTries > 0 && (DateTime.Now - lastLightSend).TotalSeconds >= 2) SendLight();
        started = true;
        // No keyboard to read the mode off (off, asleep or absent): go by the game list, so that the mouse is still set.
        if (curMode < 0 && ruleMode >= 0 && lastStatus == DateTime.MinValue && (DateTime.Now - startedAt).TotalSeconds >= 10)
        {
            curMode = ruleMode; modeWhy = reason.Length > 0 ? reason : "No game running";
            mouseWant = cfg.Modes[curMode].Mouse; mouseTries = 0;
            Log("mode " + cfg.Modes[curMode].Name + " (no keyboard)");
        }
        ApplyMouse();
        KeepAlive();
        UpdateTray();
    }

    void KeepAlive()
    {
        // Any command from the PC restarts the keyboard's sleep timer, so this keeps it awake while a listed game runs.
        if (!paused && reason.Length > 0 && cfg.KeepAwakeMinutes > 0 && links.Count > 0 && (DateTime.Now - lastSend).TotalMinutes >= cfg.KeepAwakeMinutes) SendAll(CMD, GET);

        // On a cable the keyboard does not report on its own, so ask it now and then (USB only; no radio traffic).
        if ((DateTime.Now - lastStatus).TotalMinutes >= 5 && (DateTime.Now - lastCablePoll).TotalMinutes >= 5)
        {
            lastCablePoll = DateTime.Now;
            foreach (Link l in links) if (l.IsCable) { l.Send(CMD, GET); Probe(l); }
        }

        // The mouse reports changes on its own; this finds it after it was off or asleep, and refreshes a reading older than five minutes.
        if (mice.Count > 0 && (DateTime.Now - lastMousePoll).TotalSeconds >= 60)
        {
            lastMousePoll = DateTime.Now;
            foreach (Link l in mice) if (l.Feat == 0 || (DateTime.Now - lastMouse).TotalMinutes >= 5) PollMouse(l);
        }

        // With SteelSeries GG running and the headset on, GG's polling keeps the reading fresh. GG stops polling when the headset
        // is off, and may not be running at all, so otherwise ask the dongle ourselves (USB only; it answers for a switched-off headset).
        if (headsets.Count > 0 && (DateTime.Now - lastHs).TotalSeconds >= 20 && (DateTime.Now - lastHsPoll).TotalSeconds >= 20)
        {
            lastHsPoll = DateTime.Now;
            foreach (Link l in headsets) l.Send(0xB0);
        }
        // Off on the cable the headset's level is only estimated, so there the "charged to" notice goes by the estimate.
        if (hsState == 0) { int n = 0, est = hsCable ? HsEstimate(out n) : -1; CheckChargeLevel(2, "Headset", hsCable, est >= 0, est, true); }
        CableReminder(0, "Keyboard", usbPower, chargeState == 2 || levelShown[0]);
        CableReminder(1, "Mouse", mouseCharge != 0, mouseCharge == 3 || levelShown[1]);
        CableReminder(2, "Headset", HsCharging, levelShown[2] || HsFull || (hsState == 1 && hsBattery == 100));   // off on the cable with no estimate yet, there is no telling

        if (hsEvents.Exists(delegate(Link l) { return l.Dead; }) || links.Exists(delegate(Link l) { return l.Dead; }) || mice.Exists(delegate(Link l) { return l.Dead; }) || headsets.Exists(delegate(Link l) { return l.Dead; }) || (links.Count == 0 && ++ticksSinceScan >= 10)) ScanLinks();
    }

    void Apply()
    {
        if (desired < 0) { pendingApply = false; return; }
        if (kbProfile == desired) { Confirmed(); return; }
        SendAll(CMD, SELECT, (byte)desired);
    }

    void Confirmed()
    {
        bool announce = pendingApply;
        pendingApply = false;
        if (announce) NoteMode(modeWhy);
    }

    void OnPacket(Link from, byte[] p)
    {
        if (p.Length >= 3 && p[0] == VIA_VERSION && p[1] == 0x00) { from.LastVia = DateTime.Now; return; }   // standard version reply

        // AF <81|82|83> <result> <version> <battery> <flags> <profile> <count> <transport> [<charge> <mV lo> <mV hi> <lock mask>]
        if (p.Length < 13 || p[0] != CMD || (p[1] & 0x80) == 0) return;
        if (p[1] == (GETNAME | 0x80))   // AF 84 <result> <index> <name, 28 bytes, zero padded>; Launcher stores it as 16-bit characters, high byte first
        {
            if (p.Length < 32 || p[2] != 0 || p[3] >= 3) return;
            int len = 0; while (len < 28 && (p[4 + len] != 0 || p[5 + len] != 0)) len += 2;
            string name = System.Text.Encoding.BigEndianUnicode.GetString(p, 4, len).Trim();
            if (name.Length > 0 && name != fwNames[p[3]]) { Log("profile " + (p[3] + 1) + " is named " + name); fwNames[p[3]] = name; ApplyNames(); UpdateTray(); }
            return;
        }
        if (p[1] == (LIGHT | 0x80))   // AF 85 <result> <on> <effect> <hue> <saturation> <brightness> ...: result 1 = refused for now
        {
            Log("light reply " + (p[2] == 0 ? "ok" : "refused") + ", on " + p[3] + ", brightness " + p[7]);
            if (p[2] == 0) lightTries = 0;
            // A refusal means an indicator has the light on for a moment: what it reports then is not the setting.
            if (p[2] == 0 && p.Length >= 8) { lightOn = p[3] != 0 ? 1 : 0; lightPercent = (int)Math.Round(p[7] / 2.55); UpdateTray(); }
            return;
        }
        if (p[1] > 0x83 && p[1] != 0x86 && p[1] != 0x87) return;   // not a status packet
        Log("recv " + BitConverter.ToString(p, 0, 13));
        int before = kbProfile, chargeBefore = chargeState, batteryBefore = battery, mvBefore = millivolts; bool powerBefore = usbPower;
        usbPower = (p[5] & 1) != 0; kbProfile = p[6]; lastStatus = from.LastStatus = DateTime.Now;
        // In cable mode the keyboard does not measure its battery, so keep the last wireless reading instead.
        onCable = p[8] == 1;
        if (!onCable) battery = p[4];
        else if (battery < 0) battery = history.LastLevel(0);   // started while in cable mode: go by the last level on record
        fwVersion = p[3]; stockFirmware = false; kbLink = from;
        if (fwVersion >= 2)
        {
            chargeState = p[9]; millivolts = p[10] | (p[11] << 8); kbLockMask = p[12];
            if (fwVersion >= 3 && p.Length >= 22)
            {
                if (fwVersion >= 4) { kbActuation = p[13]; kbRapidKeys = p[14]; if (kbProfile >= 0 && kbProfile < 3) { string seen = TravelText(); if (seen.Length > 0 && seen != kbDetail[kbProfile]) { kbDetail[kbProfile] = seen; SaveKbDetail(); } } } fwBuild = p[17]; rawMillivolts = p[18] | (p[19] << 8);
                Log("raw " + rawMillivolts + " mV, corrected " + millivolts + " mV");
                // Names only change in Keychron Launcher, so they are asked for once and again at each profile change. Not on a timer:
                // every packet the keyboard receives restarts its sleep countdown.
                if (namesAsked == DateTime.MinValue) from.Send(CMD, LIGHT, 0x00);   // the backlight, once
                if (namesAsked == DateTime.MinValue || before != kbProfile)
                {
                    namesAsked = DateTime.Now;
                    for (byte i = 0; i < 3; i++) from.Send(CMD, GETNAME, i);   // only over the link the keyboard just answered on
                }
            }
            // The keyboard keeps the lock choice in memory only, so send it again whenever it differs (e.g. after a restart).
            if (kbLockMask != cfg.WinLockMask && (DateTime.Now - lastLockSend).TotalSeconds >= 2) SendLock();
            // Unplugging also reads as "complete" for a moment (the charger stops before USB power is seen to go),
            // so the notice waits a few seconds and is shown only if the keyboard is still plugged in and complete.
            if (cfg.ChargedNotice && chargeBefore == 1 && chargeState == 2 && !levelShown[0])
            {
                if (chargedWait == null)
                {
                    chargedWait = new System.Windows.Forms.Timer(); chargedWait.Interval = 5000;
                    chargedWait.Tick += delegate { chargedWait.Stop(); if (usbPower && chargeState == 2 && !levelShown[0]) NoteCharged("Keyboard", 100, false); };
                }
                chargedWait.Stop(); chargedWait.Start();
            }
        }
        else chargeState = usbPower ? 1 : 0;
        // Plugging in shows how far the charger lifts the reading: the same battery, read just before and in the first minute and a half after.
        if (!powerBefore && usbPower)
        {
            plugAt = DateTime.Now; plugBase = batteryBefore; plugBaseMv = mvBefore; startRawMv = -1; liftLogged = false;
            double el, ep;
            if (history.EndLift(0, out el, out ep)) { endRawMv = MvFromPercent(ep); endLiftMv = (int)Math.Round(el * 600 / 80); }
            else endRawMv = endLiftMv = -1;
            Log("plugged in; end-of-charge lift " + (endLiftMv < 0 ? "not known yet" : endLiftMv + " mV at raw " + endRawMv + " mV"));
        }
        if (powerBefore && !usbPower) { plugBase = -1; plugBaseMv = -1; }
        if (usbPower && chargeState == 1 && !onCable && plugBase >= 0 && (DateTime.Now - plugAt).TotalSeconds <= 90)
        {
            bool first = (DateTime.Now - plugAt).TotalSeconds < 3;   // the first reading replaces the last plug-in's figure; later ones only raise it
            int lift = plugBaseMv > 0 && millivolts > 0 ? millivolts - plugBaseMv : 0, jump = battery < 100 ? battery - plugBase : 0;
            if (lift > 0 && lift <= 300 && (lift > kbLiftMv || first)) { kbLiftMv = lift; startRawMv = millivolts; Log("plug-in lift " + lift + " mV at raw " + millivolts + " mV"); }
            if (jump > 0 && jump <= 30 && (jump > kbChargeOffset || first)) kbChargeOffset = jump;
        }
        // Once the plug-in lift is settled, keep it: it grows as the battery's internal resistance rises with age, so over months it is
        // a sign of the battery's health. keyboard-lift.csv: time plugged in, voltage before (mV), lift (mV), level before (%).
        if (!liftLogged && startRawMv >= 0 && usbPower && (DateTime.Now - plugAt).TotalSeconds > 90)
        {
            liftLogged = true;
            try
            {
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "keyboard-lift.csv"),
                    plugAt.ToString("yyyy-MM-ddTHH:mm:ss") + "," + plugBaseMv + "," + kbLiftMv + "," + plugBase + Environment.NewLine);
            }
            catch { }
        }
        // No battery reading in cable mode: the notice above covers that. Without a voltage to go by, a reading of 100 while still charging
        // is as high as the estimate goes, so it counts as the level being reached.
        bool byVoltage = fwVersion >= 2 && millivolts > 0;
        CheckChargeLevel(0, "Keyboard", usbPower, chargeState == 1 && !onCable, !byVoltage && battery >= 100 && cfg.ChargedLevel < 100 ? Math.Max(KbLevel, cfg.ChargedLevel) : KbLevel);

        if (pendingApply)
        {
            if (kbProfile == desired) Confirmed();
            else if ((DateTime.Now - lastSend).TotalSeconds >= 1) SendAll(CMD, SELECT, (byte)desired);   // e.g. keyboard just woke up
        }
        else
        {
            // The keyboard is on a profile the current mode does not use: Fn+P+Z/X/C on the keyboard, or it was that way
            // when we started. Move to the first mode that uses that profile, so that the mouse follows.
            if (curMode < 0 || (cfg.Modes[curMode].Kb > 0 && cfg.Modes[curMode].Kb != kbProfile + 1))
            {
                int m = cfg.ModeForKeyboard(kbProfile + 1);
                if (m != curMode)
                {
                    curMode = m;
                    if (m >= 0) { modeWhy = "Follows the keyboard"; mouseWant = cfg.Modes[m].Mouse; mouseTries = 0; Log("mode " + cfg.Modes[m].Name + " (follows keyboard)"); ApplyMouse(); SetLight(cfg.Modes[m].Light); }
                }
            }
            if (before >= 0 && kbProfile != before && kbProfile < 3)
            {
                Log("manual switch to index " + kbProfile);
                NoteMode(p[1] == 0x81 ? "Switched on the keyboard" : "Switched manually");
            }
        }
        CheckBattery();
        if (fwVersion < 2) CheckCharged();
        UpdateTray();
    }

    void CheckBattery()
    {
        if (battery < 0 || battery > 100 || cfg.LowBattery.Count == 0) return;
        if (usbPower || battery > cfg.LowBattery[0] + 5) { shownWarn = 101; return; }
        int hit = 101;
        foreach (int t in cfg.LowBattery) if (battery <= t) hit = t;   // list is highest first, so this ends on the lowest threshold reached
        if (hit < shownWarn)
        {
            shownWarn = hit;
            NoteLow("Keyboard", battery);
        }
    }
    int shownWarn = 101;

    void SendLock() { lastLockSend = DateTime.Now; SendAll(CMD, SETLOCK, (byte)cfg.WinLockMask); }

    DateTime lastCablePoll = DateTime.MinValue, fullSince = DateTime.MinValue; bool chargedShown; System.Windows.Forms.Timer chargedWait;
    void CheckCharged()
    {
        if (!usbPower) { fullSince = DateTime.MinValue; chargedShown = false; return; }
        if (battery < 100) { fullSince = DateTime.MinValue; return; }
        if (fullSince == DateTime.MinValue) fullSince = DateTime.Now;
        if (cfg.ChargedNotice && !chargedShown && !levelShown[0] && (DateTime.Now - fullSince).TotalMinutes >= 10)
        {
            chargedShown = true;
            NoteCharged("Keyboard", 100, false);
        }
    }

    // One notice per time on the cable (0 = keyboard, 1 = mouse, 2 = headset), when a charging device climbs to charged_level.
    // It must have been seen below the level first, so plugging in a device that is already above it says nothing.
    // Once shown, the device's own "finished charging" notices are skipped until it is unplugged.
    bool[] levelShown = new bool[3], belowLevel = new bool[3];
    void CheckChargeLevel(int dev, string name, bool plugged, bool charging, int percent, bool estimated = false)
    {
        if (!plugged) { levelShown[dev] = belowLevel[dev] = false; return; }
        if (!charging || percent < 0 || percent > 100) return;
        if (percent < cfg.ChargedLevel) { belowLevel[dev] = true; return; }
        if (!cfg.ChargedNotice || levelShown[dev] || !belowLevel[dev]) return;
        levelShown[dev] = true;
        NoteCharged(name, percent, true, estimated);
    }

    // A battery that sits full on the cable wears faster, so one reminder per time on the cable, cable_reminder_hours after the device
    // was charged: it reached charged_level (the "charged to" notice) or reported that charging had finished.
    DateTime[] chargedSince = new DateTime[3]; bool[] reminded = new bool[3];
    void CableReminder(int dev, string name, bool plugged, bool charged)
    {
        if (!plugged) { chargedSince[dev] = DateTime.MinValue; reminded[dev] = false; return; }
        if (!charged || cfg.CableReminderHours <= 0 || reminded[dev]) return;
        if (chargedSince[dev] == DateTime.MinValue) { chargedSince[dev] = DateTime.Now; return; }
        if ((DateTime.Now - chargedSince[dev]).TotalHours < cfg.CableReminderHours) return;
        reminded[dev] = true;
        double mins = (DateTime.Now - chargedSince[dev]).TotalMinutes; int h = (int)Math.Round(mins / 60);
        var n = new Note(); n.Title = name + " still on the cable"; n.Seconds = 10;
        n.Detail = "Charged " + (mins < 60 ? Math.Round(mins) + " minutes" : h + (h == 1 ? " hour" : " hours")) + " ago. Unplugging spares the battery";
        overlay.Post(n);
        Log(name + " cable reminder");
        UpdateTray();   // from here until it is unplugged, its state says so too (StillOnCable)
    }

    // After the reminder, until the device is unplugged, its state on the Devices page, the widget and the tray panel reads
    // "Still on the cable", in case the note was missed, and its card says how long ago it was charged.
    bool StillOnCable(DeviceInfo di, int dev)
    {
        if (!reminded[dev]) return false;
        double mins = (DateTime.Now - chargedSince[dev]).TotalMinutes;
        di.State = "Still on the cable"; di.StateKind = 3;
        di.Add("Charged", (mins < 60 ? Math.Round(mins) + " min" : Math.Round(mins / 60) + " h") + " ago  ·  unplug to spare the battery");
        return true;
    }

    void UpdateTray()
    {
        // Battery history for the time-left estimate. A headset that is off only repeats its last level, so it is left out.
        if (lastStatus != DateTime.MinValue) history.Record(0, battery, usbPower);
        history.Record(1, mouseBattery, mouseCharge != 0);
        // While the headset is off its level is only the last one known, so it is not recorded; except on the cable, where that is the
        // level the charge started from. Unplugged while still off, the level is not known: a marker ends the charge until it is switched on.
        if (hsState > 0) history.Record(2, hsBattery, hsState == 1 || hsCable);
        else if (hsState == 0 && hsCable) history.Record(2, hsBattery, true);
        else if (hsState == 0 && history.LastPlugged(2)) history.RecordUnknown(2);
        bool stale = lastStatus == DateTime.MinValue || (DateTime.Now - lastStatus).TotalMinutes > 7;
        string text;
        if (links.Count == 0) text = "K10 HE: receiver not found";
        else if (stockFirmware) text = "K10 HE: stock firmware" + NL + "Custom firmware needed";
        else if (lastStatus == DateTime.MinValue)
            text = (DateTime.Now - firstLinkAt).TotalSeconds < 10 ? "K10 HE: waiting for keyboard" : "K10 HE: no reply" + NL + "Off, asleep or on stock firmware";
        else
        {
            string charge = chargeState == 2 ? "charged" : chargeState == 1 ? "charging" : "";
            text = "Mode: " + ModeTitle() + NL + "Keyboard: "
                 + (onCable ? (charge.Length > 0 ? charge : "on cable") + " (cable mode)" : (KbLevel != battery ? "about " : "") + KbLevel + "%" + (charge.Length > 0 ? " (" + charge + ")" : "")) + ", " + cfg.KbName(kbProfile + 1);
            if (pendingApply) text += NL + "Switching mode";
            else if (paused) text += NL + "Auto-switch paused";
            else if (stale) text += NL + "Keyboard asleep";
        }
        if (!text.StartsWith("Mode: ") && curMode >= 0) text = "Mode: " + ModeTitle() + NL + text;   // keyboard missing, mouse still follows the mode
        bool mouseSeen = mouseBattery >= 0 && mouseBattery <= 100;
        bool mouseStale = (DateTime.Now - lastMouse).TotalMinutes > 11;
        if (mouseSeen)
            text += NL + "Mouse: " + mouseBattery + "%" + (mouseCharge == 3 ? " (charged)" : mouseCharge != 0 ? " (charging)" : mouseStale ? " (asleep or off)" : "") + (mouseSlot > 0 ? ", " + SlotName(mouseSlot) : "");
        AirPodsReading ap = ApFresh();
        if (ap != null && ApLevel(ap) >= 0) history.Record(3, ApLevel(ap), ap.LeftCharging || ap.RightCharging);
        // AirPods take the headset's place while they are connected to this PC: on the icon here, and in BuildStatus on the
        // Devices page, the tray panel and the widget. The headset is back the moment they disconnect.
        bool apTop = ap != null && apConnected && ApLevel(ap) >= 0;
        bool ring = (headsets.Count > 0 && hsState >= 0) || apTop;   // with a headset there are three batteries: draw them as a ring in thirds
        bool hsOff = hsState == 0, hsKnown = hsBattery >= 0 && hsBattery <= 100;
        if (ring)
            text += NL + "Headset: " + (!hsKnown ? (hsOff ? "off" : "?") : (hsOff && hsCable && HsShown != hsBattery ? "about " + HsShown : hsBattery.ToString()) + "%" + (hsOff ? (hsCable ? (HsFull ? " (off, charged)" : " (off, charging)") : " (off)") : hsState == 1 ? " (charging)" : ""));
        SetTrayText(text);
        if (ap != null && apConnected) text += NL + "AirPods: " + (ap.Left >= 0 ? "L " + ap.Left + "%" : "") + (ap.Left >= 0 && ap.Right >= 0 ? ", " : "") + (ap.Right >= 0 ? "R " + ap.Right + "%" : "");
        iRing = ring; iMouseSeen = mouseSeen; iMouseStale = mouseStale; iHsOff = hsOff; iStale = stale; iApTop = apTop;
        DrawIcon();
        if ((window != null && !window.IsDisposed) || (flyout != null && !flyout.IsDisposed) || cfg.Widget || (widget != null && widget.Visible))   // the open window, tray panel and widget follow the tray icon
        {
            HubStatus now = BuildStatus();
            SyncWidget(now);
            if (window != null && !window.IsDisposed) window.SetStatus(now);
            if (flyout != null && !flyout.IsDisposed) flyout.SetStatus(now);
        }
    }

    // What the icon last showed, so the pulse timer can redraw it without rebuilding the tooltip.
    bool iRing, iMouseSeen, iMouseStale, iHsOff, iStale, iApTop;

    // AirPods: listened for from the start; whether they are connected to this PC is asked of Windows on each tick.
    AirPodsWatch airpods = new AirPodsWatch();
    bool apConnected; int apOutTries;
    // The last reading, if it is recent enough to stand for now: they broadcast every second or so while out of the case.
    AirPodsReading ApFresh() { AirPodsReading r = airpods.Last; return r != null && (DateTime.Now - r.Seen).TotalSeconds < 120 ? r : null; }
    // A bud taken out of the ear pauses what is playing, and one put back resumes what that paused: only while the setting is on,
    // the AirPods are connected here and Windows is playing through them.
    int apEars = -1;
    void ApEars()
    {
        AirPodsReading r = ApFresh();
        int ears = r == null ? -1 : (r.LeftInEar ? 1 : 0) + (r.RightInEar ? 1 : 0), before = apEars;
        apEars = ears;
        if (before < 0 || ears < 0 || ears == before || !cfg.AirPodsPause || !apConnected) return;
        if (outName.IndexOf("AirPods", StringComparison.OrdinalIgnoreCase) < 0) return;
        Log("AirPods in ear " + before + " -> " + ears);
        if (ears < before) MediaControl.PauseAll(); else MediaControl.ResumePaused();
    }

    // One figure for the pair: the lower bud, which is the one that runs out first.
    // A bud whose level is only remembered (shut in the case) is left out while the other one is reporting.
    static int ApLevel(AirPodsReading r)
    {
        int l = r.LeftOld && !r.RightOld && r.Right >= 0 ? -1 : r.Left, rt = r.RightOld && !r.LeftOld && r.Left >= 0 ? -1 : r.Right;
        return l >= 0 && rt >= 0 ? Math.Min(l, rt) : Math.Max(l, rt);
    }
    System.Windows.Forms.Timer pulse; int pulseStart;

    void DrawIcon()
    {
        bool ring = iRing, mouseSeen = iMouseSeen, mouseStale = iMouseStale, hsOff = iHsOff, stale = iStale;
        bool kbCharging = chargeState == 1, mouseCharging = mouseCharge == 1 || mouseCharge == 2, hsCharging = HsCharging && !HsFull;
        AirPodsReading apNow = iApTop ? ApFresh() : null;
        if (apNow != null) hsCharging = apNow.LeftCharging || apNow.RightCharging;
        bool anyCharging = ring ? kbCharging || mouseCharging || hsCharging : mouseSeen && (kbCharging || mouseCharging);
        // A charging cap fades between full and 30% brightness, starting at full, so it never vanishes; about 6 redraws a second.
        int capAlpha = 255;
        if (anyCharging && cfg.ChargePulseSeconds > 0)
        {
            if (pulse == null) { pulse = new System.Windows.Forms.Timer(); pulse.Interval = 160; pulse.Tick += delegate { DrawIcon(); }; }
            if (!pulse.Enabled) { pulseStart = Environment.TickCount; pulse.Start(); }
            double phase = (Environment.TickCount - pulseStart) / (cfg.ChargePulseSeconds * 1000.0) * 2 * Math.PI;
            capAlpha = (int)(255 * (0.3 + 0.7 * (0.5 + 0.5 * Math.Cos(phase))));
        }
        else if (pulse != null) pulse.Stop();

        using (var bmp = new Bitmap(32, 32))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (var bg = new SolidBrush(Color.FromArgb(32, 34, 40)))
                {
                    if (ring) g.FillEllipse(bg, 0, 0, 32, 32);   // a round badge, so the ring has no square corners around it
                    else g.FillRectangle(bg, 0, 0, 32, 32);
                }
                string digit = curMode >= 0 ? (curMode + 1).ToString() : "?";
                using (var f = new Font("Segoe UI", 17f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var fg = new SolidBrush(stale ? Color.FromArgb(140, 140, 150) : Color.White))
                {
                    SizeF sz = g.MeasureString(digit, f);
                    if (!mouseSeen && !ring) g.DrawString(digit, f, fg, (32 - sz.Width) / 2f, 1f);
                    else using (var big = new Font("Segoe UI", ring ? 17f : 21f, FontStyle.Bold, GraphicsUnit.Pixel))
                    {
                        sz = g.MeasureString(digit, big);
                        g.DrawString(digit, big, fg, (32 - sz.Width) / 2f, (32 - sz.Height) / 2f);
                    }
                }
                g.SmoothingMode = SmoothingMode.None;   // crisp edges for the straight gauges
                if (ring)
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    // Headset over the top, filling left to right; keyboard lower left and mouse lower right, both filling upwards from the bottom.
                    if (apNow != null) DrawArcGauge(g, 218f, 1, ApLevel(apNow), hsCharging, capAlpha, false);
                    else DrawArcGauge(g, 218f, 1, HsShown, hsCharging, capAlpha, hsOff && hsBattery > 20, reminded[2]);   // off: the last known level, greyed unless it is low (a reminder to charge it)
                    DrawArcGauge(g, 98f, 1, KbLevel, kbCharging, capAlpha, false, reminded[0]);
                    DrawArcGauge(g, 82f, -1, mouseSeen ? mouseBattery : -1, mouseCharging, capAlpha, mouseStale && mouseCharge == 0 && mouseBattery > 20, reminded[1]);   // asleep: greyed unless low (a reminder to charge it)
                }
                else if (mouseSeen)
                {
                    // Keyboard on the left, mouse on the right, as they sit on the desk. A white cap on the level marks charging.
                    DrawGauge(g, new Rectangle(0, 2, 6, 28), true, KbLevel, kbCharging, capAlpha, false, reminded[0]);
                    DrawGauge(g, new Rectangle(26, 2, 6, 28), true, mouseBattery, mouseCharging, capAlpha, mouseStale && mouseCharge == 0 && mouseBattery > 20, reminded[1]);   // asleep: greyed unless low (a reminder to charge it)
                }
                else DrawGauge(g, new Rectangle(3, 25, 26, 4), false, KbLevel, false, 255, false);
            }
            IntPtr h = bmp.GetHicon();
            Icon old = tray.Icon;
            tray.Icon = (Icon)Icon.FromHandle(h).Clone();
            Native.DestroyIcon(h);
            if (old != null) old.Dispose();
        }
    }

    // top at the given strength (0-255) over under, as one opaque colour.
    internal static Color Fade(Color top, Color under, int alpha)
    {
        return Color.FromArgb((top.R * alpha + under.R * (255 - alpha)) / 255, (top.G * alpha + under.G * (255 - alpha)) / 255, (top.B * alpha + under.B * (255 - alpha)) / 255);
    }

    internal static Color LevelColor(int percent, bool dim)
    {
        return dim ? Color.FromArgb(140, 140, 150)
             : percent <= 10 ? Color.FromArgb(230, 70, 60) : percent <= 20 ? Color.FromArgb(235, 180, 50) : Color.FromArgb(90, 200, 110);
    }

    // One third of a ring around the mode digit. start is where the fill begins, in degrees clockwise from 3 o'clock;
    // dir is +1 to fill clockwise, -1 anticlockwise. A percent outside 0-100 leaves the track empty (device off or unknown).
    // The cap past the level in the tray icon when a device is still on the cable after its reminder (CableReminder): red and steady.
    static readonly Color AlertCap = Color.FromArgb(240, 70, 60);

    static void DrawArcGauge(Graphics g, float start, int dir, int percent, bool charging, int capAlpha, bool dim, bool alert = false)
    {
        const float Thick = 4f, Span = 104f, Cap = 16f, Inset = 2f + Thick / 2;   // 120 degrees less a gap at each end; 2 px clear of the badge edge
        var r = new RectangleF(Inset, Inset, 32 - 2 * Inset, 32 - 2 * Inset);
        using (var track = new Pen(Color.FromArgb(84, 86, 96), Thick)) g.DrawArc(track, r, start, dir * Span);
        if (percent < 0 || percent > 100) return;
        float sweep = Math.Max(10f, Span * percent / 100f);
        using (var pen = new Pen(LevelColor(percent, dim), Thick)) g.DrawArc(pen, r, start, dir * sweep);
        // The cap starts a little inside the level, so no dark hairline shows where the two arcs meet.
        // Drawn as one solid colour (white faded towards what lies under the cap), so the part that overlaps the level does not show brighter.
        if (alert) using (var cap = new Pen(AlertCap, Thick)) g.DrawArc(cap, r, start + dir * (Math.Min(sweep, Span - Cap) - 2f), dir * (Cap + 2f));
        else if (charging) using (var cap = new Pen(Fade(Color.White, sweep > Span - Cap ? LevelColor(percent, dim) : Color.FromArgb(84, 86, 96), capAlpha), Thick)) g.DrawArc(cap, r, start + dir * (Math.Min(sweep, Span - Cap) - 2f), dir * (Cap + 2f));
    }

    static void DrawGauge(Graphics g, Rectangle r, bool vertical, int percent, bool charging, int capAlpha, bool dim, bool alert = false)
    {
        using (var track = new SolidBrush(Color.FromArgb(70, 72, 80))) g.FillRectangle(track, r);
        if (percent < 0 || percent > 100) return;
        using (var bar = new SolidBrush(LevelColor(percent, dim)))
        {
            if (vertical)
            {
                int h = Math.Max(2, r.Height * percent / 100);
                g.FillRectangle(bar, r.X, r.Bottom - h, r.Width, h);
                // Charging: a white cap on top of the level (inside it when the gauge is full). Brightness reads at 16 px where a hue change does not.
                if (charging || alert) using (var cap = new SolidBrush(alert ? AlertCap : Color.FromArgb(capAlpha, Color.White))) g.FillRectangle(cap, r.X, Math.Max(r.Y, r.Bottom - h - 4), r.Width, 4);
            }
            else g.FillRectangle(bar, r.X, r.Y, Math.Max(2, r.Width * percent / 100), r.Height);
        }
    }

    // NotifyIcon.Text refuses more than 63 characters although Windows shows up to 127; setting the field directly gets the rest.
    void SetTrayText(string text)
    {
        if (text.Length <= 63) { tray.Text = text; return; }
        if (text.Length > 127) text = text.Substring(0, 127);
        try
        {
            BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(NotifyIcon).GetField("text", hidden).SetValue(tray, text);
            if ((bool)typeof(NotifyIcon).GetField("added", hidden).GetValue(tray))
                typeof(NotifyIcon).GetMethod("UpdateIcon", hidden).Invoke(tray, new object[] { true });
        }
        catch { tray.Text = text.Substring(0, 63); }
    }

    // ---- on-screen notes (the app's only notifications) ----

    string lastGame = "";   // the game that last set the mode, so the note can name it when it closes

    // A mode switch: what the mode set on each device, with a reason only when the switch was not made by hand.
    void NoteMode(string why)
    {
        var n = new Note(); n.IsMode = true; n.Seconds = cfg.OverlaySeconds; n.Title = ModeTitle();
        if (cfg.Games.Exists(delegate(KeyValuePair<string, int> g) { return string.Equals(g.Key, why, StringComparison.OrdinalIgnoreCase); })) { n.Reason = why + " started"; lastGame = why; }
        else if (why == "No game running") { if (lastGame.Length > 0) n.Reason = lastGame + " closed"; lastGame = ""; }
        else if (why == "Switched on the keyboard") n.Reason = "switched on the keyboard";
        if (curMode >= 0 && curMode < cfg.Modes.Count)
        {
            Mode md = cfg.Modes[curMode]; var parts = new List<string>();
            if (md.Kb > 0) parts.Add("Keyboard " + cfg.KbName(md.Kb));
            if (md.Mouse > 0) parts.Add("Mouse " + SlotName(md.Mouse));
            n.Detail = string.Join("  ·  ", parts.ToArray());
        }
        else n.Detail = "No mode uses this keyboard profile";
        overlay.Post(n);
    }

    void NoteLow(string device, int percent)
    {
        var n = new Note(); n.Title = device + " battery low"; n.Detail = percent <= 10 ? "Plug it in now" : "Plug it in soon"; n.Percent = percent;
        overlay.Post(n);
    }

    // toLevel: it reached the "charged at" level the user set, as opposed to the device reporting that charging has finished.
    void NoteCharged(string device, int percent, bool toLevel, bool estimated = false)
    {
        var n = new Note(); n.Title = device + (toLevel ? " charged to " + (estimated ? "about " : "") + percent + "%" : " charged"); n.Detail = "You can unplug the cable"; n.Percent = percent;
        overlay.Post(n);
    }

    void NoteProblem(string title, string detail)
    {
        var n = new Note(); n.Title = title; n.Detail = detail; n.Problem = true; n.Seconds = 10;
        overlay.Post(n);
    }

    // ---- tray panel ----

    // Right-click on the tray icon: a small panel with each device's battery, the modes and the auto-switch toggle. Everything else is in the window.
    Flyout flyout; DateTime flyoutClosed = DateTime.MinValue;
    void ShowFlyout()
    {
        if (flyout != null && !flyout.IsDisposed) { flyout.Close(); return; }
        if ((DateTime.Now - flyoutClosed).TotalMilliseconds < 250) return;   // this click already closed it, by taking the focus away
        flyout = new Flyout(MakeActions(), BuildStatus());
        flyout.FormClosed += delegate { flyoutClosed = DateTime.Now; };
        flyout.PlaceNear(Cursor.Position);
        flyout.Show();
        flyout.Activate();
    }

    // The status widget: shown while it is switched on, except (if set so) while a listed game holds the mode.
    StatusWidget widget;
    void SyncWidget(HubStatus now)
    {
        bool want = cfg.Widget && !(cfg.WidgetHideInGames && now.Game.Length > 0);
        if (!want) { if (widget != null && !widget.IsDisposed) widget.Hide(); return; }
        if (widget == null || widget.IsDisposed) widget = new StatusWidget(MakeActions());
        widget.Apply(cfg, now);
        if (!widget.Visible) widget.Show();
    }

    void ToggleWidget()
    {
        Config.SaveSetting(configPath, "widget", cfg.Widget ? "off" : "on");
        cfg.Widget = !cfg.Widget;
        UpdateTray();
    }

    // Once a second while the widget or the tray panel shows audio: every third second Sonar's levels and Windows' volume are read - or
    // every fifth while Sonar does not answer (GG is not running). The ChatMix dial is not asked after: the dongle says when it is turned,
    // and the status asked for every twenty seconds carries it too.
    void AudioTick()
    {
        bool onWidget = cfg.Widget && widget != null && !widget.IsDisposed && widget.Visible, onPanel = flyout != null && !flyout.IsDisposed && flyout.Visible;
        int wanted = cfg.WidgetAudio; foreach (KeyValuePair<int, List<int>> own in cfg.AudioBy.Values) wanted |= own.Key;
        if (cfg.AudioBy.Count > 0) wanted |= 128;
        if ((!onWidget && !onPanel) || wanted == 0) { audioTicks = 99; return; }   // 99: Sonar is asked the moment one of them shows
        if ((wanted & ~1) != 0 && ++audioTicks >= (snFailed ? 5 : 3)) { audioTicks = 0; SonarKick(true); }
    }

    // Sends Sonar what is waiting to be set, then reads its levels, away from the interface thread and one such job at a time.
    void SonarKick(bool read)
    {
        if (snBusy) { snAgain |= read; return; }   // whatever is waiting goes out when the job in hand is done, and a reading asked for meanwhile follows it
        int[] vol = (int[])snWant.Clone(), mute = (int[])snMuteWant.Clone();
        for (int i = 0; i < 6; i++) snWant[i] = snMuteWant[i] = -1;
        snBusy = true;
        bool wantOut = (cfg.WidgetAudio & 128) != 0 || cfg.AudioBy.Count > 0, wantVol = (cfg.WidgetAudio & 256) != 0;
        foreach (KeyValuePair<int, List<int>> own in cfg.AudioBy.Values) if ((own.Key & 256) != 0) wantVol = true;
        // Sonar is asked only while the output device in use shows any of its levels (or one is being set): no need otherwise.
        bool askSonar = outName.Length == 0 || (cfg.AudioMaskFor(outName) & 0x7E) != 0;
        for (int i = 0; i < 6; i++) if (vol[i] >= 0 || mute[i] >= 0) askSonar = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            int[] pct = new int[6]; bool[] muted = new bool[6]; bool ok = false; string dev = "", devId = ""; int wv = -1; bool wm = false;
            try
            {
                for (int i = 0; i < 6; i++)
                {
                    if (vol[i] >= 0) sonar.SetVolume(i, vol[i]);
                    if (mute[i] >= 0) sonar.SetMuted(i, mute[i] == 1);
                }
                if (askSonar) ok = sonar.Read(pct, muted);
                if (wantOut && !AudioOut.Default(out devId, out dev)) dev = devId = "";
                if (wantVol) AudioOut.GetVolume(out wv, out wm);
            }
            catch { }
            try { BeginInvoke((MethodInvoker)delegate { SonarDone(askSonar, ok, pct, muted, dev ?? "", devId ?? "", wv, wm); }); } catch { snBusy = false; }
        });
    }

    void SonarDone(bool asked, bool ok, int[] pct, bool[] muted, string dev, string devId, int wv, bool wm)
    {
        snBusy = false;
        bool winChanged = dev != outName || wv != winVol || wm != winMuted;   // Windows' side is its own: no change to Sonar holds it back
        if (dev != outName) snAgain = true;   // another device: what to ask Sonar depends on it, so read once more
        outName = dev; outId = devId; winVol = wv; winMuted = wm;
        for (int i = 0; i < 6; i++) if (snWant[i] >= 0 || snMuteWant[i] >= 0) { if (winChanged) UpdateTray(); SonarKick(false); return; }   // changed meanwhile: this reading is already old
        bool changed = winChanged;
        if (asked)
        {
            if (snFailed == ok) changed = true;
            snFailed = !ok;
            for (int i = 0; i < 6; i++)
            {
                int v = ok ? pct[i] : -1; bool m = ok && muted[i];
                if (v != snPct[i] || m != snMuted[i]) changed = true;
                snPct[i] = v; snMuted[i] = m;
            }
        }
        if (changed) UpdateTray();
        if (snAgain) { snAgain = false; SonarKick(true); }
    }

    // From the widget or the tray panel: shown at once, then sent to Sonar.
    void SetVolume(int ch, int pct)
    {
        if (ch == 6 && winVol >= 0)
        {
            winVol = Math.Max(0, Math.Min(100, pct)); AudioOut.SetVolume(winVol);
            if (winMuted != (winVol == 0)) { winMuted = winVol == 0; AudioOut.SetMuted(winMuted); }   // as Windows' own slider does: muted at nothing, unmuted above it
            UpdateTray(); return;
        }
        if (ch < 0 || ch >= 6 || snPct[ch] < 0) return;
        snPct[ch] = snWant[ch] = Math.Max(0, Math.Min(100, pct));
        if (snMuted[ch] != (snPct[ch] == 0)) { snMuted[ch] = snPct[ch] == 0; snMuteWant[ch] = snMuted[ch] ? 1 : 0; }
        UpdateTray(); SonarKick(false);
    }
    void ToggleMute(int ch)
    {
        if (ch == 6 && winVol >= 0) { winMuted = !winMuted; AudioOut.SetMuted(winMuted); UpdateTray(); return; }
        if (ch < 0 || ch >= 6 || snPct[ch] < 0) return;
        snMuted[ch] = !snMuted[ch]; snMuteWant[ch] = snMuted[ch] ? 1 : 0;
        UpdateTray(); SonarKick(false);
    }

    // What to call an output device: the name set for it, or else its name in Windows cut short - "Speakers (Realtek(R) Audio)" is
    // "Speakers", and Sonar's "SteelSeries Sonar - Gaming (...)" is "Sonar Gaming".
    string OutLabel(string name)
    {
        foreach (KeyValuePair<string, string> n in cfg.OutputNames) if (Config.SameOut(n.Key, name)) return n.Value;
        return Config.ShortOutput(name);
    }

    // The output devices, for the widget's menu: id, what to call it, and whether it is the one in use.
    List<Tuple<string, string, bool>> OutputDevices()
    {
        var list = new List<Tuple<string, string, bool>>();
        string id, name; if (!AudioOut.Default(out id, out name)) id = "";
        var devices = AudioOut.Devices(); cfg.SortOutputs(devices);
        foreach (KeyValuePair<string, string> d in devices) if (d.Key == id || !cfg.IsHidden(d.Value)) list.Add(Tuple.Create(d.Key, OutLabel(d.Value), d.Key == id));   // a hidden device only while it is the one in use
        return list;
    }
    // What each keyboard profile was set to when it was last active, kept in a file beside the settings: the keyboard only tells of the
    // profile in use, and this way the others are still known after a restart.
    string KbDetailPath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "keyboard-profiles.txt"); } }
    void LoadKbDetail()
    {
        try { string[] lines = File.ReadAllLines(KbDetailPath); for (int i = 0; i < 3 && i < lines.Length; i++) kbDetail[i] = lines[i].Trim(); } catch { }
    }
    void SaveKbDetail() { try { File.WriteAllLines(KbDetailPath, kbDetail); } catch { } }

    // For a mode: makes the output device of that name the default one, if it is there and is not already.
    void SetOutputByName(string name)
    {
        string nowId, nowName; if (!AudioOut.Default(out nowId, out nowName)) nowId = "";
        foreach (KeyValuePair<string, string> d in AudioOut.Devices())
        {
            if (!Config.SameDevice(d.Value, name)) continue;
            outputWant = "";   // found: nothing left to wait for
            if (d.Key == nowId) return;
            Log("output " + d.Value + (AudioOut.SetDefault(d.Key) ? "" : ": could not be made the default"));
            audioTicks = 99; SonarKick(true);
            return;
        }
        Log("output " + name + ": no such device just now; it is switched to when it appears");
    }
    void SetOutput(string id)
    {
        if (!AudioOut.SetDefault(id)) Log("could not make " + id + " the default output device");
        outputWant = "";   // chosen by hand: what the mode asked for is over
        audioTicks = 99; SonarKick(true);   // show the change at once (after the job in hand, if there is one)
    }

    void ToggleWidgetTop()
    {
        Config.SaveSetting(configPath, "widget_on_top", cfg.WidgetOnTop ? "off" : "on");
        cfg.WidgetOnTop = !cfg.WidgetOnTop;
        if (window != null && !window.IsDisposed) window.ConfigChanged(true);   // the Widget page shows it too
        UpdateTray();
    }
    void ToggleWidgetLock() { ToggleWidgetOption(false); }
    void ToggleWidgetOption(bool snap)
    {
        Config.SaveSetting(configPath, snap ? "widget_snap" : "widget_lock", (snap ? cfg.WidgetSnap : cfg.WidgetLock) ? "off" : "on");
        if (snap) cfg.WidgetSnap = !cfg.WidgetSnap; else cfg.WidgetLock = !cfg.WidgetLock;
        if (window != null && !window.IsDisposed) window.ConfigChanged(true);   // the Settings page shows it too
    }

    void TogglePause() { paused = !paused; if (!paused) ruleMode = -2; Tick(); }

    HubActions MakeActions()
    {
        var a = new HubActions();
        a.ConfigPath = configPath;
        a.Cfg = delegate { return cfg; };
        a.OpenWindow = delegate(int page) { ShowWindow(page); };
        a.Exit = delegate { tray.Visible = false; Application.Exit(); };
        a.SetMode = delegate(int m) { if (m >= 0 && m < cfg.Modes.Count) SetMode(m, "Switched manually"); };
        a.TogglePause = delegate { TogglePause(); };
        a.ToggleWidget = delegate { ToggleWidget(); };
        a.ToggleWidgetLock = delegate { ToggleWidgetLock(); };
        a.ToggleWidgetSnap = delegate { ToggleWidgetOption(true); };
        a.ToggleWidgetTop = delegate { ToggleWidgetTop(); };
        a.SetVolume = delegate(int ch, int pct) { SetVolume(ch, pct); };
        a.ToggleMute = delegate(int ch) { ToggleMute(ch); };
        a.OutputDevices = delegate { return OutputDevices(); };
        a.SetOutput = delegate(string id) { SetOutput(id); };
        a.SetGame = delegate(string exe, int mode) { SetGame(exe, mode); };
        a.RunningPrograms = delegate
        {
            var list = new List<string>();
            foreach (string exe in Native.WindowedExeNames()) if (Array.IndexOf(NotGames, exe.ToLowerInvariant()) < 0) list.Add(exe);
            return list;
        };
        a.CanLock = delegate { return fwVersion >= 2; };
        a.CanLight = delegate { return fwVersion >= 3; };
        a.PreviewLight = delegate(int light) { SetLight(light); };
        a.KbDetail = delegate(int kb) { return kb >= 1 && kb <= 3 ? kbDetail[kb - 1] : ""; };
        a.MouseDetail = delegate(int slot) { return SlotText(slot, true); };
        a.MouseName = SlotName;
        // False only once the mouse has said the slot is switched off; until its slots have been read, every slot counts as usable.
        a.SlotInUse = delegate(int slot) { return !(slotLink != null && slotQueue.Count == 0 && slot >= 1 && slot <= 5 && slots[slot] != null && !slots[slot].Enabled); };
        a.NameFromKeyboard = delegate(int i) { return fwNames[i] != null; };
        a.GetAutoStart = delegate { return AutoStart; };
        a.SetAutoStart = delegate(bool on) { AutoStart = on; };
        a.GetAirPodsOutput = delegate { return cfg.AirPodsOutput; };
        a.SetAirPodsOutput = delegate(bool on) { Config.SaveSetting(configPath, "airpods_auto_output", on ? "on" : "off"); Reload(); };
        a.GetAirPodsPause = delegate { return cfg.AirPodsPause; };
        a.SetAirPodsPause = delegate(bool on) { Config.SaveSetting(configPath, "airpods_auto_pause", on ? "on" : "off"); Reload(); };
        a.SettingsSaved = delegate { Reload(); ruleMode = -2; if (fwVersion >= 2) SendLock(); Tick(); };
        a.History = delegate(int dev, int days)
        {
            BatteryReport r = history.Report(dev, days), all = days > 0 ? history.Report(dev, 0) : r;
            AirPodsReading apr = airpods.Last;
            bool plugged = dev == 0 ? usbPower : dev == 1 ? mouseCharge != 0 : dev == 3 ? apr != null && (apr.LeftCharging || apr.RightCharging) : HsCharging;
            r.PerDay = history.DrainPerDay(dev, plugged); r.Rough = dev >= 2; if (dev >= 2) r.PerHourOn = history.DrainPerHourOn(dev);   // headset and AirPods: used part of the time
            if (all.Lines.Count + all.Charges.Count > 0) { r.Cycles = all.ChargedCycles(); r.CyclesSince = all.Start; }
            return r;
        };
        return a;
    }

    // ---- main window ----

    MainWindow window;
    void ShowWindow(int page)
    {
        AskLight();
        if (window != null && !window.IsDisposed) { window.WindowState = FormWindowState.Normal; window.ShowPage(page); window.Activate(); return; }
        window = new MainWindow(MakeActions(), BuildStatus(), page);
        window.Show();
        window.Activate();
    }

    // How long the charge should last at the drain seen over the last two weeks, with that drain.
    string TimeLeft(int dev, int percent, bool plugged)
    {
        if (plugged) return "On the cable";
        if (dev >= 2)   // the headset and AirPods are off much of the time, so their time left is in hours of use
        {
            double perHour = history.DrainPerHourOn(dev);
            if (perHour <= 0) return "Not enough history yet";
            return "About " + Math.Max(1, Math.Round(percent / perHour)) + " h of use  ·  " + perHour.ToString(perHour < 10 ? "0.#" : "0", System.Globalization.CultureInfo.InvariantCulture) + "% an hour";
        }
        double perDay = history.DrainPerDay(dev, plugged);
        if (perDay <= 0) return "Not enough history yet";
        double days = percent / perDay;
        return "About " + (days >= 2 ? Math.Round(days) + " days" : Math.Max(1, Math.Round(days * 24)) + " h") + "  ·  " + perDay.ToString(perDay < 10 ? "0.#" : "0", System.Globalization.CultureInfo.InvariantCulture) + "% a day";
    }

    static string ApBud(int pct, bool charging, bool inEar) { return pct < 0 ? "Not reported" : pct + "%  ·  " + (charging ? "charging" : inEar ? "in ear" : "not in ear"); }

    static string Ago(DateTime t)
    {
        if (t == DateTime.MinValue) return "never";
        double s = (DateTime.Now - t).TotalSeconds;
        return s < 60 ? "just now" : s < 3600 ? (int)(s / 60) + " min ago" : s < 172800 ? (int)(s / 3600) + " h ago" : (int)(s / 86400) + " days ago";
    }

    // Everything the window and the tray menu show, from the same readings as the tray icon.
    HubStatus BuildStatus()
    {
        var s = new HubStatus();
        s.CurMode = curMode; s.ModeTitle = ModeTitle(); s.Paused = paused; s.PulseSeconds = cfg.ChargePulseSeconds;
        bool byGame = cfg.Games.Exists(delegate(KeyValuePair<string, int> g) { return string.Equals(g.Key, modeWhy, StringComparison.OrdinalIgnoreCase); });
        // Only a reason worth reading: a game holding the mode. "Follows the keyboard" and the like add nothing, and the window says when switching is paused.
        s.Why = curMode >= 0 && byGame ? modeWhy + " is running" : "";
        s.Game = curMode >= 0 && byGame ? modeWhy : ""; s.WidgetOn = cfg.Widget;
        s.ModeNames = cfg.Modes.ConvertAll(delegate(Mode m) { return m.Name; }).ToArray();

        var kb = new DeviceInfo(); kb.Title = "Keyboard"; kb.Sub = "Keychron K10 HE" + (fwBuild > 0 && !stockFirmware ? "  ·  custom v" + fwBuild : "");
        if (links.Count == 0) { kb.State = "Not found"; kb.Add("Connection", "Receiver or cable not found"); }
        else if (stockFirmware) { kb.State = "Stock firmware"; kb.StateKind = 3; kb.Add("Firmware", "Stock. Custom firmware is needed."); }
        else if (lastStatus == DateTime.MinValue) { kb.State = "No reply"; kb.Add("Connection", "Off, asleep or on stock firmware"); }
        else
        {
            bool asleep = (DateTime.Now - lastStatus).TotalMinutes > 7, hasLevel = battery >= 0 && battery <= 100;
            kb.Percent = hasLevel ? KbLevel : -1; kb.Charging = chargeState == 1;
            kb.Short = kbProfile >= 0 ? cfg.KbName(kbProfile + 1) : "";
            if (chargeState == 1) { kb.State = "Charging"; kb.StateKind = 2; }
            else if (chargeState == 2) { kb.State = "Charged"; kb.StateKind = 1; }
            else if (asleep) { kb.State = "Asleep"; kb.Grey = battery > 20; }
            else { kb.State = "Connected"; kb.StateKind = 1; }
            // In cable mode the keyboard does not measure its battery; the level is the last wireless reading.
            if (hasLevel && KbLevel != battery) kb.Add("Battery", "About " + KbLevel + "%  ·  reads " + battery + "% on the cable");
            else kb.Add("Battery", (hasLevel ? battery + "%" : "Unknown") + (onCable ? (hasLevel ? " before the cable" : "") + "  ·  cable mode" : "  ·  " + (usbPower ? "on the cable" : "on battery")
                + (fwVersion >= 2 && millivolts > 0 ? "  ·  " + (millivolts / 1000.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " V" : "")));
            bool locked = fwVersion >= 2 && kbProfile >= 0 && (kbLockMask >> kbProfile & 1) != 0;
            string keys = TravelText(), left = hasLevel ? TimeLeft(0, battery, usbPower) : "";
            kb.Add("Profile", cfg.KbName(kbProfile + 1) + (locked ? "  ·  Windows key locked" : ""));
            if (keys.Length > 0) kb.Add("Keys", "A" + keys.Substring(1));
            if (lightOn >= 0) kb.Add("Backlight", lightOn == 1 ? "On  ·  " + lightPercent + "%" : "Off");
            // A card holds five lines. With both of the above showing there is room for one more: the time left once there is one to give,
            // and until then when the keyboard last reported.
            bool room = kb.Lines.Count < 4, noEstimate = left.Length == 0 || left.StartsWith("Not enough");
            string until = hasLevel && chargeState == 1 && !onCable ? UntilCharged(0, KbLevel, true) : "";   // while charging, the time to go takes the line
            if (StillOnCable(kb, 0)) { }
            else if (hasLevel && (room || !noEstimate)) kb.Add(until.Length > 0 ? "Until charged" : "Time left", until.Length > 0 ? until : left);
            if (kb.Lines.Count < 5 && (room || noEstimate)) kb.Add("Last report", Ago(lastStatus));
        }

        var ms = new DeviceInfo(); ms.Title = "Mouse"; ms.Sub = "Logitech PRO X3 Superstrike";
        if (mouseBattery < 0 || mouseBattery > 100)
        {
            ms.Present = mice.Count > 0; ms.State = ms.Present ? "No reply" : "Not found";
            ms.Add("Connection", ms.Present ? "Waiting for the mouse (asleep or off?)" : "Receiver or cable not found");
        }
        else
        {
            bool asleep = (DateTime.Now - lastMouse).TotalMinutes > 11;
            ms.Percent = mouseBattery; ms.Charging = mouseCharge == 1 || mouseCharge == 2;
            ms.Short = mouseSlot > 0 ? SlotName(mouseSlot) : "";
            if (mouseCharge == 3) { ms.State = "Charged"; ms.StateKind = 1; }
            else if (ms.Charging) { ms.State = "Charging"; ms.StateKind = 2; }
            else if (asleep) { ms.State = "Asleep or off"; ms.Grey = mouseBattery > 20; }
            else { ms.State = "Connected"; ms.StateKind = 1; }
            ms.Add("Battery", mouseBattery + "%  ·  " + (mouseCharge == 3 ? "full, on the cable" : ms.Charging ? "charging" : "on battery"));
            MouseSlot cur = mouseSlot >= 1 && mouseSlot <= 5 ? slots[mouseSlot] : null;
            ms.Add("Onboard slot", (mouseSlot > 0 ? SlotName(mouseSlot) : "Unknown") + (mouseRateHz > 0 ? "  ·  " + mouseRateHz + " Hz" : "") + (cur != null && cur.Known && cur.Dpi > 0 ? "  ·  " + cur.Dpi + " DPI" : ""));
            string clicks = ClickText(mouseSlot);
            if (clicks.Length > 0) ms.Add("Clicks", clicks);
            string msUntil = ms.Charging ? UntilCharged(1, mouseBattery, true) : "";
            if (StillOnCable(ms, 1)) { }
            else if (msUntil.Length > 0) ms.Add("Until charged", msUntil); else ms.Add("Time left", TimeLeft(1, mouseBattery, mouseCharge != 0));
            ms.Add("Last report", Ago(lastMouse));
        }
        if (ghubOn && cfg.NoteGhub && ms.Present) { ms.State = "G HUB is running"; ms.StateKind = 3; ms.Add("G HUB", "Running. Close it, or the mouse will not switch slots."); }

        var hs = new DeviceInfo(); hs.Title = "Headset"; hs.Sub = "SteelSeries Arctis Nova 7 Gen 2";
        if (headsets.Count == 0) { hs.Present = false; hs.State = "Not found"; hs.Add("Connection", "USB dongle not found"); }
        else if (hsState < 0) { hs.State = "No reply"; hs.Add("Connection", "Dongle found, waiting for a report"); }
        else
        {
            bool hasLevel = hsBattery >= 0 && hsBattery <= 100, off = hsState == 0;
            int rates, est = HsEstimate(out rates);
            hs.Percent = hasLevel ? (est >= 0 ? est : hsBattery) : -1; hs.Charging = HsCharging && est < 100;
            if (off && hsCable) { hs.State = est >= 100 ? "Charged, off" : "Charging, off"; hs.StateKind = est >= 100 ? 1 : 2; hs.Grey = true; }   // the level is from before the charge
            else if (off) { hs.State = "Off"; hs.Grey = hsBattery > 20; }
            else if (hsState == 1) { hs.State = "Charging"; hs.StateKind = 2; }
            else if (hsState == 3) { hs.State = "Connected"; hs.StateKind = 1; }
            else hs.State = "State " + hsState;
            hs.Add("Battery", !hasLevel ? "Unknown" : off && hsCable ? (est >= 0 ? (est >= 100 ? "Probably full" : "About " + est + "%") + ", estimated  ·  " + hsBattery + "% last read"
                : hsBattery + "% last read  ·  " + (rates >= HsRatesNeeded ? "not readable while off" : "estimate after " + (HsRatesNeeded - rates) + " more charge" + (HsRatesNeeded - rates == 1 ? "" : "s"))) : hsBattery + "%  ·  " + (off ? "when last on" : hsState == 1 ? "charging" : "on battery"));
            string hsUntil = !hasLevel ? "" : hsState == 1 ? UntilCharged(2, hsBattery, true) : off && hsCable && est >= 0 ? UntilCharged(2, est, false) : "";
            if (StillOnCable(hs, 2)) { }
            else if (hsUntil.Length > 0) hs.Add("Until charged", hsUntil); else if (hasLevel) hs.Add("Time left", TimeLeft(2, hsBattery, HsCharging));
            // The dongle answers for a headset that is switched off, so the time of its last reply says nothing about the headset itself.
            if (!off) hs.Add("Last report", Ago(lastHs));
            else
            {
                DateTime on = lastHsOn != DateTime.MinValue ? lastHsOn : history.LastSample(2);
                if (on != DateTime.MinValue) hs.Add("Last on", Ago(on));
            }
        }
        // AirPods connected to this PC stand in the headset's place (see UpdateTray), so the page keeps its three cards.
        AirPodsReading apLast = apConnected ? airpods.Last : null;
        if (apLast == null) s.Devices = new DeviceInfo[] { kb, ms, hs };
        else
        {
            bool fresh = ApFresh() != null, inEar = apLast.LeftInEar || apLast.RightInEar, apCh = apLast.LeftCharging || apLast.RightCharging;
            var ap = new DeviceInfo(); ap.Title = "AirPods"; ap.Sub = AirPodsReading.ModelName(apLast.Model); ap.HistoryId = 3;
            ap.Percent = ApLevel(apLast); ap.Charging = fresh && apCh; ap.Grey = !fresh;
            ap.Multi = new int[] { apLast.Left, apLast.Right, apLast.Case };
            ap.MultiCharging = new bool[] { fresh && apLast.LeftCharging, fresh && apLast.RightCharging, fresh && apLast.CaseCharging };
            if (fresh && inEar) { ap.State = "In ear"; ap.StateKind = 1; }
            else if (fresh && apCh) { ap.State = "Charging"; ap.StateKind = 2; }
            else { ap.State = "Connected"; ap.StateKind = 1; }
            ap.MultiGrey = new bool[] { apLast.LeftOld, apLast.RightOld, false };
            ap.Add("Left", apLast.LeftOld ? apLast.Left + "%  ·  " + Ago(apLast.LeftSeen) : ApBud(apLast.Left, apLast.LeftCharging, apLast.LeftInEar));
            ap.Add("Right", apLast.RightOld ? apLast.Right + "%  ·  " + Ago(apLast.RightSeen) : ApBud(apLast.Right, apLast.RightCharging, apLast.RightInEar));
            ap.Add("Case", apLast.Case < 0 ? "Not reported yet  ·  open the lid" : apLast.Case + "%" + (apLast.CaseCharging ? "  ·  charging" : "") + "  ·  " + Ago(apLast.CaseSeen));
            if (ap.Percent >= 0 && !apCh) ap.Add("Time left", TimeLeft(3, ap.Percent, false));
            ap.Add("Last report", Ago(apLast.Seen));
            s.Devices = new DeviceInfo[] { kb, ms, ap };
            s.Pods = ap.Multi;
            // On the widget and the tray panel the three levels follow the name, where the other devices have their profile.
            var lv = new List<string>();
            if (apLast.Left >= 0) lv.Add("L " + apLast.Left); if (apLast.Right >= 0) lv.Add("R " + apLast.Right); if (apLast.Case >= 0) lv.Add("Case " + apLast.Case);
            ap.Short = string.Join("  ·  ", lv.ToArray());
            // For the widget's rows: 0 = a level remembered from earlier, 1 = out of the ear, 2 = in the ear, 3 = charging. The case's is "remembered" after an hour.
            s.PodsState = new int[] {
                !fresh || apLast.LeftOld ? 0 : apLast.LeftCharging ? 3 : apLast.LeftInEar ? 2 : 1,
                !fresh || apLast.RightOld ? 0 : apLast.RightCharging ? 3 : apLast.RightInEar ? 2 : 1,
                (DateTime.Now - apLast.CaseSeen).TotalHours > 1 ? 0 : fresh && apLast.CaseCharging ? 3 : 1 };
        }
        s.MixGame = mixGame; s.MixChat = mixChat; s.Vol = new int[7]; s.VolMuted = new bool[7]; snPct.CopyTo(s.Vol, 0); snMuted.CopyTo(s.VolMuted, 0); s.Vol[6] = winVol; s.VolMuted[6] = winMuted;
        s.SonarDown = snFailed && headsets.Count > 0; s.Output = outName.Length > 0 ? OutLabel(outName) : "";
        s.OutputFull = outName;
        s.MixOff = headsets.Count > 0 && mixGame < 0;
        s.GgDown = ggDown && headsets.Count > 0;   // only worth saying to someone with the headset
        return s;
    }

    // Windows' own windowed programs, left out of the "Add running program" list.
    static readonly string[] NotGames = { "switchboard.exe", "k10tray.exe", "explorer.exe", "applicationframehost.exe", "textinputhost.exe", "systemsettings.exe", "shellexperiencehost.exe", "startmenuexperiencehost.exe", "searchhost.exe", "lockapp.exe" };

    // profile is a mode number (1 = first mode): adds or changes the rule for exe; 0 removes it. Saved to config.ini straight away.
    void SetGame(string exe, int profile)
    {
        Reload();   // pick up any hand edits before rewriting the games list
        int at = cfg.Games.FindIndex(delegate(KeyValuePair<string, int> g) { return string.Equals(g.Key, exe, StringComparison.OrdinalIgnoreCase); });
        if (at >= 0) cfg.Games.RemoveAt(at);
        cfg.LostGames.RemoveAll(delegate(KeyValuePair<string, string> g) { return string.Equals(g.Key, exe, StringComparison.OrdinalIgnoreCase); });   // given a mode or removed: no longer lost
        if (profile >= 1 && profile <= cfg.Modes.Count) cfg.Games.Insert(at >= 0 ? at : cfg.Games.Count, new KeyValuePair<string, int>(exe, profile));
        cfg.SaveGames(configPath);
        ruleMode = -2; Tick();
        if (window != null && !window.IsDisposed) window.ConfigChanged(false);
    }

    const string RunKey =@"Software\Microsoft\Windows\CurrentVersion\Run";
    bool AutoStart
    {
        get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("Switchboard") != null; }
        set
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (k == null) return;
                if (value) k.SetValue("Switchboard", "\"" + Application.ExecutablePath + "\""); else k.DeleteValue("Switchboard", false);
            }
        }
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        bool created;
        using (var mutex = new Mutex(true, "Switchboard.SingleInstance", out created))
        {
            if (!created) return;
            if (Array.IndexOf(args, "--log") >= 0) Hub.LogPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Switchboard.log");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);   // buttons and labels draw their text with GDI: far cleaner on the dark window than the GDI+ default
            ToolStripManager.Renderer = new DarkMenuRenderer();
            Application.Run(new Hub());
        }
    }
}
