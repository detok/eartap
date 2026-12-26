using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Windows.Forms;
using Microsoft.Win32;

namespace EarTap {
    sealed class AirPlay : IDisposable {
        const string Key = @"Software\EarTap\AirPlay";
        readonly string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"airplay");
        readonly Timer poll = new Timer { Interval=200 };
        readonly ConcurrentQueue<string> lines = new ConcurrentQueue<string>();
        Process child;
        string host="", output, error, playback;
        int missingPlayback;
        int mode, pair;
        bool quiet=true, ready, stopping;
        DateTime deadline;
        public Action<string> Warn;
        public bool Busy { get { return child!=null; } }
        public string Level="--", Mute="Mute";
        public bool Adjustable, CanMute;
        public string Caption {
            get {
                if(stopping) return "Disconnecting...";
                if(Busy) return ready ? "Back to PC" : "Cancel connection";
                return host=="" ? "Set up AirPlay..." : "Send to receiver";
            }
        }
        public string Target {
            get {
                if(host=="") return "AirPlay  /  Windows playback";
                return new[]{"AirPlay","Yamaha Main","Yamaha Zone 2"}[mode]+"  /  "+host;
            }
        }
        public AirPlay() {
            using(var k=Registry.CurrentUser.OpenSubKey(Key)) if(k!=null) {
                host=k.GetValue("Host","") as string;
                if(!Valid(host)) host="";
                mode=Math.Max(0,Math.Min(2,Convert.ToInt32(k.GetValue("Mode",0))));
                pair=Math.Max(0,Math.Min(8,Convert.ToInt32(k.GetValue("Pair",0))));
                quiet=Convert.ToInt32(k.GetValue("Quiet",1))!=0;
            }
            poll.Tick+=delegate { Tick(); };
        }
        static bool Valid(string value) {
            IPAddress ip;
            if(!IPAddress.TryParse(value,out ip) || ip.ToString()!=value) return false;
            byte[] b=ip.GetAddressBytes();
            return b.Length==4 && (b[0]==10 || (b[0]==192 && b[1]==168) || (b[0]==172 && b[1]>=16 && b[1]<=31));
        }
        static readonly object ExtractLock=new object();
        static string BundledHelper() {
            lock(ExtractLock) {
                string version=Path.Combine(Updater.InstallDirectory,"helpers",Updater.Current.ToString(4));
                string path=Path.Combine(version,"Sender.exe");
                Directory.CreateDirectory(version);
                using(var input=typeof(AirPlay).Assembly.GetManifestResourceStream("EarTap.Sender")) {
                    if(input==null) throw new IOException("Missing embedded AirPlay helper.");
                    if(File.Exists(path)) {
                        using(var file=File.OpenRead(path))
                        using(var hash=System.Security.Cryptography.SHA256.Create()) {
                            if(Convert.ToBase64String(hash.ComputeHash(file))==Convert.ToBase64String(hash.ComputeHash(input))) return path;
                            input.Position=0;
                        }
                    }
                    string temp=path+"."+Guid.NewGuid().ToString("N");
                    try {
                        using(var file=File.Create(temp)) input.CopyTo(file);
                        if(File.Exists(path)) File.Replace(temp,path,null);
                        else File.Move(temp,path);
                    } finally { if(File.Exists(temp)) File.Delete(temp); }
                }
                return path;
            }
        }
        internal static int SmokeTest() {
            using(var p=Process.Start(new ProcessStartInfo(BundledHelper(),"self-test") { UseShellExecute=false })) {
                return p.WaitForExit(90000)?p.ExitCode:1;
            }
        }
        Process NewProcess(string args) {
            if(Updater.IsBeta) {
                string bundled=BundledHelper();
                return new Process { StartInfo=new ProcessStartInfo(bundled,args) {
                    WorkingDirectory=Path.GetDirectoryName(bundled), UseShellExecute=false, CreateNoWindow=true,
                    RedirectStandardInput=true, RedirectStandardOutput=true, StandardOutputEncoding=System.Text.Encoding.UTF8
                }};
            }
            string exe=Path.Combine(root,@"env\Scripts\python.exe");
            if(!File.Exists(exe) || !File.Exists(Path.Combine(root,"sender.py")))
                throw new Exception("Exit EarTap and run Install-AirPlay.cmd from the AirPlay source folder first.");
            return new Process { StartInfo=new ProcessStartInfo(exe,"-u -X utf8 sender.py "+args) {
                WorkingDirectory=root, UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardInput=true, RedirectStandardOutput=true, StandardOutputEncoding=System.Text.Encoding.UTF8
            }};
        }
        Remote remote;
        public bool HasYamaha { get { return host!="" && mode!=0; } }
        public int Zone { get { return mode; } }
        public string Host { get { return host; } }
        public bool RemoteOpen { get { return remote!=null && !remote.IsDisposed; } }
        public Process RemoteProcess(string target) { return NewProcess("remote "+target); }
        public void ShowRemote() {
            if(RemoteOpen) { remote.WindowState=FormWindowState.Normal; remote.Activate(); return; }
            remote=new Remote(this); remote.ShowNear(Cursor.Position);
        }
        public void Setup() {
            if(Busy) return;
            try {
                using(var scan=NewProcess("scan"))
                using(var form=new Form { Text="EarTap  /  AirPlay output", ClientSize=new Size(404,398),
                    FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false,
                    StartPosition=FormStartPosition.CenterScreen, TopMost=true, AutoScaleMode=AutoScaleMode.Dpi }) {
                    var list=new ComboBox { Left=16,Top=36,Width=370,Text=host };
                    var adapter=new ComboBox { Left=16,Top=95,Width=370,DropDownStyle=ComboBoxStyle.DropDownList };
                    adapter.Items.AddRange(new object[]{"AirPlay only","Yamaha - Main zone","Yamaha - Zone 2 (mutes Main during playback)"});
                    adapter.SelectedIndex=mode;
                    var silence=new CheckBox { Left=16,Top=128,Width=365,Text="Mute PC speakers while streaming",Checked=quiet };
                    var channels=new ComboBox { Left=16,Top=178,Width=370,DropDownStyle=ComboBoxStyle.DropDownList };
                    channels.Items.Add("Auto - stereo / surround downmix");
                    for(int i=1;i<=8;i++) channels.Items.Add("Channels "+(2*i-1)+" and "+(2*i));
                    channels.SelectedIndex=pair;
                    form.Controls.Add(new Label { Left=16,Top=155,Width=370,Text="Windows playback channels" });
                    form.Controls.Add(channels);
                    var info=new TextBox { Left=16,Top=211,Width=370,Height=125,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Text="Sends all default Windows playback including notifications. Yamaha control can wake the receiver and switch inputs. Check both zone levels before connecting." };
                    var test=new Button { Left=16,Top=349,Width=175,Height=32,Text="Test connection" };
                    test.Click+=delegate {
                        string ip=list.Text.Trim().Split(' ')[0];
                        if(!Valid(ip)) { info.Text="Choose a receiver or enter a private LAN IPv4 address"; return; }
                        string args="check "+ip+(adapter.SelectedIndex==0?" plain":" yamaha")+(adapter.SelectedIndex==2?" Zone_2":" Main_Zone")+" "+channels.SelectedIndex;
                        test.Enabled=channels.Enabled=list.Enabled=adapter.Enabled=false;
                        info.Text="Checking receiver without changing power, inputs or volume...";
                        System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                            string report;
                            try {
                                using(var probe=NewProcess(args)) {
                                    probe.Start();
                                    if(!probe.WaitForExit(35000)) { probe.Kill(); report="Connection test timed out."; }
                                    else report=probe.StandardOutput.ReadToEnd().Trim();
                                }
                            } catch(Exception ex) { report=ex.Message; }
                            try {
                                form.BeginInvoke((Action)delegate {
                                    info.Text=report.Length==0?"Helper failed. Run Install-AirPlay.cmd again.":report;
                                    test.Enabled=channels.Enabled=list.Enabled=adapter.Enabled=true;
                                });
                            } catch(InvalidOperationException) {}
                        });
                    };
                    form.Controls.Add(test);
                    var ok=new Button { Left=211,Top=349,Width=175,Height=32,Text="Save receiver" };
                    var title=new Label { Left=16,Top=12,Width=370,Text="Scanning... or enter receiver IPv4 address" };
                    form.Controls.AddRange(new Control[]{title,list,new Label {Left=16,Top=71,Text="Receiver controls",Width=300},adapter,silence,info,ok});
                    form.AcceptButton=ok;
                    ok.Click+=delegate {
                        string ip=list.Text.Trim().Split(' ')[0];
                        if(!Valid(ip)) { title.Text="Choose a receiver or enter a private LAN IPv4 address"; return; }
                        using(var k=Registry.CurrentUser.CreateSubKey(Key)) {
                            k.SetValue("Pair",channels.SelectedIndex); k.SetValue("Host",ip); k.SetValue("Mode",adapter.SelectedIndex); k.SetValue("Quiet",silence.Checked?1:0);
                        }
                        if(RemoteOpen) remote.Close();
                        host=ip; pair=channels.SelectedIndex; mode=adapter.SelectedIndex; quiet=silence.Checked; form.Close();
                    };
                    var context=System.Threading.SynchronizationContext.Current;
                    scan.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e) {
                        context.Post(delegate {
                        if(form.IsDisposed) return;
                        if(e.Data==null) title.Text="Select a receiver or enter its IPv4 address";
                        else if(e.Data.StartsWith("FOUND ")) list.Items.Add(e.Data.Substring(6));
                        },null);
                    };
                    form.Shown+=delegate { scan.Start(); scan.BeginOutputReadLine(); };
                    form.ShowDialog();
                    if(!scan.HasExited) scan.Kill();
                }
            } catch(Exception e) { MessageBox.Show(e.Message,"EarTap AirPlay"); }
        }
        public void Toggle() {
            if(Busy) { Stop(); return; }
            if(host=="") { Setup(); if(host=="") return; }
            try {
                playback=Audio.Playback(); missingPlayback=0;
                var p=NewProcess(host+(mode==0?" plain":" yamaha")+(mode==2?" Zone_2":" Main_Zone")+" "+pair);
                p.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e) { if(e.Data!=null) lines.Enqueue(e.Data); };
                error=null; ready=stopping=false;
                deadline=DateTime.UtcNow.AddSeconds(75);
                p.Start(); child=p; poll.Start(); p.BeginOutputReadLine();
            } catch(Exception e) { Stop(); Warn(e.Message); }
        }
        void Restore() {
            if(String.IsNullOrEmpty(output)) { output=null; return; }
            try { Audio.Mute(output,false); }
            catch { Warn("Could not restore the previous playback device. Check Windows mute."); }
            output=null;
        }
        public void Command(string value) {
            if(!ready || stopping) return;
            try { child.StandardInput.WriteLine(value); }
            catch { Stop(); }
        }
        void FollowPlayback() {
            string id;
            try { id=Audio.Playback(); missingPlayback=0; }
            catch {
                if(++missingPlayback>=20) { error="Windows has no default playback device."; Stop(); }
                return;
            }
            if(!String.Equals(playback,id,StringComparison.OrdinalIgnoreCase)) {
                Restore();
                playback=id;
                Command("follow");
            }
            if(quiet && output==null && !stopping) {
                try {
                    if(!Audio.Mute(id,null)) { Audio.Mute(id,true); output=id; }
                    else output=""; // Respect devices already muted before EarTap.
                } catch(Exception ex) { error=ex.Message; Stop(); }
            }
        }
        void Stop() {
            if(!Busy || stopping) return;
            stopping=true; ready=CanMute=Adjustable=false;
            Restore();
            deadline=DateTime.UtcNow.AddSeconds(18);
            try { child.StandardInput.Close(); } catch { }
        }
        void Tick() {
            bool done=child.HasExited;
            if(done) child.WaitForExit();
            string line;
            while(lines.TryDequeue(out line)) {
                if(line.StartsWith("ERROR ")) error=(error==null?"":error+" / ")+line.Substring(6);
                if(line=="ENDING") Stop();
                if(line=="READY" && !stopping && !done) {
                    ready=true;
                }
                if(line.StartsWith("LEVEL ") && ready) {
                    string[] fields=line.Split(' ');
                    if(fields.Length!=3) continue;
                    int n;
                    Adjustable=Int32.TryParse(fields[1],out n);
                    Level=Adjustable?(n/10.0).ToString("0.0")+" dB":"Fixed";
                    CanMute=fields[2]=="On" || fields[2]=="Off";
                    Mute=fields[2]=="On"?"Unmute":"Mute";
                }
            }
            if(!done) {
                if(ready) FollowPlayback();
                if(!ready && DateTime.UtcNow>deadline) {
                    error="AirPlay timed out. Check receiver power and network settings.";
                    if(stopping) { try { child.Kill(); } catch {} } else Stop();
                }
                return;
            }
            poll.Stop(); Restore();
            if(child.ExitCode!=0 && error==null) error="AirPlay helper stopped. Check Install-AirPlay.cmd and receiver compatibility.";
            child.Dispose(); child=null; ready=stopping=CanMute=Adjustable=false; Level="--"; Mute="Mute";
            if(error!=null) Warn(error);
        }
        public void Dispose() {
            if(RemoteOpen) remote.Close();
            poll.Dispose(); Stop();
            // Let the helper finish receiver rollback even after the tray exits.
            if(child!=null) child.WaitForExit(2500);
        }
    }
}
