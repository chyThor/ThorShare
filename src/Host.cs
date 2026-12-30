// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
using System;
using System.Text;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.IO;

internal static partial class Host {
    public static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string Receiver=Path.Combine(Root,"ThorReceiver.exe");
    public static readonly string State=Path.Combine(Root,"..","state");
    public static void Log(string line) {
        try { Directory.CreateDirectory(State);
            string f=Path.Combine(State,Path.GetFileName(Path.GetFullPath(Root).TrimEnd(Path.DirectorySeparatorChar))=="staging"?"tests.log":"events.log");
            if(File.Exists(f)&&new FileInfo(f).Length>512000) File.WriteAllText(f,"");
            File.AppendAllText(f,DateTime.Now.ToString("O")+" "+line+Environment.NewLine);
        }catch{}
    }
    public static bool Admin { get {return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);} }
    [StructLayout(LayoutKind.Sequential)] struct SA{public IntPtr sid;public uint attr;}
    [StructLayout(LayoutKind.Sequential)] struct SI{public int cb;public IntPtr reserved,desk,title;public uint x,y,sx,sy,cx,cy,fill,flags;public ushort show,len;public IntPtr extra,input,output,error;}
    [StructLayout(LayoutKind.Sequential)] struct PI{public IntPtr process,thread;public int pid,tid;}
    [DllImport("advapi32",SetLastError=true)] static extern bool CreateRestrictedToken(IntPtr tok,uint flags,int count,ref SA disabled,int a,IntPtr b,int c,IntPtr d,out IntPtr result);
    [DllImport("advapi32",SetLastError=true)] static extern bool SetTokenInformation(IntPtr tok,int k,ref SA sa,int size);
    [DllImport("advapi32",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool CreateProcessAsUser(IntPtr tok,string app,StringBuilder cmd,IntPtr pa,IntPtr ta,bool inherit,int flags,IntPtr env,string dir,ref SI startup,out PI process);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
    static IntPtr Sid(string s){
        var id=new SecurityIdentifier(s);byte[] a=new byte[id.BinaryLength];id.GetBinaryForm(a,0);
        var m=Marshal.AllocHGlobal(a.Length);Marshal.Copy(a,0,m,a.Length);return m;
    }
    static void Check(bool success){if(!success)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());}
    public static void LimitedLaunch(string flags){
        var admin=new SA{sid=Sid("S-1-5-32-544")};var medium=new SA{sid=Sid("S-1-16-8192"),attr=32};
        IntPtr token=IntPtr.Zero;
        try{
            using(var identity=WindowsIdentity.GetCurrent()){
                Check(CreateRestrictedToken(identity.Token,1,1,ref admin,0,IntPtr.Zero,0,IntPtr.Zero,out token));
                Check(SetTokenInformation(token,25,ref medium,Marshal.SizeOf(typeof(SA))+12));
                // Only the private, reduced token gets this DACL. It owns the process pipes.
                var acl=new System.Security.AccessControl.RawSecurityDescriptor("D:(A;;GA;;;SY)(A;;GA;;;"+identity.User.Value+")").DiscretionaryAcl;
                var bytes=new byte[acl.BinaryLength];acl.GetBinaryForm(bytes,0);
                var buf=Marshal.AllocHGlobal(bytes.Length);
                try{Marshal.Copy(bytes,0,buf,bytes.Length);var def=new SA{sid=buf};
                    Check(SetTokenInformation(token,6,ref def,IntPtr.Size));}
                finally{Marshal.FreeHGlobal(buf);}
            }
            var si=new SI{cb=Marshal.SizeOf(typeof(SI))};PI pi;
            string app=System.Windows.Forms.Application.ExecutablePath;
            Check(CreateProcessAsUser(token,app,new StringBuilder("\""+app+"\" --limited "+flags),IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,Root,ref si,out pi));
            CloseHandle(pi.thread);CloseHandle(pi.process);
        }finally{if(token!=IntPtr.Zero)CloseHandle(token);Marshal.FreeHGlobal(admin.sid);Marshal.FreeHGlobal(medium.sid);}
    }
    public static string Integrity(){
        using(var id=WindowsIdentity.GetCurrent()){
            var m=Marshal.AllocHGlobal(256);
            try{int n; Check(GetTokenInformation(id.Token,25,m,256,out n));return new SecurityIdentifier(Marshal.ReadIntPtr(m)).Value;}
            finally{Marshal.FreeHGlobal(m);}
        }
    }
    [DllImport("advapi32",SetLastError=true)]static extern bool GetTokenInformation(IntPtr tok,int cls,IntPtr mem,int len,out int bytes);
}
