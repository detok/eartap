using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace EarTap {
    // One window per tray session. The transport remains independent of the audio stream.
    sealed class Remote : Form {
        const string Pairings=@"Software\EarTap\Remotes";
        static readonly Color Ink=Color.FromArgb(22,26,33), Tile=Color.FromArgb(44,51,62),
            Mint=Color.FromArgb(117,232,192), Soft=Color.FromArgb(174,186,203);
        readonly AirPlay air;
        readonly Timer timer=new Timer { Interval=3000 };
        readonly JavaScriptSerializer json=new JavaScriptSerializer();
        readonly Panel panel=new Panel();
        readonly ComboBox targets=new ComboBox();
        readonly Label status;
        readonly float scale;
        Label level, source;
        Key power, mute, minus, plus, inputs;
        TextBox pin;
        Process session;
        bool pending, television, yamaha, connected;
        string identity, lastPower;
        int generation;
        readonly Queue<string> taps=new Queue<string>();
        [DllImport("user32.dll")] static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
        static void Media(byte key) {
            keybd_event(key,0,1,UIntPtr.Zero);
            keybd_event(key,0,3,UIntPtr.Zero);
        }
        sealed class Key : Button {
            bool hover, down;
            public bool Accent;
            public Key() {
                FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0; Cursor=Cursors.Hand;
                DoubleBuffered=true; UseVisualStyleBackColor=false; UseMnemonic=false;
            }
            protected override void OnMouseEnter(EventArgs e) { hover=true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover=down=false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseDown(MouseEventArgs e) { down=true; Invalidate(); base.OnMouseDown(e); }
            protected override void OnMouseUp(MouseEventArgs e) { down=false; Invalidate(); base.OnMouseUp(e); }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
                g.Clear(Ink);
                int w=Width-1,h=Height-1,d=Math.Min(20,Math.Min(h,w));
                Color bg=Accent?Mint:Tile;
                if(!Enabled) bg=Color.FromArgb(32,37,45);
                else if(down) bg=ControlPaint.Dark(bg);
                else if(hover) bg=ControlPaint.Light(bg,.15f);
                using(var path=new GraphicsPath()) using(var brush=new SolidBrush(bg)) {
                    path.AddArc(0,0,d,d,180,90); path.AddArc(w-d,0,d,d,270,90);
                    path.AddArc(w-d,h-d,d,d,0,90); path.AddArc(0,h-d,d,d,90,90);
                    path.CloseFigure(); g.FillPath(brush,path);
                    if(Focused && ShowFocusCues) g.DrawPath(Pens.White,path);
                }
                TextRenderer.DrawText(g,Text,Font,ClientRectangle,!Enabled?Color.Gray:Accent?Ink:Color.White,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
            }
        }
        int S(int n) { return (int)Math.Round(n*scale); }
        T Place<T>(T c,int x,int y,int w,int h,Control parent=null) where T:Control {
            c.SetBounds(S(x),S(y),S(w),S(h)); (parent??panel).Controls.Add(c); return c;
        }
        Label TextAt(string text,int y,int size,int height,Color color,Control parent=null) {
            return Place(new Label {Text=text,ForeColor=color,Font=new Font("Segoe UI",size,FontStyle.Regular),
                AutoEllipsis=true,UseMnemonic=false,TextAlign=ContentAlignment.MiddleCenter},0,y,300,height,parent==null?panel:parent);
        }
        Key ButtonAt(string text,int x,int y,int w,Action click,bool accent=false,int h=40) {
            var b=Place(new Key {Text=text,Accent=accent},x,y,w,h);
            b.Click+=delegate { click(); }; return b;
        }
        ComboBox Picker(ComboBox box,int x,int y,int w,Control parent=null) {
            box.DropDownStyle=ComboBoxStyle.DropDownList; box.FlatStyle=FlatStyle.Flat;
            box.BackColor=Tile; box.ForeColor=Color.White; box.IntegralHeight=false; box.DropDownHeight=S(200);
            return Place(box,x,y,w,28,parent);
        }
        public Remote(AirPlay controller,bool initialWindows=false) {
            air=controller;
            AutoScaleMode=AutoScaleMode.None;
            using(var g=CreateGraphics()) scale=g.DpiX/96f;
            Font=new Font("Segoe UI",10f); BackColor=Ink; ForeColor=Color.White;
            Text="EarTap Remote"; FormBorderStyle=FormBorderStyle.FixedToolWindow;
            StartPosition=FormStartPosition.Manual; ShowInTaskbar=true; KeyPreview=true;
            ClientSize=new Size(S(336),S(400));
            Picker(targets,18,19,222,this);
            var pinWindow=Place(new Key {Text="Pin", AccessibleName="Always on top"},248,14,70,34,this);
            pinWindow.Click+=delegate { TopMost=!TopMost; pinWindow.Accent=TopMost; pinWindow.Text=TopMost?"Pinned":"Pin"; pinWindow.Invalidate(); };
            Place(panel,18,61,300,277,this);
            status=TextAt("",344,9,46,Soft,this); status.Left=S(18);
            targets.Items.Add("Windows media");
            if(air.HasYamaha) targets.Items.AddRange(new object[]{"Yamaha   /   Main","Yamaha   /   Zone 2"});
            targets.Items.Add("Apple TV");
            targets.SelectedIndex=!initialWindows && air.HasYamaha?air.Zone:0;
            targets.SelectedIndexChanged+=delegate { OpenTarget(); };
            timer.Tick+=delegate {
                if(yamaha && !pending) {
                    if(air.Busy) { inputs.Enabled=power.Enabled=false; }
                    Send("read");
                }
            };
            Shown+=delegate { OpenTarget(); };
            FormClosed+=delegate { timer.Dispose(); EndSession(); };
            KeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.KeyCode==Keys.Escape) { Close(); return; }
                if(!connected || !television || targets.Focused) return;
                string cmd=e.KeyCode==Keys.Back?"menu":e.KeyCode==Keys.Space?"play_pause":null;
                if(cmd!=null) { Send(cmd); e.SuppressKeyPress=true; }
            };
        }
        protected override bool ProcessCmdKey(ref Message message,Keys key) {
            if(connected && television && !targets.Focused) {
                if(key==Keys.Left || key==Keys.Right || key==Keys.Up || key==Keys.Down) {
                    Send(key.ToString().ToLowerInvariant()); return true;
                }
                if(key==Keys.Enter) { Send("select"); return true; }
            }
            return base.ProcessCmdKey(ref message,key);
        }
        public void ShowNear(Point location) {
            var a=Screen.FromPoint(location).WorkingArea;
            Location=new Point(Math.Max(a.Left,Math.Min(a.Right-Width,location.X-Width/2)),
                Math.Max(a.Top,Math.Min(a.Bottom-Height,location.Y-Height-12))); Show();
        }
        void Clear() {
            while(panel.Controls.Count>0) panel.Controls[0].Dispose();
            pin=null; connected=false;
        }
        void EndSession() {
            generation++; timer.Stop(); pending=false; taps.Clear();
            var old=session; session=null;
            if(old!=null) Task.Run(delegate {
                try { old.StandardInput.Close(); if(!old.WaitForExit(5000)) old.Kill(); } catch {} finally { old.Dispose(); }
            });
        }
        void OpenTarget() {
            EndSession(); Clear(); identity=null;
            television=targets.SelectedIndex==targets.Items.Count-1;
            yamaha=!television && targets.SelectedIndex!=0;
            if(!television && !yamaha) { Windows(); return; }
            status.Text=television?"Looking for Apple TVs...":"Reading receiver...";
            if(yamaha) Receiver();
            try {
                session=air.RemoteProcess(television?"tv":air.Host+(targets.SelectedIndex==2?" Zone_2":" Main_Zone"));
                session.Start();
                Send(television?"scan":"read");
            } catch(Exception e) { Failed(e.Message); }
        }
        void Failed(string message) {
            EndSession(); Clear();
            TextAt("Remote unavailable",52,14,44,Color.White);
            ButtonAt("Try again",70,122,160,OpenTarget,true);
            status.Text=message;
        }
        void Transport(int y,bool tv) {
            ButtonAt("Previous",0,y,88,delegate { if(tv) Send("previous"); else Media(177); });
            ButtonAt("Play / pause",96,y,108,delegate { if(tv) Send("play_pause"); else Media(179); },true);
            ButtonAt("Next",212,y,88,delegate { if(tv) Send("next"); else Media(176); });
        }
        void Windows() {
            TextAt("WINDOWS",16,9,22,Mint);
            TextAt("Media playback",43,17,44,Color.White);
            Transport(111,false);
            ButtonAt("Vol -",0,166,88,delegate { Media(174); });
            ButtonAt("Mute",96,166,108,delegate { Media(173); });
            ButtonAt("Vol +",212,166,88,delegate { Media(175); });
            status.Text="Uses Windows media keys for the active player.";
        }
        void Receiver() {
            source=TextAt("Connecting...",0,10,26,Mint);
            level=TextAt("--",27,22,52,Color.White);
            minus=ButtonAt("-1 dB",0,90,88,delegate { Send("down"); });
            mute=ButtonAt("Mute",96,90,108,delegate { Send("mute"); });
            plus=ButtonAt("+1 dB",212,90,88,delegate { Send("up"); });
            inputs=ButtonAt("Source",0,140,146,delegate { if(!air.Busy) Send("inputs"); });
            power=ButtonAt("Power",154,140,146,delegate { if(!air.Busy) Send(lastPower=="On"?"Standby":"On"); });
            power.Enabled=inputs.Enabled=minus.Enabled=mute.Enabled=plus.Enabled=false;
            TextAt("WINDOWS PLAYBACK",194,8,26,Soft);
            Transport(226,false);
        }
        void ReceiverState(Dictionary<string,object> data) {
            lastPower=(string)data["power"];
            bool on=lastPower=="On";
            power.Text=on?"Standby":"Wake"; power.Enabled=!air.Busy;
            inputs.Enabled=on && !air.Busy;
            source.Text=on?Convert.ToString(data["source"]):"Standby";
            bool adjustable=on && data["level"]!=null;
            int db=adjustable?Convert.ToInt32(data["level"]):0;
            level.Text=!on?"Off":adjustable?(db/10.0).ToString("0.0")+" dB":"Fixed volume";
            minus.Enabled=adjustable && db>=-795; plus.Enabled=adjustable && db<=-210;
            mute.Enabled=on && (Object.Equals(data["mute"],"Off") || Object.Equals(data["mute"],"On"));
            mute.Accent=Object.Equals(data["mute"],"On"); mute.Text=mute.Accent?"Unmute":"Mute"; mute.Invalidate();
            status.Text=air.Busy?"Stop streaming to change power or source.":"Yamaha   /   "+air.Host;
            timer.Start();
        }
        void Sources(Dictionary<string,object> items) {
            if(items.Count==0) { status.Text="No selectable inputs reported."; return; }
            var menu=new ContextMenuStrip();
            foreach(var item in items) {
                string key=item.Key;
                menu.Items.Add(item.Value.ToString().Replace("&","&&"),null,delegate { if(!air.Busy) Send("source",key); });
            }
            menu.Closed+=delegate { menu.Dispose(); };
            menu.Show(inputs,new Point(0,inputs.Height));
        }
        void TVs(Dictionary<string,object> items) {
            Clear(); TextAt("Apple TV",16,17,40,Color.White);
            if(items.Count>0) {
                var list=Picker(new ComboBox(),0,83,300);
                var ids=new List<string>();
                foreach(var item in items) { ids.Add(item.Key); list.Items.Add(item.Value); }
                list.SelectedIndex=0;
                ButtonAt("Continue",0,133,300,delegate { if(pending)return; identity=ids[list.SelectedIndex]; Send("choose",identity); },true);
            }
            ButtonAt("Search again",0,187,300,delegate { Send("scan"); });
            status.Text=items.Count==0?"No Apple TV found. Check the local network.":"Remote control only. Audio routing stays unchanged.";
        }
        string Token(string save=null) {
            string key=Convert.ToBase64String(Encoding.UTF8.GetBytes(identity));
            using(var k=Registry.CurrentUser.CreateSubKey(Pairings)) {
                if(save=="") { k.DeleteValue(key,false); return null; }
                if(save!=null) k.SetValue(key,ProtectedData.Protect(Encoding.UTF8.GetBytes(save),null,DataProtectionScope.CurrentUser));
                var raw=k.GetValue(key) as byte[];
                if(raw==null) return null;
                try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(raw,null,DataProtectionScope.CurrentUser)); }
                catch(CryptographicException) { return null; }
            }
        }
        void TVSetup() {
            Clear();
            TextAt("Apple TV",16,17,40,Color.White);
            bool saved=Token()!=null;
            ButtonAt(saved?"Connect":"Pair remote",0,88,300,delegate { if(saved) Send("connect",Token()); else Send("pair"); },true);
            if(saved) Forget(142);
            ButtonAt("Choose another TV",0,196,300,OpenTarget);
            status.Text=saved?"Pairing saved for this Windows account.":"Pair to display a code on your TV.";
        }
        void Forget(int y) {
            ButtonAt("Forget",206,y,94,delegate {
                if(!pending && MessageBox.Show(this,"Remove this TV's saved pairing from this PC?","EarTap",MessageBoxButtons.YesNo)==DialogResult.Yes) {
                    Token(""); Send("forget");
                }
            });
        }
        void EnterCode() {
            Clear(); TextAt("Enter the TV code",26,15,36,Color.White);
            pin=Place(new TextBox {MaxLength=4,TextAlign=HorizontalAlignment.Center,Font=new Font("Segoe UI",18f)},75,83,150,43);
            ButtonAt("Pair",75,143,150,delegate {
                if(System.Text.RegularExpressions.Regex.IsMatch(pin.Text,"^[0-9]{4}$")) Send("pin",pin.Text);
            },true);
            ButtonAt("Cancel",75,193,150,OpenTarget); pin.Focus();
            status.Text="Use the four digits shown on your Apple TV.";
        }
        void Direction(string label,string action,int x,int y) {
            var key=ButtonAt(label,x,y,96,delegate { Send(action); });
            key.Font=new Font("Segoe UI Symbol",15f); key.AccessibleName=action;
        }
        void TVControls() {
            Clear(); connected=true;
            Direction("\u25B2","up",102,0);
            ButtonAt("Back",0,0,94,delegate { Send("menu"); });
            ButtonAt("Home",206,0,94,delegate { Send("home"); });
            Direction("\u25C0","left",0,46);
            ButtonAt("Select",102,46,96,delegate { Send("select"); },true);
            Direction("\u25B6","right",204,46);
            ButtonAt("Vol -",0,92,94,delegate { Send("volume_down"); });
            Direction("\u25BC","down",102,92);
            ButtonAt("Vol +",206,92,94,delegate { Send("volume_up"); });
            Transport(151,true);
            ButtonAt("Wake",0,220,94,delegate { Send("On"); });
            ButtonAt("Sleep",102,220,96,delegate { Send("Standby"); });
            Forget(220);
            panel.Controls[4].Focus(); status.Text="Apple TV connected";
        }
        async void Send(string action,string value="") {
            if(session==null) return;
            if(pending) {
                if((connected || yamaha) && taps.Count<4 &&
                   (action=="up" || action=="down" || action=="left" || action=="right" ||
                    action=="volume_up" || action=="volume_down" || action=="select" || action=="mute"))
                    taps.Enqueue(action);
                return;
            }
            pending=true; int ticket=generation; var p=session;
            try {
                if(television && !connected) status.Text="Working...";
                string request=json.Serialize(new {action=action,value=value});
                string line=await Task.Run(delegate { p.StandardInput.WriteLine(request); return p.StandardOutput.ReadLine(); });
                if(ticket!=generation) return;
                pending=false;
                if(line==null) { Failed("Remote helper stopped."); return; }
                var data=(Dictionary<string,object>)json.DeserializeObject(line);
                if(data.ContainsKey("error")) {
                    taps.Clear();
                    if(television && identity==null) { Failed("Apple TV discovery failed."); return; }
                    if(television && identity!=null && !connected) TVSetup();
                    status.Text=Convert.ToString(data["error"])+" - try again.";
                    if(yamaha) timer.Start();
                } else if(data.ContainsKey("devices")) TVs((Dictionary<string,object>)data["devices"]);
                else if(data.ContainsKey("selected")) {
                    TVSetup(); if(action=="choose" && Token()!=null) Send("connect",Token());
                } else if(data.ContainsKey("pin")) EnterCode();
                else if(data.ContainsKey("saved")) Send("connect",Token((string)data["saved"]));
                else if(data.ContainsKey("connected")) { if(!connected) TVControls(); else status.Text="Apple TV connected"; }
                else if(data.ContainsKey("inputs")) Sources((Dictionary<string,object>)data["inputs"]);
                else ReceiverState(data);
                if(!pending && taps.Count>0) Send(taps.Dequeue());
            } catch(Exception e) { if(ticket==generation) Failed(e.Message); }
        }
    }
}
