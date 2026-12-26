using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace EarTap {
    sealed class UpdateResult {
        public Version Version;
        public string Stage, Hash, Error;
    }
    static class Updater {
        const string Repo="https://github.com/detok/eartap";
        const string Api="https://api.github.com/repos/detok/eartap/releases/latest";
        const string BetaApi="https://api.github.com/repos/detok/eartap/releases?per_page=50";
        public static bool IsBeta { get { return Current.Revision==1; } }
        public static string Label(Version version) { return (version.Revision==1?"Beta ":"Stable ")+DisplayVersion(version); }
        public static bool Applicable(Version current,Version next) {
            return next!=null && (next.Revision==0 || next.Revision==1) &&
                (next.Revision!=current.Revision || next>current);
        }
        public static Version SelectRelease(string json,bool beta) {
            object data=new JavaScriptSerializer().DeserializeObject(json);
            object[] rows=beta?data as object[]:new object[]{data};
            if(rows==null) throw new IOException("Invalid GitHub response.");
            Version best=null;
            foreach(object row in rows) {
                var release=row as System.Collections.Generic.Dictionary<string,object>;
                object tag,draft,pre;
                if(release==null || !release.TryGetValue("tag_name",out tag) || !release.TryGetValue("draft",out draft) ||
                    !release.TryGetValue("prerelease",out pre) || !Object.Equals(draft,false) || !Object.Equals(pre,beta)) continue;
                string name=tag as string;
                if(beta) {
                    if(name==null || !name.StartsWith("beta-v",StringComparison.Ordinal)) continue;
                    name=name.Substring(5);
                }
                Version v;
                if(!TryVersion(name,out v) || name!="v"+DisplayVersion(v)) continue;
                if(beta) v=new Version(v.Major,v.Minor,v.Build,1);
                if(best==null || v>best) best=v;
            }
            if(best==null) throw new IOException(beta?"No published beta found.":"No stable release found.");
            return best;
        }
        public static string InstallDirectory { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EarTap"); } }
        public static string Target { get { return Path.Combine(InstallDirectory,"EarTap.exe"); } }
        public static Version Current { get { return Assembly.GetExecutingAssembly().GetName().Version; } }
        public static bool Installed { get { return String.Equals(Path.GetFullPath(Application.ExecutablePath),Target,StringComparison.OrdinalIgnoreCase); } }
        public static string DisplayVersion(Version v) { return v.ToString(3); }
        public static bool TryVersion(string tag,out Version version) {
            version=null;
            if(tag==null || !Regex.IsMatch(tag,@"\Av[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z")) return false;
            Version parsed;
            if(!Version.TryParse(tag.Substring(1),out parsed) || parsed.Major>65534 || parsed.Minor>65534 || parsed.Build>65534) return false;
            version=new Version(parsed.Major,parsed.Minor,parsed.Build,0); return true;
        }
        static bool Allowed(Uri uri) {
            return uri.Scheme=="https" && (uri.Host=="api.github.com" || uri.Host=="github.com" || uri.Host=="release-assets.githubusercontent.com" || uri.Host=="objects.githubusercontent.com");
        }
        static byte[] Download(string url,int maximum) {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            Uri uri=new Uri(url);
            for(int redirect=0;redirect<6;redirect++) {
                if(!Allowed(uri)) throw new InvalidOperationException("Unexpected update download host.");
                var request=(HttpWebRequest)WebRequest.Create(uri);
                request.UserAgent="EarTap/"+DisplayVersion(Current);
                request.Accept=uri.Host=="api.github.com"?"application/vnd.github+json":"application/octet-stream";
                request.Timeout=15000; request.ReadWriteTimeout=15000; request.AllowAutoRedirect=false;
                using(var response=(HttpWebResponse)request.GetResponse()) {
                    int code=(int)response.StatusCode;
                    if(code>=300 && code<400) { string next=response.Headers["Location"]; if(String.IsNullOrEmpty(next)) throw new IOException("Missing redirect."); uri=new Uri(uri,next); continue; }
                    if(code!=200 || response.ContentLength>maximum) throw new IOException("Invalid update response.");
                    using(var input=response.GetResponseStream()) using(var output=new MemoryStream()) {
                        byte[] buffer=new byte[8192]; int count;
                        while((count=input.Read(buffer,0,buffer.Length))>0) {
                            if(output.Length+count>maximum) throw new IOException("Update exceeds download size limit.");
                            output.Write(buffer,0,count);
                        }
                        return output.ToArray();
                    }
                }
            }
            throw new IOException("Too many update redirects.");
        }
        static string Hash(byte[] bytes) { using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant(); }
        static string FileHash(string path) { using(var stream=File.OpenRead(path)) using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant(); }
        public static bool ValidHash(string value) { return value!=null && Regex.IsMatch(value,@"\A[0-9a-fA-F]{64}\z"); }
        static void Verify(string path,string hash,Version version) {
            if(!ValidHash(hash) || !String.Equals(FileHash(path),hash,StringComparison.OrdinalIgnoreCase)) throw new IOException("Update checksum mismatch.");
            var assembly=AssemblyName.GetAssemblyName(path);
            if(assembly.Name!="EarTap" || assembly.Version!=version) throw new IOException("Update executable version mismatch.");
        }
        public static UpdateResult Check(bool beta) {
            var result=new UpdateResult();
            try {
                Version version=SelectRelease(Encoding.UTF8.GetString(Download(beta?BetaApi:Api,2*1024*1024)),beta);
                if(!Applicable(Current,version)) return result;
                result.Version=version;
                if(!Installed) return result;
                string root=Repo+"/releases/download/"+(beta?"beta-v":"v")+DisplayVersion(version)+"/";
                string hash=Encoding.UTF8.GetString(Download(root+"EarTap.exe.sha256",1024)).Trim();
                if(!ValidHash(hash)) throw new IOException("Invalid release checksum.");
                byte[] exe=Download(root+"EarTap.exe",100*1024*1024);
                if(!String.Equals(Hash(exe),hash,StringComparison.OrdinalIgnoreCase)) throw new IOException("Download checksum mismatch.");
                string stage=Path.Combine(InstallDirectory,"update-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                try {
                    string candidate=Path.Combine(stage,"EarTap.exe");
                    File.WriteAllBytes(candidate,exe);
                    Verify(candidate,hash,version);
                    File.Copy(Target,Path.Combine(stage,"UpdateHelper.exe"));
                    result.Stage=stage; result.Hash=hash;
                } catch { try { Directory.Delete(stage,true); } catch {} throw; }
                return result;
            } catch(WebException ex) {
                var response=ex.Response as HttpWebResponse;
                if(response!=null) response.Close();
                result.Error=ex.Message;
            } catch(Exception ex) { result.Error=ex.Message; }
            return result;
        }
        public static void Discard(UpdateResult result) {
            if(result!=null && result.Stage!=null) try { Directory.Delete(result.Stage,true); } catch {}
        }
        public static void StartHelper(UpdateResult result) {
            if(!Installed || result==null || result.Stage==null || !Applicable(Current,result.Version)) throw new InvalidOperationException("No applicable update.");
            string helper=Path.Combine(result.Stage,"UpdateHelper.exe");
            using(var self=Process.GetCurrentProcess()) {
                var start=new ProcessStartInfo(helper,"--apply-update "+self.Id+" "+result.Version.ToString(4)+" "+result.Hash);
                start.UseShellExecute=false; start.WorkingDirectory=result.Stage;
                using(var child=Process.Start(start)) if(child==null) throw new IOException("Could not start update helper.");
            }
        }
        public static void Cleanup() {
            if(!Installed) return;
            try {
                foreach(string path in Directory.GetDirectories(InstallDirectory,"update-*")) {
                    if(!Regex.IsMatch(Path.GetFileName(path),@"\Aupdate-[0-9a-f]{32}\z")) continue;
                    if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) continue;
                    if(Directory.GetLastWriteTimeUtc(path)<DateTime.UtcNow.AddDays(-2)) try { Directory.Delete(path,true); } catch {}
                }
            } catch {}
        }
        public static int Apply(string[] args) {
            string stage=Path.GetDirectoryName(Application.ExecutablePath);
            string backup=Path.Combine(stage,"Previous.exe");
            bool replaced=false;
            try {
                int pid; Version version;
                if(args.Length!=4 || !Int32.TryParse(args[1],out pid) || pid<=0 || !Version.TryParse(args[2],out version) || !ValidHash(args[3]) || !Applicable(Current,version) ||
                    !String.Equals(Path.GetDirectoryName(stage),InstallDirectory,StringComparison.OrdinalIgnoreCase) ||
                    !Regex.IsMatch(Path.GetFileName(stage),@"\Aupdate-[0-9a-f]{32}\z") ||
                    (File.GetAttributes(stage)&FileAttributes.ReparsePoint)!=0 ||
                    !String.Equals(Path.GetFileName(Application.ExecutablePath),"UpdateHelper.exe",StringComparison.OrdinalIgnoreCase)) throw new IOException("Invalid update helper invocation.");
                string candidate=Path.Combine(stage,"EarTap.exe");
                Verify(candidate,args[3],version);
                try {
                    using(var parent=Process.GetProcessById(pid)) {
                        if(!String.Equals(parent.MainModule.FileName,Target,StringComparison.OrdinalIgnoreCase)) throw new IOException("Unexpected parent process.");
                        if(!parent.WaitForExit(15000)) throw new IOException("EarTap did not exit for its update.");
                    }
                } catch(ArgumentException) { } // Parent already exited.
                // Same-volume atomic replacement, preserving the previous executable.
                if(AssemblyName.GetAssemblyName(Target).Version!=Current) throw new IOException("Installed version changed during update.");
                File.Replace(candidate,Target,backup); replaced=true;
                using(var child=Process.Start(new ProcessStartInfo(Target) { UseShellExecute=false,WorkingDirectory=InstallDirectory })) {
                    if(child==null || child.WaitForExit(4000)) throw new IOException("Updated EarTap did not stay running.");
                }
                return 0;
            } catch(Exception ex) {
                string message=ex.Message;
                if(replaced) {
                    try { File.Replace(backup,Target,null); message+="\nPrevious version restored."; }
                    catch(Exception restore) { MessageBox.Show(message+"\nRestore failed: "+restore.Message+"\nBackup: "+backup,"EarTap update",MessageBoxButtons.OK,MessageBoxIcon.Warning); return 1; }
                }
                try { if(File.Exists(Target)) Process.Start(new ProcessStartInfo(Target) { UseShellExecute=false,WorkingDirectory=InstallDirectory }); } catch {}
                MessageBox.Show(message,"EarTap update",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return 1;
            }
        }
    }
}

