// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Diagnostics;
using System.Windows.Forms;

[assembly:System.Reflection.AssemblyVersion("1.7.0.0")]
[assembly:System.Reflection.AssemblyFileVersion("1.7.0.0")]
[assembly:System.Reflection.AssemblyCopyright("Copyright (C) 2026 chyThor and ThorShare contributors")]

internal static partial class Host {
    internal sealed class Link {
        public string Adapter, Address;
        public int Prefix;
        public bool Wifi;
        public string Cidr => Address+"/"+Prefix;
        public string Key => Adapter+"|"+Cidr;
    }
    internal static int PrefixLength(IPAddress address,IPAddress mask){
        if(address.AddressFamily!=AddressFamily.InterNetwork || mask==null)return 0;
        var a=address.GetAddressBytes();var m=mask.GetAddressBytes();
        if(a[0]==0 || a[0]>=224 || a[0]==127 || (a[0]==169 && a[1]==254))return 0;
        int bits=0;bool zero=false,network=true,broadcast=true;
        for(int i=0;i<4;i++){
            int host=a[i]&(~m[i]&255);
            network &= host==0;broadcast &= host==255-m[i];
            for(int bit=128;bit>0;bit>>=1){
                if((m[i]&bit)==0)zero=true;
                else if(zero)return 0;
                else bits++;
            }
        }
        return bits>=8 && bits<=30 && !network && !broadcast?bits:0;
    }
    // Intersect Windows' physical adapter list with current preferred unicast addresses.
    public static Link[] Networks(){
        var links=new List<Link>();
        try {
            var physical=new HashSet<Guid>();
            using(var query=new ManagementObjectSearcher(@"root\StandardCimv2",
                "SELECT InterfaceGuid FROM MSFT_NetAdapter WHERE HardwareInterface = TRUE AND Virtual = FALSE AND (InterfaceType = 6 OR InterfaceType = 71)"))
            using(var rows=query.Get()){
                foreach(ManagementObject row in rows)using(row){
                    Guid id;if(Guid.TryParse((string)row["InterfaceGuid"],out id))physical.Add(id);
                }
            }
            foreach(var n in NetworkInterface.GetAllNetworkInterfaces()){
                Guid id;
                if(n.OperationalStatus!=OperationalStatus.Up||!Guid.TryParse(n.Id,out id)||!physical.Contains(id))continue;
                try{
                    foreach(var a in n.GetIPProperties().UnicastAddresses){
                        if(a.Address.AddressFamily!=AddressFamily.InterNetwork||a.DuplicateAddressDetectionState!=DuplicateAddressDetectionState.Preferred)continue;
                        int bits=PrefixLength(a.Address,a.IPv4Mask);
                        if(bits>0)links.Add(new Link{Adapter=n.Id,Address=a.Address.ToString(),Prefix=bits,Wifi=n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211});
                    }
                }catch(NetworkInformationException){continue;}
            }
        }catch(Exception e){Log("adapter query: "+e.GetType().Name);}
        return links.GroupBy(a=>a.Address).Where(g=>g.Count()==1).Select(g=>g.First()).OrderBy(a=>a.Key,StringComparer.Ordinal).ToArray();
    }
    public static string LabelFor(Link[] links){
        bool wifi=links.Any(a=>a.Wifi),wired=links.Any(a=>!a.Wifi);
        return wifi&&wired?"以太网 + Wi-Fi":wifi?"Wi-Fi":wired?"以太网":"等待网络";
    }
    public static bool NetworkOK(){return Networks().Length>0;}
    static dynamic Firewall(){return Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));}
    static string RuleName(string proto){return "ThorShare 1.7 - "+proto;}
    internal static dynamic LocalRule(string proto){
        dynamic rule=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
        rule.Name=RuleName(proto);
        rule.Description="Thor 华为分享 · 仅限直连局域网";
        rule.ApplicationName=Receiver;
        rule.Profiles=7;
        rule.Direction=1;
        rule.Protocol=proto=="UDP"?17:6;
        rule.LocalPorts=proto=="UDP"?"5684":"38790-38792";
        rule.RemoteAddresses="LocalSubnet";
        rule.InterfaceTypes="LAN,Wireless";
        rule.Action=1;
        rule.EdgeTraversal=false;
        rule.Enabled=true;
        return rule;
    }
    internal static bool Matches(dynamic r,string proto){
        return string.Equals((string)r.ApplicationName,Receiver,StringComparison.OrdinalIgnoreCase)
            &&r.Enabled && !r.EdgeTraversal && r.Profiles==7 && r.Direction==1 && r.Action==1
            &&string.Equals((string)r.RemoteAddresses,"LocalSubnet",StringComparison.OrdinalIgnoreCase)
            &&string.Equals((string)r.InterfaceTypes,"Lan,Wireless",StringComparison.OrdinalIgnoreCase)
            &&r.Protocol==(proto=="UDP"?17:6) && r.LocalPorts==(proto=="UDP"?"5684":"38790-38792");
    }
    static readonly string[] protocols={"UDP","TCP"};
    public static bool RulesOK(){
        try{
            dynamic fw=Firewall();
            foreach(string proto in protocols)if(!Matches(fw.Rules.Item(RuleName(proto)),proto))return false;
            return true;
        }catch{return false;}
    }
    // Only the explicit UAC action reaches this path. No network data or user paths are accepted as arguments.
    public static int FirewallAction(bool remove){
        if(!Admin)return 5;
        var created=new List<string>();
        try{
            dynamic rules=Firewall().Rules;
            foreach(string proto in protocols){
                dynamic rule=null;
                try{rule=rules.Item(RuleName(proto));}catch(System.IO.FileNotFoundException){}
                if(rule!=null && !Matches(rule,proto))throw new Exception("同名规则属于其他目录或已修改。请先从原目录移除规则。");
                if(remove){
                    if(rule!=null)rules.Remove(RuleName(proto));
                }else if(rule==null){
                    rules.Add(LocalRule(proto));created.Add(RuleName(proto));
                }
            }
            if(!remove && !RulesOK())throw new Exception("无法确认防火墙权限。");
            return 0;
        }catch(Exception e){
            foreach(var name in created)try{Firewall().Rules.Remove(name);}catch{}
            MessageBox.Show(e.Message,"Thor 华为分享");return 1;
        }
    }
    public static bool EnsureAccess(){
        if(RulesOK())return true;
        if(MessageBox.Show("允许在有线和 Wi-Fi 局域网查找设备并收发文件？\n\nWindows 将请求一次管理员授权，仅为本目录的传输程序添加本地子网规则。请在可信网络使用。","Thor 华为分享",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return false;
        try{
            using(var proc=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--install-firewall"){UseShellExecute=true,Verb="runas"})){
                proc.WaitForExit();return proc.ExitCode==0&&RulesOK();
            }
        }catch{return false;}
    }
}
