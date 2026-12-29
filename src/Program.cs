using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// Independent implementation. No network, user-media access or player configuration writes.
// PotPlayer IPC units: milliseconds for position, 1000 = normal speed.
public struct PlayerTarget {
    public IntPtr Handle;
    public uint ProcessId;
    public PlayerTarget(IntPtr h, uint p) { Handle = h; ProcessId = p; }
    public bool Empty { get { return Handle == IntPtr.Zero; } }
}
public interface IPlayer {
    bool Focused(PlayerTarget target);
    bool Speed(PlayerTarget target, int value);
    bool Seek(PlayerTarget target, int delta);
}
public sealed class HoldState {
    public const int HoldMilliseconds = 300;
    readonly IPlayer player;
    readonly Action<string> timing;
    PlayerTarget right, left;
    long rightStart, leftNext;
    bool speedAttempted;
    public HoldState(IPlayer p) : this(p,null) { }
    public HoldState(IPlayer p, Action<string> reportTiming) { player = p; timing = reportTiming; }
    public void Down(int key, PlayerTarget target, long now) {
        if (key == 39 && right.Empty) {
            right = target;
            rightStart = now;
            speedAttempted = false;
        } else if (key == 37 && left.Empty) {
            left = target;
            leftNext = now + 150;
            if (player.Focused(left)) player.Seek(left, -5000);
        }
    }
    public void Up(int key, long now) {
        if (key == 39 && !right.Empty) {
            if (speedAttempted) player.Speed(right, 1000);
            else if (now - rightStart < HoldMilliseconds && player.Focused(right)) player.Seek(right, 5000);
            right = new PlayerTarget();
            speedAttempted = false;
        } else if (key == 37) left = new PlayerTarget();
    }
    public void Tick(long now) {
        if (!right.Empty) {
            if (!player.Focused(right)) CancelRight();
            else if (!speedAttempted && now - rightStart >= HoldMilliseconds) {
                speedAttempted = true;
                var watch = Stopwatch.StartNew();
                bool ok = player.Speed(right, 3000);
                watch.Stop();
                if (timing != null) timing("hold trigger_ms="+(now-rightStart)+" command_ms="+watch.ElapsedMilliseconds+" verified="+ok);
            }
        }
        if (!left.Empty) {
            if (!player.Focused(left)) left = new PlayerTarget();
            else if (now >= leftNext) {
                player.Seek(left, -5000);
                leftNext = now + 150;
            }
        }
    }
    void CancelRight() {
        if (speedAttempted) player.Speed(right, 1000);
        right = new PlayerTarget();
        speedAttempted = false;
    }
    public void Cancel() { CancelRight(); left = new PlayerTarget(); }
}
public static class Native {
    public delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] public struct KeyboardData {
        public uint Key, Scan, Flags, Time;
        public UIntPtr Extra;
    }
    [StructLayout(LayoutKind.Sequential)] public struct GuiThreadInfo {
        public uint Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder b, int n);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll", SetLastError=true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll", SetLastError=true)] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] public static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint size);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll", SetLastError=true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll", SetLastError=true)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint message, UIntPtr w, IntPtr l, uint flags, uint timeout, out UIntPtr result);
    public static string Class(IntPtr h) { var b = new StringBuilder(128); GetClassName(h,b,b.Capacity); return b.ToString(); }
    public static bool Down(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }
    public static bool Modified() { return Down(16) || Down(17) || Down(18) || Down(91) || Down(92); }
}
// Apply the staged rate through a native playback action. Calibrate custom
// speed steps from the result without reading or changing player settings.
public sealed class NativeRateTransition {
    public delegate bool Stage(PlayerTarget target, int value);
    public delegate bool Action(PlayerTarget target);
    public delegate bool Read(PlayerTarget target, out long value);
    PlayerTarget last;
    int step = 100;
    public bool Apply(PlayerTarget target, int value, Stage stage, Action decrease, Read read) {
        if (target.Empty || (value != 1000 && value != 3000)) return false;
        if (last.Handle != target.Handle || last.ProcessId != target.ProcessId) { last=target; step=100; }
        for (int attempt=0; attempt<2; attempt++) {
            int staged=value+step;
            if (staged < 200 || staged > 12000 || !stage(target,staged) || !decrease(target)) return false;
            long actual;
            if (!read(target,out actual) || actual < 200 || actual > 12000) return false;
            long measured=staged-actual;
            if (measured <= 0 || measured > 9000) return false;
            step=(int)measured;
            if (actual == value) return true;
        }
        return false;
    }
}
public sealed class PotPlayer : IPlayer {
    static bool MainClass(string s) { return s.Equals("PotPlayer64",StringComparison.OrdinalIgnoreCase) || s.Equals("PotPlayer",StringComparison.OrdinalIgnoreCase); }
    public static bool Valid(PlayerTarget t) {
        if (t.Empty || !Native.IsWindow(t.Handle) || !MainClass(Native.Class(t.Handle))) return false;
        uint pid;
        Native.GetWindowThreadProcessId(t.Handle,out pid);
        if (pid != t.ProcessId) return false;
        IntPtr process = Native.OpenProcess(0x1000,false,pid);
        if (process == IntPtr.Zero) return false;
        try {
            var path = new StringBuilder(1024);
            uint length = (uint)path.Capacity;
            if (!Native.QueryFullProcessImageName(process,0,path,ref length)) return false;
            string name = Path.GetFileName(path.ToString());
            return name.Equals("PotPlayerMini64.exe",StringComparison.OrdinalIgnoreCase) || name.Equals("PotPlayerMini.exe",StringComparison.OrdinalIgnoreCase) || name.Equals("PotPlayer.exe",StringComparison.OrdinalIgnoreCase);
        } catch { return false; }
        finally { Native.CloseHandle(process); }
    }
    public static PlayerTarget Foreground() {
        IntPtr h = Native.GetForegroundWindow();
        uint pid;
        Native.GetWindowThreadProcessId(h,out pid);
        var t = new PlayerTarget(h,pid);
        return Valid(t) ? t : new PlayerTarget();
    }
    public bool Focused(PlayerTarget t) {
        if (!Valid(t) || Native.GetForegroundWindow() != t.Handle || !Native.IsWindowEnabled(t.Handle) || Native.Modified()) return false;
        var info = new Native.GuiThreadInfo();
        info.Size = (uint)Marshal.SizeOf(info);
        uint pid;
        uint thread = Native.GetWindowThreadProcessId(t.Handle,out pid);
        if (!Native.GetGUIThreadInfo(thread,ref info) || (info.Flags & 0x1e) != 0) return false;
        string cls = Native.Class(info.Focus);
        return !(cls.StartsWith("Edit",StringComparison.OrdinalIgnoreCase) || cls.StartsWith("RichEdit",StringComparison.OrdinalIgnoreCase) || cls.StartsWith("ComboBox",StringComparison.OrdinalIgnoreCase));
    }
    public static bool Command(PlayerTarget t, uint command, long arg, out long value) {
        value = 0;
        if (!Valid(t)) return false;
        UIntPtr result;
        if (Native.SendMessageTimeout(t.Handle,0x400,new UIntPtr(command),new IntPtr(arg),2,120,out result) == IntPtr.Zero) return false;
        value = unchecked((long)result.ToUInt64());
        return true;
    }
    readonly NativeRateTransition rate = new NativeRateTransition();
    bool StageRate(PlayerTarget t, int value) {
        long ignored;
        return value >= 200 && value <= 12000 && Command(t,0x5016,value,out ignored);
    }
    bool DecreaseRate(PlayerTarget t) {
        if (!Valid(t)) return false;
        UIntPtr ignored;
        return Native.SendMessageTimeout(t.Handle,0x111,new UIntPtr(10247),IntPtr.Zero,2,400,out ignored) != IntPtr.Zero;
    }
    bool ReadRate(PlayerTarget t, out long value) { return Command(t,0x5015,0,out value); }
    public bool Speed(PlayerTarget t, int value) {
        if (value != 1000 && value != 3000) return false;
        bool ok = rate.Apply(t,value,StageRate,DecreaseRate,ReadRate);
        if (!ok) {
            Program.Log("native speed apply failed");
            if (value == 3000) Program.Log("native speed recovery verified="+rate.Apply(t,1000,StageRate,DecreaseRate,ReadRate));
        }
        return ok;
    }
    public bool Seek(PlayerTarget t, int delta) {
        if (delta != 5000 && delta != -5000) return false;
        long pos, total, ignored;
        if (!Command(t,0x5004,0,out pos) || !Command(t,0x5002,0,out total) || total <= 0 || pos < 0 || pos > total) return false;
        return Command(t,0x5005,Math.Max(0,Math.Min(total-1,pos+delta)),out ignored);
    }
}
public sealed class QuitWindow : NativeWindow, IDisposable {
    readonly Action quit;
    public QuitWindow(Action action) {
        quit = action;
        CreateHandle(new CreateParams { Caption="potplayer-speed3x", Parent=new IntPtr(-3) });
        if (!Native.RegisterHotKey(Handle,1,0x4003,0x54)) throw new InvalidOperationException("Cannot register Ctrl+Alt+T");
    }
    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x312 && m.WParam.ToInt32() == 1) quit();
        base.WndProc(ref m);
    }
    public void Dispose() { Native.UnregisterHotKey(Handle,1); DestroyHandle(); }
}
public sealed class HelperContext : ApplicationContext {
    struct Input { public int Key; public bool Pressed; public long Time, Recognized; public PlayerTarget Target; }
    readonly Queue<Input> inputs = new Queue<Input>();
    readonly PotPlayer player = new PotPlayer();
    readonly HoldState state;
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Native.HookProc callback;
    readonly System.Windows.Forms.Timer timer;
    readonly NotifyIcon tray;
    readonly QuitWindow quit;
    IntPtr hook;
    bool rightCaptured, leftCaptured, disposed;
    public HelperContext() {
        state = new HoldState(player,Program.Log);
        callback = OnKeyboard;
        quit = new QuitWindow(ExitThread);
        hook = Native.SetWindowsHookEx(13,callback,Native.GetModuleHandle(null),0);
        if (hook == IntPtr.Zero) { quit.Dispose(); throw new InvalidOperationException("Keyboard hook installation failed"); }
        tray = new NotifyIcon { Icon=SystemIcons.Application, Text="potplayer-speed3x · 运行中", Visible=true };
        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Items.Add("右方向键短按前进 5 秒，长按 0.3 秒进入 3 倍速").Enabled=false;
        tray.ContextMenuStrip.Items.Add("退出（Ctrl+Alt+T）",null,delegate { ExitThread(); });
        timer = new System.Windows.Forms.Timer { Interval=10 };
        timer.Tick += Pump;
        timer.Start();
        Program.Log("started version="+Application.ProductVersion+" threshold_ms="+HoldState.HoldMilliseconds);
    }
    IntPtr OnKeyboard(int code, IntPtr message, IntPtr data) {
        if (code < 0) return Native.CallNextHookEx(hook,code,message,data);
        int msg = message.ToInt32();
        bool down = msg == 0x100 || msg == 0x104;
        bool up = msg == 0x101 || msg == 0x105;
        if (!down && !up) return Native.CallNextHookEx(hook,code,message,data);
        var key = (Native.KeyboardData)Marshal.PtrToStructure(data,typeof(Native.KeyboardData));
        if (key.Key != 37 && key.Key != 39) return Native.CallNextHookEx(hook,code,message,data);
        // KBDLLHOOKSTRUCT.time is the original input timestamp. Include dispatch
        // delay in the hold interval instead of starting after window validation.
        long arrived = clock.ElapsedMilliseconds;
        uint age = unchecked((uint)Environment.TickCount-key.Time);
        long pressedAt = Math.Max(0,arrived-Math.Min((long)age,60000));
        bool captured = key.Key == 39 ? rightCaptured : leftCaptured;
        if (up && captured) {
            inputs.Enqueue(new Input { Key=(int)key.Key,Pressed=false,Time=pressedAt });
            if (key.Key == 39) rightCaptured=false; else leftCaptured=false;
            return new IntPtr(1);
        }
        if (down) {
            if (captured) return new IntPtr(1);
            var target = PotPlayer.Foreground();
            if (!target.Empty && player.Focused(target)) {
                if (key.Key == 39) rightCaptured=true; else leftCaptured=true;
                inputs.Enqueue(new Input { Key=(int)key.Key,Pressed=true,Time=pressedAt,Recognized=clock.ElapsedMilliseconds,Target=target });
                return new IntPtr(1);
            }
        }
        return Native.CallNextHookEx(hook,code,message,data);
    }
    void Pump(object sender, EventArgs args) {
        try {
            while (inputs.Count > 0) {
                Input input = inputs.Dequeue();
                if (input.Pressed) {
                    state.Down(input.Key,input.Target,input.Time);
                    if (input.Key == 39) Program.Log("input capture_ms="+(input.Recognized-input.Time)+" dispatch_ms="+(clock.ElapsedMilliseconds-input.Time));
                }
                else state.Up(input.Key,input.Time);
            }
            state.Tick(clock.ElapsedMilliseconds);
        } catch { state.Cancel(); Program.Log("input processing failed"); }
    }
    protected override void ExitThreadCore() {
        if (!disposed) {
            disposed=true;
            timer.Stop();
            state.Cancel();
            if (hook != IntPtr.Zero) { Native.UnhookWindowsHookEx(hook); hook=IntPtr.Zero; }
            quit.Dispose();
            tray.Visible=false;
            tray.Dispose();
            timer.Dispose();
            Program.Log("stopped");
        }
        base.ExitThreadCore();
    }
}
public static class Program {
    public static string Home { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"potplayer-speed3x"); } }
    public static void Log(string text) {
        try {
            Directory.CreateDirectory(Home);
            string path=Path.Combine(Home,"status.log");
            if (File.Exists(path) && new FileInfo(path).Length > 32768) File.WriteAllText(path,"");
            File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" "+text+Environment.NewLine,Encoding.UTF8);
        } catch { }
    }
    [STAThread] public static void Main(string[] args) {
        if (args.Length == 1 && args[0] == "--self-test") { SelfTest.Run(); return; }
        if (args.Length != 0) return;
        bool created;
        using (var mutex=new Mutex(true,@"Local\potplayer-speed3x",out created)) {
            if (!created) return;
            Application.EnableVisualStyles();
            try { using (var app = new HelperContext()) Application.Run(app); }
            catch (Exception e) { Log("startup failed "+e.GetType().Name); }
            finally { mutex.ReleaseMutex(); }
        }
    }
}
public static class SelfTest {
    sealed class RateFake {
        public int Current, Step, Stages, Actions, Reads;
        public bool StageOk=true, ActionOk=true, ReadOk=true, NoOp;
        public bool Stage(PlayerTarget t,int v) { Stages++; if(StageOk)Current=v;return StageOk; }
        public bool Decrease(PlayerTarget t) { Actions++;if(ActionOk && !NoOp)Current-=Step;return ActionOk; }
        public bool Read(PlayerTarget t,out long v) { Reads++;v=Current;return ReadOk; }
    }
    sealed class Fake : IPlayer {
        public bool HasFocus=true;
        public bool Success=true;
        public List<string> Calls=new List<string>();
        public bool Focused(PlayerTarget target) { return HasFocus; }
        public bool Speed(PlayerTarget target,int value) { Calls.Add("speed "+value); return Success; }
        public bool Seek(PlayerTarget target,int value) { Calls.Add("seek "+value); return Success; }
    }
    static int count;
    static void Check(bool yes,string message) { if (!yes) throw new Exception(message); count++; }
    public static void Run() {
        string result;
        try {
            var t=new PlayerTarget(new IntPtr(123),456);
            var f=new Fake();var s=new HoldState(f);
            s.Down(39,t,0);s.Tick(299);Check(f.Calls.Count==0,"299 ms must wait");s.Up(39,299);
            Check(String.Join(",",f.Calls.ToArray())=="seek 5000","short press exactly one seek");
            f=new Fake();s=new HoldState(f);s.Down(39,t,0);s.Tick(300);s.Tick(500);s.Tick(1000);
            Check(String.Join(",",f.Calls.ToArray())=="speed 3000","fixed speed once");s.Up(39,1100);
            Check(String.Join(",",f.Calls.ToArray())=="speed 3000,speed 1000","release restore without seek");
            f=new Fake();s=new HoldState(f);s.Down(39,t,0);s.Tick(300);f.HasFocus=false;s.Tick(310);s.Up(39,400);
            Check(String.Join(",",f.Calls.ToArray())=="speed 3000,speed 1000","focus loss restore");
            f=new Fake();s=new HoldState(f);s.Down(39,t,0);f.HasFocus=false;s.Up(39,100);
            Check(f.Calls.Count==0,"no seek after focus loss");
            f=new Fake();s=new HoldState(f);s.Down(39,t,0);s.Up(39,400);
            Check(f.Calls.Count==0,"late event loop does not misclassify long as short");
            f=new Fake();s=new HoldState(f);s.Down(37,t,0);s.Tick(149);s.Tick(150);s.Tick(300);s.Up(37,310);s.Tick(600);
            Check(String.Join(",",f.Calls.ToArray())=="seek -5000,seek -5000,seek -5000","left repeat stops on release");
            f=new Fake();s=new HoldState(f);s.Down(37,t,0);f.HasFocus=false;s.Tick(150);s.Tick(300);
            Check(f.Calls.Count==1,"left stops at focus loss");
            f=new Fake();s=new HoldState(f);s.Down(39,t,0);s.Tick(300);s.Cancel();s.Cancel();
            Check(String.Join(",",f.Calls.ToArray())=="speed 3000,speed 1000","shutdown restore once");
            f=new Fake();f.Success=false;s=new HoldState(f);s.Down(39,t,0);s.Tick(300);s.Tick(500);s.Up(39,600);
            Check(String.Join(",",f.Calls.ToArray())=="speed 3000,speed 1000","failure resets without repeated commands");
            var real=new PotPlayer();long value;
            Check(!PotPlayer.Command(new PlayerTarget(),0x5016,3000,out value),"reject invalid target");
            Check(!real.Speed(t,2000),"reject unsupported speed");
            Check(!real.Seek(t,1234),"reject unsupported seek");
            CheckRates(t);
            result="PASS "+count+" assertions";
        } catch(Exception e) { result="FAIL "+e.Message; Environment.ExitCode=1; }
        File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"self-test-result.txt"),result,Encoding.UTF8);
    }
    static void CheckRates(PlayerTarget t) {
        var f=new RateFake();
        foreach(int step in new[]{50,100,500,1000}) {
            f.Step=step;f.Stages=f.Actions=f.Reads=0;var r=new NativeRateTransition();
            Check(r.Apply(t,3000,f.Stage,f.Decrease,f.Read) && f.Current==3000,"3x custom step");
            Check(f.Actions<=2,"bounded correction");
            int before=f.Actions;
            Check(r.Apply(t,1000,f.Stage,f.Decrease,f.Read) && f.Current==1000,"1x custom step");
            Check(f.Actions==before+1,"cached step single action");
            f.Step=step==500?100:500;
            Check(r.Apply(t,3000,f.Stage,f.Decrease,f.Read) && f.Current==3000,"runtime step change");
        }
        var rate=new NativeRateTransition();int old=f.Stages;
        Check(!rate.Apply(new PlayerTarget(),3000,f.Stage,f.Decrease,f.Read) && f.Stages==old,"empty denied");
        Check(!rate.Apply(t,2000,f.Stage,f.Decrease,f.Read) && f.Stages==old,"unsupported denied");
        f.StageOk=false;old=f.Actions;
        Check(!rate.Apply(t,3000,f.Stage,f.Decrease,f.Read) && f.Actions==old,"stage failure stops");f.StageOk=true;
        f.ActionOk=false;old=f.Reads;
        Check(!rate.Apply(t,3000,f.Stage,f.Decrease,f.Read) && f.Reads==old,"native failure stops");f.ActionOk=true;
        f.ReadOk=false;Check(!rate.Apply(t,3000,f.Stage,f.Decrease,f.Read),"read failure denied");f.ReadOk=true;
        f.NoOp=true;Check(!rate.Apply(t,3000,f.Stage,f.Decrease,f.Read),"no-op denied");f.NoOp=false;
        f.Step=100;Check(rate.Apply(t,3000,f.Stage,f.Decrease,f.Read),"recovery after failed read");
    }
}
