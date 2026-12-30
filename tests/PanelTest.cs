// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Text;
partial class Desk {
    string baseDir=Path.GetFullPath(Path.Combine(Host.Root,".."));
    void Proof(string msg){File.AppendAllText(Path.Combine(baseDir,"records","panel-send.txt"),DateTime.Now.ToString("O")+" "+msg+"\r\n");}
    void Expect(bool ok,string msg){if(!ok)throw new Exception(msg+" screen "+screen+" "+detail+" "+reason);Proof("PASS "+msg);}
    async Task WaitFor(Func<bool> ok){for(int i=0;i<240;i++){if(ok())return;await Task.Delay(50);}throw new Exception("timeout "+screen+" "+detail+" "+reason);}
    void ShowSamples(){
        using(var d=new Desk()){
            d.loop=true;d.quiet=true;
            d.selectedFiles=new[]{"海边日落.jpg"};d.txName="海边日落.jpg";d.total=3481272;d.done=2245800;d.txLabel="正在发送";d.peer="我的手机";d.ip="192.0.2.21";d.left=35;
            d.nearby.Add(new Nearby{Id="one",Name=d.peer,Kind="phone",Address=d.ip});
            d.nearby.Add(new Nearby{Id="two",Name="客厅平板",Kind="tablet",Address="192.0.2.22"});
            d.selectedPeer="one";
            foreach(bool night in new[]{true,false}){
                d.Theme(night);
                foreach(string page in new[]{"home","settings","devices","confirm","sending","sent","ask","progress","success","visibility"}){
                    d.ready=d.wanted=true;d.screen=page;d.last=d.txName;
                    d.choice=d.applied="known";d.contactCount=1;
                    using(var b=new Bitmap(720,576))using(var g=Graphics.FromImage(b)){
                        using(var r=Round(0,0,720,576,32))g.SetClip(r);
                        d.Draw(g,2f);b.Save(Path.Combine(baseDir,"previews",(night?"dark-":"light-")+page+".png"),ImageFormat.Png);
                    }
                }
            }
        }
        Theme(IsNight());Proof("offscreen samples built");
    }
    void TestLinks(){
        int Bits(string ip,string mask)=>Host.PrefixLength(System.Net.IPAddress.Parse(ip),System.Net.IPAddress.Parse(mask));
        Expect(Bits("198.51.100.255","255.255.252.0")==22&&Bits("198.51.103.255","255.255.252.0")==0,"non /24 broadcast boundary");
        Expect(Bits("10.1.1.1","255.0.255.0")==0&&Bits("169.254.1.2","255.255.0.0")==0&&Bits("127.0.0.1","255.0.0.0")==0,"invalid masks and non-LAN rejected");
        var wired=new Host.Link{Address="192.0.2.2",Prefix=24,Adapter="example"};
        var wifi=new Host.Link{Address="198.51.100.3",Prefix=22,Adapter="sample",Wifi=true};
        Expect(Host.LabelFor(new[]{wired,wifi})=="以太网 + Wi-Fi"&&Host.LabelFor(new[]{wifi})=="Wi-Fi"&&Host.LabelFor(new[]{wired})=="以太网","network labels");
        foreach(var proto in new[]{"UDP","TCP"}){
            dynamic r=Host.LocalRule(proto);
            Expect(Host.Matches(r,proto),"in-memory "+proto+" rule");
            r.RemoteAddresses="*";
            Expect(!Host.Matches(r,proto),"reject unrestricted "+proto+" rule");
        }
        var actual=Host.Networks();
        Proof("Physical adapters: Ethernet="+actual.Count(x=>!x.Wifi)+" Wi-Fi="+actual.Count(x=>x.Wifi));
        foreach(var link in actual){
            using(var udp=new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Parse(link.Address),0))){
                Expect(udp.Client.IsBound,"local socket "+(link.Wifi?"Wi-Fi":"Ethernet")+" /"+link.Prefix);
            }
        }
    }
    async Task TestBoth(){
        var td=Path.Combine(baseDir,"tests","duplex-"+Guid.NewGuid().ToString("N").Substring(0,8));
        Directory.CreateDirectory(td);
        string sample=Path.Combine(td,"手机测试.png");File.Copy(Path.Combine(baseDir,"previews","ShareIcons.png"),sample);
        Folder=Path.Combine(td,"in");settingsRoot=td;
        var otherInfo=new ProcessStartInfo(Host.Receiver,"--name Phone --address 127.0.0.1 --folder \""+td+"\""){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
        otherInfo.EnvironmentVariables["THOR_ONLY_SEND"]="0";
        using(var other=Process.Start(otherInfo)){
            try{
                var line=await other.StandardOutput.ReadLineAsync();
                var conf=json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(line);
                int rxPort=Convert.ToInt32(conf["port"]);
                Expect(conf["address"].ToString()=="127.0.0.1","loopback peer");
                other.StandardInput.WriteLine("{\"do\":\"config\",\"values\":{\"discoverable\":true,\"mode\":\"all\",\"ttlMs\":600000}}");
                Expect(BatchType(new[]{"软件.APK"})=="安装包"&&BatchType(new[]{"a.jpg.exe"})=="程序"&&
                    BatchType(new[]{"v.mp4","p.jpg"})=="图片和视频"&&BatchType(new[]{"a.jpg","b.pdf"})=="混合文件"&&
                    BatchType(new[]{"x.7z"})=="压缩包"&&BatchType(new[]{"a.hap","b.jpg"}).Contains("安装包"),"extension families");
                Act("visibility");Expect(screen=="visibility","mode picker");Act("all");await WaitFor(()=>Listening);
                var endTime=allEnd;
                selectedFiles=new[]{sample};count=1;total=new FileInfo(sample).Length;txName=Path.GetFileName(sample);
                nearby.Add(new Nearby{Id="stale",Kind="phone",Name="fixture",Address="192.0.2.1"});
                selectedPeer="stale";screen="confirm";scanning=true;
                Rebind();
                await WaitFor(()=>Listening);
                Expect(scanning&&screen=="devices"&&nearby.Count==0&&selectedPeer==""&&selectedFiles.Single()==sample,"network change keeps file and requires fresh selection");
                Expect(allEnd==endTime,"network change does not extend visibility");
                EndSearch();
                Expect(TimeLeft>590000&&TimeLeft<=600000,"temporary 10 minutes");
                Drop("");Start();await WaitFor(()=>Listening);
                Expect(endTime==allEnd,"worker restart does not extend visibility");
                allEnd=DateTime.UtcNow.AddSeconds(-1);
                await WaitFor(()=>applied=="known"&&choice=="known");
                Expect(Listening&&TimeLeft==0,"expired to known");
                Act("hidden");Expect(worker==null&&!wanted&&!ready,"invisible shuts listener");
                Act("known");await WaitFor(()=>Listening);
                Expect(applied=="known"&&!visibilityTimer.Enabled,"known remains enabled");
                Act("all");await WaitFor(()=>applied=="all");
                foreach(bool agree in new[]{false,true,true}){
                    other.StandardInput.WriteLine(json.Serialize(new {@do="config",values=new {discoverable=true,mode="all",ttlMs=600000,looking=true,testPort=port}}));
                    string body=json.Serialize(new {@do="send",peer="test",ip="127.0.0.1",port,total=new FileInfo(sample).Length,paths=new[]{sample},id=Guid.NewGuid().ToString("N")});
                    other.StandardInput.WriteLine(System.Text.RegularExpressions.Regex.Replace(body,@"[^\u0000-\u007f]",m=>"\\u"+((int)m.Value[0]).ToString("x4")));
                    await WaitFor(()=>screen=="ask");
                    Expect(!Visible&&job!="","manual inbound decision pending");
                    Act(agree?"yes":"no");await WaitFor(()=>job=="");
                    if(agree)Expect(screen=="success"&&File.ReadAllBytes(Path.Combine(Folder,last)).SequenceEqual(File.ReadAllBytes(sample)),"inbound PNG equal");
                    else Expect(!Directory.EnumerateFiles(Folder).Any(),"decline leaves no file");
                    Dismiss();await Task.Delay(100);
                }
                Expect(Directory.GetFiles(Folder).Length==2&&Listening,"two same-name receipts, no overwrite");
                Stop("");
                foreach(bool justSend in new[]{false,true}){
                    if(!ready){txOnly=justSend;Start();await WaitFor(()=>ready);}
                    foreach(bool yes in new[]{false,true}){
                        selectedFiles=new[]{sample};count=1;total=new FileInfo(sample).Length;
                        txName=Path.GetFileName(sample);screen="devices";scanning=true;
                        Send(new {@do="config",values=new {discoverable=!txOnly,mode=choice,ttlMs=TimeLeft,looking=true,testPort=rxPort}});
                        await WaitFor(()=>nearby.Count>0);Act("dst|"+nearby[0].Id);Expect(screen=="confirm"&&job=="","selection does not send");
                        Act("go");await WaitFor(()=>Transmitting);
                        while(true){
                            var read=other.StandardOutput.ReadLineAsync();
                            if(await Task.WhenAny(read,Task.Delay(8500))!=read)throw new Exception("peer timeout "+screen+" "+reason);
                            var item=json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(await read);
                            if((string)item["event"]=="asked"){
                                other.StandardInput.WriteLine(json.Serialize(new {@do="answer",id=item["id"],accept=yes}));break;
                            }
                        }
                        await WaitFor(()=>!Transmitting);
                        Expect(screen==(yes?"sent":"note"),yes?"delivered":"declined");
                        if(yes)Expect(Directory.GetFiles(td,"手机测试 (*).png").Any(f=>File.ReadAllBytes(f).SequenceEqual(File.ReadAllBytes(sample))),"verified PNG data");
                        Expect(!Visible&&held.Count==0&&worker!=null!=justSend,"hidden, handles released, receive intent unchanged");
                        Dismiss();if(justSend&&!yes){txOnly=true;Start();await WaitFor(()=>ready);}
                    }
                    Stop("");
                }
            }finally{other.StandardInput.Close();if(!other.WaitForExit(3000))other.Kill();}
        }
        Proof("DONE");
    }
    public static void Check(){
        if(Host.Admin){Host.LimitedLaunch("");return;}
        using(var d=new Desk()){
            var hwnd=d.Handle;d.quiet=d.loop=true;
            d.Begin(new string[0]);d.Post(async ()=>{
                try{d.TestLinks();d.ShowSamples();await d.TestBoth();}
                catch(Exception e){d.Proof("FAIL "+e);}
                finally{d.Exit();}
            });Application.Run();
        }
    }
}
class CheckDesk{[STAThread]static void Main(){Desk.Check();}}
