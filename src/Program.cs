// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading;
using System.Drawing;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using Timer=System.Windows.Forms.Timer;

partial class Desk:Form {
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run", Entry="ThorDesk";
    string settingsRoot=Host.State;
    string ConfigFile=>Path.Combine(settingsRoot,"folder.txt");
    string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),"华为分享");
    bool wanted, sleeping;
    bool waitingForLink;
    int failures;
    string NameFile=>Path.Combine(settingsRoot,"name.txt");
    string device="Thor";
    DateTime ack,started;
    readonly Timer retry=new Timer();
    readonly Timer linkChange=new Timer{Interval=350};
    string detail="", job="", peer="", ip="", last="", reason="";
    string screen="home";
    int count=1, left,port;
    long total,done;
    bool ready,exiting,choosing,startup;
    bool loop=false,quiet=false;
    bool activeUserSession=true;
    static string LoadSetting(string f){
        try{if(File.Exists(f)&&new FileInfo(f).Length<=4096)return File.ReadAllText(f).Trim();}
        catch(Exception e){Host.Log("config: "+e.Message);}return "";
    }
    static void Persist(string f,string value){
        Directory.CreateDirectory(Host.State);
        var tmp=f+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(tmp,value);if(File.Exists(f))File.Replace(tmp,f,null);else File.Move(tmp,f);}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    void LoadSettings(){
        device="Thor";
        string n=Clean(LoadSetting(NameFile));if(n.Length>0&&n.Length<=24)device=n;
        string path=LoadSetting(ConfigFile);
        if(Valid(path))Folder=path;
    }
    DateTime deadline;
    Process worker;


    readonly Timer pulse=new Timer{Interval=10000}, clock=new Timer{Interval=250}, close=new Timer{Interval=5500};
    JavaScriptSerializer serializer;
    JavaScriptSerializer json=>serializer??(serializer=new JavaScriptSerializer());
    [DllImport("user32")]static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32")]static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")]static extern int GetDpiForWindow(IntPtr w);
    [DllImport("user32")]static extern bool ShowWindow(IntPtr w,int cmd);
    #if TEST
    const string instanceKey=@"Local\ThorDesk.Tests.1";
#else
    const string instanceKey=@"Local\ThorDesk.Main.1";
#endif
    static EventWaitHandle raise;

    [STAThread]static void Main(string[] args){
        try{
            if(args.Length==1&&(args[0]=="--install-firewall"||args[0]=="--remove-firewall")){
                Environment.ExitCode=Host.FirewallAction(args[0]=="--remove-firewall");return;
            }
            SetProcessDpiAwarenessContext(new IntPtr(-4));
            #if TEST
            if(Host.Admin){
                if(args.Contains("--limited"))throw new Exception("无法降至普通权限，已退出。");
                Host.LimitedLaunch(string.Join(" ",args.Where(a=>new[]{"--startup","--preview","--measure","--smoke"}.Contains(a))));return;
            }
            #else
            int parent;
            if(Host.Admin||args.Length!=2||args[0]!="--panel"||!int.TryParse(args[1],out parent))return;
#endif
            if(Host.Integrity()!="S-1-16-8192")throw new Exception("需要以普通完整性级别运行。");
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            raise=new EventWaitHandle(false,EventResetMode.AutoReset,instanceKey,out first);
            if(!first)return;
            using(var d=new Desk()){
                var handle=d.Handle;

                Application.ThreadException+=(o,e)=>{Host.Log(e.Exception.ToString());d.Stop("操作未完成，请重新开启");};
                d.Begin(args);
#if !TEST
                d.Attach(parent);
#endif
                Application.Run();
                raise.Dispose();
            }
        }catch(Exception e){Host.Log(e.ToString());}
    }
    void Begin(string[] args){
        Host.Log("panel "+Process.GetCurrentProcess().Id+" "+Host.Integrity()+" admin="+Host.Admin);
        LoadSettings();Theme(IsNight());InitSender();InitVisibility();SystemEvents.UserPreferenceChanged+=PreferenceChanged;
        using(var k=Registry.CurrentUser.OpenSubKey(RunKey)) startup=k?.GetValue(Entry) as string==RunCmd;
        // Windows can send several address events while bringing up one hotspot.
        // Coalesce the burst without postponing the first check indefinitely.
        NetworkChange.NetworkAddressChanged+=(s,e)=>Post(QueueLinkCheck);
        linkChange.Tick+=(s,e)=>{
            linkChange.Stop();
            if(exiting||sleeping||!wanted||loop)return;
            if(worker!=null){CheckNetwork();return;}
            // Do not bypass backoff after a worker fault, only while offline.
            if(waitingForLink&&retry.Enabled)Start();
        };
        SystemEvents.PowerModeChanged+=(s,e)=>{Post(()=>{
            if(e.Mode==PowerModes.Suspend){sleeping=true;if(wanted)Retry("电脑休眠，等待恢复");}
            if(e.Mode==PowerModes.Resume){sleeping=false;if(wanted){failures=0;Retry("正在恢复接收");}}
        });};
        SystemEvents.SessionSwitch+=(s,e)=>Post(()=>{
            if(e.Reason==SessionSwitchReason.SessionLock){activeUserSession=false;if(screen=="ask")Answer(false);}
            if(e.Reason==SessionSwitchReason.SessionUnlock){activeUserSession=true;CheckNetwork();}
        });
        SystemEvents.SessionEnding+=(s,e)=>Post(Exit);
        retry.Tick+=(s,e)=>{retry.Stop();if(wanted&&!sleeping)Start();};
        pulse.Tick+=(s,e)=>{CheckNetwork();if(worker!=null){
            if((DateTime.UtcNow-ack).TotalSeconds>26){Retry("接收程序没有响应");return;}
            if((DateTime.UtcNow-started).TotalSeconds>75)failures=0;
            Send(new {@do="pulse"});
        }};
        clock.Tick+=(s,e)=>{left=Math.Max(0,(int)Math.Ceiling((deadline-DateTime.UtcNow).TotalSeconds));if(left==0)Answer(false);else Invalidate();};
        close.Tick+=(s,e)=>{close.Stop();if(screen=="success"||screen=="note"||screen=="sent"){screen="home";Hide();}};
        Application.ApplicationExit+=(s,e)=>{SystemEvents.UserPreferenceChanged-=PreferenceChanged;Stop("");Detach();};
#if TEST
        if(args.Contains("--measure")||args.Contains("--smoke")){RunTests(args);return;}
#endif
        // First launch stays in the notification area.
    }
    void Post(Action a){try{if(!exiting&&IsHandleCreated)BeginInvoke(a);}catch(InvalidOperationException){}}
    Host.Link[] networks=new Host.Link[0];
    string linkLabel="等待网络";
    bool partialLinks;
    DateTime nextProbe;
    // Do not drop an existing transfer just because another LAN (for example
    // a mobile hotspot) came up. The worker is still bound only to the old
    // addresses. Attach the new one on the next idle check. A lost or changed
    // binding always requires a fresh worker, even during confirmation.
    internal static bool CanKeepBindings(Host.Link[] previous,Host.Link[] current,bool busy){
        if(previous.Length==0||current.Length<previous.Length)return false;
        if(!busy&&current.Length!=previous.Length)return false;
        var live=current.ToDictionary(n=>n.Key,StringComparer.Ordinal);
        return previous.All(n=>live.TryGetValue(n.Key,out var now)&&n.MatchesNetwork(now));
    }
    bool SameNetwork(){
        return CanKeepBindings(networks,Host.Networks(),job!="");
    }
    void QueueLinkCheck(){
        if(!loop&&!sleeping&&!exiting&&wanted&&(worker!=null||waitingForLink)&&!linkChange.Enabled)
            linkChange.Start();
    }
    void CheckNetwork(){
        if(loop||worker==null||exiting)return;
        if(SameNetwork()&&(!partialLinks||DateTime.UtcNow<nextProbe||job!=""||InPicker))return;
        Rebind();
    }
    bool AccessForUserAction(){
        if(Host.RulesOK())return true;
        choosing=true;TopMost=false;
        try{return Host.EnsureAccess();}
        finally{choosing=false;TopMost=true;if(!exiting)OpenPanel(false);}
    }
    void Rebind(){
        bool interrupted=job!="";
        // Never reuse a stale destination. Preserve selected files during an idle search.
        bool pick=InPicker&&scanning&&job=="",sendOnly=txOnly;
        var paths=selectedFiles;var label=txName;var bytes=total;var n=count;
        Drop("网络已变化，正在重新查找");
        if(sendOnly&&interrupted){Stop("网络已变化，请重新发送");return;}
        txOnly=sendOnly;Start();
        if(interrupted)detail="网络已变化，传输中断，请重试";
        if(pick&&worker!=null){
            selectedFiles=paths;txName=label;count=n;total=bytes;
            page=0;selectedPeer="";txHint="网络已变化，请重新选择设备";screen="devices";scanning=true;
        }
    }
    void Exit(){exiting=true;Stop("");Application.ExitThread();}
    void Status(){
        PublishStatus();
        Invalidate();
    }
    static bool Valid(string path){
        try{return !string.IsNullOrEmpty(path)&&path.Length>=3&&path[1]==':'&&path[2]=='\\'&&Path.GetFullPath(path)==path&&new DriveInfo(path.Substring(0,3)).DriveType==DriveType.Fixed;}catch{return false;}
    }
    void EnsureFolder(){
        if(!Valid(Folder))throw new IOException();
        Directory.CreateDirectory(Folder);
        for(DirectoryInfo d=new DirectoryInfo(Folder);d!=null;d=d.Parent)if((d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
    }
    void Retry(string why){
        if(txOnly||!wanted||exiting){Stop(why);return;}
        Drop(why);
        failures=Math.Min(6,failures+1);
        retry.Interval=1000*Math.Min(60,2<<(failures-1));
        if(!sleeping)retry.Start();
        Host.Log("retry "+retry.Interval+" "+why);

    }
    void Start(){
        if(worker!=null)return;
        if(!txOnly&&choice=="hidden")BeginPublic();
        if(!txOnly&&choice=="all"&&TimeLeft==0)ExpireVisibility();
        wanted=true;waitingForLink=false;retry.Stop();detail="";screen="home";
        try{
            if(!loop){
                networks=Host.Networks();
                if(networks.Length==0){waitingForLink=true;Retry("等待有线、Wi-Fi 或移动热点");return;}
            }
            partialLinks=false;
            if(!loop&&!Host.RulesOK()){Stop("接收权限不匹配，请检查专用规则");return;}
            using(var h=SHA256.Create())using(var f=File.OpenRead(Host.Receiver)){
                if(BitConverter.ToString(h.ComputeHash(f)).Replace("-","")!=BuildHash.Value){Stop("程序校验失败，接收未启动");return;}
            }
            EnsureFolder();
            string path=Folder.TrimEnd('\\')+@"\.";
            var info=new ProcessStartInfo(Host.Receiver,"--name Thor --folder \""+path+"\" "+(loop?"--address 127.0.0.1 --prefix 24":string.Join(" ",networks.Select(n=>"--link "+n.Cidr)))){
                UseShellExecute=false,WorkingDirectory=Host.Root,CreateNoWindow=true,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
            info.EnvironmentVariables["THOR_LABEL"]=device;
            info.EnvironmentVariables["THOR_ONLY_SEND"]=txOnly?"1":"0";
            var p=new Process{StartInfo=info,EnableRaisingEvents=true};
            p.OutputDataReceived+=(o,e)=>{if(e.Data!=null)Post(()=>{if(worker==p)Event(e.Data);});};
            p.ErrorDataReceived+=(o,e)=>{if(!string.IsNullOrEmpty(e.Data))Host.Log("receiver "+e.Data);};
            p.Exited+=(o,e)=>Post(()=>{if(worker==p)Retry("接收进程已退出");});
            worker=p;started=ack=DateTime.UtcNow;p.Start();p.BeginOutputReadLine();p.BeginErrorReadLine();pulse.Start();Status();Host.Log("worker "+p.Id);
        }catch(Exception e){Host.Log(e.ToString());Stop("无法启动，请检查目录和接收程序");}
    }
    void Stop(string message){choice="hidden";visibilityTimer.Stop();wanted=false;waitingForLink=false;failures=0;retry.Stop();Drop(message);}
    void Drop(string message){
        clock.Stop();pulse.Stop();linkChange.Stop();close.Stop();editor.Visible=false;
        var p=worker;worker=null;ready=false;applied="hidden";job="";screen="home";detail=message;
        if(p!=null){
            try{if(!p.HasExited){p.StandardInput.Close();if(!p.WaitForExit(2600)){p.Kill();p.WaitForExit(1000);}}}catch(Exception e){Host.Log(e.Message);}
            p.Dispose();Host.Log("worker stopped");
        }
        ClearTx();Status();
    }
    void Send(object command){
        if(worker==null)return;
        try{worker.StandardInput.WriteLine(System.Text.RegularExpressions.Regex.Replace(json.Serialize(command),@"[^\u0000-\u007f]",m=>"\\u"+((int)m.Value[0]).ToString("x4")));worker.StandardInput.Flush();}
        catch{Retry("接收程序已断开");}
    }
    static string Clean(string s){
        return new string((s??"").Where(c=>!char.IsControl(c)&&char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format).Take(140).ToArray()).Trim();
    }
    void Event(string raw){
        var v=json.Deserialize<Dictionary<string,object>>(raw);
        string S(string k)=>v.ContainsKey(k)?Convert.ToString(v[k]):"";
        if(SenderEvent(v))return;
        string id=S("id");
        switch(S("event")){
            case "visibility":
                applied=S("mode");
                if(applied=="known"&&choice=="all"&&TimeLeft==0)ExpireVisibility();
                Host.Log("visibility "+applied);Status();break;
            case "recognized":Host.Log("known discovery reply");break;
            case "ack":ack=DateTime.UtcNow;break;
            case "ready":
                port=Convert.ToInt32(v["port"]);
                var bound=((System.Collections.IEnumerable)v["addresses"]).Cast<object>().Select(x=>x.ToString()).ToArray();
                var live=networks.Where(n=>bound.Contains(n.Address)).ToArray();
                if((loop?S("address")!="127.0.0.1":live.Length==0||live.Length!=bound.Length)||port<38790||port>38792){Stop("监听地址不匹配");return;}
                partialLinks=live.Length<networks.Length;nextProbe=DateTime.UtcNow.AddSeconds(45);
                linkLabel=Host.LabelFor(live);
                if(partialLinks)detail="部分网卡端口被占用，稍后重试";
                ready=true;Configure(scanning);Status();Host.Log("ready links="+bound.Length);break;
            case "asked":
                if(!activeUserSession||!Listening||job!=""||choosing){Send(new {@do="answer",id,accept=false});return;}
                if(InPicker)EndSearch();close.Stop();job=id;peer=Clean(S("sender"));ip=PeerPath(S("local"),S("ip"));total=Convert.ToInt64(v["total"]);done=0;
                count=((System.Collections.ICollection)v["files"]).Count;screen="ask";
                if(count<1||count>100||total<0||total>2147483648L){Answer(false);return;}
                left=35;deadline=DateTime.UtcNow.AddSeconds(left);clock.Start();OpenPanel(true);
                Host.Log("offer count="+count+" bytes="+total);
#if TEST
                TestOffer();
#endif
                break;
            case "incoming":
                if(job!=id||screen!="progress")return;
                done=Convert.ToInt64(v["done"]);Invalidate();break;
            case "stored":
                if(job!=id)return;
                clock.Stop();job="";screen="success";
                var names=(System.Collections.IEnumerable)v["names"];
                last=Clean(names.Cast<object>().FirstOrDefault()?.ToString());Host.Log("stored "+total);
                OpenPanel(true);close.Start();break;
            case "lost":
                if(job!=id)return;
                job="";clock.Stop();Note(S("reason")=="cancelled"?"对方已取消":"传输未完成，请重试");break;
            case "limit":if(InPicker)EndSearch();Note("单次最多 100 个文件、2 GiB");break;
            case "issue":Retry("发现消息发送失败");break;
        }
    }
    void Note(string msg){reason=msg;screen="note";OpenPanel(true);close.Start();}
    void Answer(bool yes){
        if(job==""||screen!="ask")return;
        clock.Stop();yes=yes&&DateTime.UtcNow<deadline&&Listening&&(choice!="all"||TimeLeft>0);
        if(yes&&!loop&&(!SameNetwork()||!Host.RulesOK())){Retry("网络或接收权限已变化");return;}
        if(yes)try{EnsureFolder();}catch{yes=false;detail="收件目录不可用";}
        var id=job;
        if(yes){screen="progress";Invalidate();}else{job="";screen="home";Hide();}
        Host.Log(yes?"accept":"decline");Send(new {@do="answer",id,accept=yes});
    }
    string RunCmd=>"\""+Path.Combine(Host.Root,"ThorDesk.exe")+"\" --startup";
    void ToggleStartup(){
        try{using(var k=Registry.CurrentUser.CreateSubKey(RunKey)){
            var val=k.GetValue(Entry);
            if(val!=null&&!Equals(val,RunCmd))throw new InvalidOperationException();
            if(startup)k.DeleteValue(Entry,false);else k.SetValue(Entry,RunCmd);
            startup=!startup;detail="";
        }}catch{detail="开机启动设置未更改";}Invalidate();
    }
    void Choose(){
        if(job!="")return;
        choosing=true;close.Stop();
        try{
            using(var d=new FolderBrowserDialog{Description="选择本地收件文件夹",SelectedPath=Folder,ShowNewFolderButton=true}){
                TopMost=false;
                if(d.ShowDialog(this)!=DialogResult.OK)return;
                var dest=d.SelectedPath;
                if(!Valid(dest)){detail="请选择本机磁盘上的普通目录";return;}
                string saved=Folder;Folder=dest;
                try{EnsureFolder();Persist(ConfigFile,Folder);}
                catch{Folder=saved;detail="无法使用这个目录";return;}
                if(wanted){Drop("");Start();}else detail="";
            }
        }finally{choosing=false;TopMost=true;OpenPanel(false);}
    }
    void OpenFolder(){
        try{EnsureFolder();Process.Start(new ProcessStartInfo(Folder){UseShellExecute=true});Hide();if(job=="")screen="home";}
        catch{detail="无法打开收件目录";Invalidate();}
    }
    void Dismiss(){editor.Visible=false;if(InPicker)EndSearch();if(screen=="ask")Answer(false);else{if(job=="")screen="home";Hide();}}
}
