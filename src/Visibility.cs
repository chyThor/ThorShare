// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

partial class Desk {
    readonly Timer visibilityTimer=new Timer{Interval=1000};
    DateTime allEnd;
    long allStart;
    string choice="hidden", applied="hidden";
    int TimeLeft {
        get {
            var elapsed=(Stopwatch.GetTimestamp()-allStart)*1000.0/Stopwatch.Frequency;
            return (int)Math.Max(0,Math.Min(600000,Math.Min(600000-elapsed,(allEnd-DateTime.UtcNow).TotalMilliseconds)));
        }
    }
    string Countdown=>TimeSpan.FromSeconds((TimeLeft+999)/1000).ToString(@"mm\:ss");
    void InitVisibility(){
        visibilityTimer.Tick+=(s,e)=>{
            if(choice!="all"){visibilityTimer.Stop();return;}
            if(TimeLeft==0)ExpireVisibility();
            else if(Visible&&(screen=="home"||screen=="visibility"))Invalidate();
        };
    }
    void ExpireVisibility(){
        if(choice!="all")return;
        choice="known";visibilityTimer.Stop();
        if(screen=="ask")Answer(false);
        if(ready&&!txOnly)Configure(scanning);
        Status();
    }
    void BeginPublic(){
        allStart=Stopwatch.GetTimestamp();allEnd=DateTime.UtcNow.AddMinutes(10);
        choice="all";visibilityTimer.Start();
    }
    void SelectMode(string next){
        if(job!=""||choosing||txOnly)return;
        if(next!="hidden"&&!loop&&worker==null&&!AccessForUserAction()){detail="未获得局域网权限";screen="home";return;}
        var page=screen;
        if(next=="hidden"){Stop("");}
        else {
            if(next=="all")BeginPublic();else{choice="known";visibilityTimer.Stop();}
            if(ready)Configure(false);else if(worker==null)Start();
        }
        if(page=="visibility")screen=page;
        Status();
    }
    bool VisibilityAction(string key){
        switch(key){
            case "visibility":screen="visibility";break;
            case "all":case "known":case "hidden":SelectMode(key);break;
            case "toggle":SelectMode(wanted?"hidden":"all");break;
            default:return false;
        }
        return true;
    }
    void VisibilityView(Graphics g){
        IconButton(g,"back",11,10);IconButton(g,"close",309,10);
        Glyph(g,"share",167,10,26,Blue);
        Label(g,"华为分享",0,35,W,17,Ink,true,true,29);
        Fill(g,Paper,16,72,328,135,16);
        void Row(int i,string key,string title){
            int y=72+45*i;
            bool active=choice==key;
            Color bg=hover==key?Hover:Paper;
            if(hover==key)Fill(g,bg,16,y,328,45,14);
            Color icon=key=="hidden"?Sub:active?Blue:Ink;
            Glyph(g,"share",32,y+12,21,icon);
            if(key=="known"){
                using(var b=new SolidBrush(bg))g.FillEllipse(b,43,y+21,13,13);
                using(var b=new SolidBrush(icon))g.FillEllipse(b,44.5f,y+22.5f,10,10);
                using(var b=new SolidBrush(bg)){g.FillEllipse(b,48,y+24,3,3);g.FillEllipse(b,46.5f,y+28,6,3.4f);}
            }
            Label(g,title,66,y,232,14.5f,active?Blue:Ink,active,false,45);
            if(active)Glyph(g,"ok",307,y+13,19,Blue);
            Hit(key,16,y,328,45);
            if(i<2)using(var pen=new Pen(Muted,0.8f))g.DrawLine(pen,67,y+45,329,y+45);
        }
        Row(0,"all","所有人可见（10 分钟）");
        Row(1,"known","仅分享过的设备可见");
        Row(2,"hidden","不可见");
        string hint=choice=="hidden"?"已关闭接收，仍可主动发送文件":
            !ready||applied!=choice?(detail!=""?detail:"正在开启接收…"):
            choice=="all"?Countdown+" 后仅分享过的设备可见":
            contactCount==0?"暂无记录，可先选择所有人可见":"已分享过的 "+contactCount+" 台设备可发现「"+device+"」";
        Label(g,hint,15,210,330,12,Sub,false,true,28);
        Label(g,"更多设置",90,242,180,14,Blue,true,true,34);
        Hit("settings",90,240,180,38);
    }
}
