// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
using System;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using Microsoft.Win32.SafeHandles;

partial class Desk {
    readonly EventWaitHandle[] channel=new EventWaitHandle[8];
    readonly RegisteredWaitHandle[] watchers=new RegisteredWaitHandle[4];
    EventWaitHandle owner;
    [DllImport("kernel32",SetLastError=true)] static extern IntPtr OpenProcess(int access,bool inherit,int pid);
    void Attach(int parent){
        var h=OpenProcess(0x100000,false,parent);
        if(h==IntPtr.Zero)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        owner=new EventWaitHandle(false,EventResetMode.ManualReset);
        owner.SafeWaitHandle=new SafeWaitHandle(h,true);
        string key=@"Local\ThorDesk.Link."+Process.GetCurrentProcess().Id+".";
        for(int i=0;i<channel.Length;i++){
            bool first;
            channel[i]=new EventWaitHandle(false,(i==2||i==3||i==4)?EventResetMode.ManualReset:EventResetMode.AutoReset,key+i,out first);
            if(!first)throw new IOException("Duplicate event");
        }
        watchers[0]=ThreadPool.RegisterWaitForSingleObject(channel[0],(o,b)=>Post(()=>ActivatePanel(false)),null,-1,false);
        watchers[1]=ThreadPool.RegisterWaitForSingleObject(owner,(o,b)=>Post(Exit),null,-1,true);
        watchers[2]=ThreadPool.RegisterWaitForSingleObject(channel[5],(o,b)=>Post(()=>ActivatePanel(true)),null,-1,false);
        watchers[3]=ThreadPool.RegisterWaitForSingleObject(channel[7],(o,b)=>Post(()=>{
            if(!wanted&&worker==null&&!Visible&&!choosing&&job=="")Exit();
        }),null,-1,false);
        PublishStatus();
        // A live updater may hand off an already enabled idle receiver exactly once.
        // No persistent ON setting, no control over acceptance, no changes to network checks.
        var nonce=Environment.GetEnvironmentVariable("THOR_LIVE_UPDATE");
        Environment.SetEnvironmentVariable("THOR_LIVE_UPDATE",null);
        Guid keyId;
        if(Guid.TryParseExact(nonce,"N",out keyId)){
            try{
                using(var handoff=EventWaitHandle.OpenExisting(@"Local\ThorDesk.Update."+keyId.ToString("N"),
                    System.Security.AccessControl.EventWaitHandleRights.Synchronize)){
                    if(handoff.WaitOne(0)&&Host.NetworkOK()&&Host.RulesOK()){
                        Host.Log("resuming previously enabled receiver after live update");
                        // Updates may resume listening but never extend public visibility.
                        choice="known";Start();
                    }
                }
            }catch(Exception ex){Host.Log("update handoff ignored: "+ex.Message);}
        }
    }
    void ActivatePanel(bool check){
        if(exiting||choosing)return;
        if(check){
            // Diagnostics draw only into memory. Never show a form, change the switch or send input.
            if(Visible||wanted||worker!=null)return;
            using(var b=new Bitmap(450,360))using(var g=Graphics.FromImage(b)){Draw(g,1.25f);}
            channel[6].Set();return;
        }
        if(Visible&&!Transmitting&&!InPicker&&screen!="ask"&&screen!="progress"&&screen!="home"){
            close.Stop();screen="home";editor.Visible=false;
        }
        OpenPanel(false);
    }
    void PublishStatus(){
        if(channel[1]==null)return;
        int s=txOnly?0:Listening?3:worker!=null?1:wanted?2:0;
        if((s&1)!=0)channel[2].Set();else channel[2].Reset();
        if((s&2)!=0)channel[3].Set();else channel[3].Reset();
        channel[1].Set();
    }
    void Detach(){
        foreach(var w in watchers)if(w!=null)w.Unregister(null);
        if(channel[4]!=null)channel[4].Set();
        foreach(var c in channel)if(c!=null)c.Dispose();
        if(owner!=null)owner.Dispose();
    }
}
