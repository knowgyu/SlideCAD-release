using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace SlideCAD;

internal sealed class Host : IDisposable
{
    const string Class = "SlideCAD.Host";
    const int CopyData = 0x4A;
    static readonly nint MessageOnly = -3;
    readonly WindowProc callback;
    readonly nint window;
    readonly Action notify, leave;
    readonly nint module = GetModuleHandle(null);

    public Host(Action notify, Action leave)
    {
        this.notify = notify;
        this.leave = leave;
        callback = Dispatch;
        var cls = new WindowClass { Procedure = Marshal.GetFunctionPointerForDelegate(callback), Instance = module, Name = Class };
        if (RegisterClass(ref cls) == 0) throw new InvalidOperationException();
        window = CreateWindowEx(0, Class, "", 0, 0, 0, 0, 0, MessageOnly, 0, module, 0);
        if (window == 0) throw new InvalidOperationException();
    }

    public static bool TakeOver(Mutex mutex)
    {
        var old = FindWindowEx(MessageOnly, 0, Class, null);
        if (old == 0)
        {
            MessageBox.Show("이전 SlideCAD를 트레이에서 끝낸 뒤 다시 실행하세요");
            return false;
        }
        string path = Environment.ProcessPath!;
        var data = new Payload { Size = (path.Length+1)*2, Text = Marshal.StringToHGlobalUni(path) };
        var timer = Stopwatch.StartNew();
        try
        {
            if (SendMessageTimeout(old, CopyData, 0, ref data, 2, 5000, out var answer) == 0 || answer != 2)
                return false;
            try { return mutex.WaitOne(Math.Max(0,5000-(int)timer.ElapsedMilliseconds)); }
            catch (AbandonedMutexException) { return true; }
        }
        finally { Marshal.FreeHGlobal(data.Text); }
    }

    nint Dispatch(nint hwnd, uint message, nint w, nint l)
    {
        if (message != CopyData || l == 0) return DefWindowProc(hwnd,message,w,l);
        var data = Marshal.PtrToStructure<Payload>(l);
        if (data.Size is < 4 or > 65536 || data.Size%2 != 0 || data.Text == 0) return 0;
        var path = Marshal.PtrToStringUni(data.Text,data.Size/2-1);
        if (!Path.IsPathFullyQualified(path)) return 0;
        bool same = string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(same ? notify : leave);
        return same ? 1 : 2;
    }

    public void Dispose()
    {
        DestroyWindow(window);
        UnregisterClass(Class,module);
        GC.KeepAlive(callback);
    }

    delegate nint WindowProc(nint h, uint m, nint w, nint l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WindowClass
    {
        public uint Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background, Menu;
        public string Name;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Payload { public nint Tag; public int Size; public nint Text; }
    [DllImport("kernel32", CharSet=CharSet.Unicode)] static extern nint GetModuleHandle(string? name);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern ushort RegisterClass(ref WindowClass c);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern bool UnregisterClass(string name,nint module);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern nint FindWindowEx(nint parent,nint after,string name,string? title);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern nint CreateWindowEx(int ex,string name,string title,int style,int x,int y,int width,int height,nint parent,nint menu,nint module,nint param);
    [DllImport("user32")] static extern bool DestroyWindow(nint window);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern nint DefWindowProc(nint h,uint m,nint w,nint l);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern nint SendMessageTimeout(nint h,uint m,nint w,ref Payload data,uint flags,uint timeout,out nint result);
}
