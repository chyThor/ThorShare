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
using System.Net;
using Role=Host.AdapterRole;

// No socket binds, network changes or real hotspot toggles. Exercise the same
// role, address and selection logic used by the production network snapshot.
static class NetworkCases {
    internal static void Run(Action<bool,string> expect){
        int Bits(string ip,string mask)=>Host.PrefixLength(IPAddress.Parse(ip),IPAddress.Parse(mask));
        expect(Bits("198.51.100.255","255.255.252.0")==22&&Bits("198.51.103.255","255.255.252.0")==0,"non /24 broadcast boundary");
        expect(Bits("10.1.1.1","255.0.255.0")==0&&Bits("169.254.1.2","255.255.0.0")==0&&Bits("127.0.0.1","255.0.0.0")==0,"invalid masks and non-LAN rejected");
        var wiredRole=Host.Role(6,true,false,false,null,null);
        var wifiRole=Host.Role(71,true,false,false,null,null);
        var component=Guid.NewGuid().ToString("B")+@"\VWIFIMP_WFD";
        var hostedRole=Host.Role(71,false,true,true,component,null);
        expect(wiredRole==Role.Ethernet&&wifiRole==Role.Wifi&&hostedRole==Role.HotspotCandidate,
            "physical interfaces and hidden Windows Wi-Fi Direct distinguished");
        expect(Host.Role(71,false,true,true,null,component+@"\instance")==hostedRole
            &&Host.Role(71,false,true,true,"vwifimp_sap",null)==hostedRole,"PnP fallback and SoftAP");
        var vpn=Host.Role(53,false,true,false,"tunnel",null);
        var vm=Host.Role(6,false,true,false,"virtual-switch",null);
        expect(vpn==Role.Ignore&&vm==Role.Ignore&&Host.Role(71,false,true,true,"vwifimp_wfd_extra",null)==Role.Ignore
            &&Host.Role(6,true,false,true,null,null)==Role.Ignore,"tunnels, virtual switches and other hidden interfaces excluded");
        Host.Link Make(Role role,string ip,bool gateway=false,string mask="255.255.255.0")
            =>Host.LinkFor(role,Guid.NewGuid(),IPAddress.Parse(ip),IPAddress.Parse(mask),gateway);
        Host.Link[] Select(Func<bool> on,params Host.Link[] links)
            =>Host.SelectLinks(links.Where(l=>l!=null).ToList(),on);
        var wired=Make(wiredRole,"192.0.2.2",true);
        var wifi=Make(wifiRole,"10.42.19.34",true,"255.255.255.224");
        var hosted=Make(hostedRole,"172.22.64.33",false,"255.255.255.224");
        int queries=0;
        bool On(){queries++;return true;}
        var client=Select(On,wifi);
        expect(client.Single()==wifi&&wifi.Cidr=="10.42.19.34/27"&&!wifi.Hotspot
            &&Host.LabelFor(client)=="Wi-Fi","client on a phone or third-party hotspot keeps the actual mask");
        var normal=Select(On,wired,wifi);
        var withVirtual=Select(On,Make(vpn,"10.0.5.2"),wifi,Make(vm,"172.23.0.2"),wired);
        expect(queries==0&&normal.Select(l=>l.Key).SequenceEqual(withVirtual.Select(l=>l.Key)),
            "unrelated VPN or VM churn cannot change the worker link keys or query tethering");
        expect(Host.LabelFor(normal)=="以太网 + Wi-Fi"&&Host.LabelFor(new[]{wired})=="以太网","network labels");
        expect(Make(hostedRole,"172.22.12.1",true)==null&&Make(hostedRole,"198.51.100.23")==null
            &&Make(hostedRole,"172.16.1.1",false,"255.224.0.0")==null
            &&Make(hostedRole,"192.168.9.1",false,"255.254.0.0")==null,
            "hosted interface requires a private subnet and no upstream IPv4 gateway");
        expect(Select(()=>false,wifi,hosted).Single()==wifi,"inactive mobile hotspot cannot admit a Wi-Fi Direct session");
        expect(Select(()=>throw new UnauthorizedAccessException(),wired,hosted).Single()==wired,
            "denied hotspot query preserves physical links");
        expect(Select(On,wired,hosted,Make(hostedRole,"10.6.2.1")).Single()==wired&&queries==0,
            "ambiguous hotspot interfaces excluded");
        var active=Select(On,hosted);
        expect(queries==1&&active.Single()==hosted&&hosted.Cidr=="172.22.64.33/27"
            &&Host.LabelFor(active)=="移动热点","Windows hotspot uses a non-default address and prefix");
        var combined=Select(On,wired,wifi,hosted);
        expect(combined.Length==3&&Host.LabelFor(combined)=="有线、Wi-Fi、热点"
            &&Host.LabelFor(new[]{wifi,hosted})=="Wi-Fi + 热点"&&Host.LabelFor(new[]{wired,hosted})=="有线 + 热点"
            &&combined.Where(l=>!l.Hotspot).SequenceEqual(normal),"adding or removing the hotspot preserves both original paths");
        expect(Select(On,wifi,Make(wiredRole,wifi.Address),hosted).Single()==hosted,
            "ambiguous local IPv4 addresses are not bound");
        var first=Guid.NewGuid();var second=Guid.NewGuid();
        Host.Link Snapshot(params (string Adapter,Guid Id)[] ids){
            var snapshot=Host.LinkFor(wifiRole,Guid.Parse(wifi.Adapter),IPAddress.Parse(wifi.Address),
                IPAddress.Parse("255.255.255.224"),true);
            Host.AssignNetworkIds(new[]{snapshot},ids);
            return snapshot;
        }
        var original=Snapshot();
        var known=Snapshot((wifi.Adapter,first),(wifi.Adapter,first),(wired.Adapter,second));
        expect(original.NetworkId==Guid.Empty&&known.NetworkId==first&&original.MatchesNetwork(known)
            &&original.NetworkId==first,"late network identity is learned without rebinding");
        var ambiguous=Snapshot((wifi.Adapter,second),(wifi.Adapter,first));
        expect(ambiguous.NetworkId==Guid.Empty&&original.MatchesNetwork(ambiguous)
            &&original.MatchesNetwork(Snapshot((wifi.Adapter,Guid.Empty)))&&original.NetworkId==first,
            "missing or ambiguous network identities preserve the last confirmed network");
        expect(original.MatchesNetwork(Snapshot((wifi.Adapter,first),("vpn",second)))
            &&original.MatchesNetwork(Snapshot(("vpn",Guid.NewGuid()),(wifi.Adapter,first))),
            "only the bound adapter's identity matters");
        var switched=Snapshot((wifi.Adapter,second));
        expect(switched.Key==original.Key&&!original.MatchesNetwork(switched)&&original.NetworkId==first,
            "same adapter, address and prefix on a different network triggers rebinding");
    }
}

partial class Desk {
    string baseDir=Path.GetFullPath(Path.Combine(Host.Root,".."));
    void Proof(string msg){File.AppendAllText(Path.Combine(baseDir,"records","panel-send.txt"),DateTime.Now.ToString("O")+" "+msg+"\r\n");}
    void Expect(bool ok,string msg){if(!ok)throw new Exception(msg+" screen "+screen+" "+detail+" "+reason);Proof("PASS "+msg);}
    async Task WaitFor(Func<bool> ok){for(int i=0;i<240;i++){if(ok())return;await Task.Delay(50);}throw new Exception("timeout "+screen+" "+detail+" "+reason);}
    void ShowSamples(){
        using(var d=new Desk()){
            d.loop=true;d.quiet=true;
            d.selectedFiles=new[]{"海边日落.jpg"};d.txName="海边日落.jpg";d.total=3481272;d.done=2245800;d.txLabel="正在发送";d.peer="我的手机";d.ip="192.0.2.21";d.left=35;
            d.networks=new[]{
                new Host.Link{Address="198.51.100.7",Prefix=25},
                new Host.Link{Address="203.0.113.6",Prefix=26,Wifi=true},
                new Host.Link{Address="192.0.2.1",Prefix=27,Wifi=true,Hotspot=true}};
            d.nearby.Add(new Nearby{Id="one",Name=d.peer,Kind="phone",Address=d.ip,Local=d.networks[2].Address});
            d.nearby.Add(new Nearby{Id="two",Name="客厅平板",Kind="tablet",Address="203.0.113.22",Local=d.networks[1].Address});
            d.selectedPeer="one";
            foreach(bool night in new[]{true,false}){
                d.Theme(night);
                d.device="Thor";d.linkLabel=Host.LabelFor(d.networks);
                foreach(string page in new[]{"home","settings","devices","confirm","sending","sent","ask","progress","success","visibility"}){
                    d.ready=d.wanted=true;d.screen=page;d.last=d.txName;
                    d.choice=d.applied="known";d.contactCount=1;
                    using(var b=new Bitmap(720,576))using(var g=Graphics.FromImage(b)){
                        using(var r=Round(0,0,720,576,32))g.SetClip(r);
                        d.Draw(g,2f);b.Save(Path.Combine(baseDir,"previews",(night?"dark-":"light-")+page+".png"),ImageFormat.Png);
                    }
                }
                d.screen="home";d.ready=d.wanted=true;
                d.linkLabel=Host.LabelFor(new[]{new Host.Link(),new Host.Link{Wifi=true},new Host.Link{Wifi=true,Hotspot=true}});
                foreach(bool longName in new[]{false,true})
                foreach(float zoom in new[]{1f,1.5f,2f}){
                    d.device=longName?"移动工作站上的长设备名称用于验证热点状态":"Thor";
                    using(var b=new Bitmap((int)(360*zoom),(int)(288*zoom)))using(var g=Graphics.FromImage(b)){
                        using(var r=Round(0,0,b.Width,b.Height,16*zoom))g.SetClip(r);
                        d.Draw(g,zoom);
                        string prefix=(night?"dark-":"light-")+(longName?"hotspot-long-":"hotspot-");
                        b.Save(Path.Combine(baseDir,"previews",prefix+(int)(zoom*100)+".png"),ImageFormat.Png);
                    }
                }
            }
        }
        Theme(IsNight());Proof("offscreen samples built");
    }
    void TestLinks(){
        NetworkCases.Run(Expect);
        // No Begin() or message loop on this instance. A synthetic address event
        // must only schedule a check while waiting explicitly for connectivity.
        using(var idle=new Desk()){
            idle.quiet=true;
            idle.QueueLinkCheck();
            Expect(!idle.linkChange.Enabled,"offline event while OFF cannot start a listener");
            idle.wanted=true;
            idle.QueueLinkCheck();
            Expect(!idle.linkChange.Enabled,"irrelevant events respect worker fault backoff");
            idle.waitingForLink=true;
            for(int i=0;i<6;i++)idle.QueueLinkCheck();
            Expect(idle.linkChange.Enabled&&idle.worker==null,"offline address changes coalesce without launching a worker");
            idle.Stop("");
            Expect(!idle.linkChange.Enabled&&!idle.waitingForLink&&!idle.wanted,"OFF cancels pending network recovery");
        }
        var wifi=new Host.Link{Adapter="a",Address="198.51.100.8",Prefix=24,Wifi=true};
        var hotspot=new Host.Link{Adapter="b",Address="10.21.0.1",Prefix=26,Wifi=true,Hotspot=true};
        using(var d=new Desk()){
            var cable=new Host.Link{Adapter="c",Address="192.0.2.10",Prefix=24};
            d.networks=new[]{wifi,hotspot,cable};d.screen="devices";d.scanning=true;
            Expect(d.PeerPath(cable.Address,"192.0.2.20").StartsWith("有线")&&
                d.PeerPath(wifi.Address,"198.51.100.7").StartsWith("Wi-Fi")&&
                d.PeerPath(hotspot.Address,"10.21.0.2").StartsWith("移动热点"),
                "the panel identifies the actual local interface of each destination");
            // An identical remote address can be reachable from two adapters.
            cable.Address="198.51.100.9";
            void Advert(string local){
                d.Event(d.json.Serialize(new {@event="peer",id="m",name="Fixture",kind="phone",ip="198.51.100.5",local,port=38790}));
            }
            Advert("203.0.113.1");
            Expect(d.nearby.Count==0,"a peer reported on an unknown local IP is ignored");
            Advert(wifi.Address);d.selectedPeer="m";d.screen="confirm";
            Advert(wifi.Address);
            Expect(d.screen=="confirm"&&d.nearby.Count==1,"unchanged route preserves the selected device");
            Advert(cable.Address);
            Expect(d.nearby.Single().Local==cable.Address&&d.screen=="devices"&&d.selectedPeer==""&&d.job=="",
                "the same phone changing interfaces requires a fresh selection");
            d.networks=new[]{wifi};
            Expect(d.PeerPath(wifi.Address,"198.51.100.5")=="198.51.100.5","one active network keeps the compact address");
        }
        var original=new[]{wifi};var expanded=new[]{wifi,hotspot};var none=new Host.Link[0];
        Expect(CanKeepBindings(original,original,false)&&CanKeepBindings(original,original,true),
            "unchanged links keep the worker");
        Expect(CanKeepBindings(original,expanded,true)&&!CanKeepBindings(original,expanded,false),
            "new link joins after a transfer without interrupting it");
        Expect(!CanKeepBindings(expanded,original,true)&&!CanKeepBindings(original,none,true)
            &&!CanKeepBindings(none,none,false),"link removal or no links invalidates the worker");
        var firstNetwork=Guid.NewGuid();
        var sameAddress=new Host.Link{Adapter=wifi.Adapter,Address=wifi.Address,Prefix=wifi.Prefix,
            Wifi=true,NetworkId=firstNetwork};
        Expect(CanKeepBindings(original,new[]{sameAddress},true)&&wifi.NetworkId==firstNetwork,
            "late network identity does not interrupt a transfer");
        sameAddress.NetworkId=Guid.NewGuid();
        Expect(!CanKeepBindings(original,new[]{sameAddress},true)&&!CanKeepBindings(original,new[]{sameAddress},false),
            "network switch with a reused address invalidates stale destinations");
        foreach(var changed in new[]{
            new Host.Link{Adapter="a",Address="198.51.100.9",Prefix=24,Wifi=true},
            new Host.Link{Adapter="a",Address=wifi.Address,Prefix=25,Wifi=true},
            new Host.Link{Adapter="c",Address=wifi.Address,Prefix=24,Wifi=true}}){
            Expect(!CanKeepBindings(original,new[]{changed,hotspot},true),
                "new address, subnet or adapter invalidates an old binding");
        }
        foreach(var proto in new[]{"UDP","TCP"}){
            dynamic r=Host.LocalRule(proto);
            Expect(Host.Matches(r,proto),"in-memory "+proto+" rule");
            r.RemoteAddresses="*";
            Expect(!Host.Matches(r,proto),"reject unrestricted "+proto+" rule");
        }
        var actual=Host.Networks();
        Proof("Read-only IPv4 links: Ethernet="+actual.Count(x=>!x.Wifi)+" Wi-Fi="+
            actual.Count(x=>x.Wifi&&!x.Hotspot)+" hosted="+actual.Count(x=>x.Hotspot));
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
