using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

// Adaptive display-refresh frame pacer for 60Hz–360Hz monitors.
// Uses DWM VSync (DwmFlush) when the active monitor matches DWM composition
// rate, and switches automatically to a Windows high-resolution waitable timer
// on mixed-Hz multi-monitor setups or when DWM flush is unavailable.
internal sealed class FramePacer : IDisposable
{
    public const int WM_APP_FRAME = 0x8001;
    public const int ModeIdle = 0;
    public const int ModeSleep = 1;
    public const int ModeActive = 2;

    const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x00000002;
    const uint TIMER_ALL_ACCESS = 0x001F0003;
    const int ENUM_CURRENT_SETTINGS = -1;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfoEx
    {
        public int cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct UnsignedRatio { public uint uiNumerator, uiDenominator; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct DwmTimingInfo
    {
        public int cbSize;
        public UnsignedRatio rateRefresh;
        public ulong qpcRefreshPeriod;
        public UnsignedRatio rateCompose;
        public ulong qpcVBlank;
        public ulong cRefresh;
        public uint cDXRefresh;
        public ulong qpcCompose;
        public ulong cFrame;
        public uint cDXPresent;
        public ulong cRefreshFrame;
        public ulong cFrameSubmitted;
        public uint cDXPresentSubmitted;
        public ulong cFrameConfirmed;
        public uint cDXPresentConfirmed;
        public ulong cRefreshConfirmed;
        public uint cDXRefreshConfirmed;
        public ulong cFramesLate;
        public uint cFramesOutstanding;
        public ulong cFrameDisplayed;
        public ulong qpcFrameDisplayed;
        public ulong cRefreshFrameDisplayed;
        public ulong cFrameComplete;
        public ulong qpcFrameComplete;
        public ulong cFramePending;
        public ulong qpcFramePending;
        public ulong cFramesDisplayed;
        public ulong cFramesComplete;
        public ulong cFramesPending;
        public ulong cFramesAvailable;
        public ulong cFramesDropped;
        public ulong cFramesMissed;
        public ulong cRefreshNextDisplayed;
        public ulong cRefreshNextPresented;
        public ulong cRefreshesDisplayed;
        public ulong cRefreshesPresented;
        public ulong cRefreshStarted;
        public ulong cPixelsReceived;
        public ulong cPixelsDrawn;
        public ulong cBuffersEmpty;
    }

    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("dwmapi.dll")] static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, ref DwmTimingInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoEx lpmi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DevMode lpDevMode);
    [DllImport("user32.dll", SetLastError = true)] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWaitableTimerEx(IntPtr lpTimerAttributes, string lpTimerName, uint dwFlags, uint dwDesiredAccess);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetWaitableTimer(IntPtr hTimer, ref long pDueTime, int lPeriod, IntPtr pfnCompletionRoutine, IntPtr lpArgToCompletionRoutine, bool fResume);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateEvent(IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string lpName);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetEvent(IntPtr hEvent);
    [DllImport("kernel32.dll", SetLastError = true)] static extern uint WaitForMultipleObjects(uint nCount, IntPtr[] lpHandles, bool bWaitAll, uint dwMilliseconds);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr hObject);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint uPeriod);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint uPeriod);

    readonly IntPtr targetHwnd;
    readonly IntPtr stopEvent;
    readonly IntPtr wakeEvent;
    readonly IntPtr waitTimer;
    readonly bool raisedTimerResolution;
    readonly Stopwatch watch = Stopwatch.StartNew();
    Thread thread;

    volatile int mode = ModeActive;
    volatile int idleMs = 100;
    volatile int targetHzInt = 6000; // Hz * 100 for atomic lock-free reads
    volatile int dwmSyncPreferred = 1;
    int monitorGeneration;
    volatile bool stopped;
    int pendingFrame;

    public double RefreshRate { get { return targetHzInt / 100.0; } }

    public FramePacer(IntPtr hwnd)
    {
        targetHwnd = hwnd;
        stopEvent = CreateEvent(IntPtr.Zero, true, false, null);
        wakeEvent = CreateEvent(IntPtr.Zero, false, false, null);
        waitTimer = CreateWaitableTimerEx(IntPtr.Zero, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        if (waitTimer == IntPtr.Zero)
        {
            waitTimer = CreateWaitableTimerEx(IntPtr.Zero, null, 0, TIMER_ALL_ACCESS);
            if (timeBeginPeriod(1) == 0)
                raisedTimerResolution = true;
        }
    }

    public static double QueryMonitorHz(IntPtr monitor)
    {
        if (monitor != IntPtr.Zero)
        {
            try
            {
                var mi = new MonitorInfoEx();
                mi.cbSize = Marshal.SizeOf(typeof(MonitorInfoEx));
                if (GetMonitorInfo(monitor, ref mi) && !string.IsNullOrEmpty(mi.szDevice))
                {
                    var dm = new DevMode();
                    dm.dmSize = (ushort)Marshal.SizeOf(typeof(DevMode));
                    if (EnumDisplaySettings(mi.szDevice, ENUM_CURRENT_SETTINGS, ref dm) && dm.dmDisplayFrequency > 1)
                        return Math.Max(30.0, Math.Min(360.0, (double)dm.dmDisplayFrequency));
                }
            }
            catch (Exception) { }
        }
        return QueryDwmHz();
    }

    public static double QueryDwmHz()
    {
        try
        {
            var info = new DwmTimingInfo();
            info.cbSize = Marshal.SizeOf(typeof(DwmTimingInfo));
            if (DwmGetCompositionTimingInfo(IntPtr.Zero, ref info) == 0)
            {
                if (info.rateRefresh.uiDenominator > 0 && info.rateRefresh.uiNumerator > 0)
                {
                    double hz = info.rateRefresh.uiNumerator / (double)info.rateRefresh.uiDenominator;
                    if (hz >= 30.0 && hz <= 360.0) return hz;
                }
                if (info.rateCompose.uiDenominator > 0 && info.rateCompose.uiNumerator > 0)
                {
                    double hz = info.rateCompose.uiNumerator / (double)info.rateCompose.uiDenominator;
                    if (hz >= 30.0 && hz <= 360.0) return hz;
                }
            }
        }
        catch (Exception) { }
        return 60.0;
    }

    public void UpdateMonitor(IntPtr monitor)
    {
        double monHz = QueryMonitorHz(monitor);
        double dwmHz = QueryDwmHz();
        // Use DwmFlush VSync when DWM composes at this monitor's refresh rate.
        // On mixed-Hz multi-monitor setups (e.g. 60Hz primary + 180Hz secondary),
        // switch to the high-resolution waitable timer matched to the active display.
        bool useDwm = Math.Abs(dwmHz - monHz) <= 3.5;
        double effectiveHz = useDwm ? dwmHz : monHz;
        int nextHz = Math.Max(3000, Math.Min(36000, (int)Math.Round(effectiveHz * 100.0)));
        int nextPref = useDwm ? 1 : 0;
        if (nextHz != targetHzInt || nextPref != dwmSyncPreferred)
        {
            targetHzInt = nextHz;
            dwmSyncPreferred = nextPref;
            Interlocked.Increment(ref monitorGeneration);
            if (wakeEvent != IntPtr.Zero) SetEvent(wakeEvent);
        }
    }

    public void SetMode(int newMode, int idleDelayMs)
    {
        int prev = mode;
        idleMs = idleDelayMs > 10 ? idleDelayMs : 10;
        mode = newMode;
        if (prev != newMode && wakeEvent != IntPtr.Zero)
            SetEvent(wakeEvent);
    }

    public void CompleteFrame()
    {
        Interlocked.Exchange(ref pendingFrame, 0);
    }

    public void Start()
    {
        if (thread != null || stopped) return;
        thread = new Thread(Loop);
        thread.IsBackground = true;
        thread.Name = "PawCursor.FramePacer";
        thread.Priority = ThreadPriority.AboveNormal;
        thread.Start();
    }

    void PostTick()
    {
        if (stopped || targetHwnd == IntPtr.Zero) return;
        if (Interlocked.CompareExchange(ref pendingFrame, 1, 0) == 0)
        {
            if (!PostMessage(targetHwnd, WM_APP_FRAME, IntPtr.Zero, IntPtr.Zero))
                Interlocked.Exchange(ref pendingFrame, 0);
        }
    }

    void WaitDuration(double seconds, IntPtr[] timerHandles, IntPtr[] idleHandles)
    {
        if (seconds <= 0.0002) return;
        if (waitTimer != IntPtr.Zero)
        {
            long due = -(long)Math.Round(seconds * 10000000.0);
            if (due >= 0) due = -1;
            if (SetWaitableTimer(waitTimer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
            {
                WaitForMultipleObjects(3, timerHandles, false, 1000);
                return;
            }
        }
        uint ms = (uint)Math.Max(1, (int)Math.Round(seconds * 1000.0));
        WaitForMultipleObjects(2, idleHandles, false, ms);
    }

    void Loop()
    {
        IntPtr[] idleHandles = { stopEvent, wakeEvent };
        IntPtr[] timerHandles = { stopEvent, wakeEvent, waitTimer };
        double nextDeadline = watch.Elapsed.TotalSeconds;
        int fastDwmCount = 0;
        int slowDwmCount = 0;
        bool dwmDisabled = false;
        int lastGen = Thread.VolatileRead(ref monitorGeneration);

        while (!stopped)
        {
            int curMode = mode;
            if (curMode == ModeIdle)
            {
                WaitForMultipleObjects(2, idleHandles, false, (uint)idleMs);
                if (stopped) break;
                PostTick();
                nextDeadline = watch.Elapsed.TotalSeconds;
                continue;
            }

            if (curMode == ModeSleep)
            {
                double period = 1.0 / 30.0;
                double now = watch.Elapsed.TotalSeconds;
                if (nextDeadline < now - period * 2.0) nextDeadline = now;
                nextDeadline += period;
                WaitDuration(nextDeadline - now, timerHandles, idleHandles);
                if (stopped) break;
                PostTick();
                continue;
            }

            // Active mode: full display refresh rate (60Hz / 120Hz / 144Hz / 165Hz / 180Hz / 240Hz / 360Hz)
            int gen = Thread.VolatileRead(ref monitorGeneration);
            if (gen != lastGen)
            {
                lastGen = gen;
                fastDwmCount = 0;
                slowDwmCount = 0;
                dwmDisabled = false;
                nextDeadline = watch.Elapsed.TotalSeconds;
            }

            int pref = dwmSyncPreferred;
            double hz = targetHzInt / 100.0;
            double framePeriod = 1.0 / hz;

            if (pref == 1 && !dwmDisabled)
            {
                double t0 = watch.Elapsed.TotalSeconds;
                int hr;
                try { hr = DwmFlush(); }
                catch (Exception) { hr = -1; }
                if (stopped) break;
                double elapsed = watch.Elapsed.TotalSeconds - t0;

                if (hr != 0)
                {
                    dwmDisabled = true;
                    nextDeadline = watch.Elapsed.TotalSeconds;
                    continue;
                }
                if (elapsed < 0.0008)
                {
                    if (++fastDwmCount >= 4)
                    {
                        // DwmFlush is not blocking (e.g., RDP / disconnected session); use waitable timer.
                        dwmDisabled = true;
                        nextDeadline = watch.Elapsed.TotalSeconds;
                        continue;
                    }
                }
                else
                {
                    fastDwmCount = 0;
                    if (hz > 75.0 && elapsed > framePeriod * 1.45)
                    {
                        if (++slowDwmCount >= 6)
                        {
                            // DwmFlush is pacing to a slower monitor than the active high-Hz display.
                            dwmDisabled = true;
                            nextDeadline = watch.Elapsed.TotalSeconds;
                            continue;
                        }
                    }
                    else
                    {
                        slowDwmCount = 0;
                    }
                }

                PostTick();
                nextDeadline = watch.Elapsed.TotalSeconds;
            }
            else
            {
                double now = watch.Elapsed.TotalSeconds;
                if (nextDeadline < now - framePeriod * 2.0)
                    nextDeadline = now;
                nextDeadline += framePeriod;
                WaitDuration(nextDeadline - now, timerHandles, idleHandles);
                if (stopped) break;
                PostTick();
            }
        }
    }

    public void Dispose()
    {
        stopped = true;
        if (stopEvent != IntPtr.Zero) SetEvent(stopEvent);
        if (thread != null)
        {
            if (thread.IsAlive && !thread.Join(500))
                try { thread.Interrupt(); } catch (Exception) { }
            thread = null;
        }
        if (waitTimer != IntPtr.Zero) CloseHandle(waitTimer);
        if (wakeEvent != IntPtr.Zero) CloseHandle(wakeEvent);
        if (stopEvent != IntPtr.Zero) CloseHandle(stopEvent);
        if (raisedTimerResolution) timeEndPeriod(1);
    }
}
