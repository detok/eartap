using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace EarTap {
    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey {
        public Guid Format; public uint Id;
        public PropertyKey(string format, uint id) { Format = new Guid(format); Id = id; }
    }
    // Large enough for native PROPVARIANT on both x86 and x64; value union starts at offset 8.
    [StructLayout(LayoutKind.Explicit, Size=24)]
    struct PropVariant {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public short Bool;
        [FieldOffset(8)] public IntPtr Pointer;
    }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceEnumerator {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint state, out IDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceCollection {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice {
        [PreserveSig] int Activate(ref Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }
    // IAudioEndpointVolume vtable in native order, through GetMute.
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEndpointVolume {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr callback);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr callback);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float level, IntPtr context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel,float level,IntPtr context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel,float level,IntPtr context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel,out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel,out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute,IntPtr context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
    sealed class Endpoint {
        public string Id, Name;
        public Endpoint(string id, string name) { Id=id; Name=name; }
    }
    static class Audio {
        static readonly Guid EnumeratorId = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        static PropertyKey ListenKey = new PropertyKey("24DBB0FC-9311-4B3D-9CF0-18FF155639D4", 1);
        static PropertyKey FriendlyName = new PropertyKey("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14);
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant value);
        static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
        static void Release(object o) { if(o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }
        static IDeviceEnumerator Open() { return (IDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorId)); }
        public static List<Endpoint> Inputs() {
            var results = new List<Endpoint>(); IDeviceEnumerator e=null; IDeviceCollection c=null;
            try {
                e=Open(); Check(e.EnumAudioEndpoints(1,1,out c)); uint count; Check(c.GetCount(out count));
                for(uint i=0;i<count;i++) {
                    IDevice d=null; IPropertyStore s=null;
                    try {
                        Check(c.Item(i,out d)); string id; Check(d.GetId(out id));
                        Check(d.OpenPropertyStore(0,out s)); PropVariant p;
                        Check(s.GetValue(ref FriendlyName,out p));
                        try { results.Add(new Endpoint(id, p.Type==31 ? (Marshal.PtrToStringUni(p.Pointer) ?? id) : id)); }
                        finally { PropVariantClear(ref p); }
                    } finally { Release(s); Release(d); }
                }
                results.Sort(delegate(Endpoint a,Endpoint b) { return String.Compare(a.Name,b.Name,StringComparison.CurrentCultureIgnoreCase); });
                return results;
            } finally { Release(c); Release(e); }
        }
        static T WithStore<T>(string id, uint access, Func<IPropertyStore,T> action) {
            IDeviceEnumerator e=null; IDevice d=null; IPropertyStore s=null;
            try {
                e=Open(); Check(e.GetDevice(id,out d)); uint state; Check(d.GetState(out state));
                if(state!=1) throw new InvalidOperationException("The selected input is not active. Reconnect it or select another input.");
                Check(d.OpenPropertyStore(access,out s)); return action(s);
            } finally { Release(s); Release(d); Release(e); }
        }
        static T WithVolume<T>(string id, Func<IEndpointVolume,T> action) {
            IDeviceEnumerator e=null; IDevice d=null; object volume=null;
            try {
                e=Open(); Check(e.GetDevice(id,out d)); uint state; Check(d.GetState(out state));
                if(state!=1) throw new InvalidOperationException("The selected input is not active.");
                Guid iid=typeof(IEndpointVolume).GUID;
                Check(d.Activate(ref iid,23,IntPtr.Zero,out volume)); // CLSCTX_ALL
                return action((IEndpointVolume)volume);
            } finally { Release(volume); Release(d); Release(e); }
        }
        public static string Playback() {
            IDeviceEnumerator e=null; IDevice d=null;
            try {
                e=Open(); Check(e.GetDefaultAudioEndpoint(0,1,out d));
                string id; Check(d.GetId(out id)); return id;
            } finally { Release(d); Release(e); }
        }
        public static bool Mute(string id,bool? value) {
            return WithVolume<bool>(id,delegate(IEndpointVolume v) {
                if(value.HasValue) { Check(v.SetMute(value.Value,IntPtr.Zero)); return value.Value; }
                bool state; Check(v.GetMute(out state)); return state;
            });
        }
        static int VolumePercent(IEndpointVolume v) {
            float level; Check(v.GetMasterVolumeLevelScalar(out level));
            if(Single.IsNaN(level) || Single.IsInfinity(level)) throw new InvalidOperationException("Invalid input volume returned by Windows.");
            return Math.Max(0,Math.Min(100,(int)Math.Round(level*100)));
        }
        public static int ReadVolume(string id) {
            return WithVolume<int>(id,VolumePercent);
        }
        public static int SetVolume(string id,int percent) {
            if(percent<0 || percent>100) throw new ArgumentOutOfRangeException("percent");
            return WithVolume<int>(id,delegate(IEndpointVolume v) {
                Check(v.SetMasterVolumeLevelScalar(percent/100f,IntPtr.Zero));
                return VolumePercent(v);
            });
        }
        public static bool Read(string id) {
            return WithStore<bool>(id,0,delegate(IPropertyStore s) {
                PropVariant p; Check(s.GetValue(ref ListenKey,out p));
                try {
                    if(p.Type==0 || p.Type==1) return false;
                    if(p.Type!=11) throw new InvalidOperationException("Windows returned an unexpected monitoring property type.");
                    return p.Bool!=0;
                } finally { PropVariantClear(ref p); }
            });
        }
        public static bool Set(string id,bool enabled) {
            WithStore<bool>(id,2,delegate(IPropertyStore s) {
                PropVariant p=new PropVariant(); p.Type=11; p.Bool=enabled ? (short)-1 : (short)0;
                Check(s.SetValue(ref ListenKey,ref p)); Check(s.Commit()); return true;
            });
            bool actual=Read(id);
            if(actual!=enabled) throw new InvalidOperationException("Windows did not confirm the requested monitoring change.");
            return actual;
        }
    }
    // Read-only CCD database query: Windows' Win+P projection topology.
    // No SetDisplayConfig, DDC/CI, monitor input commands or keyboard hooks.
    enum ProjectionMode : uint { Unknown=0, PcOnly=1, Duplicate=2, Extend=4, SecondOnly=8 }
    static class Projection {
        const uint DatabaseCurrent=4;
        const int InsufficientBuffer=122;
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags,ref uint paths,IntPtr pathArray,ref uint modes,IntPtr modeArray,out uint topology);
        public static ProjectionMode Read() {
            for(int attempt=0;attempt<3;attempt++) {
                uint paths,modes,topology;
                int result=GetDisplayConfigBufferSizes(DatabaseCurrent,out paths,out modes);
                if(result!=0 || paths==0 || modes==0 || paths>4096 || modes>8192) return ProjectionMode.Unknown;
                // The arrays are never interpreted. Allocate a generous 128 bytes per native
                // entry (DISPLAYCONFIG_PATH_INFO=72, DISPLAYCONFIG_MODE_INFO=64).
                IntPtr pathArray=IntPtr.Zero,modeArray=IntPtr.Zero;
                try {
                    pathArray=Marshal.AllocHGlobal(checked((int)paths*128));
                    modeArray=Marshal.AllocHGlobal(checked((int)modes*128));
                    result=QueryDisplayConfig(DatabaseCurrent,ref paths,pathArray,ref modes,modeArray,out topology);
                    if(result==InsufficientBuffer) continue;
                    if(result!=0 || paths==0) return ProjectionMode.Unknown;
                    switch(topology) {
                        case 1: return paths==1 ? ProjectionMode.PcOnly : ProjectionMode.Unknown;
                        case 2: return paths>=2 ? ProjectionMode.Duplicate : ProjectionMode.Unknown;
                        case 4: return paths>=2 ? ProjectionMode.Extend : ProjectionMode.Unknown;
                        case 8: return paths==1 ? ProjectionMode.SecondOnly : ProjectionMode.Unknown;
                        default: return ProjectionMode.Unknown;
                    }
                } finally {
                    if(pathArray!=IntPtr.Zero) Marshal.FreeHGlobal(pathArray);
                    if(modeArray!=IntPtr.Zero) Marshal.FreeHGlobal(modeArray);
                }
            }
            return ProjectionMode.Unknown;
        }
        public static string Label(ProjectionMode mode) {
            switch(mode) {
                case ProjectionMode.PcOnly: return "PC screen only";
                case ProjectionMode.Duplicate: return "Duplicate";
                case ProjectionMode.Extend: return "Extend";
                case ProjectionMode.SecondOnly: return "Second screen only";
                default: return "Unknown / unavailable";
            }
        }
    }
    // Debounce two consecutive valid samples. Unknown readings never change audio
    // or invalidate a manual override for the most recently handled mode.
    sealed class ProjectionTracker {
        ProjectionMode candidate,handled;
        int count;
        public void Reset() { candidate=handled=ProjectionMode.Unknown; count=0; }
        public bool Observe(ProjectionMode mode,out bool enabled) {
            enabled=false;
            if(mode==ProjectionMode.Unknown) { candidate=mode; count=0; return false; }
            if(candidate!=mode) { candidate=mode; count=1; return false; }
            if(count<2) count++;
            if(count<2 || handled==mode) return false;
            handled=mode; enabled=mode==ProjectionMode.SecondOnly; return true;
        }
    }
    // Small, transient flyout. It never changes the default endpoint, capture mute,
    // or the Listen setting unless the user explicitly presses the monitoring button.
    sealed class VolumeFlyout : Form {
        readonly string endpointId;
        readonly TrackBar slider;
        readonly Label level, hint;
        readonly Button monitoring;
        readonly Action toggleMonitoring;
        readonly Func<bool?> readMonitoring;
        readonly System.Windows.Forms.Timer refresh;
        bool syncing;
        int? lastRequested;
        int? lastActual;
        string volumeError="";
        public VolumeFlyout(string id,string name,Action toggle,Func<bool?> read,AirPlay air) {
            endpointId=id; toggleMonitoring=toggle; readMonitoring=read;
            Text="EarTap - Audio";
            FormBorderStyle=FormBorderStyle.FixedToolWindow;
            ShowInTaskbar=false; TopMost=true; StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.Dpi; AutoScaleDimensions=new SizeF(96f,96f);
            ClientSize=new Size(330,air.HasYamaha?330:281);
            var heading=new Label { Text="Input volume",Location=new Point(14,10),Size=new Size(300,23),Font=new Font(SystemFonts.MessageBoxFont,FontStyle.Bold) };
            var device=new Label { Text=name,Location=new Point(14,34),Size=new Size(300,22),AutoEllipsis=true };
            slider=new TrackBar { Minimum=0,Maximum=100,TickStyle=TickStyle.None,SmallChange=1,LargeChange=10,AutoSize=false,Location=new Point(8,62),Size=new Size(256,32),Enabled=false,AccessibleName="Selected recording input volume" };
            level=new Label { Text="--",Location=new Point(266,66),Size=new Size(52,22),TextAlign=ContentAlignment.MiddleRight };
            monitoring=new Button { Text="Monitoring",Location=new Point(14,104),Size=new Size(302,30),Enabled=false };
            hint=new Label { Text="Recording input only",Location=new Point(14,140),Size=new Size(302,31),AutoEllipsis=true,ForeColor=SystemColors.GrayText };
            Controls.AddRange(new Control[]{heading,device,slider,level,monitoring,hint});
            var target=new Label { Left=14,Top=176,Width=302,Height=23,Font=heading.Font };
            var send=new Button { Left=14,Top=201,Width=198,Height=32 };
            var setup=new Button { Left=218,Top=201,Width=98,Height=32,Text="Settings" };
            var down=new Button { Left=14,Top=243,Width=48,Height=33,Text="-1 dB" };
            var volume=new Label { Left=64,Top=243,Width=94,Height=33,TextAlign=ContentAlignment.MiddleCenter };
            var up=new Button { Left=160,Top=243,Width=52,Height=33,Text="+1 dB" };
            var mute=new Button { Left=218,Top=243,Width=98,Height=33 };
            Controls.AddRange(new Control[]{target,send,setup,down,volume,up,mute});
            var remote=new Button { Left=14,Top=air.HasYamaha?284:243,Width=302,Height=34,Text="Open remote",FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(28,40,48),ForeColor=Color.FromArgb(117,232,192) };
            remote.Click+=delegate { air.ShowRemote(); };
            Controls.Add(remote);
            mute.Visible=volume.Visible=up.Visible=down.Visible=air.HasYamaha;
            Action sync=delegate {
                target.Text=air.Target; send.Text=air.Caption; setup.Enabled=!air.Busy;
                down.Enabled=up.Enabled=air.Adjustable; mute.Enabled=air.CanMute;
                volume.Text=air.Level; mute.Text=air.Mute;
            };
            send.Click+=delegate { air.Toggle(); if(!IsDisposed) sync(); };
            setup.Click+=delegate { air.Setup(); };
            mute.Click+=delegate { air.Command("mute"); };
            down.Click+=delegate { air.Command("down"); };
            up.Click+=delegate { air.Command("up"); };
            sync();
            slider.ValueChanged+=delegate { ChangeVolume(); };
            slider.MouseUp+=delegate { lastRequested=null; RefreshVolume(); };
            monitoring.Click+=delegate { toggleMonitoring(); RefreshMonitoring(); };
            KeyPreview=true; KeyDown+=delegate(object sender,KeyEventArgs e) { if(e.KeyCode==Keys.Escape) { e.Handled=true; Close(); } };
            Deactivate+=delegate { Close(); };
            refresh=new System.Windows.Forms.Timer { Interval=750 };
            refresh.Tick+=delegate { sync(); if(!slider.Capture && (Control.MouseButtons&MouseButtons.Left)==0) RefreshVolume(); RefreshMonitoring(); };
            Shown+=delegate { RefreshVolume(); RefreshMonitoring(); refresh.Start(); };
            FormClosed+=delegate { refresh.Stop(); refresh.Dispose(); };
        }
        public void ShowNear(Point cursor) {
            Rectangle area=Screen.FromPoint(cursor).WorkingArea;
            // Scale the form for the screen before final clamping.
            Location=cursor;
            Show();
            if(IsDisposed) return;
            area=Screen.FromPoint(cursor).WorkingArea;
            int x=Math.Max(area.Left,Math.Min(cursor.X-Width/2,area.Right-Width));
            int y=cursor.Y-Height-12;
            if(y<area.Top) y=cursor.Y+12;
            y=Math.Max(area.Top,Math.Min(y,area.Bottom-Height));
            Location=new Point(x,y);
            Activate();
        }
        void ShowActual(int actual,bool moveThumb) {
            lastActual=actual; syncing=true;
            try {
                if(moveThumb) slider.Value=actual;
                level.Text=actual.ToString()+"%"; slider.Enabled=true;
            } finally { syncing=false; }
        }
        void RefreshVolume() {
            if(String.IsNullOrEmpty(endpointId)) { hint.Text="No recording input selected"; return; }
            try {
                int actual=Audio.ReadVolume(endpointId);
                if(lastActual!=actual || !slider.Enabled || slider.Value!=actual) ShowActual(actual,true);
                else level.Text=actual.ToString()+"%";
                lastRequested=null; volumeError="";
            } catch {
                lastActual=null; lastRequested=null; slider.Enabled=false; level.Text="--";
                volumeError="Input volume unavailable";
            }
            UpdateHint();
        }
        void ChangeVolume() {
            if(syncing || !slider.Enabled) return;
            int requested=slider.Value;
            if(lastRequested==requested) return;
            try {
                int actual=Audio.SetVolume(endpointId,requested);
                lastRequested=requested;
                ShowActual(actual,false);
                volumeError="";
            } catch {
                lastRequested=null; lastActual=null; slider.Enabled=false; level.Text="--";
                volumeError="Could not set input volume";
            }
            UpdateHint();
        }
        void UpdateHint() {
            hint.Text=String.IsNullOrEmpty(volumeError) ? "Recording input only (not PC output)" : volumeError;
        }
        void RefreshMonitoring() {
            bool? state=readMonitoring();
            monitoring.Enabled=state.HasValue;
            monitoring.Text=state.HasValue ? (state.Value ? "Monitoring ON - turn off" : "Monitoring OFF - turn on") : "Monitoring unavailable";
        }
    }
    sealed class Tray : ApplicationContext {
        const string SettingsKey=@"Software\EarTap";
        const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu;
        readonly ToolStripMenuItem status, toggle, on, off, inputs, startup, autoSwitch, projectionStatus;
        readonly ProjectionTracker projectionTracker=new ProjectionTracker();
        bool autoEnabled;
        string autoResult="";
        int ticks;
        readonly System.Windows.Forms.Timer timer;
        readonly Icon green, gray, amber;
        string selectedId="", selectedName="";
        bool? current;
        readonly AirPlay air=new AirPlay();
        VolumeFlyout flyout;
        readonly ToolStripMenuItem betaUpdates, updateAuto, updateStatus, updateCheck;
        bool autoUpdates, checkingUpdate, manualUpdate;
        volatile UpdateResult completedUpdate;
        UpdateResult pendingUpdate;
        DateTime nextUpdateCheck=DateTime.UtcNow.AddSeconds(15);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);
        static Icon MakeIcon(Color color,bool enabled,bool unknown) {
            using(var b=new Bitmap(32,32)) {
                using(var g=Graphics.FromImage(b)) {
                    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using(var brush=new SolidBrush(Color.FromArgb(27,34,44))) g.FillEllipse(brush,1,1,30,30);
                    using(var pen=new Pen(color,3)) {
                        pen.StartCap=pen.EndCap=System.Drawing.Drawing2D.LineCap.Round;
                        g.DrawArc(pen,7,6,18,18,180,180);
                        g.DrawLine(pen,7,15,7,23); g.DrawLine(pen,25,15,25,23);
                        g.DrawLine(pen,7,23,11,23); g.DrawLine(pen,21,23,25,23);
                        if(!enabled && !unknown) g.DrawLine(pen,6,26,26,6);
                    }
                    if(unknown) using(var brush=new SolidBrush(color)) g.FillEllipse(brush,14,23,4,4);
                }
                IntPtr h=b.GetHicon(); try { using(var icon=Icon.FromHandle(h)) return (Icon)icon.Clone(); } finally { DestroyIcon(h); }
            }
        }
        public Tray() {
            using(var k=Registry.CurrentUser.OpenSubKey(SettingsKey)) if(k!=null) {
                selectedId=(string)k.GetValue("InputId",""); selectedName=(string)k.GetValue("InputName","");
                autoEnabled=Object.Equals(k.GetValue("AutoSwitch",0),1);
                autoUpdates=Updater.Installed && Object.Equals(k.GetValue("AutoUpdates",0),1);
            }
            green=MakeIcon(Color.FromArgb(77,230,154),true,false);
            gray=MakeIcon(Color.FromArgb(180,190,202),false,false);
            amber=MakeIcon(Color.FromArgb(255,193,82),false,true);
            menu=new ContextMenuStrip();
            status=new ToolStripMenuItem("EarTap") { Enabled=false };
            toggle=new ToolStripMenuItem("Toggle monitoring",null,delegate { Change(null); });
            on=new ToolStripMenuItem("Monitoring ON",null,delegate { Change(true); });
            off=new ToolStripMenuItem("Monitoring OFF",null,delegate { Change(false); });
            inputs=new ToolStripMenuItem("Select recording input");
            startup=new ToolStripMenuItem("Start with Windows",null,delegate { ChangeStartup(); });
            autoSwitch=new ToolStripMenuItem("AutoSwitch (Win+P)",null,delegate { ToggleAutoSwitch(); }) { Checked=autoEnabled };
            projectionStatus=new ToolStripMenuItem("Projection: checking...") { Enabled=false };
            bool beta=Object.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\EarTap","BetaUpdates",Updater.IsBeta?1:0)??(Updater.IsBeta?1:0),1);
            betaUpdates=new ToolStripMenuItem("Beta updates",null,delegate { ChangeChannel(); }) { Checked=beta,Enabled=Updater.Installed };
            updateAuto=new ToolStripMenuItem("Automatically install updates",null,delegate { ToggleUpdates(); }) { Checked=autoUpdates, Enabled=Updater.Installed };
            updateCheck=new ToolStripMenuItem("Check for updates...",null,delegate { CheckUpdates(true); });
            updateStatus=new ToolStripMenuItem("EarTap "+Updater.Label(Updater.Current)) { Enabled=false };
            var updates=new ToolStripMenuItem("Updates");
            updates.DropDownItems.AddRange(new ToolStripItem[]{updateStatus,updateCheck,betaUpdates,updateAuto,new ToolStripMenuItem("GitHub releases",null,delegate { try { Process.Start("https://github.com/detok/eartap/releases"); } catch(Exception ex) { Error(ex); } })});
            menu.Items.AddRange(new ToolStripItem[]{status,new ToolStripSeparator(),new ToolStripMenuItem("Input volume...",null,delegate { ShowVolume(); }),toggle,on,off,new ToolStripSeparator(),inputs,new ToolStripMenuItem("Refresh inputs",null,delegate { Populate(); RefreshState(); }),new ToolStripMenuItem("Windows recording settings",null,delegate { try { Process.Start("control.exe","mmsys.cpl,,1"); } catch(Exception ex) { Error(ex); } }),new ToolStripSeparator(),autoSwitch,projectionStatus,new ToolStripMenuItem("Reapply automatic rule",null,delegate { if(autoEnabled) { projectionTracker.Reset(); autoResult="Waiting for stable projection"; } }),new ToolStripSeparator(),updates,startup,new ToolStripMenuItem("Exit",null,delegate { ExitThread(); })});
            var cast=new ToolStripMenuItem("AirPlay",null,delegate { air.Toggle(); });
            var receiver=new ToolStripMenuItem("AirPlay settings...",null,delegate { air.Setup(); });
            menu.Items.Insert(3,new ToolStripMenuItem("Open remote",null,delegate { air.ShowRemote(); }));
            menu.Items.Insert(3,cast); menu.Items.Insert(4,receiver);
            menu.Opening+=delegate { cast.Text="AirPlay - "+air.Caption; receiver.Enabled=!air.Busy; Populate(); RefreshState(); UpdateStartup(); UpdateProjectionStatus(SafeProjection()); };
            tray=new NotifyIcon { Icon=amber, Text="EarTap - select an input", ContextMenuStrip=menu, Visible=true };
            air.Warn=delegate(string message) { tray.ShowBalloonTip(6000,"EarTap AirPlay",message,ToolTipIcon.Warning); };
            tray.MouseClick+=delegate(object sender,MouseEventArgs args) { if(args.Button==MouseButtons.Left) ShowVolume(); else if(args.Button==MouseButtons.Middle) Change(null); };
            timer=new System.Windows.Forms.Timer { Interval=1000 }; timer.Tick+=delegate { if(++ticks%5==0) RefreshState(); PollProjection(); PollUpdates(); }; timer.Start();
            Populate(); RefreshState(); UpdateProjectionStatus(SafeProjection());
            // AirPlay follows Windows playback without requiring a recording input.
        }
        void ChangeChannel() {
            if(checkingUpdate) return;
            try {
                bool beta=!betaUpdates.Checked;
                using(var k=Registry.CurrentUser.CreateSubKey(SettingsKey)) k.SetValue("BetaUpdates",beta?1:0,RegistryValueKind.DWord);
                betaUpdates.Checked=beta;
                Updater.Discard(pendingUpdate); pendingUpdate=null; manualUpdate=false;
                updateStatus.Text="EarTap "+Updater.Label(Updater.Current)+" - checking "+(beta?"beta":"stable")+" next";
                nextUpdateCheck=DateTime.UtcNow.AddSeconds(15);
            } catch(Exception e) { Error(e); }
        }
        void ToggleUpdates() {
            try {
                bool next=!autoUpdates;
                using(var k=Registry.CurrentUser.CreateSubKey(SettingsKey)) k.SetValue("AutoUpdates",next?1:0,RegistryValueKind.DWord);
                autoUpdates=next; updateAuto.Checked=next;
                if(next) { nextUpdateCheck=DateTime.UtcNow; }
                else if(!manualUpdate) { Updater.Discard(pendingUpdate); pendingUpdate=null; updateStatus.Text="Automatic updates disabled"; }
            } catch(Exception ex) { Error(ex); }
        }
        void CheckUpdates(bool manual) {
            if(manual) manualUpdate=true;
            if(checkingUpdate) return;
            if(pendingUpdate!=null) { if(manual) OfferUpdate(); return; }
            checkingUpdate=true; updateStatus.Text="Checking GitHub...";
            bool beta=betaUpdates.Checked;
            betaUpdates.Enabled=false;
            nextUpdateCheck=beta?DateTime.UtcNow.AddMinutes(5):DateTime.UtcNow.AddHours(6);
            var worker=new Thread(delegate() { completedUpdate=Updater.Check(beta); });
            worker.IsBackground=true; worker.Start();
        }
        void OfferUpdate() {
            var result=pendingUpdate;
            if(result==null) { manualUpdate=false; return; }
            if(result.Stage==null) {
                MessageBox.Show("EarTap "+Updater.Label(result.Version)+" is available. Portable copies can be updated from GitHub Releases.","EarTap updates",MessageBoxButtons.OK,MessageBoxIcon.Information);
                pendingUpdate=null; manualUpdate=false; return;
            }
            var answer=MessageBox.Show("Install EarTap "+Updater.Label(result.Version)+" now? EarTap will restart; your settings are retained.","EarTap updates",MessageBoxButtons.YesNo,MessageBoxIcon.Question);
            manualUpdate=false;
            if(answer==DialogResult.Yes) ApplyUpdate();
            else { Updater.Discard(pendingUpdate); pendingUpdate=null; updateStatus.Text="Update postponed"; }
        }
        void ApplyUpdate() {
            try {
                Updater.StartHelper(pendingUpdate);
                pendingUpdate=null;
                ExitThread();
            } catch(Exception ex) {
                updateStatus.Text="Could not start update";
                Updater.Discard(pendingUpdate); pendingUpdate=null; manualUpdate=false;
                tray.ShowBalloonTip(4000,"EarTap update",ex.Message,ToolTipIcon.Warning);
            }
        }
        void PollUpdates() {
            if(completedUpdate!=null) {
                var result=completedUpdate; completedUpdate=null; checkingUpdate=false; betaUpdates.Enabled=Updater.Installed;
                if(result.Error!=null) {
                    updateStatus.Text="Update check failed";
                    if(betaUpdates.Checked!=Updater.IsBeta) nextUpdateCheck=DateTime.UtcNow.AddMinutes(5);
                    if(manualUpdate) MessageBox.Show(result.Error,"EarTap updates",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    manualUpdate=false;
                } else if(result.Version==null) {
                    updateStatus.Text="EarTap "+Updater.Label(Updater.Current)+" - up to date";
                    if(manualUpdate) MessageBox.Show("You have the latest selected release.","EarTap updates");
                    manualUpdate=false;
                } else if(manualUpdate || autoUpdates) {
                    pendingUpdate=result; updateStatus.Text="Update "+Updater.Label(result.Version)+" ready";
                    if(manualUpdate) { OfferUpdate(); return; }
                } else Updater.Discard(result);
            }
            if(pendingUpdate!=null && autoUpdates && !manualUpdate && (current==false || String.IsNullOrEmpty(selectedId)) && !air.Busy && !air.RemoteOpen && flyout==null && !menu.Visible) {
                updateStatus.Text="Installing update"; ApplyUpdate(); return;
            }
            if(autoUpdates && !checkingUpdate && pendingUpdate==null && DateTime.UtcNow>=nextUpdateCheck) CheckUpdates(false);
        }
        void CloseVolume() {
            if(flyout!=null && !flyout.IsDisposed) flyout.Close();
            flyout=null;
        }
        void ShowVolume() {
            if(flyout!=null && !flyout.IsDisposed) { flyout.Activate(); return; }
            RefreshState();
            var popup=new VolumeFlyout(selectedId,selectedName,delegate { Change(null); },delegate { return current; },air);
            flyout=popup;
            popup.FormClosed+=delegate { if(flyout==popup) flyout=null; };
            popup.ShowNear(Cursor.Position);
        }
        ProjectionMode SafeProjection() {
            try { return Projection.Read(); } catch { return ProjectionMode.Unknown; }
        }
        void UpdateProjectionStatus(ProjectionMode mode) {
            projectionStatus.Text="Projection: "+Projection.Label(mode)+(String.IsNullOrEmpty(autoResult) ? "" : " | "+autoResult);
        }
        void ToggleAutoSwitch() {
            bool next=!autoEnabled;
            try {
                using(var k=Registry.CurrentUser.CreateSubKey(SettingsKey)) k.SetValue("AutoSwitch",next?1:0,RegistryValueKind.DWord);
                autoEnabled=next; autoSwitch.Checked=next;
                projectionTracker.Reset(); autoResult=next ? "Waiting for stable projection" : "";
                UpdateProjectionStatus(SafeProjection());
            } catch(Exception ex) { Error(ex); }
        }
        void PollProjection() {
            if(!autoEnabled) return;
            ProjectionMode mode=SafeProjection();
            if(String.IsNullOrEmpty(selectedId)) { autoResult="Select an input"; UpdateProjectionStatus(mode); return; }
            bool desired;
            if(projectionTracker.Observe(mode,out desired)) {
                try {
                    bool before=Audio.Read(selectedId);
                    current=before==desired ? before : Audio.Set(selectedId,desired);
                    RenderState();
                    autoResult=desired ? "Auto ON" : "Auto OFF";
                } catch(Exception ex) {
                    RefreshState(); autoResult="Auto failed; use Reapply";
                    tray.ShowBalloonTip(4500,"EarTap AutoSwitch",ex.Message,ToolTipIcon.Warning);
                }
            }
            UpdateProjectionStatus(mode);
        }
        void ShowHint() { tray.ShowBalloonTip(4000,"EarTap","Right-click this icon, then Select recording input. Choose your console's Line In.",ToolTipIcon.Info); }
        void Populate() {
            inputs.DropDownItems.Clear();
            try {
                var devices=Audio.Inputs();
                foreach(var d in devices) {
                    Endpoint endpoint=d;
                    if(d.Id==selectedId) selectedName=d.Name;
                    var item=new ToolStripMenuItem(d.Name) { Checked=d.Id==selectedId, ToolTipText=d.Id };
                    item.Click+=delegate { Select(endpoint); }; inputs.DropDownItems.Add(item);
                }
                if(devices.Count==0) inputs.DropDownItems.Add(new ToolStripMenuItem("No active recording inputs") { Enabled=false });
            } catch(Exception ex) { inputs.DropDownItems.Add(new ToolStripMenuItem("Could not list inputs: "+ex.Message) { Enabled=false }); }
        }
        void Select(Endpoint endpoint) {
            if(selectedId!=endpoint.Id) { CloseVolume(); projectionTracker.Reset(); autoResult=""; }
            selectedId=endpoint.Id; selectedName=endpoint.Name;
            try { using(var k=Registry.CurrentUser.CreateSubKey(SettingsKey)) { k.SetValue("InputId",selectedId); k.SetValue("InputName",selectedName); } } catch(Exception ex) { Error(ex); }
            RefreshState();
        }
        void RefreshState() {
            current=null;
            if(!String.IsNullOrEmpty(selectedId)) { try { current=Audio.Read(selectedId); } catch { } }
            RenderState();
        }
        void RenderState() {
            string state=current.HasValue ? (current.Value ? "ON" : "OFF") : "Unavailable";
            if(String.IsNullOrEmpty(selectedId)) state="Select an input";
            tray.Icon=current.HasValue ? (current.Value ? green : gray) : amber;
            string tip="EarTap: "+state+(String.IsNullOrEmpty(selectedName) ? "" : " - "+selectedName);
            tray.Text=tip.Length>63 ? tip.Substring(0,63) : tip;
            status.Text=state+(String.IsNullOrEmpty(selectedName) ? "" : " - "+selectedName);
            toggle.Text=current.HasValue ? (current.Value ? "Turn monitoring OFF" : "Turn monitoring ON") : "Toggle monitoring";
            toggle.Enabled=current.HasValue; on.Enabled=off.Enabled=current.HasValue;
            on.Checked=current==true; off.Checked=current==false;
        }
        void Change(bool? desired) {
            if(String.IsNullOrEmpty(selectedId)) { ShowHint(); return; }
            try {
                bool before=Audio.Read(selectedId); bool target=desired ?? !before;
                current=before==target ? before : Audio.Set(selectedId,target);
                RenderState();
                if(autoEnabled) { autoResult="Manual override until next mode change"; UpdateProjectionStatus(SafeProjection()); }
            } catch(Exception ex) { RefreshState(); Error(ex); }
        }
        void Error(Exception ex) { MessageBox.Show(ex.Message+"\n\nNo monitoring change is assumed unless Windows confirms it. You can check the input in Windows recording settings.","EarTap",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
        void UpdateStartup() {
            try { using(var key=Registry.CurrentUser.OpenSubKey(RunKey)) startup.Checked=key!=null && String.Equals(key.GetValue("EarTap") as string,"\""+Application.ExecutablePath+"\"",StringComparison.OrdinalIgnoreCase); } catch { startup.Checked=false; }
        }
        void ChangeStartup() {
            try { UpdateStartup(); using(var key=Registry.CurrentUser.CreateSubKey(RunKey)) { if(startup.Checked) key.DeleteValue("EarTap",false); else key.SetValue("EarTap","\""+Application.ExecutablePath+"\""); } UpdateStartup(); } catch(Exception ex) { Error(ex); }
        }
        protected override void ExitThreadCore() { air.Dispose(); Updater.Discard(pendingUpdate); pendingUpdate=null; CloseVolume(); timer.Stop(); timer.Dispose(); tray.Visible=false; tray.Dispose(); menu.Dispose(); green.Dispose(); gray.Dispose(); amber.Dispose(); base.ExitThreadCore(); }
    }
    static class Program {
        static void InstallBeta() {
            const string key=@"Software\EarTap";
            if(MessageBox.Show("Install EarTap Beta for your Windows account and enable automatic beta updates? This replaces your installed EarTap, keeps your settings and lets you switch back under Updates.","EarTap Beta",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes) return;
            try {
                System.IO.Directory.CreateDirectory(Updater.InstallDirectory);
                string temp=Updater.Target+"."+Guid.NewGuid().ToString("N");
                System.IO.File.Copy(Application.ExecutablePath,temp);
                try {
                    if(System.IO.File.Exists(Updater.Target)) System.IO.File.Replace(temp,Updater.Target,Updater.Target+".previous");
                    else System.IO.File.Move(temp,Updater.Target);
                } finally { if(System.IO.File.Exists(temp)) System.IO.File.Delete(temp); }
                using(var k=Registry.CurrentUser.CreateSubKey(key)) {
                    k.SetValue("BetaUpdates",1,RegistryValueKind.DWord);
                    k.SetValue("AutoUpdates",1,RegistryValueKind.DWord);
                }
                Process.Start(new ProcessStartInfo(Updater.Target) { UseShellExecute=false,WorkingDirectory=Updater.InstallDirectory });
            } catch(Exception ex) { MessageBox.Show(ex.Message,"EarTap installation"); }
        }
        [STAThread] static void Main(string[] args) {
            if(args.Length==1 && args[0]=="--test-bundle") { Environment.ExitCode=AirPlay.SmokeTest(); return; }
            if(args.Length>0 && args[0]=="--apply-update") { Environment.ExitCode=Updater.Apply(args); return; }
            bool first; using(var mutex=new Mutex(true,@"Local\EarTap.Tray.v1",out first)) {
                if(!first) { MessageBox.Show("EarTap is already running. Look in the notification area (the ^ arrow).","EarTap"); return; }
                if(Updater.IsBeta && !Updater.Installed) {
                    mutex.ReleaseMutex(); mutex.Close(); InstallBeta(); return;
                }
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Updater.Cleanup(); Application.Run(new Tray()); GC.KeepAlive(mutex);
            }
        }
    }
}

