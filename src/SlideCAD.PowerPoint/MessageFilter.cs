using System.Runtime.InteropServices;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SlideCAD.PowerPoint.Tests")]

namespace SlideCAD.PowerPoint;

[ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IOleMessageFilter
{
    [PreserveSig] int HandleInComingCall(int callType, nint taskCaller, int tickCount, nint interfaceInfo);
    [PreserveSig] int RetryRejectedCall(nint taskCallee, int tickCount, int rejectType);
    [PreserveSig] int MessagePending(nint taskCallee, int tickCount, int pendingType);
}

// FR-42: when PowerPoint is busy (dialog open, saving) it rejects calls. Retry for up to 300 ms,
// then give up so the call fails with RPC_E_CALL_REJECTED and the scene is hidden until next time.
sealed class MessageFilter : IOleMessageFilter
{
    [ThreadStatic] internal static bool InteractiveRead;
    const int SERVERCALL_RETRYLATER = 2;
    const int PENDINGMSG_WAITDEFPROCESS = 2;
    const int RetryBudgetMs = 300;
    const int RetryStepMs = 80;

    [DllImport("ole32.dll")]
    static extern int CoRegisterMessageFilter(IOleMessageFilter? filter, out IOleMessageFilter? previous);

    // Call on the STA thread that makes the PowerPoint calls; null removes the filter.
    public static void Register(MessageFilter? filter) =>
        Marshal.ThrowExceptionForHR(CoRegisterMessageFilter(filter, out _));

    public int HandleInComingCall(int callType, nint taskCaller, int tickCount, nint interfaceInfo) => 0;

    // Returns the delay before retrying, or -1 to cancel the call.
    public int RetryRejectedCall(nint taskCallee, int tickCount, int rejectType) =>
        !InteractiveRead && rejectType == SERVERCALL_RETRYLATER && tickCount < RetryBudgetMs
            ? Math.Min(RetryStepMs, RetryBudgetMs - tickCount)
            : -1;

    public int MessagePending(nint taskCallee, int tickCount, int pendingType) => PENDINGMSG_WAITDEFPROCESS;
}
