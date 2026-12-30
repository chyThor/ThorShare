// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
using System;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Diagnostics;
using Timer=System.Windows.Forms.Timer;
partial class Desk {
    sealed class Nearby { public string Id,Name,Address,Kind,Local; public int Port; }
    // Show the actual incoming interface in a multi-network session. A PC
    // connected to a phone hotspot is a Wi-Fi client, just like on a router.
    string PeerPath(string local,string remote){
        var route=networks.FirstOrDefault(n=>n.Address==local);
        if(route==null||networks.Length<2)return remote;
        var via=route.Hotspot?"移动热点":route.Wifi?"Wi-Fi":"有线";
        return via+"  ·  "+remote;
    }
    readonly List<Nearby> nearby=new List<Nearby>();
    readonly List<FileStream> held=new List<FileStream>();
    bool txOnly,scanning,txCancel;
    string[] selectedFiles;
    string txName="",txLabel="",txHint="",selectedPeer="";
    int page,contactCount;
    readonly Timer scanTime=new Timer{Interval=90000};
    bool Transmitting=>screen=="sending";
    bool InPicker=>screen=="devices"||screen=="confirm";
    bool Listening=>ready&&!txOnly&&applied==choice&&choice!="hidden";
    void InitSender(){
        scanTime.Tick+=(s,e)=>{scanTime.Stop();if(InPicker)EndSearch("搜索已结束，请重新选择文件");};
    }
    void ClearTx(){
        foreach(var f in held)f.Dispose();
        held.Clear();scanTime.Stop();scanning=false;
        selectedFiles=null;selectedPeer="";nearby.Clear();page=0;
        txOnly=false;txCancel=false;
    }
    void EndSearch(string text=""){
        bool alone=txOnly;
        if(!alone&&worker!=null&&scanning)Configure(false);
        ClearTx();if(alone)Stop("");
        screen="home";detail=text;Invalidate();
    }
    void Configure(bool scan){
        scanning=scan;
        if(scan)scanTime.Start();else scanTime.Stop();
        int ttlMs=choice=="all"?TimeLeft:0;
        if(choice=="all"&&ttlMs==0){choice="known";visibilityTimer.Stop();}
        Send(new {@do="config",values=new {discoverable=!txOnly,mode=txOnly?"hidden":choice,ttlMs,looking=scan}});
    }
    static bool PlainFile(string path){
        if(!Valid(path)||path.IndexOf(':',2)>=0||!File.Exists(path))return false;
        if((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)return false;
        for(var d=new FileInfo(path).Directory;d!=null;d=d.Parent)
            if((d.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        return true;
    }
    void PickFiles(){
        if(job!=""||choosing||exiting)return;
        if(!Host.NetworkOK()){detail="请连接有线、Wi-Fi 或移动热点";Invalidate();return;}
        if(!AccessForUserAction()){detail="未获得局域网权限";Invalidate();return;}
        choosing=true;detail="";
        try{
            using(var pick=new OpenFileDialog{Title="选择要发送到手机或平板的文件",Multiselect=true,CheckFileExists=true,CheckPathExists=true,RestoreDirectory=true,DereferenceLinks=false,Filter="所有文件|*.*"}){
                TopMost=false;
                if(pick.ShowDialog(this)!=DialogResult.OK)return;
                var paths=pick.FileNames;
                if(paths.Length<1||paths.Length>100||!paths.All(PlainFile)){detail="请选择 1 至 100 个本机普通文件";return;}
                var length=paths.Sum(f=>new FileInfo(f).Length);
                if(length>2147483648L){detail="文件总大小不能超过 2 GiB";return;}
                if(!Host.NetworkOK()||!Host.RulesOK()){detail="网络已变化，未发送";return;}
                if(worker==null&&wanted){detail="等待网络恢复";return;}
                if(worker==null){
                    txOnly=true;Start();
                    if(worker==null){txOnly=false;return;}
                }
                selectedFiles=paths;count=paths.Length;total=length;
                txName=Clean(Path.GetFileName(paths[0]));txHint="";page=0;nearby.Clear();
                screen="devices";scanning=true;
                if(ready)Configure(true);
            }
        }catch(Exception ex){Host.Log("pick "+ex.GetType().Name);EndSearch("无法读取所选文件");}
        finally{choosing=false;TopMost=true;if(!exiting)OpenPanel(false);}
    }
    void StartTransfer(){
        if(screen!="confirm"||!ready||!scanning||selectedFiles==null||job!="")return;
        var dst=nearby.FirstOrDefault(p=>p.Id==selectedPeer);
        if(dst==null){screen="devices";txHint="对方暂时离线";return;}
        if(!loop&&(!SameNetwork()||!Host.RulesOK())){EndSearch("网络已变化，未发送");return;}
        try{
            foreach(var f in selectedFiles){
                if(!PlainFile(f))throw new IOException();
                held.Add(new FileStream(f,FileMode.Open,FileAccess.Read,FileShare.Read));
            }
            if(held.Sum(f=>f.Length)!=total)throw new IOException();
        }catch{EndSearch("文件已改变或被占用，请重选");return;}
        scanTime.Stop();scanning=false;txCancel=false;
        job="tx-"+Guid.NewGuid().ToString("N");
        txLabel="正在连接";done=0;screen="sending";peer=dst.Name;ip=dst.Address;
        Host.Log("send request count="+count+" bytes="+total);
        Send(new {@do="send",id=job,peer=dst.Id,local=dst.Local,ip=dst.Address,port=dst.Port,paths=selectedFiles,total});
    }
    bool SenderEvent(Dictionary<string,object> v){
        string S(string k)=>v.ContainsKey(k)?Convert.ToString(v[k]):"";
        var id=S("id");var action=S("event");
        switch(action){
            case "contacts":contactCount=Convert.ToInt32(v["count"]);Invalidate();return true;
            case "peer":
                if(!InPicker||!scanning)return true;
                var entry=new Nearby{Id=id,Name=Clean(S("name")),Address=S("ip"),Local=S("local"),Kind=S("kind"),Port=Convert.ToInt32(v["port"])};
                if(!loop&&!networks.Any(n=>n.Address==entry.Local))return true;
                int i=nearby.FindIndex(o=>o.Id==id);
                if(i>=0){
                    var old=nearby[i];
                    if(screen=="confirm"&&id==selectedPeer&&(old.Name!=entry.Name||old.Port!=entry.Port||old.Address!=entry.Address||old.Local!=entry.Local)){
                        screen="devices";selectedPeer="";txHint=old.Local!=entry.Local?"连接已变化，请重新选择设备":"设备信息已变化，请重新选择";
                    }
                    nearby[i]=entry;
                }else if(nearby.Count<64)nearby.Add(entry);
                Host.Log("nearby "+entry.Kind);Invalidate();return true;
            case "peer_gone":
                nearby.RemoveAll(o=>o.Id==id);
                if(screen=="confirm"&&id==selectedPeer){screen="devices";txHint="设备暂时离线";}
                page=Math.Min(page,Math.Max(0,(nearby.Count-1)/2));Invalidate();return true;
            case "scan_end":if(InPicker)EndSearch("搜索已结束，请重新选择文件");return true;
            case "tx_offer":case "outgoing":case "tx_end":
                if(id!=job||!Transmitting)return true;
                if(action=="tx_offer"){txLabel="等待对方接收";Host.Log("send handshake complete");}
                else if(action=="outgoing"){done=Convert.ToInt64(v["done"]);txLabel=done==total?"正在确认送达":"正在发送";}
                else {
                    string result=S("result");
                    Host.Log("send "+result+" count="+count+" bytes="+total);
                    string msg;
                    switch(result){
                        case "delivered":msg="已发送";break;
                        case "declined":msg="对方已拒绝";break;
                        case "cancelled":msg="已取消发送";break;
                        case "identity":msg="设备身份已变化，已停止发送";break;
                        case "busy":msg="当前正在传输，请稍后重试";break;
                        case "gone":msg="设备已离线，请重试";break;
                        case "invalid":msg="文件已变化，请重新选择";break;
                        case "timeout":msg="对方未响应，请重试";break;
                        default:msg="未能送达，请检查对方设备";break;
                    }
                    bool alone=txOnly;
                    job="";
                    if(alone)Stop("");else ClearTx();
                    if(result=="delivered"){screen="sent";OpenPanel(true);close.Start();}
                    else Note(msg);
                }
                Invalidate();return true;
        }
        return false;
    }
    bool SenderAction(string key){
        if(key=="pick"){PickFiles();return true;}
        if(key=="pickback"){
            if(screen=="confirm"){screen="devices";selectedPeer="";}else EndSearch();
            return true;
        }
        if(key=="prev"||key=="next"){page=Math.Max(0,Math.Min(Math.Max(0,(nearby.Count-1)/2),page+(key=="prev"?-1:1)));return true;}
        if(key.StartsWith("dst|")&&screen=="devices"){
            selectedPeer=key.Substring(4);
            if(nearby.Any(p=>p.Id==selectedPeer))screen="confirm";
            return true;
        }
        if(key=="go"){StartTransfer();return true;}
        if(key=="txcancel"&&Transmitting){if(!txCancel){txCancel=true;Send(new {@do="cancel",id=job});}return true;}
        return false;
    }
    static string[] Categories(){
        using(var data=typeof(Desk).Assembly.GetManifestResourceStream("Thor.Categories"))
        using(var r=new StreamReader(data))return r.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
    }
    static readonly Lazy<string[]> kinds=new Lazy<string[]>(Categories);
    static string FileKind(string path){
        string name=Path.GetFileName(path);
        int i=name.LastIndexOf('.');
        if(i<1)return "文件";
        string ext=name.Substring(i+1).ToLowerInvariant();
        foreach(string line in kinds.Value){
            var row=line.Split(' ');
            if(row.Skip(1).Contains(ext))return row[0];
        }
        return "文件";
    }
    static string BatchType(string[] paths){
        var types=paths.Select(FileKind).Distinct().ToList();
        if(types.Count==1)return types[0];
        if(types.Contains("安装包"))return "混合文件（含安装包）";
        if(types.All(t=>t=="图片"||t=="视频"))return "图片和视频";
        return "混合文件";
    }
    string BatchName=>count>1?txName+" 等 "+count+" 个文件":txName;
    void DrawSender(Graphics g){
        if(InPicker){
            IconButton(g,"pickback",12,11);
            Label(g,screen=="confirm"?"确认发送":"发送文件",54,12,235,18,Ink,true,false,32);
            IconButton(g,"close",308,11);
            Fill(g,Paper,16,55,328,57,15);
            Glyph(g,"file",30,71,23,Blue);Label(g,BatchName,64,60,258,14,Ink,true);
            Label(g,BatchType(selectedFiles)+"   ·   "+SizeText,64,83,256,12,Sub);
            if(screen=="devices"){
                Label(g,txHint==""?"附近的设备":txHint,22,119,252,13,Sub);
                if(page>0)IconButton(g,"prev",264,115);
                if((page+1)*2<nearby.Count)IconButton(g,"next",304,115);
                if(nearby.Count==0){
                    Glyph(g,"share",167,160,26,Blue);
                    Label(g,"正在查找手机和平板",15,189,330,15,Ink,true,true);
                    Label(g,"请在对方设备上开启华为分享",15,217,330,13,Sub,false,true);
                }
                for(int n=0;n<2&&page*2+n<nearby.Count;n++){
                    var dst=nearby[page*2+n];int y=150+61*n;string k="dst|"+dst.Id;
                    Fill(g,hover==k?Hover:Paper,16,y,328,55,15);
                    Glyph(g,dst.Kind=="tablet"?"tablet":"phone",30,y+15,24,Blue);
                    Label(g,dst.Name,65,y+4,247,14,Ink,true);Label(g,PeerPath(dst.Local,dst.Address),65,y+25,235,12,Sub);
                    Glyph(g,"arrow",308,y+18,17,Sub);Hit(k,16,y,328,55);
                }
            }else{
                var dst=nearby.FirstOrDefault(p=>p.Id==selectedPeer);
                if(dst==null)return;
                Label(g,"发送到",18,121,324,13,Sub,false,true);
                Label(g,dst.Name,18,146,324,17,Ink,true,true);
                Label(g,PeerPath(dst.Local,dst.Address),18,173,324,13,Sub,false,true);
                Button(g,"pickback","返回",18,221,155,false);Button(g,"go","发送",187,221,155,true);
            }
        }else{
            bool ok=screen=="sent";
            Fill(g,Paper,0,0,W,H,16);Fill(g,Mist,155,19,50,50,25);
            Glyph(g,ok?"ok":"share",166,30,28,Blue);
            Label(g,ok?"已发送":txCancel?"正在取消":txLabel,16,76,328,18,Ink,true,true,32);
            Label(g,peer,14,108,332,14,Sub,false,true);
            Label(g,BatchName,15,135,330,14,Ink,true,true);
            if(ok){Label(g,SizeText,15,162,330,13,Sub,false,true);Button(g,"close","完成",42,218,276,true);}
            else{
                float f=total==0?0:Math.Min(1,done/(float)total);
                Fill(g,Mist,32,179,240,6,3);if(f>0)Fill(g,Blue,32,179,240*f,6,3);
                Label(g,Math.Floor(f*100)+"%",275,169,60,13,Blue,true,true);
                Button(g,"txcancel","取消发送",22,218,151,false);Button(g,"close","收起",187,218,151,true);
            }
        }
    }
}
