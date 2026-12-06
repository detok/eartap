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
    sealed class Tray : ApplicationContext {
        const string SettingsKey=@"Software\EarTap";
        const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu;
        readonly ToolStripMenuItem status, toggle, on, off, inputs, startup;
        readonly System.Windows.Forms.Timer timer;
        readonly Icon green, gray, amber;
        string selectedId="", selectedName="";
        bool? current;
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
            menu.Items.AddRange(new ToolStripItem[]{status,new ToolStripSeparator(),toggle,on,off,new ToolStripSeparator(),inputs,new ToolStripMenuItem("Refresh inputs",null,delegate { Populate(); RefreshState(); }),new ToolStripMenuItem("Windows recording settings",null,delegate { try { Process.Start("control.exe","mmsys.cpl,,1"); } catch(Exception ex) { Error(ex); } }),new ToolStripSeparator(),startup,new ToolStripMenuItem("Exit",null,delegate { ExitThread(); })});
            menu.Opening+=delegate { Populate(); RefreshState(); UpdateStartup(); };
            tray=new NotifyIcon { Icon=amber, Text="EarTap - select an input", ContextMenuStrip=menu, Visible=true };
            tray.MouseClick+=delegate(object sender,MouseEventArgs args) { if(args.Button==MouseButtons.Left) { if(String.IsNullOrEmpty(selectedId)) ShowHint(); else Change(null); } };
            timer=new System.Windows.Forms.Timer { Interval=5000 }; timer.Tick+=delegate { RefreshState(); }; timer.Start();
            Populate(); RefreshState();
            if(String.IsNullOrEmpty(selectedId)) ShowHint();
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
            } catch(Exception ex) { RefreshState(); Error(ex); }
        }
        void Error(Exception ex) { MessageBox.Show(ex.Message+"\n\nNo monitoring change is assumed unless Windows confirms it. You can check the input in Windows recording settings.","EarTap",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
        void UpdateStartup() {
            try { using(var key=Registry.CurrentUser.OpenSubKey(RunKey)) startup.Checked=key!=null && String.Equals(key.GetValue("EarTap") as string,"\""+Application.ExecutablePath+"\"",StringComparison.OrdinalIgnoreCase); } catch { startup.Checked=false; }
        }
        void ChangeStartup() {
            try { UpdateStartup(); using(var key=Registry.CurrentUser.CreateSubKey(RunKey)) { if(startup.Checked) key.DeleteValue("EarTap",false); else key.SetValue("EarTap","\""+Application.ExecutablePath+"\""); } UpdateStartup(); } catch(Exception ex) { Error(ex); }
        }
        protected override void ExitThreadCore() { timer.Stop(); timer.Dispose(); tray.Visible=false; tray.Dispose(); menu.Dispose(); green.Dispose(); gray.Dispose(); amber.Dispose(); base.ExitThreadCore(); }
    }
    static class Program {
        [STAThread] static void Main() {
            bool first; using(var mutex=new Mutex(true,@"Local\EarTap.Tray.v1",out first)) {
                if(!first) { MessageBox.Show("EarTap is already running. Look in the notification area (the ^ arrow).","EarTap"); return; }
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Tray()); GC.KeepAlive(mutex);
            }
        }
    }
}
