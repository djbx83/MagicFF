using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MagicFF.Core.Jobs;

/// <summary>
/// Windows 11 treats a process without a visible window as background work: it may run it on efficiency
/// cores at lower clocks (EcoQoS) and ignore its timer-resolution requests, so the sleeps behind "-re"
/// become ~15.6 ms coarse. ffmpeg started from a terminal has a console window and is not affected;
/// ffmpeg started by this app (no window) is. This opts the child process out of both behaviours.
/// </summary>
public static class ProcessTuning
{
    private const int ProcessPowerThrottling = 4; // PROCESS_INFORMATION_CLASS.ProcessPowerThrottling
    private const uint CurrentVersion = 1; // PROCESS_POWER_THROTTLING_CURRENT_VERSION
    private const uint ExecutionSpeed = 0x1; // PROCESS_POWER_THROTTLING_EXECUTION_SPEED
    private const uint IgnoreTimerResolution = 0x4; // PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION

    /// <summary>Set to false to measure the difference.</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>Returns true when the setting was applied.</summary>
    public static bool DisableThrottling(Process process)
    {
        if (!Enabled || !OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            // ControlMask = the behaviours we decide on; StateMask = 0 means "off" for each of them.
            var state = new PowerThrottlingState
            {
                Version = CurrentVersion,
                ControlMask = ExecutionSpeed | IgnoreTimerResolution,
                StateMask = 0,
            };
            return SetProcessInformation(process.Handle, ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PowerThrottlingState>());
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or EntryPointNotFoundException)
        {
            return false; // exited already, or an old Windows without the API
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess, int processInformationClass, ref PowerThrottlingState processInformation, uint processInformationSize);
}
