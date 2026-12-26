using System;
namespace EarTap {
    static class ProjectionTests {
        static void Expect(bool condition,string message) { if(!condition) throw new Exception(message); }
        static int Main() {
            var tracker=new ProjectionTracker(); bool enabled;
            Expect(!tracker.Observe(ProjectionMode.Extend,out enabled),"First sample must not apply");
            Expect(tracker.Observe(ProjectionMode.Extend,out enabled)&&!enabled,"Extend off");
            Expect(!tracker.Observe(ProjectionMode.Extend,out enabled),"Manual override must survive same mode");
            Expect(!tracker.Observe(ProjectionMode.SecondOnly,out enabled),"Debounce");
            Expect(!tracker.Observe(ProjectionMode.Unknown,out enabled),"Unknown must not apply");
            Expect(!tracker.Observe(ProjectionMode.SecondOnly,out enabled),"Unknown resets candidate");
            Expect(tracker.Observe(ProjectionMode.SecondOnly,out enabled)&&enabled,"Second only on");
            Expect(!tracker.Observe(ProjectionMode.Unknown,out enabled),"Unknown must not turn off");
            Expect(!tracker.Observe(ProjectionMode.SecondOnly,out enabled),"Same mode after unknown");
            Expect(!tracker.Observe(ProjectionMode.SecondOnly,out enabled),"Override survives unknown");
            Expect(!tracker.Observe(ProjectionMode.PcOnly,out enabled),"Debounce PC");
            Expect(tracker.Observe(ProjectionMode.PcOnly,out enabled)&&!enabled,"PC off");
            Expect(!tracker.Observe(ProjectionMode.Duplicate,out enabled),"Debounce Duplicate");
            Expect(tracker.Observe(ProjectionMode.Duplicate,out enabled)&&!enabled,"Duplicate off");
            tracker.Reset();
            Expect(!tracker.Observe(ProjectionMode.Duplicate,out enabled),"Reapply debounce");
            Expect(tracker.Observe(ProjectionMode.Duplicate,out enabled)&&!enabled,"Reapply off");
            Version version;
            Expect(Updater.TryVersion("v1.3.10",out version)&&version==new Version(1,3,10,0),"Stable release version");
            Expect(!Updater.TryVersion("v1.3.1-beta",out version),"Reject prerelease tag");
            Expect(!Updater.TryVersion("v1.3.65535",out version),"Reject overflow version");
            Expect(!Updater.TryVersion("v1.3.1/other",out version),"Reject unsafe tag");
            Expect(Updater.ValidHash(new string('a',64))&&!Updater.ValidHash("abc"),"Checksum format");
            Version beta=Updater.SelectRelease(@"[{""tag_name"":""beta-v1.4.10"",""draft"":false,""prerelease"":true},
                {""tag_name"":""beta-v1.4.11"",""draft"":true,""prerelease"":true},
                {""tag_name"":""v2.0.0"",""draft"":false,""prerelease"":false},
                {""tag_name"":""beta-v1.4.8"",""draft"":false,""prerelease"":true}]",true);
            Version stable=Updater.SelectRelease(@"{""tag_name"":""v1.3.2"",""draft"":false,""prerelease"":false}",false);
            Expect(beta==new Version(1,4,10,1),"Select newest published beta");
            Expect(Updater.Applicable(beta,stable) && Updater.Applicable(stable,beta),"Allow either channel switch");
            Expect(!Updater.Applicable(beta,beta) && !Updater.Applicable(stable,new Version(1,3,1,0)),"No same channel downgrade");
            Console.WriteLine("Projection and updater logic tests passed.");
            return 0;
        }
    }
}

