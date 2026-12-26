using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
namespace EarTap {
    static class RemoteTests {
        static object Call(Remote instance,string name,params object[] args) {
            return typeof(Remote).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(instance,args);
        }
        static void Check(Remote remote,string label) {
            Application.DoEvents();
            using(var image=new Bitmap(remote.Width,remote.Height)) {
                remote.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
                foreach(Control c in remote.Controls) {
                    if(!remote.ClientRectangle.Contains(c.Bounds)) throw new Exception("Clipped remote control: "+label);
                    if(!(c is Panel)) continue;
                    foreach(Control key in c.Controls) {
                        if(!c.ClientRectangle.Contains(key.Bounds)) throw new Exception("Clipped key: "+key.Text);
                        foreach(Control other in c.Controls)
                            if(other!=key && other.Bounds.IntersectsWith(key.Bounds)) throw new Exception("Overlapping controls: "+label);
                    }
                }
            }
            Console.WriteLine("Rendered "+label);
        }
        [STAThread] static void Main() {
            Application.EnableVisualStyles();
            using(var air=new AirPlay())
            using(var remote=new Remote(air,true)) {
                remote.Show();
                Check(remote,"Windows");
                Call(remote,"Clear"); Call(remote,"Receiver");
                Call(remote,"ReceiverState",new Dictionary<string,object>{{"source","AirPlay"},{"power","On"},{"level",-355},{"mute","Off"}});
                Check(remote,"Yamaha");
                Call(remote,"EnterCode"); Check(remote,"Pairing");
                Call(remote,"TVControls"); Check(remote,"Apple TV");
                typeof(Remote).GetField("identity",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(remote,Guid.NewGuid().ToString());
                if((string)Call(remote,"Token","test-value")!="test-value") throw new Exception("Pairing storage failed");
                Call(remote,"Token","");
                if(Call(remote,"Token",new object[]{null})!=null) throw new Exception("Forget failed");
                remote.Close();
            }
        }
    }
}
